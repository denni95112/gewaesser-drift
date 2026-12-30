namespace FlightTime.Core;

public enum FlightState
{
    /// <summary>No statement: no samples or no take-off point.</summary>
    Unknown,
    /// <summary>One battery of a pair seems to have failed.</summary>
    Failure,
    /// <summary>Turn round now.</summary>
    Red,
    /// <summary>Turn round now, against this wind there is no safe way home from here.</summary>
    NoReturn,
    NoData,
    /// <summary>On the way home. Arrival is measured, null until then.</summary>
    Home,
    /// <summary>Landing reserve reached close to home.</summary>
    Near,
    /// <summary>Red in at most two minutes on the present course.</summary>
    Yellow,
    Ok
}

/// <summary>Result for one moment.</summary>
public sealed record FlightStatus
{
    public required double Time { get; init; }
    public FlightState State { get; init; }
    /// <summary>Age of the newest position, seconds.</summary>
    public double Age { get; init; }
    public double Percent { get; init; }
    public double? Distance { get; init; }
    public double Height { get; init; }
    /// <summary>Landing reserve that counts now, with the points for cold.</summary>
    public double Floor { get; init; }
    public double ColdPoints { get; init; }
    public bool TemperatureKnown { get; init; }
    public bool WindKnown { get; init; }
    /// <summary>Headwind on the way home used for the calculation, m/s.</summary>
    public double? Headwind { get; init; }
    /// <summary>Highest consumption of this flight compared with a usual battery.</summary>
    public double Consumption { get; init; } = 1;
    /// <summary>Battery at landing if the crew turns round now. Negative infinity: no way home. Can be below 0.</summary>
    public double? Arrival { get; init; }
    /// <summary>Seconds until red on the present course.</summary>
    public double? TurnIn { get; init; }
    /// <summary>Distance to the take-off point at that time.</summary>
    public double? TurnDistance { get; init; }
    /// <summary>Points the display lost at once (Failure).</summary>
    public double Drop { get; init; }
    /// <summary>Points between the two batteries of a pair (Failure).</summary>
    public double PairGap { get; init; }
    /// <summary>Wind measured by the drone, m/s and where the air moves.</summary>
    public Vec? MeasuredWind { get; init; }
    /// <summary>Percent for the way home as calculated by the drone.</summary>
    public double? HomeNeed { get; init; }
    /// <summary>NoData far away from home.</summary>
    public bool TurnBack { get; init; }
    /// <summary>Begin of red.</summary>
    public double? Since { get; init; }
    /// <summary>Percent per second on the present course.</summary>
    public double Burn { get; init; }
    /// <summary>Position when the crew has reacted, relative to the take-off point.</summary>
    public Vec? AheadPosition { get; init; }
    /// <summary>Arrival as calculated, also while it is measured on the way home.</summary>
    internal double Calculated { get; init; }
    internal double AheadPercent { get; init; }
    /// <summary>Points by which the drone itself expects a more expensive way home.</summary>
    internal double Dearer { get; init; }
    internal HomeConditions? Conditions { get; init; }
}

public sealed record TrackerOptions(Aircraft Type)
{
    public FlightSettings Settings { get; init; } = new();
    /// <summary>What counted at this time, if it was changed during the flight. Null: always the values above and below.</summary>
    public Func<double, ConditionsInForce>? InForce { get; init; }
    /// <summary>Wind that was known at this time.</summary>
    public Func<double, Wind?> Wind { get; init; } = _ => null;
    /// <summary>Wind speed read from the controller that counts at this time.</summary>
    public Func<double, double?> TypedWind { get; init; } = _ => null;
    /// <summary>Factor on the consumption for the payload, null = unknown.</summary>
    public double? Payload { get; init; }
    /// <summary>Consumption of this battery compared with the others. Only a higher one counts.</summary>
    public double BatteryFactor { get; init; } = 1;
}

/// <param name="Payload">Factor on the consumption, null = unknown.</param>
public readonly record struct ConditionsInForce(FlightSettings Settings, double? Payload, double BatteryFactor);

/// <summary>
/// Follows one flight from the take-off. What was once noticed (red, failed battery, high consumption) is kept, so
/// <see cref="Status"/> must be called for every step in between: <see cref="Replay"/> does that.
/// Rule: every input may only shorten the range, unknown is never 0. Formulas: docs/RECHENWEG.md
/// </summary>
public sealed class FlightTracker(TrackerOptions options)
{
    private const double MaxPairGap = 10; // up to 3 points are usual
    private const double MaxConsumption = 1.6; // more is no weak battery but a wrong value

