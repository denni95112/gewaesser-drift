using FlightTime.Core;

namespace WaterDrift.Core;

/// <summary>Outline of an area on open water, rings of places.</summary>
public sealed record AreaPart(Zone Zone, IReadOnlyList<IReadOnlyList<Vec>> Rings);

/// <summary>
/// River, open water and shores together: the first zone is what brings half of all cases with the shortest flight, the whole
/// nine tenths. What has left the area is in none of them, see <see cref="Share"/>.
/// </summary>
/// <param name="River">Stretches of the river, empty if everything is on open water.</param>
/// <param name="Cells">Squares of the first zone on open water, for the flight plan.</param>
/// <param name="FirstArea">Square metres of open water in the first zone.</param>
/// <param name="WholeArea">In both zones.</param>
/// <param name="Velocity">Current where it most probably is, m/s, with what was measured.</param>
/// <param name="IsEbb">Towards the sea.</param>
/// <param name="Turns">When the current turns there, seconds since 1970, NaN if not known.</param>
/// <param name="Kilometre">Of the Ems, where most of what drifts on is. Null on open water.</param>
/// <param name="InRiver">Share of everything, 0 to 1. The same for the others.</param>
/// <param name="Ashore">On the shores of the open water. On the bank of the river: <see cref="Aground"/>.</param>
/// <param name="Left">Out of the area in which the program calculates.</param>
/// <param name="Apart">Metres between the two sources of the current, null with only one.</param>
public sealed record TidalResult(CanalResult River, IReadOnlyList<AreaPart> Areas, IReadOnlyList<Vec> Cells, IReadOnlyList<Shore> Shores, double FirstArea, double WholeArea, Vec Centre, Vec Velocity, bool IsEbb, double Turns,
    double? Kilometre, double InRiver, double Ashore, double Left, bool IsTributary, double? Apart)
{
    /// <summary>Waters into which it can have got at the upper end, where nothing is calculated any more.</summary>
    public IReadOnlyList<string> Upstream { get; init; } = [];
    /// <summary>A drift measured on site is part of it.</summary>
    public bool IsMeasured { get; init; }
    /// <summary>Places in the second zone on open water, for the flight plan.</summary>
    public IReadOnlyList<Vec> Outer { get; init; } = [];
    /// <summary>In so many of all cases it lies in one of the shown zones, 0 to 1. Counted, at the worst time of the span and for the worse of both: stays ashore or drifts on.</summary>
    public required double Share { get; init; }
    /// <summary>The same for the first zone alone.</summary>
    public required double FirstShare { get; init; }
    /// <summary>More of what drifts on is in the river than on open water.</summary>
    public required bool IsRiver { get; init; }
    /// <summary>How the object itself moves there, with the wind. Null: the wind can carry it in very different directions.</summary>
    public required Vec? Drift { get; init; }
    /// <summary>Share that the wind has pressed onto a bank of the river, a part of InRiver.</summary>
    public required double Aground { get; init; }
    /// <summary>Where most of these are. Null: hardly any.</summary>
    public Likely? Stranded { get; init; }
    /// <summary>Where most of those are that drift on.</summary>
    public required Likely Drifting { get; init; }
    public required Adrift Adrift { get; init; }
    /// <summary>A part of it lies in Leda, Jümme and so on, where nothing was ever measured.</summary>
    public bool IsRough { get; init; }
    /// <summary>Where most of these lie, seen from the river. Null: on both sides.</summary>
    public Vec? Bank { get; init; }
    /// <summary>Share that is still followed, but outside of the checked area: at the islands or off the coast.</summary>
    public required double Beyond { get; init; }
    /// <summary>Kilometres of the Ems in both zones, null without any.</summary>
    public (double From, double To)? Kilometres { get; init; }
    /// <summary>When the used forecast of the current was calculated, null without one.</summary>
    public double? ForecastRun { get; init; }
    /// <summary>All of them right now, to check the result. Ashore and out of the area they are where they were last.</summary>
    internal IReadOnlyList<Drifter> Drifters { get; init; } = [];
}

/// <param name="Reach">Null on open water.</param>
/// <summary>Where the most of something is.</summary>
/// <param name="Water">Name of the river, or <see cref="Mouth"/> and so on.</param>
/// <param name="Kilometre">Only of the Ems.</param>
public sealed record Likely(string Water, double? Kilometre)
{
    public const string Ems = "Ems", Dollard = "Dollard", Mouth = "Emsmündung", Islands = "Inseln";
}

/// <summary>Shares of those that drift on, 0 to 1.</summary>
public sealed record Adrift(double River, double Open, double Left, double Beyond);

/// <param name="IsFloating">Never stays ashore.</param>
internal readonly record struct Drifter(Vec Place, int? Reach, double Along, bool IsAshore, bool IsLeft, bool IsFloating);

/// <summary>
/// Where something floating can be on the tidal Ems, the Leda, the Juemme, in the Dollard and in the Ems mouth. Many particles
/// drift with the water, each with its own lasting error of current, tide, wind, time and place. In the river they follow
/// its line (<see cref="TidalRiver"/>), west of Emden they are free (<see cref="OpenWater"/>).
/// </summary>
public sealed class TidalSearch
{
    private const int Particles = 2000;
    private const double Step = 60; // seconds
    private const double OpenStep = 180; // seconds
    private const double Bin = 100; // metres
    /// <summary>Squares on open water, metres.</summary>
    public const double Size = 150;
    private const double ShoreBin = 500;
    /// <summary>Metres that one flight over the water sees, only to compare river, open water and shore.</summary>
    private const double Sweep = 35;
    /// <summary>Distance that is kept from the shore, metres.</summary>
    private const double Off = 5;
    /// <summary>
    /// So far the wind has to press something against the shore until it stays there, metres. Assumed. Nobody knows whether it
    /// stays at all, so half of the particles never do, and the zones have to hold for each half: see <see cref="Choose"/>.
    /// </summary>
    private const double Grounds = 30, GroundsLate = 120;
    /// <summary>Less than this share is only told in words.</summary>
    private const double Few = 0.05;
    private const double TideError = 720; // seconds
    private const double MeasuredError = 0.1; // m/s
    private const double Fades = 7200; // seconds
    /// <summary>
    /// Some kilometres away the current is another one, metres. Between the measuring points of 2018 the error of one said
    /// little about the next at 3 to 11 km.
    /// </summary>
    private const double FadesAfter = 4000;
    /// <summary>Longer than this nothing useful is left.</summary>
    public const double Longest = 12 * 3600;
    private const double PapenburgKm = 0.39;
    private static readonly GeoPoint Papenburg = new(53.10833, 7.36556);
    /// <summary>Emssperrwerk at Gandersum.</summary>
    private static readonly GeoPoint Barrier = new(53.3213, 7.3067);
    /// <summary>Tidal lower ends of waters that go on upstream.</summary>
    private static readonly string[] SideWaters = ["Nordgeorgsfehnkanal", "Barßeler Tief", "Aper Tief", "Sagter Ems", "Nordloher Tief", "Soeste"];
    private static readonly HashSet<string> Names = ["Ems", "Eems / Ems", "Emder Vaarwater / Emder Fahrwasser", "Ems Nebenarm Bingumer Sand", "Leda", "Jümme", "", .. SideWaters];
    /// <summary>West of Emden the river is an estuary, and lines are the wrong picture.</summary>
    private static readonly double SeaEnd = Waterways.ToMetres(new(53.33, OpenWater.RiverEnd)).X;

