namespace FlightTime.Core;

/// <summary>A way home from at least 500 m: what it really used against what was calculated when the drone set off.</summary>
public sealed record WayHome
{
    /// <summary>Begin, seconds since 1970.</summary>
    public required double Time { get; init; }
    public required double Distance { get; init; }
    /// <summary>False for a flight that ended somewhere else.</summary>
    public required bool Arrived { get; init; }
    /// <summary>It never came closer, somebody has to look at it.</summary>
    public bool Unjudged { get; init; }
    /// <summary>Average speed over ground, m/s.</summary>
    public double? Speed { get; init; }
    public double? Percent { get; init; }
    public double? Used { get; init; }
    /// <summary>Seconds of hovering on the way.</summary>
    public double? Pause { get; init; }
    public double? Headwind { get; init; }
    public bool WindKnown { get; init; }
    /// <summary>Points calculated without any margin.</summary>
    public double? Expected { get; init; }
    /// <summary>Points calculated with all margins as in the display. Null: too much wind.</summary>
    public double? Cautious { get; init; }
    /// <summary>More than 0: the display was too optimistic.</summary>
    public double? Excess { get; init; }
    /// <summary>Percent as calculated by the drone itself when it set off.</summary>
    public double? Drone { get; init; }
}

public sealed record FirstRed(double Percent, double Distance);

/// <summary>Summary of a finished flight.</summary>
/// <param name="Time">Take-off, seconds since 1970.</param>
/// <param name="Battery">Serial numbers, null if they are not reported.</param>
/// <param name="Factor">Used against expected points of the whole flight, 1 = usual, null if less than 15 points were used.</param>
public sealed record FlightSummary(
    double Time, double Minutes, double From, double To, double Farthest, double? Factor, IReadOnlyList<WayHome> WaysHome, FirstRed? Red, string? Battery = null, int? Cycles = null);

/// <summary>After the landing: was the calculation careful enough, and how good are the batteries?</summary>
public static class Evaluation
{
    private const double Farthest = 500; // shorter ways home say nothing
    private const double Arrived = 100;

    public static FlightSummary Analyse(Flight flight, TrackerOptions options)
    {
        var type = options.Type;
        var first = flight.Samples[0];
        var last = flight.Samples[^1];
        var (tracker, results) = Replay.Follow(flight, options);
        var used = type.ToPoints(first.Percent!.Value) - type.ToPoints(last.Percent!.Value);
        double? factor = used >= 15 && tracker.ExpectedPoints > 0 ? Whole(1000 * used / tracker.ExpectedPoints) / 1000 : null;
        var red = results.FirstOrDefault(result => result.State is FlightState.Red or FlightState.NoReturn);
        return new(
            first.Time, Statistics.Rounded((last.Time - first.Time) / 60)!.Value, first.Percent.Value, last.Percent.Value,
            Whole(Math.Max(0, flight.Samples.Max(sample => sample.HomeDistance ?? 0))), factor, WaysHome(flight, options),
            red is null ? null : new(red.Percent, Whole(red.Distance!.Value)),
            last.Measured?.Battery, last.Measured?.Cycles);
    }

    public static List<WayHome> WaysHome(Flight flight, TrackerOptions options)
    {
        var ways = new List<WayHome>();
        if (Telemetry.FindHome(flight.Ground, flight.Samples) is not { } home) return ways;
        var located = flight.Samples.Where(sample => sample.Position is not null).ToList();
        var distance = located.Select(sample => sample.Position!.Value.DistanceTo(home)).ToArray();
        var from = 0;
        while (from < located.Count)
        {
            var arrives = Array.FindIndex(distance, from + 1 < distance.Length ? from + 1 : distance.Length, d => d < Arrived);
            var arrived = arrives != -1;
            var end = arrived ? arrives : located.Count - 1;
            var far = from;
            for (var i = from; i <= end; i++) if (distance[i] >= distance[far]) far = i;
            // Not at home: up to the closest point after the farthest one
            if (!arrived)
            {
                end = far;
                for (var i = far; i < located.Count; i++) if (distance[i] < distance[end]) end = i;
            }
            if (distance[far] >= Farthest)
            {
                var start = far;
                while (start < end && distance[start] > distance[far] - 50) start++;
                var way = distance[far] - distance[end] >= Farthest - Arrived ? Judge(options, located[start..(end + 1)], distance[start], distance[end], home) : null;
                if (way is not null) ways.Add(way with { Arrived = arrived });
                else if (!arrived) ways.Add(new() { Time = located[far].Time, Distance = Whole(distance[far]), Arrived = false, Unjudged = true });
            }
            if (!arrived) break;
            // The next way home begins after the drone has left again
            from = end + 1;
            while (from < located.Count && distance[from] < Arrived) from++;
        }
        return ways;
    }

