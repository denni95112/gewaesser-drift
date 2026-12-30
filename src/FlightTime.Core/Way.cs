namespace FlightTime.Core;

/// <summary>Conditions for flying along a straight way.</summary>
/// <param name="Hover">Points per minute while hovering.</param>
/// <param name="Winds">Possible winds, the most expensive one counts.</param>
/// <param name="Extra">Headwind added to the forecast, m/s.</param>
/// <param name="Least">Smallest headwind that is expected, m/s.</param>
/// <param name="Speed">Highest speed over ground, m/s.</param>
public sealed record WayConditions(double Hover, IReadOnlyList<Vec> Winds, double Extra, double Least, double Density, double Speed);

public static class Way
{
    internal const double MinGroundSpeed = 3;

    /// <summary>
    /// Points per metre in the direction <paramref name="u"/> (length 1), infinity if it can not be flown. The worse of both
    /// flight modes counts.
    /// </summary>
    public static double CostPerMetre(Aircraft type, Vec u, WayConditions conditions)
    {
        double worst = 0;
        foreach (var wind in conditions.Winds)
        {
            var along = u.X * wind.X + u.Y * wind.Y;
            var across = Math.Abs(u.X * wind.Y - u.Y * wind.X);
            var headwind = Math.Max(conditions.Least, conditions.Extra - along);
            foreach (var airspeed in (ReadOnlySpan<double>)[type.Fast, type.Slow])
            {
                if (across >= airspeed) return double.PositiveInfinity;
                var ground = Math.Min(conditions.Speed, Math.Sqrt(airspeed * airspeed - across * across) - headwind);
                if (ground < MinGroundSpeed) return double.PositiveInfinity;
                var needed = Vec.Hypot(ground + headwind, across);
                worst = Math.Max(worst, conditions.Hover * Math.Max(0.9, type.Power(needed, conditions.Density)) / (60 * ground));
            }
        }
        return worst;
    }

    /// <summary>Points for climbing to the return height, descent and landing. DJI does not climb close to the take-off point.</summary>
    public static double LandingPoints(double hover, double height, double returnHeight, double distance)
    {
        var top = distance < 50 ? height : Math.Max(height, returnHeight);
        return hover / 60 * ((top - height) / 4 * 1.32 + top / 3 + 40);
    }

    /// <summary>How many times more a way against this wind costs than with it, both at the usual speed. Null: too much wind.</summary>
    public static double? AgainstWithRatio(Aircraft type, double windSpeed)
    {
        var against = Cost(-windSpeed);
        return double.IsInfinity(against) ? null : against / Cost(windSpeed);

        double Cost(double along) => CostPerMetre(type, new(0, 1), new(1, [new(0, along)], 0, double.NegativeInfinity, Air.Standard, FlightSettings.HomeSpeed));
    }
}

/// <summary>Everything that follows from settings, forecast and typed wind.</summary>
public sealed record HomeConditions(bool WindKnown, double Floor, double ColdPoints, bool TemperatureKnown, double ReturnHeight, WayConditions Way)
{
    private const double MaxForecastAge = 24;
    private const double MeasuredMargin = 2;
    private const double WarmBattery = 20;

    /// <param name="typedWind">Read from the controller, only the speed. It can only shorten the range.</param>
    /// <param name="measuredWind">Measured by the drone. It counts beside the forecast, the worse one decides.</param>
    /// <param name="battery">Temperature of the battery. A cold one needs more reserve, whatever the air has.</param>
    public static HomeConditions For(Aircraft type, FlightSettings settings, Wind? wind, double? typedWind, Vec? measuredWind = null, double? battery = null)
    {
        var vectors = wind is { Vectors.Count: > 0 } ? wind.Vectors : null;
        var known = vectors is not null && !(wind!.AgeHours > MaxForecastAge);
        // An old forecast is still used: losing it must never make the range larger
        var extra = vectors is null ? 0 : wind!.AgeHours <= 6 ? 3.3 : wind.AgeHours <= 12 ? 3.5 : 3.9;
        var typed = typedWind is { } value ? value + 1 : 0;
        // The last known temperature stays, an unknown one counts as the coldest
        var temperature = vectors is not null ? wind!.Temperature : null;
        double cold = 0;
        if (settings.ColdFloor)
        {
            // Without a forecast the battery itself tells whether it is cold
            cold = temperature is null ? battery >= WarmBattery ? 0 : type.Cold[0].Points : type.Cold.FirstOrDefault(entry => temperature < entry.Below).Points;
            cold = Math.Max(cold, battery < 10 ? 10 : battery < 15 ? 5 : 0);
        }
        var air = temperature is { } celsius ? Air.Density(celsius, wind!.Pressure ?? 1013.25) : 0;
        // The direction is only known to 45 degrees. The margin is smaller than for a forecast, but the wind can still change
        var winds = vectors ?? [Vec.Zero];
        if (measuredWind is { Length: > 0 } measured)
            winds = [.. winds, .. new[] { -22.5, 0, 22.5 }.Select(turn => measured.Turned(turn) * (Math.Max(0, measured.Length + MeasuredMargin - extra) / measured.Length))];
        return new(known, Math.Max(FlightSettings.LowestFloor, settings.Floor) + cold, cold, temperature is not null || battery is not null, settings.ReturnHeight, new(
            0, winds, extra,
            Math.Max(known ? settings.MinHeadwind : FlightSettings.UnknownHeadwind, typed),
            known && temperature is not null ? air : Math.Max(1.29, air), // unknown: cold air
            FlightSettings.HomeSpeed));
    }
}

/// <summary>
/// The printed card, a rule for the head: turn round below 30 % plus k per km.
/// </summary>
public static class TurnCard
{
    public const double Base = 30;
    /// <summary>Up to this wind in 100 m height, points per km. With more wind: do not fly out with the wind.</summary>
    public static readonly IReadOnlyList<(double UpTo, double PerKilometre)> Winds = [(4, 10), (7, 15), (9, 20)];

    /// <summary>Percent at which the crew turns round, null if it must not be that far away.</summary>
    public static int? Percent(double kilometres, double perKilometre, double coldPoints = 0)
    {
        var percent = Math.Ceiling(Base + coldPoints + perKilometre * kilometres);
        return percent > 95 ? null : (int)percent;
    }
}