    private readonly Aircraft type = options.Type;
    private readonly double baseHover = options.Type.Hover * Math.Max(1, options.Payload ?? options.Type.Payload);
    private readonly List<Sample> samples = [];
    private readonly List<double> shown = []; // percent as reported, also if it rises again
    private readonly List<double> model = []; // expected points since take-off, for every sample
    private double batteryFactor = options.BatteryFactor;
    private double consumption = 1;
    private double? redSince;
    private double? failureDrop;
    private double pairGap; // 0 = the pair is equally full
    private (int From, double Closing)? homeward;

    /// <summary>Take-off point or null.</summary>
    public Vec? Home { get; set; }
    public Sample? Last => samples.Count > 0 ? samples[^1] : null;
    /// <summary>Points a usual battery would have used since the take-off.</summary>
    public double ExpectedPoints => model.Count > 0 ? model[^1] : 0;

    /// <summary>
    /// After the same flight was calculated anew, for example with a new forecast: red does not disappear with that, it ends as
    /// always on the way home or with 5 points above the reserve.
    /// </summary>
    public void KeepRed(FlightTracker earlier) => redSince ??= earlier.redSince;

    /// <summary>Takes new cleaned samples.</summary>
    public void Add(IEnumerable<Sample> more)
    {
        foreach (var raw in more)
        {
            var last = Last;
            if (last is not null && raw.Time <= last.Time) continue;
            // The display never rises during a flight
            var sample = last is null ? raw : raw with { Percent = Math.Min(raw.Percent!.Value, last.Percent!.Value), Height = raw.Height ?? last.Height };
            samples.Add(sample);
            shown.Add(raw.Percent!.Value);
            var i = samples.Count - 1;
            if (last is null)
            {
                model.Add(0);
                continue;
            }
            var dt = sample.Time - last.Time;
            var wind = options.Wind(sample.Time);
            var moved = last.Position is { } from && sample.Position is { } to ? (to - from) * (1 / dt) : Vec.Zero;
            var air = sample.Measured?.Wind ?? (wind is { Vectors.Count: > 0 } ? wind.Vectors[0] : Vec.Zero);
            var climb = Math.Max(0, ((sample.Height ?? 0) - (last.Height ?? 0)) / dt);
            var density = wind?.Temperature is { } celsius ? Air.Density(celsius, wind.Pressure ?? 1013.25) : Air.Standard;
            model.Add(model[i - 1] + baseHover * type.Power((moved - air).Length, density) * (1 + 0.08 * Math.Min(climb, 6)) * dt / 60);
            NoticeFailure(i);
            NoticeConsumption(i);
        }
    }

    /// <summary>One battery of a pair fails: the display drops at once and stays there (accident of a M210: 97 -> 48 %).</summary>
    private void NoticeFailure(int i)
    {
        if (samples[i].Measured?.PairGap >= MaxPairGap && samples[i - 1].Measured?.PairGap >= MaxPairGap) pairGap = Math.Max(pairGap, samples[i].Measured!.PairGap!.Value);
        if (failureDrop is not null || i < 2) return;
        var start = i - 1;
        while (start > 0 && samples[i - 1].Time - samples[start - 1].Time <= 15) start--;
        if (start == i - 1) start--; // no data in between: compare with the last sample before the gap
        var drop = samples[start].Percent!.Value - samples[i - 1].Percent!.Value;
        var usual = 0.15 * Math.Max(0, samples[i - 1].Time - samples[start].Time - 15);
        // It has to stay there, one wrong value is no failure
        bool Stays(int k) => shown[k] <= samples[k].Percent + 3;
        if (drop >= 10 + usual && Stays(i - 1) && Stays(i)) failureDrop = drop;
    }

    /// <summary>Used against expected points of the last 8 minutes. Only a higher consumption counts, for the whole flight.</summary>
    private void NoticeConsumption(int i)
    {
        var start = i;
        while (start > 0 && samples[i].Time - samples[start - 1].Time <= 480 && samples[start].Time - samples[start - 1].Time <= 30) start--;
        var used = type.ToPoints(samples[start].Percent!.Value) - type.ToPoints(samples[i].Percent!.Value);
        var expected = model[i] - model[start];
        if (used < 5 || expected <= 0) return;
        const double prior = 0.15 * 0.15;
        var noise = 0.06 * 0.06 + Math.Pow(0.6 / used, 2);
        consumption = Math.Min(MaxConsumption, Math.Max(consumption, Math.Exp(Math.Log(used / expected) * prior / (prior + noise))));
    }