    private readonly Waterways waters;
    private readonly HashSet<int> river = [];
    private readonly Dictionary<int, double> toSea = []; // node -> metres to the end at Emden
    private readonly Dictionary<int, bool> isTributary = []; // reach
    private readonly double papenburgToSea;
    private readonly double mouth; // of the Leda
    private readonly int seaNode;
    private readonly Coast coast = Coast.EastFrisia;
    private readonly (Vec South, Vec North) gate; // across the fairway at Emden
    private readonly double barrierToSea; // of the Emssperrwerk
    private readonly System.Collections.Concurrent.ConcurrentDictionary<(int X, int Y), bool> wet = [], enclosed = [];

    public TidalSearch(Waterways waters)
    {
        this.waters = waters;
        // Everything that hangs together with the Ems at Papenburg
        var start = waters.Near(Waterways.ToMetres(Papenburg), 2000).FirstOrDefault(spot => spot.Reach is { IsTidal: true, Name: "Ems" }).Reach;
        if (start is null) return;
        var open = new Queue<int>([start.A]);
        var seen = new HashSet<int> { start.A };
        while (open.TryDequeue(out var node))
            foreach (var reach in waters.At(node).Where(reach => reach.IsTidal && Names.Contains(reach.Name) && !(reach.Name == "" && reach.Length > 500)))
            {
                // The fairway is cut at Emden
                if (waters.Nodes[reach.A].X < SeaEnd && waters.Nodes[reach.B].X < SeaEnd) continue;
                river.Add(reach.Id);
                foreach (var next in new[] { reach.A, reach.B }) if (seen.Add(next)) open.Enqueue(next);
            }
        // Entrances of locks and harbours without a name: nothing flows there, and whatever drifts by would be caught in them
        river.ExceptWith(river.Where(id => waters.Reaches[id] is { Name: "" } reach && (Here(reach.A).Count() == 1 || Here(reach.B).Count() == 1)).ToList());
        var sea = seaNode = seen.Where(node => Here(node).Any()).MinBy(node => waters.Nodes[node].X);
        var queue = new PriorityQueue<int, double>();
        toSea[sea] = 0;
        queue.Enqueue(sea, 0);
        while (queue.TryDequeue(out var node, out var distance))
        {
            if (distance > toSea[node]) continue;
            foreach (var reach in Here(node))
            {
                var (other, length) = (reach.A == node ? reach.B : reach.A, distance + reach.Length);
                if (toSea.TryGetValue(other, out var known) && known <= length) continue;
                toSea[other] = length;
                queue.Enqueue(other, length);
            }
        }
        foreach (var id in river) isTributary[id] = waters.Reaches[id].Name is "Leda" or "Jümme" || SideWaters.Contains(waters.Reaches[id].Name);
        mouth = river.Where(id => isTributary[id]).SelectMany(id => new[] { waters.Reaches[id].A, waters.Reaches[id].B }).Min(node => toSea[node]);
        var gauge = Waterways.Project(start, Waterways.ToMetres(Papenburg));
        papenburgToSea = ToSea(start, gauge.Along);
        var barrier = waters.Near(Waterways.ToMetres(Barrier), 600).First(spot => river.Contains(spot.Reach.Id));
        barrierToSea = ToSea(barrier.Reach, barrier.Along);
        var end = waters.Nodes[sea] + new Vec(-60, 0);
        var north = coast.Crossing(end, end + new Vec(0, 1000))?.Place ?? end;
        var south = new Vec(end.X, Waterways.ToMetres(new(OpenWater.Dam(OpenWater.RiverEnd), OpenWater.RiverEnd)).Y);
        gate = (south + (north - south) * 0.05, south + (north - south) * 0.92);
    }

    private IEnumerable<Reach> Here(int node) => waters.At(node).Where(reach => river.Contains(reach.Id));

    public bool Contains(Reach reach) => river.Contains(reach.Id);

    private double ToSea(Reach reach, double along) => Math.Min(toSea[reach.A] + along, toSea[reach.B] + reach.Length - along);

    /// <summary>Kilometre of the waterway Ems. On the Leda: of its mouth.</summary>
    public double Kilometre(Reach reach, double along) => PapenburgKm + (papenburgToSea - (isTributary[reach.Id] ? mouth : ToSea(reach, along))) / 1000;

    /// <summary>Speed at the surface towards the sea, m/s. Null: the tide is not known.</summary>
    private double? Flow(IReadOnlyList<TideGauge> gauges, Reach reach, double along, double time)
    {
        if (!isTributary[reach.Id]) return TidalRiver.Speed(gauges.Where(gauge => gauge.Name != "Leda").ToList(), Kilometre(reach, along), time);
        // Nobody has published a measurement for the Leda: a rough estimate that gets weaker upstream with the range of the tide
        var leda = gauges.FirstOrDefault(gauge => gauge.Name == "Leda");
        if (leda is null || TidalRiver.PhaseAt(leda, time) is not { } phase) return null;
        return (phase.IsEbb ? 0.75 : -0.9) * TidalRiver.Shape(phase.Part, phase.IsEbb) * phase.Range * Math.Exp(-(ToSea(reach, along) - mouth) / 18000);
    }

    /// <summary>Does the calculation hold here? Rivers up to the end of the tide, open water between Emden and Borkum.</summary>
    public bool Covers(Vec place, double radius) => IsOpen(place) || InRiver(place, radius) is not null;

    /// <summary>Above the Emssperrwerk: with a closed one there is no usual tide.</summary>
    public bool IsAboveBarrier(Vec place, double radius) => InRiver(place, radius) is { } spot && ToSea(spot.Reach, spot.Along) + radius > barrierToSea;

    private bool IsOpen(Vec place) => OpenWater.Contains(Waterways.ToPlace(place)) && coast.IsWater(place);

    /// <summary>Pieces of river around this place, the nearest first. The fairway at Emden is wide, and its line lies in the north.</summary>
    private IEnumerable<Spot> River(Vec place, double radius) =>
        waters.Near(place, Math.Max(OpenWater.IsFairway(Waterways.ToPlace(place)) ? 1500 : CanalSearch.Snap * 4, radius)).Where(spot => river.Contains(spot.Reach.Id));

    private Spot? InRiver(Vec place, double radius) => IsOpen(place) ? null : River(place, radius).Select(spot => (Spot?)spot).FirstOrDefault();

