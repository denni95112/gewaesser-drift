using System.Buffers.Binary;
using FlightTime.Core;

namespace WaterDrift.Core;

/// <summary>Current of the upper five metres on a grid, one time. Rows from north to south or the other way round, see <see cref="First"/>.</summary>
/// <param name="First">Place of the first value.</param>
/// <param name="Last">Place of the last value.</param>
/// <param name="East">m/s to the east, NaN on land.</param>
/// <param name="North">m/s to the north, NaN on land.</param>
public sealed record CurrentField(double Time, GeoPoint First, GeoPoint Last, int Columns, int Rows, float[] East, float[] North)
{
    /// <summary>When the forecast was calculated, seconds since 1970. Not in the file, see its name.</summary>
    public double Run { get; init; }

    /// <summary>Only the part between these places, to save memory.</summary>
    public CurrentField Crop(GeoPoint a, GeoPoint b)
    {
        int Column(double longitude) => (int)Math.Clamp(Math.Round((longitude - First.Longitude) / (Last.Longitude - First.Longitude) * (Columns - 1)), 0, Columns - 1);
        int Row(double latitude) => (int)Math.Clamp(Math.Round((latitude - First.Latitude) / (Last.Latitude - First.Latitude) * (Rows - 1)), 0, Rows - 1);
        GeoPoint Place(int column, int row) => new(First.Latitude + (Last.Latitude - First.Latitude) * row / (Rows - 1), First.Longitude + (Last.Longitude - First.Longitude) * column / (Columns - 1));
        var (left, right) = (Math.Min(Column(a.Longitude), Column(b.Longitude)), Math.Max(Column(a.Longitude), Column(b.Longitude)));
        var (low, high) = (Math.Min(Row(a.Latitude), Row(b.Latitude)), Math.Max(Row(a.Latitude), Row(b.Latitude)));
        float[] Cut(float[] values) => [.. Enumerable.Range(low, high - low + 1).SelectMany(row => values[(row * Columns + left)..(row * Columns + right + 1)])];
        return new(Time, Place(left, low), Place(right, high), right - left + 1, high - low + 1, Cut(East), Cut(North)) { Run = Run };
    }

    /// <summary>Between the four values around the place, only those in the water count.</summary>
    /// <returns>Null: outside of the grid or on land.</returns>
    public Vec? At(GeoPoint place)
    {
        var x = (place.Longitude - First.Longitude) / (Last.Longitude - First.Longitude) * (Columns - 1);
        var y = (place.Latitude - First.Latitude) / (Last.Latitude - First.Latitude) * (Rows - 1);
        if (!(x >= 0 && y >= 0 && x <= Columns - 1 && y <= Rows - 1)) return null;
        var (column, row) = ((int)x, (int)y);
        double east = 0, north = 0, weights = 0;
        for (var i = 0; i < 2; i++)
            for (var k = 0; k < 2; k++)
            {
                if (column + i >= Columns || row + k >= Rows) continue;
                var weight = (1 - Math.Abs(x - column - i)) * (1 - Math.Abs(y - row - k));
                var index = (row + k) * Columns + column + i;
                if (weight <= 0 || float.IsNaN(East[index]) || float.IsNaN(North[index])) continue;
                east += weight * East[index];
                north += weight * North[index];
                weights += weight;
            }
        return weights > 0.2 ? new(east / weights, north / weights) : null;
    }
}

/// <summary>
/// Reads the current forecast of the BSH (GRIB edition 1, latitude-longitude grid, simple packing, CC BY 4.0). Only what
/// these files use. The file has to be unpacked before, it comes as bzip2.
/// </summary>
public static class Grib1
{
    private const int EastPart = 49;
    private const int NorthPart = 50;