    private double HoverPoints => baseHover * Math.Max(type.Margin * Math.Max(1, batteryFactor), consumption * 1.05);

    private Vec? Velocity(int end)
    {
        const double span = 20;
        var last = samples[end];
        var i = end;
        while (i > 0 && last.Time - samples[i].Time < span) i--;
        var first = samples[i];
        var dt = last.Time - first.Time;
        return dt < 4 || dt > span + 30 || first.Position is not { } from || last.Position is not { } to ? null : (to - from) * (1 / dt);
    }

    /// <summary>Median of the last two minutes in the air, null without enough values.</summary>
    private Vec? MeasuredWind()
    {
        var winds = new List<Vec>();
        for (var i = samples.Count - 1; i >= 0 && samples[^1].Time - samples[i].Time <= 120; i--)
            if (samples[i] is { Height: > 15, Measured.Wind: { } wind }) winds.Add(wind);
        return winds.Count < 5 ? null : new(Statistics.Median(winds.Select(wind => wind.X))!.Value, Statistics.Median(winds.Select(wind => wind.Y))!.Value);
    }

    private double? DistanceAt(Sample sample) => Home is { } home && sample.Position is { } position ? position.DistanceTo(home) : sample.HomeDistance;

    /// <summary>Points for the way home. Without a take-off point only the distance is known: headwind all the way.</summary>
    private double PointsHome(Vec? point, double distance, double height, HomeConditions conditions)
    {
        var hover = HoverPoints;
        var landing = Way.LandingPoints(hover, height, conditions.ReturnHeight, distance);
        if (distance < 1) return landing;
        var way = conditions.Way with { Hover = hover };
        if (point is { } p) return Way.CostPerMetre(type, p * (-1 / distance), way) * distance + landing;
        var strongest = conditions.Way.Winds.Max(wind => wind.Length);
        return Way.CostPerMetre(type, new(1, 0), way with { Winds = [new(-strongest, 0)] }) * distance + landing;
    }

    /// <summary>Battery at landing after a way home from there, may be below 0.</summary>
    private double Arrival(double percent, Vec? point, double distance, double height, HomeConditions conditions)
    {
        var need = PointsHome(point, distance, height, conditions);
        return double.IsInfinity(need) ? double.NegativeInfinity : type.ToPercent(type.ToPoints(percent - type.Rounding) - need);
    }

    /// <summary>Percent per second at this speed over ground.</summary>
    private double Burn(Sample last, Vec? speed, HomeConditions conditions)
    {
        var percent = last.Percent!.Value;
        var airspeed = speed is { } v ? (v - conditions.Way.Winds[0]).Length : 0;
        var modelled = HoverPoints / 60 * Math.Max(1, type.Power(airspeed, conditions.Way.Density)) * type.WeightAt(percent);
        var reported = last.Remaining > 0 ? percent / last.Remaining.Value : 0;
        return Math.Min(0.15, Math.Max(modelled, reported));
    }

    /// <summary>Does the drone fly home? A search flies towards home, too, so this alone changes nothing.</summary>
    private void NoticeHomeward(int i)
    {
        var now = samples[i];
        var j = i;
        while (j > 0 && now.Time - samples[j].Time < 20) j--;
        var dt = now.Time - samples[j].Time;
        if (DistanceAt(now) is not { } distance || DistanceAt(samples[j]) is not { } earlier || dt < 10 || dt > 50)
        {
            homeward = null;
            return;
        }
        var closing = (earlier - distance) / dt;
        if (homeward is null)
        {
            if (closing >= 5 && distance > 50) homeward = (j, closing);
        }
        else
        {
            homeward = closing < 2 ? null : (homeward.Value.From, closing);
        }
    }