    /// <summary>Every piece of river inside the circle around the place, at least the nearest one.</summary>
    private List<(Reach Reach, double From, double To)> Starts(LastSeen seen)
    {
        var near = River(seen.Place, seen.Radius).ToList();
        // A wide river: the radius counts from its bank, not from the line in the middle
        var radius = Math.Max(seen.Radius, near[0].Distance + seen.Radius);
        return [.. near.Where(spot => spot.Distance <= radius).SelectMany(spot => CanalSearch.Within(spot, seen.Place, radius).Select(part => (spot.Reach, part.From, Math.Max(part.To, part.From + 1))))];
    }

    private static (Reach, double) Pick(List<(Reach Reach, double From, double To)> starts, double share)
    {
        var goal = share * starts.Sum(part => part.To - part.From);
        foreach (var (reach, from, to) in starts)
        {
            if (goal <= to - from) return (reach, Math.Min(reach.Length, from + goal));
            goal -= to - from;
        }
        return (starts[^1].Reach, Math.Min(starts[^1].Reach.Length, starts[^1].To));
    }

    /// <summary>A measurement counts where the same water runs: not one from a harbour, not from the Leda for the Ems.</summary>
    private double? Counts(Measurement measured, LastSeen seen)
    {
        var distance = measured.From.DistanceTo(seen.Place);
        if (distance > 15000) return null;
        // Nor does the still water of a basin say anything about the current outside
        if (OpenWater.Contains(Waterways.ToPlace(measured.From)) && coast.IsEnclosed(measured.From) && !(coast.IsEnclosed(seen.Place) && distance < 1500)) return null;
        // The nearest water decides. In a harbour or canal nothing is measured about the tide
        var nearest = waters.Near(measured.From, CanalSearch.Snap * 4).OrderBy(spot => Math.Max(0, spot.Distance - spot.Reach.Width / 2)).Select(spot => spot.Reach).FirstOrDefault();
        if (nearest is null || !river.Contains(nearest.Id)) return nearest is null or { IsTidal: true } && OpenWater.Contains(Waterways.ToPlace(measured.From)) && coast.IsWater(measured.From) ? distance : null;
        return InRiver(seen.Place, seen.Radius) is not { } place || isTributary[place.Reach.Id] == isTributary[nearest.Id] ? distance : null;
    }

    private bool IsOpenEnd(Reach reach, double along)
    {
        var node = along < 1 ? reach.A : along > reach.Length - 1 ? reach.B : -1;
        return node >= 0 && node != seaNode && waters.Closed(node) is null && waters.At(node).Any(other => !river.Contains(other.Id));
    }

    private string UpstreamName(Reach reach, double along) =>
        waters.At(along < 1 ? reach.A : reach.B).Where(other => !river.Contains(other.Id)).Select(other => other.Name).FirstOrDefault(name => name != "") ?? reach.Name;

    private struct Particle
    {
        public Reach? Reach; // null: on open water
        public double Along;
        public Vec Place;
        public double Side; // metres from the line of the river, to the right for whoever looks to the sea
        public bool IsAshore, IsLeft; // ashore in the river: on its bank
        public bool IsUnknown; // the current was not known somewhere
        public double Pressed; // metres against the shore
        public Vec Error; // lasting error of the current on open water, in standard deviations
        public Vec Correction; // measured minus calculated, on open water
        public bool IsAtEnd; // the river goes on there, but nothing is known about it
        public (int Line, double Along) Shore;
    }