    public static IReadOnlyList<CurrentField> Read(ReadOnlySpan<byte> data)
    {
        var parts = new Dictionary<double, (float[]? East, float[]? North, GeoPoint First, GeoPoint Last, int Columns, int Rows)>();
        while (data.IndexOf("GRIB"u8) is >= 0 and var start)
        {
            data = data[start..];
            if (data.Length < 8 || data[7] != 1) throw new InvalidDataException("Not GRIB edition 1");
            var length = Three(data[4..]);
            if (length > data.Length) throw new InvalidDataException("The file is incomplete");
            Message(data[..length], parts);
            data = data[length..];
        }
        return [.. parts.Where(part => part.Value is { East: not null, North: not null }).OrderBy(part => part.Key)
            .Select(part => new CurrentField(part.Key, part.Value.First, part.Value.Last, part.Value.Columns, part.Value.Rows, part.Value.East!, part.Value.North!))];
    }

    private static int Three(ReadOnlySpan<byte> bytes) => bytes[0] << 16 | bytes[1] << 8 | bytes[2];
    /// <summary>The first bit is the sign.</summary>
    private static int SignedThree(ReadOnlySpan<byte> bytes) => Three(bytes) is var value && (value & 0x800000) != 0 ? -(value & 0x7FFFFF) : value;
    private static int SignedTwo(ReadOnlySpan<byte> bytes) => BinaryPrimitives.ReadUInt16BigEndian(bytes) is var value && (value & 0x8000) != 0 ? -(value & 0x7FFF) : value;

    private static void Message(ReadOnlySpan<byte> message, Dictionary<double, (float[]?, float[]?, GeoPoint, GeoPoint, int, int)> parts)
    {
        var product = message[8..];
        product = product[..Three(product)];
        var grid = message[(8 + product.Length)..];
        if ((product[7] & 128) == 0) throw new InvalidDataException("A message without a grid");
        grid = grid[..Three(grid)];
        var rest = message[(8 + product.Length + grid.Length)..];
        var (columns, rows) = (BinaryPrimitives.ReadUInt16BigEndian(grid[6..]), BinaryPrimitives.ReadUInt16BigEndian(grid[8..]));
        var first = new GeoPoint(SignedThree(grid[10..]) / 1000.0, SignedThree(grid[13..]) / 1000.0);
        var last = new GeoPoint(SignedThree(grid[17..]) / 1000.0, SignedThree(grid[20..]) / 1000.0);
        ReadOnlySpan<byte> map = [];
        if ((product[7] & 64) != 0)
        {
            map = rest[6..Three(rest)];
            rest = rest[Three(rest)..];
        }
        if (rest[10] != 16) throw new InvalidDataException("Another packing than 16 bits");
        // Value = (reference + number * 2^scale) / 10^decimals, the reference is an IBM number
        var scale = Math.Pow(2, SignedTwo(rest[4..]));
        var decimals = Math.Pow(10, SignedTwo(product[26..]));
        var word = BinaryPrimitives.ReadUInt32BigEndian(rest[6..]);
        var reference = (word >> 31 == 0 ? 1 : -1) * ((word & 0xFFFFFF) / 16777216.0) * Math.Pow(16, (int)(word >> 24 & 127) - 64);
        var values = new float[columns * rows];
        var next = 11;
        for (var i = 0; i < values.Length; i++)
        {
            if (!map.IsEmpty && (map[i / 8] >> 7 - i % 8 & 1) == 0)
            {
                values[i] = float.NaN;
                continue;
            }
            values[i] = (float)((reference + BinaryPrimitives.ReadUInt16BigEndian(rest[next..]) * scale) / decimals);
            next += 2;
        }
        var run = new DateTimeOffset(2000 + product[12] % 100, product[13], product[14], product[15], product[16], 0, TimeSpan.Zero);
        var unit = product[17] switch { 0 => 60, 1 => 3600, 13 => 900, 254 => 1, _ => throw new InvalidDataException("Another unit of time") };
        var time = run.ToUnixTimeSeconds() + (double)product[18] * unit;
        var known = parts.GetValueOrDefault(time);
        if (product[8] == EastPart) parts[time] = (values, known.Item2, first, last, columns, rows);
        else if (product[8] == NorthPart) parts[time] = (known.Item1, values, first, last, columns, rows);
    }
}