    /// <summary>On the way home the measured consumption counts: over the way flown and as reported by the drone.</summary>
    private double? HomewardArrival(int i)
    {
        var (from, closing) = homeward!.Value;
        var now = samples[i];
        var start = samples[from];
        var distance = DistanceAt(now)!.Value;
        var flown = DistanceAt(start)!.Value - distance;
        var used = start.Percent!.Value - now.Percent!.Value;
        var reported = new List<double>();
        for (var k = i; k >= from && now.Time - samples[k].Time <= 20; k--)
            if (samples[k].Remaining > 0) reported.Add(samples[k].Percent!.Value / samples[k].Remaining!.Value);
        double? rate = null;
        if (used >= 5 && flown > 200) rate = (used + 0.5) / flown;
        // The reported value follows a change with a delay of up to 30 s
        if (reported.Count >= 3 && now.Time - start.Time >= 60) rate = Math.Max(rate ?? 0, Statistics.Median(reported)!.Value / closing);
        if (rate is null) return null;
        var landing = Way.LandingPoints(HoverPoints, now.Height ?? 0, 0, 0) * type.WeightAt(now.Percent!.Value);
        return now.Percent!.Value - rate.Value * distance - landing;
    }

    private readonly record struct Moment(Vec? Point, double Distance, double Percent);

    public FlightStatus Status(double now)
    {
        if (samples.Count == 0) return new() { Time = now };
        var last = samples[^1];
        var settings = options.Settings;
        if (options.InForce?.Invoke(now) is { } current) (settings, batteryFactor) = (current.Settings, current.BatteryFactor);
        var measuredWind = MeasuredWind();
        var conditions = HomeConditions.For(type, settings, options.Wind(now), options.TypedWind(now), measuredWind, last.Measured?.Temperature);
        // Without a position the last known one counts, and its age
        var k = samples.Count - 1;
        while (k > 0 && DistanceAt(samples[k]) is null) k--;
        var located = samples[k];
        var known = DistanceAt(located);
        var age = Math.Max(0, now - (known is null ? last : located).Time);
        var height = last.Height ?? 0;
        var result = new FlightStatus
        {
            Time = now, Age = age, Percent = last.Percent!.Value, Distance = known, Height = height, Floor = conditions.Floor, ColdPoints = conditions.ColdPoints,
            TemperatureKnown = conditions.TemperatureKnown, WindKnown = conditions.WindKnown, Consumption = consumption,
            MeasuredWind = measuredWind, HomeNeed = last.Measured?.HomeNeed
        };
        if (pairGap > 0) return result with { State = FlightState.Failure, PairGap = pairGap };
        if (failureDrop is { } drop) return result with { State = FlightState.Failure, Drop = drop };
        if (known is not { } distance) return result;

        NoticeHomeward(k);
        var speed = Velocity(k) is { Length: >= 3 } moving ? moving : (Vec?)null;
        var point = Home is { } home && located.Position is { } position ? position - home : (Vec?)null;
        var ahead = Math.Min(age, FlightSettings.DataAge) + FlightSettings.Reaction;
        var burn = Burn(last, speed, conditions);
        var then = At(ahead);
        var headwind = conditions.Way.Least;
        if (point is { } p && distance > 1)
        {
            var u = p * (-1 / distance);
            foreach (var wind in conditions.Way.Winds) headwind = Math.Max(headwind, conditions.Way.Extra - u.X * wind.X - u.Y * wind.Y);
        }
        // The drone knows its speed and height for the way home. If it expects a dearer one, that counts, never a cheaper one
        var arrival = Value(ahead);
        var dearer = last.Measured?.HomeNeed is { } need && double.IsFinite(arrival) ? Math.Max(0, arrival - (then.Percent - need)) : 0;
        arrival -= dearer;
        result = result with { Arrival = arrival, Calculated = arrival, Burn = burn, Headwind = headwind, AheadPosition = then.Point, AheadPercent = then.Percent, Dearer = dearer, Conditions = conditions };

        // Red ends when the way home is measured, not when it begins
        if (homeward is not null && age <= FlightSettings.DataAge && HomewardArrival(k) is { } measured)
        {
            redSince = null;
            return result with { State = FlightState.Home, Arrival = measured };
        }
        var shortage = arrival < conditions.Floor;
        var farthest = Math.Max(distance, then.Distance);
        if (shortage && farthest > FlightSettings.NearHome) redSince ??= now;
        else if (redSince is not null && arrival >= conditions.Floor + 5) redSince = null;
        // Red stays red without data. Close to home the reserve alone is no alarm, but no way home or an almost empty battery is
        if (redSince is not null || (farthest > FlightSettings.AtHome && arrival < FlightSettings.Critical))
            return result with { State = double.IsNegativeInfinity(arrival) ? FlightState.NoReturn : FlightState.Red, Since = redSince ?? now, TurnIn = 0 };
        if (age > FlightSettings.DataAge) return result with { State = FlightState.NoData, TurnBack = distance > FlightSettings.NearHome };
        if (shortage) return result with { State = FlightState.Near, TurnIn = 0 };
        if (homeward is not null) return result with { State = FlightState.Home, Arrival = null }; // not measured yet

        for (var t = 30; t <= 1800; t += 30)
        {
            if (Value(ahead + t) - dearer >= conditions.Floor) continue;
            double low = t - 30, high = t;
            for (var n = 0; n < 4; n++)
            {
                var middle = (low + high) / 2;
                if (Value(ahead + middle) - dearer >= conditions.Floor) low = middle;
                else high = middle;
            }
            var turnDistance = At(ahead + low).Distance;
            var soon = low <= FlightSettings.WarnBefore && turnDistance > FlightSettings.NearHome;
            return result with { State = soon ? FlightState.Yellow : FlightState.Ok, TurnIn = low, TurnDistance = turnDistance };
        }
        return result with { State = FlightState.Ok };

        // Where the drone is and what is left after these seconds
        Moment At(double seconds)
        {
            var there = point is { } from ? from + (speed ?? Vec.Zero) * seconds : (Vec?)null;
            return new(there, there?.Length ?? distance + (speed?.Length ?? 0) * seconds, last.Percent!.Value - burn * seconds);
        }

        double Value(double seconds)
        {
            var moment = At(seconds);
            return Arrival(moment.Percent, moment.Point, moment.Distance, height, conditions);
        }
    }