    /// <param name="gauges">High and low waters of the Ems, for the river.</param>
    /// <param name="sea">For everything west of Emden.</param>
    /// <returns>Null: not here, or the tide is not known.</returns>
    /// <param name="isClosed">The Emssperrwerk is closed. Then nothing gets above it.</param>
    public TidalResult? Find(LastSeen seen, SurfaceWind wind, IReadOnlyList<TideGauge> gauges, SeaState? sea, Measurement? measured, double now, double until, int seed = 1, bool isClosed = false)
    {
        if (now - seen.Earliest > Longest) return null;
        var spot = InRiver(seen.Place, seen.Radius);
        if (spot is { } river)
        {
            if (Flow(gauges, river.Reach, river.Along, now) is null || Flow(gauges, river.Reach, river.Along, seen.Earliest) is null) return null;
        }
        else if (sea is null || !IsOpen(seen.Place) || !OpenWater.IsKnown(sea, now) || !OpenWater.IsKnown(sea, seen.Earliest)) return null;

        // Speeds in the river for every minute and every 500 m, all particles share them
        var begin = seen.Earliest - 4 * TideError;
        var speeds = new Dictionary<(int Reach, int Part, int Minute), (double? Speed, double Error)>();
        (double? Speed, double Error) Speed(Reach reach, double along, double time)
        {
            var key = (reach.Id, (int)(along / 500), (int)((time - begin) / Step));
            if (speeds.TryGetValue(key, out var known)) return known;
            var middle = Math.Min(reach.Length, (key.Item2 + 0.5) * 500);
            return speeds[key] = (Flow(gauges, reach, middle, begin + key.Item3 * Step), TidalRiver.Error(Kilometre(reach, middle)));
        }

        // Two sources on open water: every second particle follows the forecast, if there is one for the whole time
        var hasForecast = sea?.HasForecast(begin, until + 4 * TideError) == true;
        Vec Current(Vec place, double time, bool forecast) => sea is null ? Vec.Zero : OpenWater.Current(sea, Waterways.ToPlace(place), time, forecast) ?? Vec.Zero;

        // Measured minus calculated: along the river, and for the two sources on open water
        if (measured is not null && Counts(measured, seen) is null) measured = null;
        double riverCorrection = 0;
        var isLeda = false;
        var openCorrections = new[] { Vec.Zero, Vec.Zero };
        if (measured is not null)
        {
            var middle = (measured.Start + measured.End) / 2;
            if (InRiver(measured.From, 0) is { } place)
            {
                isLeda = isTributary[place.Reach.Id];
                var u = SeaDirection(place.Reach, place.Along);
                riverCorrection = measured.Velocity.X * u.X + measured.Velocity.Y * u.Y - (Flow(gauges, place.Reach, place.Along, middle) ?? 0);
                // The same fairway goes on outside
                if (!isLeda) openCorrections = [u * riverCorrection, u * riverCorrection];
            }
            else
            {
                openCorrections = [measured.Velocity - Current(measured.From, middle, false), measured.Velocity - Current(measured.From, middle, hasForecast)];
                var u = SeaDirection(waters.Reaches[Here(seaNode).First().Id], 0);
                riverCorrection = (openCorrections[0].X + openCorrections[1].X) / 2 * u.X + (openCorrections[0].Y + openCorrections[1].Y) / 2 * u.Y;
            }
        }
        // It counts for the hours and the kilometres around it, also when it is old in the meantime
        double Kept(double time) => measured is null ? 0 : Math.Exp(-Math.Abs(time - measured.End) / Fades);
        double Near(Vec place) => measured is null ? 0 : Math.Exp(-place.DistanceTo(measured.From) / FadesAfter);
        double Counted(Reach reach, double along, double time) => measured is not null && isLeda == isTributary[reach.Id] ? Kept(time) * Near(reach.At(along)) : 0;
        double weight = 0, steps = 0;
        var isMeasuredInside = measured is not null && IsEnclosed(measured.From);
        // In a harbour only the edge of the current is known: anything between nothing and the value outside
        bool IsEnclosed(Vec place) => enclosed.GetOrAdd(Cell(place), cell => coast.IsEnclosed(Middle(cell)));

        var random = new Random(seed);
        double Normal() => Math.Sqrt(-2 * Math.Log(1 - random.NextDouble())) * Math.Cos(2 * Math.PI * random.NextDouble());
        Vec Around() => seen.Place + new Vec(Normal(), Normal()) * (seen.Radius / 2.146);
        var slices = Enumerable.Range(0, 5).Select(i => now + (until - now) * i / 4).ToList();
        var counts = slices.Select(_ => new Moment()).ToList();
        var ends = new Dictionary<string, int>();
        var drifters = new List<Drifter>(Particles);
        var unknown = 0;
        var banks = Vec.Zero; // directions of the banks on which something has stranded
        var means = new[] { (Sum: Vec.Zero, Count: 0), (Sum: Vec.Zero, Count: 0) };
        var starts = spot is null ? [] : Starts(seen);
        for (var i = 0; i < Particles; i++)
        {
            var useForecast = hasForecast && i % 2 == 1;
            var particle = new Particle { Place = seen.Place, Error = new(Normal(), Normal()), Correction = openCorrections[useForecast ? 1 : 0] };
            if (spot is not null)
            {
                // The circle can reach out of the river
                if (Around() is var place && IsOpen(place)) particle.Place = place;
                else
                {
                    (particle.Reach, particle.Along) = Pick(starts, random.NextDouble());
                    var half = particle.Reach.Width / 2;
                    particle.Side = Math.Clamp(Side(spot.Value, place), -half, half);
                }
            }
            else
                // In a harbour most of the circle lies on land: until it is water
                for (var k = 0; k < 40; k++)
                {
                    var place = Around();
                    if (coast.Crossing(seen.Place, place) is not null && !coast.IsWater(place)) continue;
                    particle.Place = place;
                    break;
                }
            var time = seen.Earliest + (seen.Latest - seen.Earliest) * random.NextDouble();
            var tide = Normal() * TideError;
            var (one, two, three) = (Normal(), Normal(), Normal());
            var (drag, cross) = (Normal(), Normal());
            var side = random.NextDouble() < 0.5 ? 1 : -1;
            var choice = random.NextDouble();
            var shelter = Math.Pow(random.NextDouble(), 2);
            var isFloating = i / 2 % 2 == 1; // never stays ashore. Both halves use both sources of the current
            var grounds = random.NextDouble() < 0.6 ? Grounds : GroundsLate;
            if (isFloating) grounds = double.PositiveInfinity;
            // An unknown wind blows for every particle from somewhere else. For half of them it is weaker: a strong one presses
            // almost everything ashore, and nothing would be left of what drifts on in a calm
            var (angle, strength) = (random.NextDouble() * 2 * Math.PI, random.NextDouble() < 0.5 ? 1 : random.NextDouble());
            var somewhere = new Vec(Math.Sin(angle), Math.Cos(angle)) * (wind.Direction is null && wind.Typed is { } typed ? typed : SurfaceWind.Unknown * strength);
            // Drift with the wind and across it, both sides are equally likely
            var share = Math.Max(0, seen.What.Usual + (seen.What.Fast - seen.What.Usual) * 0.6 * drag);
            Vec Pushed(Vec push)
            {
                var way = push * share + new Vec(push.Y, -push.X) * (side * 0.4 * share);
                // The spread was measured from 5 m/s on, in a calm there is none
                if (push.Length > 0) way += (push.Unit() * (drag * seen.What.Spread / 2) + new Vec(push.Y, -push.X).Unit() * (cross * seen.What.Spread / 3)) * Math.Min(1, push.Length / 5);
                return way;
            }
            // Every hour with its own wind, as far as it is known
            var blowing = wind.Series is not null ? wind.At(time) ?? somewhere : wind.Direction is { } known ? known * (1 - wind.Missing) + somewhere * wind.Missing : somewhere;
            var leeway = Pushed(blowing);

            Settle(ref particle);
            var slice = 0;
            while (slice < slices.Count)
            {
                if (time >= slices[slice])
                {
                    counts[slice].Add(particle, isFloating);
                    if (slice++ == 0)
                    {
                        if (particle.IsUnknown) unknown++;
                        drifters.Add(new(particle.Reach?.At(particle.Along) ?? particle.Place, particle.Reach?.Id, particle.Along, particle.IsAshore, particle.IsLeft, isFloating));
                        if (particle is { Reach: null, IsLeft: false })
                        {
                            var group = useForecast ? 1 : 0;
                            means[group] = (means[group].Sum + particle.Place, means[group].Count + 1);
                        }
                    }
                    continue;
                }
                var seconds = Math.Min(particle.Reach is null ? OpenStep : Step, slices[slice] - time + 0.01);
                if (wind.Series is not null && (wind.At(time) ?? somewhere) is var newer && newer != blowing) (blowing, leeway) = (newer, Pushed(newer));
                if (particle.IsAshore) { }
                else if (particle.Reach is { } reach)
                {
                    var u = SeaDirection(reach, particle.Along);
                    var here = Counted(reach, particle.Along, time);
                    (weight, steps) = (weight + here, steps + 1);
                    var (flow, error) = Speed(reach, particle.Along, time + tide);
                    particle.IsUnknown |= flow is null;
                    var speed = (flow ?? 0) + riverCorrection * here + one * MeasuredError * here + two * error * (1 - here) + leeway.X * u.X + leeway.Y * u.Y;
                    var way = speed * seconds;
                    if (isClosed && way < 0 && !isTributary[reach.Id]) way = Math.Min(0, Math.Max(way, ToSea(reach, particle.Along) - barrierToSea));
                    (particle.Reach, particle.Along, var isOut) = Move(reach, particle.Along, way, choice);
                    particle.IsAtEnd = !isOut && speed < 0 && IsOpenEnd(particle.Reach!, particle.Along);
                    // The wind presses it to a bank, and there it stays after a while
                    var half = particle.Reach!.Width / 2;
                    var across = (leeway.X * u.Y - leeway.Y * u.X) * seconds;
                    particle.Side = particle.Side * half / (reach.Width / 2) + across; // where the river gets narrower the water does, too
                    if (Math.Abs(particle.Side) > half)
                    {
                        particle.Pressed += Math.Min(Math.Abs(across), Math.Abs(particle.Side) - half);
                        particle.Side = Math.Sign(particle.Side) * half;
                        particle.IsAshore = particle.Pressed > grounds && !isOut;
                        if (particle.IsAshore) banks += SeaDirection(particle.Reach, particle.Along) is var downstream ? new Vec(downstream.Y, -downstream.X) * Math.Sign(particle.Side) : Vec.Zero;
                    }
                    if (isOut) (particle.Reach, particle.Place) = (null, gate.South + (gate.North - gate.South) * ((particle.Side / half + 1) / 2));
                }
                else if ((sea is null ? null : OpenWater.Current(sea, Waterways.ToPlace(particle.Place), time + tide, useForecast)) is var current && (current is not null || !particle.IsLeft))
                {
                    var isInside = IsEnclosed(particle.Place);
                    var here = isInside == isMeasuredInside ? Kept(time) * Near(particle.Place) : 0;
                    (weight, steps) = (weight + here, steps + 1);
                    var velocity = (current ?? Vec.Zero) + particle.Correction * here
                        + new Vec(two, three) * (MeasuredError * here) + particle.Error * (OpenWater.Error(Waterways.ToPlace(particle.Place)) * (1 - here));
                    if (isInside) velocity *= here + shelter * (1 - here);
                    Drift(ref particle, (velocity + leeway) * seconds, leeway * seconds, grounds);
                }
                time += seconds;
            }
            if (particle.IsAtEnd) ends[UpstreamName(particle.Reach!, particle.Along)] = ends.GetValueOrDefault(UpstreamName(particle.Reach!, particle.Along)) + 1;
        }
        // Better no area than one that ends where a gauge is missing
        if (unknown > Particles * Few) return null;
        double? apart = hasForecast && means[0].Count > Particles / 10 && means[1].Count > Particles / 10 ? (means[0].Sum * (1.0 / means[0].Count)).DistanceTo(means[1].Sum * (1.0 / means[1].Count)) : null;
        var upstream = ends.Where(entry => entry.Value > Particles * Few).OrderByDescending(entry => entry.Value).Select(entry => entry.Key).ToList();

        // Water and object at one place, for the text
        Vec Water(Vec place, Spot? inRiver, double time)
        {
            if (inRiver is { } here)
                return SeaDirection(here.Reach, here.Along) * ((Flow(gauges, here.Reach, here.Along, time) ?? double.NaN) + riverCorrection * Counted(here.Reach, here.Along, time));
            var kept = Kept(time) * Near(place);
            var atlas = Current(place, time, false) + openCorrections[0] * kept;
            return hasForecast ? (atlas + Current(place, time, true) + openCorrections[1] * kept) * 0.5 : atlas;
        }
        var stranded = drifters.Count(drifter => drifter is { IsAshore: true, Reach: not null });
        // On dry flats and in small creeks no source has a value, that is not the same as standing water
        bool IsKnown(Vec place) => sea is not null && OpenWater.Current(sea, Waterways.ToPlace(place), now, false) is not null;
        return Collect(seen, spot, wind, counts, Water, IsKnown, apart, now, until) with
        {
            Bank = stranded > 0 && banks.Length > 0.7 * stranded ? banks.Unit() : null,
            Upstream = upstream, IsMeasured = steps > 0 && weight / steps > 0.1, Drifters = drifters, ForecastRun = hasForecast ? sea!.Around(now)?.Before.Run : null
        };
    }

