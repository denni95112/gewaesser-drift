using FlightTime.Core;

namespace WaterDrift.Core;

/// <summary>What the crew knows. Times in seconds since 1970.</summary>
/// <param name="Radius">How exact the place is, metres.</param>
/// <param name="WentUnder">True: was seen going under. False: certainly floats. Null: unknown.</param>
/// <param name="IsSheltered">Trees or houses along the canal.</param>
public sealed record LastSeen(Vec Place, double Radius, double Earliest, double Latest, DriftObject What, bool? WentUnder, CanalFlow Flow, bool IsSheltered);

/// <summary>Wind in 10 m height.</summary>
/// <param name="Direction">Points to where the air moves, m/s, mean since the last sighting. Null: unknown.</param>
/// <param name="Hours">Every hour since then, the last one is now.</param>
/// <param name="Typed">Speed without a direction, entered by the crew, m/s.</param>
/// <param name="Missing">Share of the time since the last sighting for which nothing is known, 0 to 1.</param>
public sealed record SurfaceWind(Vec? Direction, IReadOnlyList<Vec>? Hours = null, double? Typed = null, double Missing = 0)
{
    /// <summary>
    /// The same hours with their time, and those that come. Two hours to the one side and two back are no calm: what was
    /// pressed ashore in the first ones can still lie there.
    /// </summary>
    public IReadOnlyList<(double Time, Vec Wind)>? Series { get; init; }

    /// <returns>Null: nothing is known about this hour.</returns>
    public Vec? At(double time)
    {
        if (Series is null) return null;
        (double Away, Vec Wind)? best = null;
        foreach (var (hour, wind) in Series)
            if (Math.Abs(hour - time) is var away && away <= 2700 && !(best?.Away <= away)) best = (away, wind);
        return best?.Wind;
    }


    /// <summary>Assumed in every direction when nothing is known.</summary>
    public const double Unknown = 10;
    public double Speed => Direction?.Length ?? Typed ?? Unknown;
    public bool HasGaps => Missing > 0;
    /// <summary>For places and hours that count one by one.</summary>
    internal IEnumerable<Vec> Each => Hours is { Count: > 0 } hours ? hours : Direction is { } one ? [one] : [];

    /// <summary>Mean of the hours.</summary>
    public static SurfaceWind Of(IReadOnlyList<Vec> hours, double missing = 0) => new(hours.Count == 0 ? null : new Vec(hours.Average(wind => wind.X), hours.Average(wind => wind.Y)), hours, null, hours.Count > 0 ? missing : 0);
}

/// <summary>First = the usual case, Then = the fastest case, Rest = up to the next lock.</summary>
public enum Zone { First, Then, Rest }

/// <summary>Side of the canal, seen from A to B.</summary>
public enum Bank { Both, Left, Right }

/// <summary>Part of a reach that is searched.</summary>
/// <param name="Distance">Metres along the water from the last known place.</param>
public sealed record Stretch(Reach Reach, double From, double To, Zone Zone, Bank Bank, double Distance)
{
    public double Length => To - From;
}

/// <summary>A structure on the way, metres along the water from the last known place.</summary>
public sealed record End(Structure Structure, double Distance);

/// <param name="IsReached">Something can have got there in the fastest case.</param>
public sealed record Opening(string River, Vec Place, double Distance, bool IsReached);

/// <param name="Ends">Structures that end the search, the nearest first.</param>
/// <param name="Openings">Where the water goes on into the tidal Ems, Leda or Juemme.</param>
/// <param name="GoesOn">The search ends somewhere only because it is far enough, not at a lock.</param>
/// <param name="Beside">Structures on the bank, for example a pumping station that takes in water.</param>
public sealed record CanalResult(IReadOnlyList<Spot> Start, IReadOnlyList<Stretch> Stretches, IReadOnlyList<End> Ends, IReadOnlyList<End> Beside, double UsualTime, double LongestTime)
{
    public IReadOnlyList<Opening> Openings { get; init; } = [];
    public bool GoesOn { get; init; }
    public double Length(Zone zone) => Stretches.Where(stretch => stretch.Zone == zone).Sum(stretch => stretch.Length);
}

