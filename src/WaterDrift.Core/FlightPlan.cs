using FlightTime.Core;

namespace WaterDrift.Core;

/// <summary>How a drone searches.</summary>
/// <param name="ImageWidth">Width of the thermal image on the ground, metres, camera straight down.</param>
public sealed record SearchCamera(double ImageWidth, double Height)
{
    public const double Speed = 8; // m/s
    /// <summary>Beside the water, on both sides: whoever got out lies there.</summary>
    public const double Shore = 5;
    private const double Overlap = 0.85;

    /// <summary>Thermal image in 50 m height, the smaller value where the data sheets do not agree. M300 with H20T.</summary>
    public static SearchCamera Of(Aircraft type) => new(type.Id switch { "M30T" => 42, "M4T" => 32, _ => 28 }, 50);

    public int Passes(double width) => Math.Max(1, (int)Math.Ceiling((width + 2 * Shore) / (ImageWidth * Overlap)));
}

/// <summary>Drone and place to take off.</summary>
/// <param name="Battery">Percent at take-off.</param>
/// <param name="MaxDistance">Farthest distance from the pilot that the unit allows, metres. Infinity: only the battery decides.</param>
public sealed record FlightInput(Vec Pilot, Aircraft Type, double Battery, Wind? Wind, double? TypedWind, FlightSettings Settings, double MaxDistance);

/// <param name="Metres">Length of the canal that is reached from here.</param>
/// <param name="Minutes">Time over the water, all passes.</param>
/// <param name="Road">Empty: the place chosen by the crew.</param>
public sealed record TakeOff(Vec Place, string Road, double Metres, double Minutes, int Batteries)
{
    /// <summary>Farthest place that is searched from here, metres.</summary>
    public double Farthest { get; init; }
    /// <summary>Part of the work in the first zone that is done from here, 0 to 1.</summary>
    public double Share { get; init; }
    /// <summary>Part of the second zone that is in range, 0 to 1. Null: there is none on open water.</summary>
    public double? Outer { get; init; }
}

/// <param name="Places">In this order. The first one is the place of the crew, also if it reaches nothing.</param>
/// <param name="Missed">Metres that can not be reached from any place.</param>
/// <param name="Limit">What ends the range of the first place.</param>
public sealed record FlightPlan(IReadOnlyList<TakeOff> Places, double Missed, RangeLimit Limit, double Reserve, bool WindKnown)
{
    /// <summary>Part of the work in the first zone that can not be done from any place, 0 to 1.</summary>
    public double MissedShare { get; init; }
    public bool IsPossible => Places.Any(place => place.Metres > 0);
}

public enum RangeLimit { None, Distance, Battery, Wind }

/// <summary>
/// How far does the drone get from a place, and from where does it go on? The way home is calculated as carefully as in the
/// flight time program: whoever follows a search area must not fly out farther than the battery allows.
/// </summary>
public sealed class FlightPlanner(Waterways waters)
{
    private const double Step = 50; // metres
    private const int MostPlaces = 5;
    /// <summary>A flight must be worth it: at least so much is searched, metres.</summary>
    private const double Worth = 500;
    /// <summary>Speed on the way to the place where the search begins.</summary>
    private const double Transit = 12; // m/s

    private sealed record Piece(Vec Place, Vec Direction, double Length, int Passes, Zone Zone);

    private sealed class Costs
    {
        private readonly Aircraft type;
        private readonly double hover;
        private readonly HomeConditions home;
        private readonly double returnHeight;
        private readonly double maxDistance;
        private readonly double height;
        public double Usable { get; }
        public double Reserve => home.Floor;
        public bool WindKnown => home.WindKnown;

        public Costs(FlightInput input, SearchCamera camera)
        {
            type = input.Type;
            hover = type.Hover * type.Margin * type.Payload;
            home = HomeConditions.For(type, input.Settings, input.Wind, input.TypedWind);
            home = home with { Way = home.Way with { Hover = hover } };
            returnHeight = input.Settings.ReturnHeight;
            maxDistance = input.MaxDistance;
            height = camera.Height;
            Usable = type.ToPoints(input.Battery) - type.Rounding - type.ToPoints(home.Floor);
        }

        /// <summary>Points for a metre of searching, the more expensive direction counts.</summary>
        public double Search(Vec direction)
        {
            var slow = home.Way with { Speed = SearchCamera.Speed, Least = 0 };
            return Math.Max(Way.CostPerMetre(type, direction, slow), Way.CostPerMetre(type, direction * -1, slow));
        }

