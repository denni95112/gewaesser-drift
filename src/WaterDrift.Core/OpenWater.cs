using FlightTime.Core;

namespace WaterDrift.Core;

/// <summary>What is known about the current outside of the river.</summary>
/// <param name="HighWaters">High waters at Helgoland, seconds since 1970, the clock of the atlas.</param>
/// <param name="Range">Range of the tide compared with the mean.</param>
/// <param name="Forecast">Forecast of the BSH, the oldest time first. Empty: only the atlas counts.</param>
public sealed record SeaState(IReadOnlyList<double> HighWaters, double Range, IReadOnlyList<CurrentField> Forecast)
{
    /// <summary>Between two times that are farther apart one is missing, seconds.</summary>
    private const double LongestStep = 3700;

    /// <summary>Is there a value for the whole span, without a gap?</summary>
    public bool HasForecast(double from, double to)
    {
        for (var i = Index(from); i >= 0 && i < Forecast.Count - 1 && Forecast[i + 1].Time - Forecast[i].Time <= LongestStep; i++)
            if (Forecast[i + 1].Time >= to) return true;
        return false;
    }

    /// <summary>The fields before and after this time.</summary>
    /// <returns>Null: before, after or in a gap.</returns>
    public (CurrentField Before, CurrentField After, double Part)? Around(double time)
    {
        var i = Index(time);
        if (i < 0 || i >= Forecast.Count - 1) return null;
        var (before, after) = (Forecast[i], Forecast[i + 1]);
        return after.Time - before.Time <= LongestStep ? (before, after, (time - before.Time) / (after.Time - before.Time)) : null;
    }

    /// <summary>Last field that is not later than this time, -1: none.</summary>
    private int Index(double time)
    {
        var (low, high) = (0, Forecast.Count);
        while (low < high)
        {
            var middle = (low + high) / 2;
            if (Forecast[middle].Time <= time) low = middle + 1; else high = middle;
        }
        return low - 1;
    }
}

/// <summary>Current in the Dollard and the Ems mouth from two sources that fail in different places: atlas and forecast.</summary>
public static class OpenWater
{
    /// <summary>The program calculates here: from the Rheiderland to Borkum, up to the islands.</summary>
    public const double West = 6.5, East = 7.255, South = 53.2, North = 53.6;
    /// <summary>East of here the fairway belongs to the river: the grids are much too slow in it.</summary>
    public const double RiverEnd = 7.178;
    /// <summary>The Geise dam between the fairway and the Dollard, up to Pogum.</summary>
    private static readonly GeoPoint[] Geise = [new(53.3282, RiverEnd), new(53.3282, 7.1879), new(53.3225, 7.2040), new(53.3207, 7.2252), new(53.3206, East)];

    /// <summary>Latitude of the dam.</summary>
    public static double Dam(double longitude)
    {
        for (var i = 1; i < Geise.Length; i++)
            if (longitude <= Geise[i].Longitude) return Geise[i - 1].Latitude + (Geise[i].Latitude - Geise[i - 1].Latitude) * Math.Max(0, longitude - Geise[i - 1].Longitude) / (Geise[i].Longitude - Geise[i - 1].Longitude);
        return Geise[^1].Latitude;
    }

    public static bool Contains(GeoPoint place) => place is { Longitude: >= West and < East, Latitude: >= South and <= North } && (place.Longitude < RiverEnd || place.Latitude < Dam(place.Longitude));

    /// <summary>Between the dam and the harbour of Emden: this is still the river, if it is water at all.</summary>
    public static bool IsFairway(GeoPoint place) => place is { Longitude: >= RiverEnd and < East, Latitude: < 53.34 } && place.Latitude >= Dam(place.Longitude);

    /// <summary>
    /// Whoever has drifted there is still followed and shown: Juist, Memmert, Norderney, the sea off Borkum. A search can not
    /// begin there, nothing has been checked.
    /// </summary>
    public const double FarWest = 6.35, FarEast = 7.6, FarNorth = 53.85;
    public static bool IsFollowed(GeoPoint place) => Contains(place) || place is { Longitude: >= FarWest and < FarEast, Latitude: >= South and <= FarNorth } && (place.Longitude < RiverEnd || place.Latitude > 53.4);

    /// <summary>Is the tide known at this time?</summary>
    public static bool IsKnown(SeaState sea, double time) => TidalAtlas.Coast.At(Knock, time, sea.HighWaters, sea.Range) is not null;
    private static readonly GeoPoint Knock = new(53.3288, 7.0076);

    /// <summary>
    /// Lasting error of the current, m/s, standard deviation of each direction. Measured at Eemshaven and at five points
    /// between Gatjebogen and Emden, a little more than found there.
    /// </summary>
    public static double Error(GeoPoint place) => Contains(place) ? 0.12 + 0.08 * Math.Clamp((place.Longitude - 6.88) / 0.1, 0, 1) : 0.25;

    /// <returns>From the other source where this one has no value. Null: on land, or nothing is known.</returns>
    public static Vec? Current(SeaState sea, GeoPoint place, double time, bool forecast) => Near(sea, place, time, forecast) ?? Near(sea, place, time, !forecast);

    private static Vec? Near(SeaState sea, GeoPoint place, double time, bool forecast)
    {
        if (At(sea, place, time, forecast) is { } current) return current;
        // On the flats and close to the shore the grids have no value: half of the nearest one
        var sum = Vec.Zero;
        var count = 0;
        foreach (var (north, east) in new[] { (0.008, 0.0), (-0.008, 0.0), (0.0, 0.0135), (0.0, -0.0135) })
            if (At(sea, new(place.Latitude + north, place.Longitude + east), time, forecast) is { } near)
            {
                sum += near;
                count++;
            }
        return count > 0 ? sum * (0.5 / count) : null;
    }

    private static Vec? At(SeaState sea, GeoPoint place, double time, bool forecast)
    {
        if (!forecast) return TidalAtlas.Coast.At(place, time, sea.HighWaters, sea.Range);
        return sea.Around(time) is var (before, after, part) && before.At(place) is { } a && after.At(place) is { } b ? a * (1 - part) + b * part : null;
    }
}