/// <summary>
/// Where something floating can be on a canal. No model of the flow: how fast can it move at most, how fast does it usually
/// move, and which locks, weirs and pumps stop it. In between it can lie at any place, because it gets caught on the banks.
/// </summary>
public sealed class CanalSearch(Waterways waters)
{
    /// <summary>A place farther from the water than this is a mistake.</summary>
    public const double Snap = 150;
    /// <summary>So far the rest of the section is shown, metres.</summary>
    public const double RestLimit = 6000;
    private const double BesideWater = 100;
    private const double Farthest = 60000;
    private const double Slowest = 0.01; // m/s, also against the wind
    private const double Trees = 0.4;
    private const double Open = 0.7;
    /// <summary>Drift of the uppermost water itself with the wind.</summary>
    private const double SurfaceDrift = 0.005;

    /// <summary>Speed in both directions of every segment, m/s.</summary>
    /// <param name="measured">Null: nothing measured, or it does not count here.</param>
    private static double Speed(Reach reach, int segment, bool toB, LastSeen seen, SurfaceWind wind, Flows? measured, bool fast)
    {
        var u = reach.Direction(segment) * (toB ? 1 : -1);
        // Without a forecast the wind can push in every direction
        var along = wind.Direction is not { } w ? fast ? wind.Speed : 0 : fast ? Math.Max(wind.Each.Max(hour => hour.X * u.X + hour.Y * u.Y), wind.HasGaps ? SurfaceWind.Unknown : double.NegativeInfinity) : w.X * u.X + w.Y * u.Y;
        var flow = fast ? seen.Flow.Fast : seen.Flow.Usual;
        if (measured is not null)
        {
            double known;
            if (measured.Direction.TryGetValue(reach.Id, out var sign))
            {
                // The water follows the canal around every bend, only the amount and "up" or "down" are kept
                var speed = measured.Speed * (toB ? sign : -sign);
                known = fast ? Math.Max(0.03, speed * 1.3 + 0.02 + measured.Uncertainty) : speed;
            }
            // Behind a junction nobody knows how it is shared out: both directions, and never less than usual
            else known = Math.Max(flow, fast ? measured.Speed * 1.3 + 0.02 + measured.Uncertainty : measured.Speed);
            flow = measured.Weight * known + (1 - measured.Weight) * flow;
        }
        if (fast)
        {
            // Against the wind it lies in the shelter of the bank and only the water moves it
            var push = Math.Max(0, along);
            return Math.Max(Slowest, flow + push * (seen.What.Fast + SurfaceDrift) + seen.What.Spread * Math.Min(1, push / 5));
        }
        return Math.Max(Slowest, flow + along * seen.What.Usual * (seen.IsSheltered ? Trees : Open));
    }

    /// <summary>What a measurement says about the canals around it.</summary>
    /// <param name="Speed">m/s</param>
    /// <param name="Direction">Reach -> 1 if the water runs there from A to B, -1 the other way.</param>
    private sealed record Flows(double Speed, double Uncertainty, double Weight, IReadOnlyDictionary<int, int> Direction);

    private Flows? Follow(Measurement measured, LastSeen seen, double now)
    {
        if (measured.From.DistanceTo(seen.Place) > Measurement.Reach || measured.Weight(now) <= 0) return null;
        var spot = waters.Near(measured.From, Snap).Where(spot => !spot.Reach.IsTidal).Select(spot => (Spot?)spot).FirstOrDefault();
        if (spot is not { } place) return null;
        // It only counts for the hours around it. For a longer drift the usual assumptions fill the rest
        var span = Math.Max(60, now - seen.Earliest);
        const int steps = 60;
        var weight = Enumerable.Range(0, steps).Average(i => Math.Clamp(1 - Math.Abs(seen.Earliest + (i + 0.5) * span / steps - measured.End) / Measurement.CountsFor, 0, 1)) * measured.Weight(now);
        var u = place.Reach.Direction(place.Along);
        var along = measured.Velocity.X * u.X + measured.Velocity.Y * u.Y;
        var direction = new Dictionary<int, int> { [place.Reach.Id] = along >= 0 ? 1 : -1 };
        foreach (var node in new[] { place.Reach.A, place.Reach.B })
        {
            var (reach, at) = (place.Reach, node);
            while (waters.Closed(at) is null && waters.At(at) is { Count: 2 } two)
            {
                var next = two[0].Id == reach.Id ? two[1] : two[0];
                if (next.IsTidal || direction.ContainsKey(next.Id)) break;
                // Out of the end of one is into the beginning of the other
                var runsOut = direction[reach.Id] == (reach.B == at ? 1 : -1);
                direction[next.Id] = runsOut == (next.A == at) ? 1 : -1;
                (reach, at) = (next, next.A == at ? next.B : next.A);
            }
        }
        return new(measured.Velocity.Length, measured.Uncertainty, weight, direction);
    }