    /// <summary>Null if this was no way home: a search towards home or many detours.</summary>
    private static WayHome? Judge(TrackerOptions options, List<Sample> way, double from, double to, Vec home)
    {
        const double still = 1; // m/s
        const double minPause = 20;
        const double slow = 5;
        var type = options.Type;
        var a = way[0];
        var b = way[^1];
        // Hovering on the way costs, but it is no mistake of the calculation
        double pause = 0, standing = 0, path = 0;
        for (var i = 1; i <= way.Count; i++)
        {
            if (i < way.Count)
            {
                var dt = way[i].Time - way[i - 1].Time;
                var step = way[i].Position!.Value.DistanceTo(way[i - 1].Position!.Value);
                path += step;
                if (dt <= 30 && step < still * dt)
                {
                    standing += dt;
                    continue;
                }
            }
            if (standing >= minPause) pause += standing;
            standing = 0;
        }
        var speed = (from - to) / Math.Max(1, b.Time - a.Time - pause);
        // What the display calculated with when the drone set off for home
        var now = options.InForce?.Invoke(a.Time) ?? new(options.Settings, options.Payload, options.BatteryFactor);
        var conditions = HomeConditions.For(type, now.Settings, options.Wind(a.Time), options.TypedWind(a.Time), a.Measured?.Wind);
        var hover = type.Hover * Math.Max(1, now.Payload ?? type.Payload);
        var u = (home - a.Position!.Value).Unit();
        var percent = a.Percent!.Value;
        var winds = way.Select(sample => sample.Measured?.Wind).OfType<Vec>().ToList();
        // Without any margin: the wind that was measured on the way, or the forecast
        var air = winds.Count >= 5 ? new(Statistics.Median(winds.Select(wind => wind.X))!.Value, Statistics.Median(winds.Select(wind => wind.Y))!.Value) : conditions.Way.Winds[0];
        var headwind = -(u.X * air.X + u.Y * air.Y);
        // Slow but straight and against a strong wind: held up by it, exactly the way home that must be looked at. Otherwise a search
        if (speed < slow && (path > 1.2 * (from - to) || speed + headwind < 10)) return null;
        var cautious = Use(conditions.Way with { Hover = hover * type.Margin * Math.Max(1, now.BatteryFactor) });
        var used = percent - b.Percent!.Value;
        return new()
        {
            Time = a.Time, Distance = Whole(from), Arrived = false, Speed = Statistics.Rounded(speed), Percent = percent, Used = used, Pause = Whole(pause),
            Headwind = Statistics.Rounded(headwind), WindKnown = conditions.WindKnown,
            Expected = Statistics.Rounded(Use(conditions.Way with { Hover = hover, Winds = [air], Extra = 0, Least = double.NegativeInfinity, Speed = Math.Max(Way.MinGroundSpeed, speed) })),
            Cautious = Statistics.Rounded(cautious), Excess = Statistics.Rounded(used - cautious), Drone = a.Measured?.HomeNeed
        };

        double? Use(WayConditions way)
        {
            var cost = Way.CostPerMetre(type, u, way);
            return double.IsInfinity(cost) ? null : percent - type.ToPercent(type.ToPoints(percent) - cost * (from - to) - way.Hover * pause / 60);
        }
    }

    private static double Whole(double value) => Math.Floor(value + 0.5);
}