    /// <summary>
    /// Line on the map: from every point inside, the drone still gets home with the reserve. Its edge fits exactly to state Red.
    /// </summary>
    /// <param name="later">Seconds from now for which the line shall still count. The battery of that time is used.</param>
    /// <returns>Points in the same coordinates as the samples, or null.</returns>
    public IReadOnlyList<Vec>? Border(FlightStatus status, int directions = 72, double later = 0)
    {
        if (Home is not { } home || status.AheadPosition is not { } point || status.Conditions is not { } conditions) return null;
        if (status.Calculated < status.Floor || status.Arrival < status.Floor) return null;
        if (status.State is FlightState.Failure or FlightState.NoData) return null;
        var left = type.ToPoints(status.AheadPercent - status.Burn * later - status.Dearer - type.Rounding) - type.ToPoints(conditions.Floor);
        var onward = conditions.Way with { Hover = HoverPoints, Least = 0 };
        if (later > 0 && !Fits(Vec.Zero)) return null;
        var line = new Vec[directions];
        for (var k = 0; k < directions; k++)
        {
            var angle = 2 * Math.PI * k / directions;
            var u = new Vec(Math.Sin(angle), Math.Cos(angle));
            double r = 0;
            while (r < 15000 && Fits(u * (r + 250))) r += 250;
            var high = r + 250;
            for (var n = 0; n < 5; n++)
            {
                var middle = (r + high) / 2;
                if (Fits(u * middle)) r = middle;
                else high = middle;
            }
            line[k] = home + u * r;
        }
        return line;

        bool Fits(Vec target)
        {
            var way = target - point;
            var d = way.Length;
            var outbound = d < 1 ? 0 : Way.CostPerMetre(type, way * (1 / d), onward) * d;
            return outbound + PointsHome(target, target.Length, status.Height, conditions) <= left;
        }
    }
}

/// <summary>Follows a recorded flight as it would have been seen live.</summary>
public static class Replay
{
    /// <summary>Seconds between two calculations.</summary>
    public const double Step = 10;

    /// <param name="until">Stop at this time, null = to the end.</param>
    /// <param name="look">Called after every step, for example to draw the line of that moment.</param>
    public static (FlightTracker Tracker, List<FlightStatus> Results) Follow(Flight flight, TrackerOptions options, double? until = null, Action<FlightTracker, FlightStatus>? look = null)
    {
        var tracker = new FlightTracker(options);
        var results = new List<FlightStatus>();
        if (flight.Samples.Count == 0) return (tracker, results);
        var end = until ?? flight.Samples[^1].Time;
        var next = 0;
        for (var t = flight.Samples[0].Time; ; t = Math.Min(end, t + Step))
        {
            var from = next;
            while (next < flight.Samples.Count && flight.Samples[next].Time <= t) next++;
            if (next > from)
            {
                tracker.Home = Telemetry.FindHome(flight.Ground, flight.Samples[..next]);
                tracker.Add(flight.Samples[from..next]);
            }
            results.Add(tracker.Status(t));
            look?.Invoke(tracker, results[^1]);
            if (t >= end) return (tracker, results);
        }
    }
}