    /// <summary>Which bank the wind pushes to. Along the canal nobody can say.</summary>
    public static Bank BankAt(Reach reach, int segment, SurfaceWind wind)
    {
        var u = reach.Direction(segment);
        Bank? bank = wind.HasGaps ? Bank.Both : null;
        foreach (var hour in wind.Each)
        {
            var across = hour.Length > 1.5 ? (u.X * hour.Y - u.Y * hour.X) / hour.Length : 0; // positive: to the left
            var here = Math.Abs(across) < Math.Sin(45 * Math.PI / 180) ? Bank.Both : across > 0 ? Bank.Left : Bank.Right;
            if (bank is not null && bank != here) return Bank.Both; // the wind has turned
            bank = here;
        }
        return bank ?? Bank.Both;
    }

    /// <param name="until">End of the time for which the result is valid.</param>
    /// <returns>Null: there is no canal here.</returns>
    public CanalResult? Find(LastSeen seen, SurfaceWind wind, Measurement? measured, double now, double until)
    {
        var near = waters.Near(seen.Place, Math.Max(Snap, seen.Radius)).Where(spot => !spot.Reach.IsTidal).ToList();
        if (near.Count == 0) return null;
        // Inside the radius everything is possible, but at least the nearest water
        var start = near.Where(spot => spot.Distance <= Math.Max(seen.Radius, near[0].Distance + 5)).ToList();
        var flows = measured is null ? null : Follow(measured, seen, now);
        var usual = Math.Max(0, now - (seen.Earliest + seen.Latest) / 2);
        var longest = Math.Max(0, until - seen.Earliest);

        var first = Spread(start, seen, longest: usual, (reach, segment, toB) => Speed(reach, segment, toB, seen, wind, flows, false));
        var then = Spread(start, seen, longest: longest, (reach, segment, toB) => Speed(reach, segment, toB, seen, wind, flows, true));
        // Metres instead of seconds: a speed of 1
        var rest = Spread(start, seen, longest: RestLimit, (_, _, _) => 1);
        var far = Spread(start, seen, longest: Farthest, (_, _, _) => 1); // only for the distances
        // Told from the last known place, not from the edge of the circle around it
        var own = Spread([near[0]], seen with { Radius = 0 }, longest: Farthest, (_, _, _) => 1);
        double Away(double fromPlace, double fromCircle) => double.IsInfinity(fromPlace) ? fromCircle + seen.Radius : fromPlace;
        double AwayNode(int node) => Away(own.Nodes.GetValueOrDefault(node, double.PositiveInfinity), far.Nodes[node]);

        var stretches = new List<Stretch>();
        foreach (var reach in rest.Reached.Keys.Union(first.Reached.Keys).Union(then.Reached.Keys).ToList())
        {
            var everything = rest.Reached.GetValueOrDefault(reach) ?? [];
            var one = Cover(first.Reached.GetValueOrDefault(reach) ?? []);
            var two = Cover([.. first.Reached.GetValueOrDefault(reach) ?? [], .. then.Reached.GetValueOrDefault(reach) ?? []]);
            var cuts = new SortedSet<double>(reach.Along);
            foreach (var (from, to) in one.Concat(two).Concat(Cover(everything)))
            {
                cuts.Add(from);
                cuts.Add(to);
            }
            var list = cuts.ToList();
            for (var i = 0; i < list.Count - 1; i++)
            {
                var middle = (list[i] + list[i + 1]) / 2;
                if (list[i + 1] - list[i] < 0.01) continue;
                Zone zone;
                if (Holds(one, middle)) zone = Zone.First;
                else if (Holds(two, middle)) zone = Zone.Then;
                else if (Holds(Cover(everything), middle)) zone = Zone.Rest;
                else continue;
                var bank = BankAt(reach, reach.Segment(middle), wind);
                var distance = Away(own.Distance(reach, middle), far.Distance(reach, middle));
                if (stretches.Count > 0 && stretches[^1] is var last && last.Reach == reach && last.Zone == zone && last.Bank == bank && Math.Abs(last.To - list[i]) < 0.01)
                    stretches[^1] = last with { To = list[i + 1], Distance = Math.Min(last.Distance, distance) };
                else stretches.Add(new(reach, list[i], list[i + 1], zone, bank, distance));
            }
        }
        var shown = then.Nodes.Keys.Concat(rest.Nodes.Keys).ToHashSet();
        var ends = far.Nodes.Where(entry => shown.Contains(entry.Key) && waters.Closed(entry.Key) is not null).Select(entry => new End(waters.Closed(entry.Key)!, AwayNode(entry.Key))).OrderBy(end => end.Distance).ToList();
        var beside = (from structure in waters.Structures
                      where structure.Node is null
                      from stretch in stretches
                      where structure.Place.DistanceTo(stretch.Reach.At((stretch.From + stretch.To) / 2)) < stretch.Length / 2 + BesideWater
                      let spot = Waterways.Project(stretch.Reach, structure.Place)
                      where spot.Distance < BesideWater && spot.Along >= stretch.From && spot.Along <= stretch.To
                      group Away(own.Distance(stretch.Reach, spot.Along), far.Distance(stretch.Reach, spot.Along)) by structure into found
                      select new End(found.Key, found.Min())).OrderBy(end => end.Distance).ToList();
        var openings = (from entry in far.Nodes
                        where shown.Contains(entry.Key) && waters.Closed(entry.Key) is null
                        from river in waters.At(entry.Key).Where(reach => reach.IsTidal)
                        orderby AwayNode(entry.Key)
                        select new Opening(river.Name, waters.Nodes[entry.Key], AwayNode(entry.Key), then.Nodes.ContainsKey(entry.Key))).DistinctBy(opening => opening.River).ToList();
        // Is there any place at which it only stops because it is far enough?
        var goesOn = rest.Reached.Keys.Union(then.Reached.Keys).Any(reach => Cover([.. rest.Reached.GetValueOrDefault(reach) ?? [], .. then.Reached.GetValueOrDefault(reach) ?? []])
            .Any(part => (part.From > 1 && part.From < reach.Length - 1) || (part.To > 1 && part.To < reach.Length - 1)));
        return new(start, stretches, ends, beside, usual, longest) { Openings = openings, GoesOn = goesOn };
    }