    private void Drift(ref Particle particle, Vec way, Vec push, double grounds)
    {
        // The water runs along a shore and not through it: an error towards it can not last, there it turns round, and what was
        // measured farther out ends. Otherwise everything would gather there. Only the wind presses something onto it
        for (var turn = 0; turn < 3 && way.Length > 0.1; turn++)
        {
            if (coast.Crossing(particle.Place, particle.Place + way) is not { } hit)
            {
                particle.Place += way;
                break;
            }
            var u = way.Unit();
            var towards = new Vec(-hit.Direction.Y, hit.Direction.X);
            if (towards.X * u.X + towards.Y * u.Y < 0) towards *= -1;
            var distance = particle.Place.DistanceTo(hit.Place);
            if (particle.Error.X * towards.X + particle.Error.Y * towards.Y is > 0 and var against) particle.Error -= towards * (2 * against);
            if (particle.Correction.X * towards.X + particle.Correction.Y * towards.Y is > 0 and var pushed) particle.Correction -= towards * pushed;
            particle.Pressed += turn == 0 ? Math.Max(0, push.X * towards.X + push.Y * towards.Y) : 0;
            if (distance > Off) particle.Place += u * (distance - Off);
            if (particle.Pressed > grounds)
            {
                (particle.IsAshore, particle.Shore) = (true, (hit.Line, hit.Along));
                return;
            }
            way = hit.Direction * ((way.Length - distance) * (u.X * hit.Direction.X + u.Y * hit.Direction.Y));
        }
        Settle(ref particle);
    }

    /// <summary>In the fairway of Emden it belongs to the river, and outside of everything nothing is calculated.</summary>
    private void Settle(ref Particle particle)
    {
        if (particle.Reach is not null) return;
        var place = Waterways.ToPlace(particle.Place);
        // Whoever went out can come back with the next tide
        particle.IsLeft = !OpenWater.IsFollowed(place);
        if (!OpenWater.IsFairway(place) || River(particle.Place, 0).FirstOrDefault(spot => !isTributary[spot.Reach.Id]) is not { Reach: not null } spot) return;
        (particle.Reach, particle.Along, particle.IsLeft) = (spot.Reach, spot.Along, false);
        particle.Side = Math.Clamp(Side(spot, particle.Place), -spot.Reach.Width / 2, spot.Reach.Width / 2);
    }

    /// <summary>Metres from the line of the river, to the right for whoever looks to the sea.</summary>
    private double Side(Spot spot, Vec place)
    {
        var (u, way) = (SeaDirection(spot.Reach, spot.Along), place - spot.Place);
        return way.X * u.Y - way.Y * u.X;
    }

    /// <summary>All particles at one time: those that stay ashore, those that drift on, and all of them.</summary>
    private sealed class Moment
    {
        public Slice Both { get; } = new();
        public Slice[] Halves { get; } = [new(), new()];

        public void Add(Particle particle, bool isFloating)
        {
            Both.Add(particle);
            Halves[isFloating ? 1 : 0].Add(particle);
        }
    }

    /// <summary>How many are where.</summary>
    private sealed class Slice
    {
        public Dictionary<(int Reach, int Bin), int> River { get; } = [];
        public Dictionary<(int X, int Y), int> Open { get; } = [];
        public Dictionary<(int Line, int Bin), int> Shore { get; } = [];
        public int Left { get; private set; }
        public Dictionary<(int Reach, int Bin), int> Bank { get; } = [];
        public int Aground => Bank.Values.Sum();
        public int Beyond { get; private set; }

        public void Add(Particle particle)
        {
            if (particle.Reach is { } reach)
            {
                var bin = (reach.Id, (int)(Math.Min(particle.Along, reach.Length - 0.01) / Bin));
                Count(River, bin);
                if (particle.IsAshore) Count(Bank, bin);
                return;
            }
            if (particle.IsLeft)
            {
                Left++;
                return;
            }
            if (particle.IsAshore) Count(Shore, (particle.Shore.Line, (int)(particle.Shore.Along / ShoreBin)));
            else Count(Open, Cell(particle.Place));
            if (!OpenWater.Contains(Waterways.ToPlace(particle.Place))) Beyond++;
        }