        /// <summary>Points for way out, way home and landing, and what makes it impossible.</summary>
        public (double Points, RangeLimit Limit) Frame(Vec pilot, Vec place)
        {
            var way = place - pilot;
            var distance = way.Length;
            if (distance > maxDistance) return (double.PositiveInfinity, RangeLimit.Distance);
            var points = Out(pilot, place) + Home(pilot, place);
            return (points, double.IsInfinity(points) ? RangeLimit.Wind : RangeLimit.None);
        }

        /// <summary>Points for take-off and the way to the place.</summary>
        public double Out(Vec pilot, Vec place) => hover / 60 * (height / 3 * 1.32 + 20) + Move(pilot, place);

        /// <summary>Points for a way without searching.</summary>
        public double Move(Vec from, Vec to) => (to - from) is { Length: > 1 } way ? Way.CostPerMetre(type, way.Unit(), home.Way with { Speed = Transit, Least = 0 }) * way.Length : 0;

        /// <summary>Points for the way home and the landing, calculated as carefully as in the flight time program.</summary>
        public double Home(Vec pilot, Vec place)
        {
            var way = pilot - place;
            var distance = way.Length;
            var u = distance > 1 ? way.Unit() : new Vec(0, 1);
            return Way.CostPerMetre(type, u, home.Way) * (distance + FlightSettings.Reaction * SearchCamera.Speed) + hover / 60 * FlightSettings.Reaction + Way.LandingPoints(hover, height, returnHeight, distance);
        }
    }

    /// <param name="cells">Centres of the squares to search on open water.</param>
    /// <param name="size">Side of such a square, metres.</param>
    /// <param name="shores">Pieces of shore, one flight along each.</param>
    /// <param name="outer">Places in the second zone, only to tell whether they are in range.</param>
    public FlightPlan Plan(CanalResult result, FlightInput input, IReadOnlyList<Vec>? cells = null, double size = 0, IReadOnlyList<IReadOnlyList<Vec>>? shores = null, IReadOnlyList<Vec>? outer = null)
    {
        var camera = SearchCamera.Of(input.Type);
        var costs = new Costs(input, camera);
        var open = Pieces(result, camera);
        open.AddRange((cells ?? []).Select(cell => new Piece(cell, new(0, 1), size, (int)Math.Ceiling(size / (camera.ImageWidth * 0.8)), Zone.First)));
        open.AddRange((shores ?? []).SelectMany(line => line.Zip(line.Skip(1))).Where(pair => pair.First.DistanceTo(pair.Second) > 0.1).SelectMany(pair =>
        {
            var count = (int)Math.Ceiling(pair.First.DistanceTo(pair.Second) / Step);
            var part = (pair.Second - pair.First) * (1.0 / count);
            return Enumerable.Range(0, count).Select(i => new Piece(pair.First + part * (i + 0.5), part.Unit(), part.Length, 1, Zone.First));
        }));
        // Where squares or shores are searched, metres would mean nothing, and the second zone is only asked for its range
        var isArea = cells is { Count: > 0 } || shores is { Count: > 0 };
        var second = (outer ?? []).Concat(isArea ? open.Where(piece => piece.Zone != Zone.First).Select(piece => piece.Place) : []).ToList();
        if (isArea) open.RemoveAll(piece => piece.Zone != Zone.First);
        var whole = open.Where(piece => piece.Zone == Zone.First).Sum(piece => piece.Length * piece.Passes);
        double? Outer(Vec pilot) => second.Count > 0 ? second.Count(place => costs.Frame(pilot, place) is (var points, RangeLimit.None) && costs.Usable - points >= costs.Search(new(0, 1)) * Worth) / (double)second.Count : null;
        var limit = RangeLimit.None;
        var places = new List<TakeOff> { Fly(input.Pilot, "", open, costs, out var own, true) };
        // The most important part that it does not reach
        if (open.Where(piece => !own.Contains(piece)).OrderBy(piece => piece.Zone).FirstOrDefault() is { } lost)
            limit = costs.Frame(input.Pilot, lost.Place) is (_, not RangeLimit.None) and var frame ? frame.Limit
                // The way home can be possible where nothing can be searched against the wind
                : double.IsInfinity(costs.Search(lost.Direction)) ? RangeLimit.Wind : RangeLimit.Battery;
        open.RemoveAll(own.Contains);

        var bridges = result.Stretches.Select(stretch => stretch.Reach.Id).Distinct().SelectMany(id => waters.Bridges[id]).ToList();
        while (open.Count > 0 && places.Count < MostPlaces && bridges.Count > 0)
        {
            // The place from which the most is reached. The usual zone counts four times
            var best = bridges.Select(bridge =>
            {
                var place = Fly(bridge.Place, bridge.Road, open, costs, out var reached);
                return (bridge, place, reached, value: reached.Sum(piece => piece.Length * (piece.Zone == Zone.First ? 4 : 1)));
            }).MaxBy(entry => entry.value);
            if (best.value < Math.Min(Worth, open.Sum(piece => piece.Length) / 2)) break;
            places.Add(Fly(best.bridge.Place, best.bridge.Road, open, costs, out _, true));
            open.RemoveAll(best.reached.Contains);
        }
        return new([.. places.Select(place => place with { Share = whole > 0 ? place.Share / whole : 0, Outer = Outer(place.Place) })], open.Sum(piece => piece.Length), limit, costs.Reserve, costs.WindKnown) { MissedShare = whole > 0 ? open.Where(piece => piece.Zone == Zone.First).Sum(piece => piece.Length * piece.Passes) / whole : 0 };
    }