    // ---- Spreading along the network ----
    private sealed record Spreading(Dictionary<Reach, List<(double From, double To)>> Reached, Dictionary<int, double> Nodes, IReadOnlyList<(Reach Reach, double From, double To)> Sources)
    {
        /// <summary>Only for speed 1: metres from the start.</summary>
        public double Distance(Reach reach, double along)
        {
            var best = double.PositiveInfinity;
            foreach (var source in Sources) if (source.Reach == reach) best = Math.Min(best, Math.Max(0, Math.Max(source.From - along, along - source.To)));
            if (Nodes.TryGetValue(reach.A, out var a)) best = Math.Min(best, a + along);
            if (Nodes.TryGetValue(reach.B, out var b)) best = Math.Min(best, b + reach.Length - along);
            return best;
        }
    }

    private Spreading Spread(IReadOnlyList<Spot> start, LastSeen seen, double longest, Func<Reach, int, bool, double> speed)
    {
        var reached = new Dictionary<Reach, List<(double, double)>>();
        var nodes = new Dictionary<int, double>();
        var queue = new PriorityQueue<int, double>();
        var sources = new List<(Reach, double, double)>();
        var times = new Dictionary<(int, bool), double[]>();

        // Seconds from the end where it starts to every point of the line
        double[] Times(Reach reach, bool toB)
        {
            if (times.TryGetValue((reach.Id, toB), out var known)) return known;
            var count = reach.Line.Count;
            var result = new double[count];
            if (toB) for (var i = 1; i < count; i++) result[i] = result[i - 1] + (reach.Along[i] - reach.Along[i - 1]) / speed(reach, i - 1, true);
            else for (var i = count - 2; i >= 0; i--) result[i] = result[i + 1] + (reach.Along[i + 1] - reach.Along[i]) / speed(reach, i, false);
            return times[(reach.Id, toB)] = result;
        }

        double TimeAt(Reach reach, bool toB, double along)
        {
            var (list, i) = (Times(reach, toB), reach.Segment(along));
            var length = reach.Along[i + 1] - reach.Along[i];
            return length <= 0 ? list[i] : list[i] + (list[i + 1] - list[i]) * (along - reach.Along[i]) / length;
        }

        // How far it gets from here in the given time
        double Until(Reach reach, bool toB, double from, double seconds)
        {
            var list = Times(reach, toB);
            var goal = TimeAt(reach, toB, from) + seconds;
            if (toB)
            {
                if (goal >= list[^1]) return reach.Length;
                var i = 0;
                while (list[i + 1] < goal) i++;
                return reach.Along[i] + (reach.Along[i + 1] - reach.Along[i]) * (goal - list[i]) / Math.Max(1e-9, list[i + 1] - list[i]);
            }
            if (goal >= list[0]) return 0;
            var k = list.Length - 1;
            while (list[k - 1] < goal) k--;
            return reach.Along[k] - (reach.Along[k] - reach.Along[k - 1]) * (goal - list[k]) / Math.Max(1e-9, list[k - 1] - list[k]);
        }

        void Add(Reach reach, double from, double to)
        {
            if (!reached.TryGetValue(reach, out var list)) reached[reach] = list = [];
            if (to > from) list.Add((from, to));
        }

        void Come(int node, double time)
        {
            if (time > longest || nodes.TryGetValue(node, out var before) && before <= time) return;
            nodes[node] = time;
            queue.Enqueue(node, time);
        }

        foreach (var spot in start)
        {
            foreach (var (from, to) in Within(spot, seen.Place, seen.Radius))
            {
                sources.Add((spot.Reach, from, to));
                Add(spot.Reach, Until(spot.Reach, false, from, longest), Until(spot.Reach, true, to, longest));
                Come(spot.Reach.A, Times(spot.Reach, false)[0] - TimeAt(spot.Reach, false, from));
                Come(spot.Reach.B, Times(spot.Reach, true)[^1] - TimeAt(spot.Reach, true, to));
            }
        }
        var finished = new HashSet<int>();
        while (queue.TryDequeue(out var node, out var time))
        {
            if (!finished.Add(node) || waters.Closed(node) is not null) continue;
            foreach (var reach in waters.At(node))
            {
                if (reach.IsTidal) continue;
                if (reach.A == node)
                {
                    Add(reach, 0, Until(reach, true, 0, longest - time));
                    Come(reach.B, time + Times(reach, true)[^1]);
                }
                if (reach.B == node)
                {
                    Add(reach, Until(reach, false, reach.Length, longest - time), reach.Length);
                    Come(reach.A, time + Times(reach, false)[0]);
                }
            }
        }
        return new(reached, nodes, sources);
    }