        private static void Count(Dictionary<(int, int), int> list, (int, int) key) => list[key] = list.GetValueOrDefault(key) + 1;
    }

    private static (int X, int Y) Cell(Vec place) => ((int)Math.Floor(place.X / Size), (int)Math.Floor(place.Y / Size));
    private static Vec Middle((int X, int Y) cell) => new Vec(cell.X + 0.5, cell.Y + 0.5) * Size;

    private Vec SeaDirection(Reach reach, double along) => reach.Direction(along) * (toSea[reach.B] < toSea[reach.A] ? 1 : -1);

    /// <param name="metres">Positive towards the sea.</param>
    /// <param name="choice">0 to 1, decides at a junction. A particle always chooses in the same way.</param>
    private (Reach, double, bool) Move(Reach reach, double along, double metres, double choice)
    {
        for (var guard = 0; guard < 20; guard++)
        {
            var toB = toSea[reach.B] < toSea[reach.A] == metres >= 0;
            var room = toB ? reach.Length - along : along;
            if (Math.Abs(metres) <= room) return (reach, along + (toB ? 1 : -1) * Math.Abs(metres), false);
            var node = toB ? reach.B : reach.A;
            var rest = Math.Abs(metres) - room;
            var current = reach;
            var next = Here(node).Where(other => other.Id != current.Id && (toSea[other.A == node ? other.B : other.A] < toSea[node]) == metres >= 0).OrderBy(other => other.Id).ToList();
            if (next.Count == 0) return (reach, toB ? reach.Length : 0, metres >= 0 && toSea[node] < 1);
            // The same particle always decides in the same way, but not at every fork for the same side
            var share = choice * 1000003 + node * 0.6180339887;
            var goal = (share - Math.Floor(share)) * next.Sum(other => other.Width);
            var chosen = next[^1];
            foreach (var other in next)
            {
                if (goal < other.Width) { chosen = other; break; }
                goal -= other.Width;
            }
            (reach, along, metres) = (chosen, chosen.A == node ? 0 : chosen.Length, metres >= 0 ? rest : -rest);
        }
        return (reach, along, false);
    }

    private TidalResult Collect(LastSeen seen, Spot? start, SurfaceWind wind, List<Moment> counts, Func<Vec, Spot?, double, Vec> water, Func<Vec, bool> isKnown, double? apart, double now, double until)
    {
        double Part(Dictionary<(int, int), int> list) => list.Values.Sum() / (double)Particles;
        var (atStart, atEnd) = (counts[0].Both, counts[^1].Both);
        var (inRiver, open, ashore, left) = (Part(atStart.River), Part(atStart.Open), Part(atStart.Shore), atStart.Left / (double)Particles);
        var (first, all) = Choose(counts);
        var areas = new List<AreaPart>();
        if (all.Open.Count > 0) areas.Add(new(Zone.Then, Outline.Of(all.Open, Size)));
        if (first.Open.Count > 0) areas.Add(new(Zone.First, Outline.Of(first.Open, Size)));

        var total = Math.Max(1, atEnd.Shore.Values.Sum());
        var strips = new List<Shore>();
        foreach (var key in all.Shore.Order())
        {
            var isFirst = first.Shore.Contains(key);
            bool Same(int bin) => all.Shore.Contains((key.Line, bin)) && first.Shore.Contains((key.Line, bin)) == isFirst;
            if (Same(key.Bin - 1)) continue;
            var last = key.Bin;
            while (Same(last + 1)) last++;
            strips.Add(new(coast.Part(key.Line, key.Bin * ShoreBin, (last + 1) * ShoreBin), Enumerable.Range(key.Bin, last - key.Bin + 1).Sum(bin => atEnd.Shore.GetValueOrDefault((key.Line, bin))) / (double)total, isFirst ? Zone.First : Zone.Then));
        }

        // Counted and not assumed: what lies outside of the area, on small islands that nobody shows or in a zone with only a few
        // For each half on its own, the worse one is told
        double Counted(Chosen zone) => counts.SelectMany(moment => moment.Halves).Min(slice => slice.River.Where(entry => zone.River.Contains(entry.Key)).Sum(entry => entry.Value) + slice.Open.Where(entry => zone.Open.Contains(entry.Key)).Sum(entry => entry.Value)
            + slice.Shore.Where(entry => zone.Shore.Contains(entry.Key)).Sum(entry => entry.Value)) / (Particles / 2.0);

        // Where most of them are now, and what the water does there
        // What drifts on: that is where the water counts. What stays ashore is told beside it
        var (staying, drifting) = (counts[0].Halves[0], counts[0].Halves[1]);
        double Half(Dictionary<(int, int), int> list) => list.Values.Sum() / (Particles / 2.0);
        var adrift = new Adrift(Half(drifting.River), Half(drifting.Open), drifting.Left / (Particles / 2.0), drifting.Beyond / (Particles / 2.0));
        var isRiver = adrift.River > adrift.Open || adrift.River == adrift.Open && inRiver > open;
        Likely InWater(Vec place) => new(Waterways.ToPlace(place) switch { { Latitude: > OpenWater.North } => Likely.Islands, { Longitude: > 7.04, Latitude: < 53.322 } => Likely.Dollard, _ => Likely.Mouth }, null);
        Likely InReach(Reach reach, double along) => isTributary[reach.Id] ? new(reach.Name == "" ? "Leda" : reach.Name, null) : new(Likely.Ems, Kilometre(reach, along));
        (Reach Reach, double Along) Densest(Dictionary<(int Reach, int Bin), int> bins)
        {
            var best = bins.MaxBy(entry => Enumerable.Range(-5, 11).Sum(k => bins.GetValueOrDefault((entry.Key.Reach, entry.Key.Bin + k)))).Key;
            return (waters.Reaches[best.Reach], Math.Min(waters.Reaches[best.Reach].Length, (best.Bin + 0.5) * Bin));
        }
        Vec centre;
        Spot? here = null;
        if (isRiver)
        {
            var (reach, along) = Densest(drifting.River.Count > 0 ? drifting.River : atStart.River);
            centre = reach.At(along);
            here = new(reach, along, 0);
        }
        else if ((drifting.Open.Count > 0 ? drifting.Open : atStart.Open) is { Count: > 0 } cells)
            centre = Middle(cells.MaxBy(entry => Enumerable.Range(-2, 5).Sum(x => Enumerable.Range(-2, 5).Sum(y => cells.GetValueOrDefault((entry.Key.X + x, entry.Key.Y + y))))).Key);
        else centre = strips.MaxBy(strip => strip.Share) is { } most ? most.Line[most.Line.Count / 2] : seen.Place;

        // Not one place, but where many of them are
        var places = here is not null ? [centre] : (drifting.Open.Count > 0 ? drifting.Open : atStart.Open).OrderByDescending(entry => entry.Value).Select(entry => Middle(entry.Key)).Where(isKnown).Take(25).DefaultIfEmpty(centre).ToList();
        Vec Mean(double time) => places.Aggregate(Vec.Zero, (sum, place) => sum + water(place, here, time)) * (1.0 / places.Count);
        var velocity = Mean(now) is { X: not double.NaN } known ? known : Vec.Zero;
        // The ebb runs to the west and north-west everywhere between Emden and Borkum
        var sea = here is { } river ? SeaDirection(river.Reach, river.Along) : new Vec(-0.8, 0.6);
        var isEbb = velocity.X * sea.X + velocity.Y * sea.Y >= 0;
        var turns = double.NaN;
        for (var time = now; time < now + 10 * 3600; time += 120)
            if (Mean(time) is var then && then.X * velocity.X + then.Y * velocity.Y < 0) { turns = time; break; }
        // In the river only the part along it counts
        var blowing = wind.Series is not null ? wind.At(now) : wind.Direction is { } mean ? mean * (1 - wind.Missing) : null;
        var push = (blowing ?? Vec.Zero) * seen.What.Usual;
        // How much single ones differ from that, half of it to the side
        var unsure = blowing is null ? wind.Direction is null ? wind.Speed : SurfaceWind.Unknown : wind.Series is null ? SurfaceWind.Unknown * wind.Missing : 0;
        var blow = (blowing?.Length ?? 0) + unsure;
        // In a river only what goes along it: a wind across moves single ones to both sides, but none of them far
        var straight = here is null || blowing is not { Length: > 0 } air ? 1 : Math.Abs(air.X * sea.X + air.Y * sea.Y) / air.Length;
        var aside = here is null ? 1 : Math.Sqrt(Math.Max(0, 1 - straight * straight));
        var spread = blow * (seen.What.Usual * 0.4 * aside + (seen.What.Fast - seen.What.Usual) * 0.6 * straight) + seen.What.Spread / 2 * Math.Min(1, blow / 5) + unsure * seen.What.Usual;
        if (here is not null) push = sea * (push.X * sea.X + push.Y * sea.Y);
        Vec? drift = spread > 0.15 && (velocity + push).Length < spread ? null : velocity + push;
        var stretches = Stretches(start, wind, first.River, all.River);
        var ems = stretches.Where(stretch => !isTributary[stretch.Reach.Id]).SelectMany(stretch => new[] { Kilometre(stretch.Reach, stretch.From), Kilometre(stretch.Reach, stretch.To) }).ToList();
        var duration = (now - (seen.Earliest + seen.Latest) / 2, until - seen.Earliest);
        return new(new(start is { } spot ? [spot] : [], stretches, [], [], duration.Item1, duration.Item2), areas, [.. first.Open.Select(Middle)], strips, first.Open.Count * Size * Size, all.Open.Count * Size * Size,
            centre, velocity, isEbb, turns, here is { } place ? Kilometre(place.Reach, place.Along) : null, inRiver, ashore, left, here is { } leda && isTributary[leda.Reach.Id], apart)
        {
            // On a shore of the open water the marked strips say where
            Stranded = staying.Aground >= Particles / 2 * 2 * Few && Densest(staying.Bank) is var bank ? InReach(bank.Reach, bank.Along) : null,
            Drifting = here is { } densest ? InReach(densest.Reach, densest.Along) : InWater(centre), Adrift = adrift, IsRough = stretches.Any(stretch => isTributary[stretch.Reach.Id]),
            Outer = [.. all.Open.Where(cell => !first.Open.Contains(cell)).Select(Middle), .. strips.Where(strip => strip.Zone == Zone.Then).SelectMany(strip => strip.Line)], Share = Counted(all), FirstShare = Counted(first), IsRiver = isRiver, Drift = drift, Kilometres = ems.Count > 0 ? (ems.Min(), ems.Max()) : null, Aground = atStart.Aground / (double)Particles, Beyond = atStart.Beyond / (double)Particles
        };
    }

