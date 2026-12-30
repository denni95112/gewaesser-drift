using System.Text.Json;
using FlightTime.Core;

namespace WaterDrift.Core;

public enum StructureKind { Lock, Weir, Siel, Pump, Culvert }

/// <summary>Something that holds up whatever floats.</summary>
/// <param name="Node">Null: it stands beside the water and does not close it.</param>
public sealed record Structure(int? Node, Vec Place, StructureKind Kind, string Name);

/// <summary>A bridge for cars: a place to take off.</summary>
public sealed record Bridge(int Reach, double Along, Vec Place, string Road);

/// <summary>A place on the water: so many metres from the start of a reach.</summary>
public readonly record struct Spot(Reach Reach, double Along, double Distance)
{
    public Vec Place => Reach.At(Along);
}

/// <summary>Water between two nodes: junctions, ends and structures.</summary>
/// <param name="Width">Metres.</param>
/// <param name="IsMeasured">The width was measured in the map, otherwise it is assumed.</param>
public sealed record Reach(int Id, int A, int B, string Name, double Width, bool IsMeasured, bool IsTidal, IReadOnlyList<Vec> Line)
{
    /// <summary>Metres from A to every point.</summary>
    public IReadOnlyList<double> Along { get; } = Lengths(Line);
    public double Length => Along[^1];

    private static double[] Lengths(IReadOnlyList<Vec> line)
    {
        var along = new double[line.Count];
        for (var i = 1; i < line.Count; i++) along[i] = along[i - 1] + line[i].DistanceTo(line[i - 1]);
        return along;
    }

    /// <summary>Segment that holds this place, 0 to Count - 2.</summary>
    internal int Segment(double along)
    {
        var i = 0;
        while (i < Line.Count - 2 && Along[i + 1] < along) i++;
        return i;
    }

    public Vec At(double along)
    {
        var i = Segment(along);
        var length = Along[i + 1] - Along[i];
        return length <= 0 ? Line[i] : Line[i] + (Line[i + 1] - Line[i]) * Math.Clamp((along - Along[i]) / length, 0, 1);
    }

    /// <summary>Direction from A to B at this place, length 1.</summary>
    public Vec Direction(double along) => Direction(Segment(along));

    internal Vec Direction(int segment)
    {
        var step = Line[segment + 1] - Line[segment];
        return step.Length > 0 ? step.Unit() : new(0, 1);
    }

    /// <summary>The line between two places on it.</summary>
    public IReadOnlyList<Vec> Part(double from, double to)
    {
        var points = new List<Vec> { At(from) };
        for (var i = 0; i < Line.Count; i++) if (Along[i] > from && Along[i] < to) points.Add(Line[i]);
        points.Add(At(to));
        return points;
    }
}

/// <summary>The canals of East Frisia. All places are metres from <see cref="Reference"/>.</summary>
public sealed class Waterways
{
    public static readonly GeoPoint Reference = new(53.4, 7.5);
    private const double CellSize = 500;

    public string Source { get; }
    public IReadOnlyList<Vec> Nodes { get; }
    public IReadOnlyList<Reach> Reaches { get; }
    public IReadOnlyList<Structure> Structures { get; }
    public ILookup<int, Bridge> Bridges { get; }
    private readonly List<Reach>[] atNode;
    private readonly Dictionary<int, Structure> closed;
    private readonly Dictionary<(int, int), List<Reach>> grid = [];

    public Waterways(string source, IReadOnlyList<Vec> nodes, IReadOnlyList<Reach> reaches, IReadOnlyList<Structure> structures, IEnumerable<Bridge> bridges)
    {
        (Source, Nodes, Reaches, Structures) = (source, nodes, reaches, structures);
        Bridges = bridges.ToLookup(bridge => bridge.Reach);
        atNode = nodes.Select(_ => new List<Reach>()).ToArray();
        closed = structures.Where(structure => structure.Node is not null).GroupBy(structure => structure.Node!.Value).ToDictionary(group => group.Key, group => group.First());
        foreach (var reach in reaches)
        {
            atNode[reach.A].Add(reach);
            if (reach.B != reach.A) atNode[reach.B].Add(reach);
            for (var i = 0; i < reach.Line.Count - 1; i++)
            {
                var (a, b) = (reach.Line[i], reach.Line[i + 1]);
                for (var x = Cell(Math.Min(a.X, b.X)); x <= Cell(Math.Max(a.X, b.X)); x++)
                    for (var y = Cell(Math.Min(a.Y, b.Y)); y <= Cell(Math.Max(a.Y, b.Y)); y++)
                    {
                        if (!grid.TryGetValue((x, y), out var list)) grid[(x, y)] = list = [];
                        if (list.Count == 0 || list[^1] != reach) list.Add(reach);
                    }
            }
        }
    }