/// <summary>One flight and the battery that was used.</summary>
public sealed class BatteryFlight
{
    public required double Time { get; init; }
    public required double Minutes { get; init; }
    public required double From { get; init; }
    public required double To { get; init; }
    public double? Factor { get; init; }
    /// <summary>Assigned by hand.</summary>
    public bool Fixed { get; init; }
    public long? Battery { get; set; }
}

public readonly record struct BatteryUse(double Time, long Battery);

/// <param name="More">Consumption compared with the other batteries in percent, null = not comparable yet.</param>
/// <param name="Weak">Certainly weaker than the others.</param>
public sealed record BatteryComparison(int Flights, double? More, double? Uncertain, bool Weak);

public static class Batteries
{
    /// <summary>
    /// Which battery was in the drone? A choice counts for the flight during which it was made, or that follows within half an
    /// hour, and for the next ones, as long as the battery was not changed.
    /// </summary>
    /// <param name="flights">Of one drone in the order of time.</param>
    /// <param name="uses">Choices on the live page in the order of time.</param>
    public static void Assign(IEnumerable<BatteryFlight> flights, IReadOnlyList<BatteryUse> uses)
    {
        BatteryFlight? before = null;
        foreach (var flight in flights)
        {
            var end = flight.Time + flight.Minutes * 60 + 30;
            // Chosen after the last landing: it is for this flight
            var from = Math.Min(flight.Time - 5, Math.Max(flight.Time - 1800, before is null ? 0 : before.Time + before.Minutes * 60 + 30));
            var own = uses.Where(use => use.Time > from && use.Time <= end).Select(use => (long?)use.Battery).LastOrDefault();
            var same = before is not null && flight.Time - before.Time < 4 * 3600 && flight.From < before.To + 2;
            if (!flight.Fixed) flight.Battery = own ?? (same ? before!.Battery : null);
            before = flight;
        }
    }

    /// <summary>
    /// Compares the batteries of one type. Every flight is compared with the flights of the other batteries in the same weeks,
    /// so that winter and summer do not count.
    /// </summary>
    public static Dictionary<long, BatteryComparison> Compare(IEnumerable<BatteryFlight> flights)
    {
        const double prior = 0.07; // spread between batteries
        const double noise = 0.08; // spread between flights
        const double window = 60 * 86400;
        var usable = flights.Where(flight => flight.Battery is > 0 && flight.Factor > 0).ToList();
        var result = new Dictionary<long, BatteryComparison>();
        foreach (var group in usable.GroupBy(flight => flight.Battery!.Value))
        {
            var others = usable.Where(flight => flight.Battery != group.Key).ToList();
            var differences = new List<double>();
            foreach (var flight in group)
            {
                var near = others.Where(other => Math.Abs(other.Time - flight.Time) <= window).ToList();
                var compare = near.Count >= 3 ? near : others;
                if (compare.Count >= 3) differences.Add(Math.Log(flight.Factor!.Value) - Statistics.Median(compare.Select(other => Math.Log(other.Factor!.Value)))!.Value);
            }
            var own = group.Count();
            if (differences.Count == 0)
            {
                result[group.Key] = new(own, null, null, false);
                continue;
            }
            // One odd flight must not decide: far away values count less
            var mean = Statistics.Median(differences)!.Value;
            for (var round = 0; round < 5; round++)
            {
                double weights = 0, sum = 0;
                foreach (var difference in differences)
                {
                    var weight = 1 / (1 + Math.Pow((difference - mean) / noise, 2) / 4);
                    weights += weight;
                    sum += difference * weight;
                }
                mean = sum / (weights + Math.Pow(noise / prior, 2));
            }
            var deviation = Math.Sqrt(1 / (1 / (prior * prior) + differences.Count / (noise * noise)));
            result[group.Key] = new(own, Statistics.Rounded(100 * (Math.Exp(mean) - 1)), Statistics.Rounded(100 * 1.3 * deviation),
                differences.Count >= 5 && mean - 1.9 * deviation > 0.05);
        }
        return result;
    }

    /// <summary>Factor on the consumption that counts live. Only a higher one, and only with enough flights.</summary>
    public static double? LiveFactor(BatteryComparison? comparison) =>
        comparison is { Flights: >= 10, More: > 0 } ? Math.Min(1.3, 1 + comparison.More.Value / 100) : null;
}
