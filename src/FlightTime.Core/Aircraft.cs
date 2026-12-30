namespace FlightTime.Core;

/// <summary>From this percentage on the display falls by this factor faster than <see cref="Aircraft.Hover"/>.</summary>
public readonly record struct Weight(double From, double Factor);

/// <summary>Below this temperature these points are added to the landing reserve.</summary>
public readonly record struct ColdReserve(double Below, double Points);

/// <summary>
/// Start values of a type of drone. Where they come from: docs/GRUNDLAGEN.md
/// </summary>
/// <param name="Hover">Percent per minute while hovering, new battery.</param>
/// <param name="Margin">Factor on hover for the spread between flights, more without own data.</param>
/// <param name="A">Power against airspeed: 1 - A*x² + B*x³ with x = airspeed / BestSpeed.</param>
/// <param name="B">See A.</param>
/// <param name="BestSpeed">Airspeed with the longest range, m/s.</param>
/// <param name="Fast">Airspeed that can be reached in sport mode, m/s.</param>
/// <param name="Slow">The same in normal mode.</param>
/// <param name="Payload">Factor on hover for an unknown payload (M300: DJI gives 31 instead of 43 min with 2.7 instead of 0.7 kg).</param>
/// <param name="Rounding">Points taken off the display, 2 for a pair of batteries.</param>
/// <param name="CycleLimit">Charging cycles for which DJI rates the battery.</param>
public sealed record Aircraft(
    string Id, string Name, double Hover, double Margin, double A, double B, double BestSpeed, double Fast, double Slow,
    double Payload, double Rounding, int CycleLimit, IReadOnlyList<Weight> Weights, IReadOnlyList<ColdReserve> Cold)
{
    public static readonly Aircraft M30T = new("M30T", "Matrice 30T", 2.95, 1.10, 0.816, 0.908, 14, 23, 17, 1, 2, 400,
        [new(40, 1), new(0, 1.05)], [new(0, 5), new(5, 3)]);

    public static readonly Aircraft M4T = new("M4T", "Matrice 4T", 3.05, 1.10, 0.984, 0.992, 14, 21, 17, 1, 1, 200,
        [new(90, 1.35), new(80, 1.15), new(70, 1.05), new(40, 1), new(0, 1.05)], [new(0, 10), new(10, 5)]);

    public static readonly Aircraft M300 = new("M300", "Matrice 300 RTK", 2.33, 1.25, 0.816, 0.908, 14, 23, 17, 1.39, 2, 200,
        [new(40, 1), new(0, 1.05)], [new(0, 5), new(5, 3)]);

    public static readonly IReadOnlyList<Aircraft> All = [M30T, M4T, M300];

    public static Aircraft? ById(string? id) => All.FirstOrDefault(type => type.Id == id);

    /// <summary>Name of the model in UAV-BOS -> type, null for all others: they get no values.</summary>
    public static Aircraft? ByModel(string? model)
    {
        var name = (model ?? "").ToUpperInvariant();
        foreach (var part in new[] { "MATRICE", "DJI", " ", "_", "-" }) name = name.Replace(part, "");
        return name switch
        {
            "30" or "30T" or "30SERIES" or "M30" or "M30T" or "M30SERIES" => M30T,
            "4T" or "4E" or "4SERIES" or "M4T" or "M4E" or "M4SERIES" => M4T,
            "300" or "300RTK" or "M300" or "M300RTK" => M300,
            _ => null
        };
    }

    // One percent does not always last equally long. "Points" are percent of a display that falls evenly.

    internal double WeightAt(double percent)
    {
        foreach (var weight in Weights) if (percent >= weight.From) return weight.Factor;
        return Weights[^1].Factor;
    }

    public double ToPoints(double percent)
    {
        if (percent <= 0) return percent / Weights[^1].Factor;
        double points = 0;
        var top = percent;
        foreach (var weight in Weights)
        {
            if (top <= weight.From) continue;
            points += (top - weight.From) / weight.Factor;
            top = weight.From;
        }
        return points;
    }

    public double ToPercent(double points)
    {
        if (points <= 0) return points * Weights[^1].Factor;
        double percent = 0;
        var rest = points;
        for (var i = Weights.Count - 1; i >= 0; i--)
        {
            var to = i > 0 ? Weights[i - 1].From : double.PositiveInfinity;
            var part = (to - Weights[i].From) / Weights[i].Factor;
            if (rest <= part) return percent + rest * Weights[i].Factor;
            percent = to;
            rest -= part;
        }
        return percent;
    }

    /// <summary>
    /// Power compared with hovering. Cold air costs more, thin warm air is never counted as an advantage.
    /// </summary>
    public double Power(double airspeed, double density = Air.Standard)
    {
        var x = airspeed / BestSpeed;
        return Math.Max(0.85, 1 - A * x * x + B * Math.Pow(Math.Max(1, density / Air.Standard), 1.5) * x * x * x);
    }
}

/// <summary>What the crew can change. The defaults are explained in docs/RECHENWEG.md.</summary>
public sealed record FlightSettings
{
    /// <summary>Lowest battery at landing, never below <see cref="LowestFloor"/>.</summary>
    public double Floor { get; init; } = 25;
    /// <summary>More reserve when it is cold.</summary>
    public bool ColdFloor { get; init; } = true;
    /// <summary>Height for the way home set in DJI Pilot, m.</summary>
    public double ReturnHeight { get; init; } = 100;
    /// <summary>Headwind that is always expected on the way home, also in calm air, m/s.</summary>
    public double MinHeadwind { get; init; } = 7;

    public const double LowestFloor = 20;
    /// <summary>Headwind without a forecast.</summary>
    public const double UnknownHeadwind = 10;
    /// <summary>Fastest way home over ground, m/s.</summary>
    public const double HomeSpeed = 15;
    /// <summary>Seconds until the crew has turned the drone.</summary>
    public const double Reaction = 20;
    /// <summary>Closer than this the landing reserve alone is no alarm, only a note.</summary>
    public const double NearHome = 500;
    /// <summary>Battery at landing that is an alarm at any distance ...</summary>
    public const double Critical = 10;
    /// <summary>... except directly at the take-off point.</summary>
    public const double AtHome = 50;
    /// <summary>Seconds between yellow and red.</summary>
    public const double WarnBefore = 120;
    /// <summary>Older data give no statement, seconds.</summary>
    public const double DataAge = 30;
}