    /// <summary>Pieces of the river, squares of open water and pieces of shore.</summary>
    private sealed record Chosen(HashSet<(int Reach, int Bin)> River, HashSet<(int X, int Y)> Open, HashSet<(int Line, int Bin)> Shore)
    {
        public Chosen() : this([], [], []) { }
    }

    /// <summary>
    /// What brings the most for a minute of flight comes first, no matter whether it is river, open water or shore, until half
    /// and nine tenths of everything is in it. At every time of the span, so that the zones hold until the next calculation.
    /// </summary>
    private (Chosen First, Chosen All) Choose(List<Moment> moments)
    {
        var (first, all) = (new Chosen(), new Chosen());
        // What stays ashore and what drifts on, each for itself: nobody knows which of them is right
        var slices = moments.SelectMany(moment => moment.Halves).ToList();
        foreach (var slice in slices)
        {
            // Smoothed, otherwise chance makes holes. A few by chance are no reason to search somewhere
            var pieces = new List<(int Kind, (int, int) Key, double Mass, double Way)>();
            if (slice.River.Values.Sum() >= Particles / 2 * Few)
                foreach (var (key, mass) in Smooth(slice.River, 0, 2, key => key.Item2 >= 0 && key.Item2 * Bin < waters.Reaches[key.Item1].Length))
                    pieces.Add((0, key, mass, Bin * Math.Ceiling((waters.Reaches[key.Item1].Width + 2 * SearchCamera.Shore) / Sweep)));
            if (slice.Open.Values.Sum() >= Particles / 2 * Few)
                {
                // A thin cloud needs more, otherwise it falls apart into hundreds of spots
                var reach = (int)Math.Clamp(Math.Ceiling(2 * Math.Sqrt(slice.Open.Count / 400.0)), 2, 6);
                foreach (var (key, mass) in Smooth(slice.Open, reach, reach, IsWet)) pieces.Add((1, key, mass, Size * Size / Sweep));
            }
            if (slice.Shore.Values.Sum() >= Particles / 2 * Few)
                foreach (var (key, mass) in slice.Shore) pieces.Add((2, key, mass, ShoreBin));
            var total = pieces.Sum(piece => piece.Mass);
            double sum = 0;
            foreach (var (kind, key, mass, _) in pieces.OrderByDescending(piece => piece.Mass / piece.Way))
            {
                if (sum >= total * 0.9) break;
                foreach (var zone in sum < total * 0.5 ? new[] { first, all } : [all]) (kind == 0 ? zone.River : kind == 1 ? zone.Open : zone.Shore).Add(key);
                sum += mass;
            }
        }
        // No holes by chance in the first part of the river and of a shore
        double Sea((int Reach, int Bin) key) => ToSea(waters.Reaches[key.Reach], Math.Min(waters.Reaches[key.Reach].Length, (key.Bin + 0.5) * Bin));
        var middle = first.River.ToLookup(key => isTributary[key.Item1], Sea);
        foreach (var key in all.River.Where(key => !first.River.Contains(key)).ToList())
            if (middle[isTributary[key.Item1]].Any(other => other <= Sea(key) && Sea(key) - other < 500) && middle[isTributary[key.Item1]].Any(other => other >= Sea(key) && other - Sea(key) < 500)) first.River.Add(key);
        foreach (var zone in new[] { first.Shore, all.Shore })
            foreach (var (line, bin) in zone.Where(key => !zone.Contains((key.Line, key.Bin + 1)) && zone.Contains((key.Line, key.Bin + 2))).ToList()) zone.Add((line, bin + 1));
        all.Shore.UnionWith(first.Shore);

        // Small islands beside a large area only distract, unless something is there
        Tidy(first.Open, slices);
        all.Open.UnionWith(first.Open);
        Tidy(all.Open, slices);
        all.Open.UnionWith(first.Open);
        return (first, all);
    }