    private static int Cell(double metres) => (int)Math.Floor(metres / CellSize);

    public IReadOnlyList<Reach> At(int node) => atNode[node];

    /// <summary>What closes the water here, null if it is open.</summary>
    public Structure? Closed(int node) => closed.GetValueOrDefault(node);

    public static Vec ToMetres(GeoPoint place) => place.From(Reference);
    public static GeoPoint ToPlace(Vec metres) => Reference.Move(metres);

    /// <summary>Nearest place on every reach within this distance, the nearest first.</summary>
    public IReadOnlyList<Spot> Near(Vec place, double within)
    {
        var found = new Dictionary<int, Spot>();
        for (var x = Cell(place.X - within); x <= Cell(place.X + within); x++)
            for (var y = Cell(place.Y - within); y <= Cell(place.Y + within); y++)
                foreach (var reach in grid.GetValueOrDefault((x, y)) ?? [])
                    if (!found.ContainsKey(reach.Id) && Project(reach, place) is var spot && spot.Distance <= within) found[reach.Id] = spot;
        return [.. found.Values.OrderBy(spot => spot.Distance)];
    }

    internal static Spot Project(Reach reach, Vec place)
    {
        var best = new Spot(reach, 0, double.PositiveInfinity);
        for (var i = 0; i < reach.Line.Count - 1; i++)
        {
            var (a, step) = (reach.Line[i], reach.Line[i + 1] - reach.Line[i]);
            var length = step.Length;
            var share = length > 0 ? Math.Clamp(((place.X - a.X) * step.X + (place.Y - a.Y) * step.Y) / (length * length), 0, 1) : 0;
            var distance = (a + step * share).DistanceTo(place);
            if (distance < best.Distance) best = new(reach, reach.Along[i] + length * share, distance);
        }
        return best;
    }

    private static readonly Lazy<Waterways> eastFrisia = new(() =>
    {
        using var stream = typeof(Waterways).Assembly.GetManifestResourceStream("gewaesser.json")!;
        return Read(stream);
    });

    /// <summary>The network that comes with the program.</summary>
    public static Waterways EastFrisia => eastFrisia.Value;

    // ---- File from tools/gewaesser/bauen.py ----
    public static Waterways Read(Stream json)
    {
        using var document = JsonDocument.Parse(json);
        var root = document.RootElement;
        static Vec Place(JsonElement point) => ToMetres(new(point[0].GetDouble(), point[1].GetDouble()));
        static string Text(JsonElement element, string name) => element.GetProperty(name).GetString() ?? "";
        var names = root.GetProperty("names").EnumerateArray().Select(name => name.GetString() ?? "").ToList();
        var nodes = root.GetProperty("nodes").EnumerateArray().Select(Place).ToList();
        var reaches = root.GetProperty("reaches").EnumerateArray().Select((reach, id) =>
        {
            var values = reach.GetProperty("p").EnumerateArray().Select(value => value.GetDouble()).ToArray();
            var line = Enumerable.Range(0, values.Length / 2).Select(i => ToMetres(new(values[2 * i], values[2 * i + 1]))).ToList();
            return new Reach(id, reach.GetProperty("a").GetInt32(), reach.GetProperty("b").GetInt32(), names[reach.GetProperty("n").GetInt32()],
                reach.GetProperty("w").GetDouble(), reach.GetProperty("m").GetInt32() == 1, reach.GetProperty("t").GetInt32() == 1, line);
        }).ToList();
        var structures = root.GetProperty("structures").EnumerateArray().Select(structure =>
        {
            int? node = structure.GetProperty("i").ValueKind == JsonValueKind.Number ? structure.GetProperty("i").GetInt32() : null;
            return new Structure(node, node is { } index ? nodes[index] : Place(structure.GetProperty("p")), Enum.Parse<StructureKind>(Text(structure, "k"), true), Text(structure, "n"));
        }).ToList();
        var bridges = root.GetProperty("bridges").EnumerateArray().Select(bridge => new Bridge(bridge.GetProperty("r").GetInt32(), bridge.GetProperty("s").GetDouble(), Place(bridge.GetProperty("p")), Text(bridge, "n")));
        return new(Text(root, "source"), nodes, reaches, structures, bridges);
    }
}