    /// <summary>Every part of the line inside the circle, at least its nearest place. A winding canal can come back into it.</summary>
    internal static List<(double From, double To)> Within(Spot spot, Vec centre, double radius)
    {
        var parts = new List<(double, double)> { (spot.Along, spot.Along) };
        var line = spot.Reach.Line;
        for (var i = 0; i < line.Count - 1; i++)
        {
            var (a, step) = (line[i] - centre, line[i + 1] - line[i]);
            var length = step.Length;
            if (length <= 0) continue;
            var u = step * (1 / length);
            var along = -(a.X * u.X + a.Y * u.Y);
            var beside = Math.Abs(a.X * u.Y - a.Y * u.X);
            if (beside > radius) continue;
            var half = Math.Sqrt(radius * radius - beside * beside);
            var (from, to) = (Math.Max(0, along - half), Math.Min(length, along + half));
            if (to > from) parts.Add((spot.Reach.Along[i] + from, spot.Reach.Along[i] + to));
        }
        return Cover(parts);
    }

    private static List<(double From, double To)> Cover(IEnumerable<(double From, double To)> parts)
    {
        var result = new List<(double From, double To)>();
        foreach (var part in parts.OrderBy(part => part.From))
        {
            if (result.Count > 0 && part.From <= result[^1].To + 0.01) result[^1] = (result[^1].From, Math.Max(result[^1].To, part.To));
            else result.Add(part);
        }
        return result;
    }

    private static bool Holds(List<(double From, double To)> parts, double along) => parts.Any(part => part.From <= along && along <= part.To);
}
