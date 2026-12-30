using FlightTime.Core;

namespace WaterDrift.Core;

/// <summary>
/// Drift measured on site: the drone stood above something that floats low in the water, for example an orange.
/// </summary>
/// <param name="Start">Seconds since 1970.</param>
public sealed record Measurement(double Start, double End, Vec From, Vec To)
{
    /// <summary>After this time only the usual assumptions count again, seconds.</summary>
    public const double CountsFor = 7200;
    /// <summary>It says nothing about waters farther away, metres.</summary>
    public const double Reach = 4000;
    public const double ShortestTime = 60;
    /// <summary>GPS and the eye of the pilot: so exact is the way, metres.</summary>
    private const double Error = 5;

    public double Seconds => End - Start;
    public Vec Velocity => (To - From) * (1 / Math.Max(1, Seconds));
    /// <summary>Uncertainty of the speed, m/s.</summary>
    public double Uncertainty => Error / Math.Max(1, Seconds);

    /// <summary>1 = just measured, 0 = too old.</summary>
    public double Weight(double now) => Math.Clamp(1 - (now - End) / CountsFor, 0, 1);

    /// <summary>From many positions of the drone the best straight line, so that one bad position does not matter.</summary>
    /// <returns>Null: too short or too few positions.</returns>
    public static Measurement? Of(IReadOnlyList<(double Time, Vec Place)> track)
    {
        if (track.Count < 3 || track[^1].Time - track[0].Time < ShortestTime) return null;
        var time = track.Average(point => point.Time);
        var middle = new Vec(track.Average(point => point.Place.X), track.Average(point => point.Place.Y));
        double square = 0, x = 0, y = 0;
        foreach (var (t, place) in track)
        {
            square += (t - time) * (t - time);
            x += (t - time) * (place.X - middle.X);
            y += (t - time) * (place.Y - middle.Y);
        }
        var speed = new Vec(x / square, y / square);
        return new(track[0].Time, track[^1].Time, middle + speed * (track[0].Time - time), middle + speed * (track[^1].Time - time));
    }
}