    private bool IsWet((int X, int Y) cell) => wet.GetOrAdd(cell, key => OpenWater.IsFollowed(Waterways.ToPlace(Middle(key))) && coast.IsWater(Middle(key)));

    /// <summary>Spreads every count over so many neighbours in both directions, less to the edge. Nothing gets lost.</summary>
    private static Dictionary<(int, int), double> Smooth(Dictionary<(int, int), int> counts, int first, int second, Func<(int, int), bool> isPossible)
    {
        var result = new Dictionary<(int, int), double>();
        var around = new List<((int, int) Key, int Weight)>();
        foreach (var (key, count) in counts)
        {
            around.Clear();
            for (var x = -first; x <= first; x++)
                for (var y = -second; y <= second; y++)
                    if ((key.Item1 + x, key.Item2 + y) is var other && (counts.ContainsKey(other) || isPossible(other))) around.Add((other, (first + 1 - Math.Abs(x)) * (second + 1 - Math.Abs(y))));
            double weights = around.Sum(entry => entry.Weight);
            foreach (var (other, weight) in around) result[other] = result.GetValueOrDefault(other) + count * weight / weights;
        }
        return result;
    }

    /// <summary>Takes away small islands and fills small holes. An island with more than two percent stays.</summary>
    private static void Tidy(HashSet<(int X, int Y)> cells, List<Slice> slices)
    {
        if (cells.Count == 0) return;
        const int small = 13; // 0.3 km²
        var islands = Groups(cells, cells.Contains);
        var most = islands.Max(island => island.Count);
        foreach (var island in islands.Where(island => island.Count < Math.Min(most / 2.0, small) && slices.Max(slice => island.Sum(slice.Open.GetValueOrDefault)) < Particles / 2 * 0.02)) cells.ExceptWith(island);
        var (left, right, low, high) = (cells.Min(cell => cell.X) - 1, cells.Max(cell => cell.X) + 1, cells.Min(cell => cell.Y) - 1, cells.Max(cell => cell.Y) + 1);
        var empty = Enumerable.Range(left, right - left + 1).SelectMany(x => Enumerable.Range(low, high - low + 1).Select(y => (x, y))).Where(cell => !cells.Contains(cell)).ToHashSet();
        foreach (var hole in Groups(empty, empty.Contains).Where(hole => hole.Count < small && !hole.Contains((left, low)))) cells.UnionWith(hole);
    }

    /// <summary>Squares that hang together by their sides.</summary>
    private static List<List<(int X, int Y)>> Groups(HashSet<(int X, int Y)> cells, Func<(int X, int Y), bool> contains)
    {
        var groups = new List<List<(int X, int Y)>>();
        var seen = new HashSet<(int X, int Y)>();
        foreach (var start in cells)
        {
            if (!seen.Add(start)) continue;
            var group = new List<(int X, int Y)> { start };
            for (var i = 0; i < group.Count; i++)
                foreach (var next in new[] { (group[i].X + 1, group[i].Y), (group[i].X - 1, group[i].Y), (group[i].X, group[i].Y + 1), (group[i].X, group[i].Y - 1) })
                    if (contains(next) && seen.Add(next)) group.Add(next);
            groups.Add(group);
        }
        return groups;
    }

    private List<Stretch> Stretches(Spot? start, SurfaceWind wind, HashSet<(int Reach, int Bin)> first, HashSet<(int Reach, int Bin)> all)
    {
        var from = start is { } spot ? ToSea(spot.Reach, spot.Along) : 0;
        var stretches = new List<Stretch>();
        foreach (var group in all.GroupBy(key => key.Reach))
        {
            var reach = waters.Reaches[group.Key];
            foreach (var bin in group.Select(key => key.Bin).Order())
            {
                var (a, b) = (bin * Bin, Math.Min(reach.Length, (bin + 1) * Bin));
                var zone = first.Contains((group.Key, bin)) ? Zone.First : Zone.Then;
                var bank = CanalSearch.BankAt(reach, reach.Segment((a + b) / 2), wind);
                var distance = Math.Abs(ToSea(reach, (a + b) / 2) - from);
                if (stretches.Count > 0 && stretches[^1] is var last && last.Reach == reach && last.Zone == zone && last.Bank == bank && Math.Abs(last.To - a) < 0.01) stretches[^1] = last with { To = b, Distance = Math.Min(last.Distance, distance) };
                else stretches.Add(new(reach, a, b, zone, bank, distance));
            }
        }
        return stretches;
    }
}

/// <summary>Outline of squares as smooth rings.</summary>
public static class Outline
{
    public static IReadOnlyList<IReadOnlyList<Vec>> Of(HashSet<(int X, int Y)> cells, double size)
    {
        // Every edge without a neighbour, the square always on the left
        var edges = new Dictionary<(int X, int Y), List<(int X, int Y)>>();
        void Add((int, int) from, (int, int) to)
        {
            if (!edges.TryGetValue(from, out var list)) edges[from] = list = [];
            list.Add(to);
        }
        foreach (var (x, y) in cells)
        {
            if (!cells.Contains((x, y - 1))) Add((x, y), (x + 1, y));
            if (!cells.Contains((x + 1, y))) Add((x + 1, y), (x + 1, y + 1));
            if (!cells.Contains((x, y + 1))) Add((x + 1, y + 1), (x, y + 1));
            if (!cells.Contains((x - 1, y))) Add((x, y + 1), (x, y));
        }
        var rings = new List<IReadOnlyList<Vec>>();
        while (edges.Count > 0)
        {
            var start = edges.Keys.First();
            var ring = new List<Vec>();
            var at = start;
            do
            {
                ring.Add(new Vec(at.X, at.Y) * size);
                var next = edges[at][^1];
                edges[at].RemoveAt(edges[at].Count - 1);
                if (edges[at].Count == 0) edges.Remove(at);
                at = next;
            }
            while (at != start && edges.ContainsKey(at));
            rings.Add(Smooth(Smooth(ring)));
        }
        return rings;
    }

    private static List<Vec> Smooth(List<Vec> ring)
    {
        var result = new List<Vec>();
        for (var i = 0; i < ring.Count; i++)
        {
            var (a, b) = (ring[i], ring[(i + 1) % ring.Count]);
            result.Add(a * 0.75 + b * 0.25);
            result.Add(a * 0.25 + b * 0.75);
        }
        return result;
    }
}
