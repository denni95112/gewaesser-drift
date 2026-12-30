using System.Text.Json;
using FlightTime.Core;

namespace WaterDrift.Core;

/// <summary>A piece of shore on which something has come to rest.</summary>
/// <param name="Share">Part of everything that is ashore, 0 to 1.</param>
public sealed record Shore(IReadOnlyList<Vec> Line, double Share, Zone Zone)
{
    public double Length => Line.Zip(Line.Skip(1)).Sum(pair => pair.First.DistanceTo(pair.Second));
}

/// <summary>Coastline from the Ems mouth to the Jade, from OpenStreetMap. Metres as in <see cref="Waterways"/>.</summary>
public sealed class Coast
{
    private const double CellSize = 1000;
    private readonly List<(Vec A, Vec B, int Line, double Along)> segments = [];
    private readonly List<IReadOnlyList<Vec>> lines = [];
    private readonly Dictionary<(int, int), List<int>> grid = [];

    public Coast(IEnumerable<IReadOnlyList<Vec>> coast)
    {
        foreach (var line in coast)
        {
            double along = 0;
            for (var i = 0; i < line.Count - 1; i++)
            {
                var (a, b) = (line[i], line[i + 1]);
                for (var x = Cell(Math.Min(a.X, b.X)); x <= Cell(Math.Max(a.X, b.X)); x++)
                    for (var y = Cell(Math.Min(a.Y, b.Y)); y <= Cell(Math.Max(a.Y, b.Y)); y++)
                    {
                        if (!grid.TryGetValue((x, y), out var list)) grid[(x, y)] = list = [];
                        list.Add(segments.Count);
                    }
                segments.Add((a, b, lines.Count, along));
                along += a.DistanceTo(b);
            }
            lines.Add(line);
        }
    }

    private static readonly Lazy<Coast> eastFrisia = new(() =>
    {
        using var stream = typeof(Coast).Assembly.GetManifestResourceStream("kueste.json")!;
        return new(JsonSerializer.Deserialize<double[][]>(stream)!.Select(line => Enumerable.Range(0, line.Length / 2).Select(i => Waterways.ToMetres(new(line[2 * i], line[2 * i + 1]))).ToList()));
    });
    public static Coast EastFrisia => eastFrisia.Value;

    private static int Cell(double metres) => (int)Math.Floor(metres / CellSize);

    /// <summary>In the fairway of the Ems mouth, certainly water.</summary>
    private static readonly Vec Fairway = Waterways.ToMetres(new(53.43, 6.925));

    /// <summary>On the sea side of the coastline: the way from the fairway crosses it an even number of times.</summary>
    public bool IsWater(Vec place)
    {
        var count = 0;
        var step = place - Fairway;
        foreach (var (a, b, _, _) in segments)
        {
            var left = step.X * (a.Y - Fairway.Y) - step.Y * (a.X - Fairway.X) > 0;
            var right = step.X * (b.Y - Fairway.Y) - step.Y * (b.X - Fairway.X) > 0;
            if (left == right) continue;
            var side = b - a;
            if (side.X * (Fairway.Y - a.Y) - side.Y * (Fairway.X - a.X) > 0 != side.X * (place.Y - a.Y) - side.Y * (place.X - a.X) > 0) count++;
        }
        return count % 2 == 0;
    }

    /// <summary>First place where this way meets the shore.</summary>
    /// <returns>Null: it stays in the water. Along: metres on this coastline. Direction: of the shore there.</returns>
    public (Vec Place, int Line, double Along, Vec Direction)? Crossing(Vec from, Vec to)
    {
        (Vec, int, double, Vec)? best = null;
        var nearest = double.PositiveInfinity;
        var step = to - from;
        for (var x = Cell(Math.Min(from.X, to.X)); x <= Cell(Math.Max(from.X, to.X)); x++)
            for (var y = Cell(Math.Min(from.Y, to.Y)); y <= Cell(Math.Max(from.Y, to.Y)); y++)
                foreach (var id in grid.GetValueOrDefault((x, y)) ?? [])
                {
                    var (a, b, line, along) = segments[id];
                    var side = b - a;
                    var cross = step.X * side.Y - step.Y * side.X;
                    if (Math.Abs(cross) < 1e-9) continue;
                    var between = a - from;
                    var t = (between.X * side.Y - between.Y * side.X) / cross;
                    var u = (between.X * step.Y - between.Y * step.X) / cross;
                    if (t is < 0 or > 1 || u is < 0 or > 1 || t >= nearest) continue;
                    nearest = t;
                    best = (from + step * t, line, along + u * side.Length, side.Unit());
                }
        return best;
    }

    /// <summary>In a harbour or a narrow arm: shore on almost every side within 700 m. The grids of the current know nothing about it.</summary>
    public bool IsEnclosed(Vec place)
    {
        const int directions = 16;
        return Enumerable.Range(0, directions).Count(i => Crossing(place, place + new Vec(Math.Sin(i * 2 * Math.PI / directions), Math.Cos(i * 2 * Math.PI / directions)) * 700) is not null) >= 11;
    }

    /// <summary>The coastline between two places on it.</summary>
    public IReadOnlyList<Vec> Part(int line, double from, double to)
    {
        var points = new List<Vec>();
        double along = 0;
        var list = lines[line];
        for (var i = 0; i < list.Count - 1; i++)
        {
            var length = list[i].DistanceTo(list[i + 1]);
            if (along + length >= from && along <= to && length > 0)
            {
                if (points.Count == 0) points.Add(list[i] + (list[i + 1] - list[i]) * Math.Clamp((from - along) / length, 0, 1));
                points.Add(list[i] + (list[i + 1] - list[i]) * Math.Clamp((to - along) / length, 0, 1));
            }
            along += length;
        }
        return points;
    }
}
