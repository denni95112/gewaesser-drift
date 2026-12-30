using System.IO.Compression;
using FlightTime.Core;

namespace WaterDrift.Core;

/// <summary>
/// Usual tidal current of the upper metres for every hour around high water at Helgoland. Tidal current atlas of the BSH,
/// 900 m, dl-de/by-2-0, packed by tools/gewaesser/atlas.py. It comes with the program and needs no connection.
/// </summary>
public sealed class TidalAtlas
{
    private const sbyte Land = -128;
    private const double Unit = 0.02; // m/s
    private const int Mean = 0;
    /// <summary>Half a tide and a bit: farther away from every high water one is missing.</summary>
    private const double Farthest = 6.7 * 3600;
    private const double Period = 12.42 * 3600;

    private readonly int columns, rows, types;
    private readonly double west, south, stepEast, stepNorth;
    private readonly sbyte[] values;

    private TidalAtlas(Stream packed)
    {
        using var unpacked = new GZipStream(packed, CompressionMode.Decompress);
        using var reader = new BinaryReader(unpacked);
        columns = reader.ReadInt32();
        rows = reader.ReadInt32();
        var hours = reader.ReadInt32();
        types = reader.ReadInt32();
        (west, south, stepEast, stepNorth) = (reader.ReadDouble(), reader.ReadDouble(), reader.ReadDouble(), reader.ReadDouble());
        var bytes = reader.ReadBytes(hours * types * rows * columns * 2);
        values = new sbyte[bytes.Length];
        Buffer.BlockCopy(bytes, 0, values, 0, bytes.Length);
    }

    private static readonly Lazy<TidalAtlas> coast = new(() => new(typeof(TidalAtlas).Assembly.GetManifestResourceStream("gezeitenstrom.bin.gz")!));
    public static TidalAtlas Coast => coast.Value;

    /// <summary>
    /// The atlas is too slow in the narrow part, compared with five measuring points of August 2018: from 1.0 at 6.9° E to 1.5
    /// in the fairway of Emden.
    /// </summary>
    private static double Correction(double longitude) => 1 + 0.5 * Math.Clamp((longitude - 6.9) / 0.23, 0, 1);

    /// <param name="hours">After high water at Helgoland, -6.2 to 6.2.</param>
    /// <returns>Null: on land or outside.</returns>
    private Vec? At(GeoPoint place, double hours)
    {
        var (x, y) = ((place.Longitude - west) / stepEast, (place.Latitude - south) / stepNorth);
        if (!(x >= 0 && y >= 0 && x <= columns - 1 && y <= rows - 1)) return null;
        var (column, row) = ((int)x, (int)y);
        // The cycle is a little longer than the 12 hours of the atlas
        var time = Math.Clamp(hours + 6, 0, 12);
        var hour = Math.Min(11, (int)time);
        double east = 0, north = 0, weights = 0;
        for (var i = 0; i < 2; i++)
            for (var k = 0; k < 2; k++)
            {
                if (column + i >= columns || row + k >= rows) continue;
                var weight = (1 - Math.Abs(x - column - i)) * (1 - Math.Abs(y - row - k));
                var (a, b) = (Index(hour, column + i, row + k), Index(hour + 1, column + i, row + k));
                if (weight <= 0 || values[a] == Land || values[b] == Land) continue;
                var part = time - hour;
                east += weight * ((1 - part) * values[a] + part * values[b]);
                north += weight * ((1 - part) * values[a + 1] + part * values[b + 1]);
                weights += weight;
            }
        return weights > 0.2 ? new Vec(east, north) * (Unit / weights * Correction(place.Longitude)) : null;

        int Index(int h, int c, int r) => (((h * types + Mean) * rows + r) * columns + c) * 2;
    }

    /// <param name="highWaters">High waters at Helgoland, seconds since 1970.</param>
    /// <param name="range">Range of the tide compared with the mean.</param>
    /// <returns>Null: on land, outside, or no high water is known around this time.</returns>
    public Vec? At(GeoPoint place, double time, IReadOnlyList<double> highWaters, double range = 1)
    {
        if (highWaters.Count == 0) return null;
        // At Eemshaven the tide is 15 minutes further than the atlas says
        time += 900;
        var before = highWaters.Where(high => high <= time).DefaultIfEmpty(double.NegativeInfinity).Max();
        var after = highWaters.Where(high => high > time).DefaultIfEmpty(double.PositiveInfinity).Min();
        if (double.IsInfinity(before) && !double.IsInfinity(after)) before = after - Period;
        if (double.IsInfinity(after)) after = before + Period;
        if (time - before > 1.15 * Period || Math.Min(time - before, after - time) > Farthest || after - before > 1.3 * Period) return null;
        // Between two high waters the cycle is stretched to its real length
        var part = (time - before) / (after - before);
        var hours = part < 0.5 ? part * 12.42 : (part - 1) * 12.42;
        return At(place, hours) is { } current ? current * range : null;
    }
}