    /// <summary>Farthest place in this direction from which something is still searched, metres.</summary>
    public static double Farthest(FlightInput input, Vec direction)
    {
        var costs = new Costs(input, SearchCamera.Of(input.Type));
        double farthest = 0;
        for (var distance = Step; distance <= Math.Min(input.MaxDistance, 20000); distance += Step)
        {
            var (frame, limit) = costs.Frame(input.Pilot, input.Pilot + direction * distance);
            if (limit == RangeLimit.None && costs.Usable - frame >= costs.Search(direction) * Worth) farthest = distance;
        }
        return farthest;
    }

    private static List<Piece> Pieces(CanalResult result, SearchCamera camera)
    {
        var pieces = new List<Piece>();
        foreach (var stretch in result.Stretches.Where(stretch => stretch.Zone != Zone.Rest))
        {
            var count = Math.Max(1, (int)Math.Ceiling(stretch.Length / Step));
            var length = stretch.Length / count;
            for (var i = 0; i < count; i++)
            {
                var along = stretch.From + (i + 0.5) * length;
                pieces.Add(new(stretch.Reach.At(along), stretch.Reach.Direction(along), length, camera.Passes(stretch.Reach.Width), stretch.Zone));
            }
        }
        return pieces;
    }

    private static TakeOff Fly(Vec pilot, string road, List<Piece> open, Costs costs, out HashSet<Piece> reached, bool withFlights = false)
    {
        reached = new(ReferenceEqualityComparer.Instance as IEqualityComparer<Piece>);
        double metres = 0, seconds = 0;
        foreach (var piece in open)
        {
            var (frame, limit) = costs.Frame(pilot, piece.Place);
            if (limit != RangeLimit.None) continue;
            var search = costs.Search(piece.Direction);
            if (!(costs.Usable - frame >= search * Math.Max(Worth, piece.Length * piece.Passes))) continue;
            reached.Add(piece);
            metres += piece.Length;
            seconds += piece.Length * piece.Passes / SearchCamera.Speed;
        }
        return new(pilot, road, metres, seconds / 60, withFlights ? Flights(pilot, [.. reached], costs) : 0)
        {
            Farthest = reached.Select(piece => piece.Place.DistanceTo(pilot)).DefaultIfEmpty(0).Max(), Share = reached.Where(piece => piece.Zone == Zone.First).Sum(piece => piece.Length * piece.Passes) // of the whole: see Plan
        };
    }

    /// <summary>
    /// Flights one after the other: out to the nearest piece that is still open, on to the next ones, and home as long as the
    /// battery is enough for the way home from there. So every single one lands with the reserve.
    /// </summary>
    private static int Flights(Vec pilot, List<Piece> open, Costs costs)
    {
        var flights = 0;
        while (open.Count > 0 && flights < 99)
        {
            flights++;
            // The farthest one first, then back towards the pilot: the way out is flown only once
            var next = open.MaxBy(piece => piece.Place.DistanceTo(pilot))!;
            var used = costs.Out(pilot, next.Place);
            var at = next.Place;
            var isFirst = true;
            while (true)
            {
                var cost = costs.Move(at, next.Place) + costs.Search(next.Direction) * next.Length * next.Passes;
                if (!isFirst && used + cost + costs.Home(pilot, next.Place) > costs.Usable) break;
                used += cost;
                at = next.Place;
                open.Remove(next);
                isFirst = false;
                if (open.Count == 0) break;
                next = open.MinBy(piece => piece.Place.DistanceTo(at))!;
            }
        }
        return flights;
    }
}
