using System.Buffers.Binary;
using ICSharpCode.SharpZipLib.BZip2;

namespace WaterDrift.Server.Tests;

/// <summary>Writes a current forecast as the BSH does it: GRIB edition 1, packed with bzip2. The same current everywhere.</summary>
internal static class GribFile
{
    /// <summary>
    /// Name and content of one of the three files of a run, a day each in steps of 15 minutes. As in the real files every field
    /// names only its own time, the time of the calculation stands nowhere but in the name.
    /// </summary>
    public static KeyValuePair<string, byte[]> Of(DateTime run, int day, double east = 0.3, double north = 0)
    {
        using var file = new MemoryStream();
        foreach (var step in Enumerable.Range(day * 96 + 1, 96))
        {
            file.Write(Message(run.AddMinutes(15 * step), 49, east));
            file.Write(Message(run.AddMinutes(15 * step), 50, north));
        }
        file.Position = 0;
        using var packed = new MemoryStream();
        BZip2.Compress(file, packed, false, 9);
        return new($"Current_ofi_{run:yyyyMMddHH}_{day:00}.grb.bz2", packed.ToArray());
    }

    private static byte[] Message(DateTime time, byte part, double speed)
    {
        var product = new byte[28];
        (product[2], product[7], product[8]) = (28, 128, part);
        (product[12], product[13], product[14], product[15], product[16], product[17]) = ((byte)(time.Year % 100), (byte)time.Month, (byte)time.Day, (byte)time.Hour, (byte)time.Minute, 13);
        product[27] = 2; // two decimals
        var grid = new byte[32];
        (grid[2], grid[7], grid[9]) = (32, 3, 3);
        foreach (var (at, value) in new[] { (10, 53000), (13, 6000), (17, 54000), (20, 8000) }) (grid[at], grid[at + 1], grid[at + 2]) = ((byte)(value >> 16), (byte)(value >> 8), (byte)value);
        var values = new byte[11 + 18];
        (values[2], values[10]) = (29, 16);
        // The smallest value is -5 m/s: the number that is added has the IBM format
        BinaryPrimitives.WriteUInt32BigEndian(values.AsSpan(6), 0x80000000 | 67u << 24 | (uint)(500 / 4096.0 * 16777216));
        for (var i = 0; i < 9; i++) BinaryPrimitives.WriteUInt16BigEndian(values.AsSpan(11 + 2 * i), (ushort)Math.Round((speed + 5) * 100));
        var length = 8 + product.Length + grid.Length + values.Length + 4;
        return [.. "GRIB"u8, (byte)(length >> 16), (byte)(length >> 8), (byte)length, 1, .. product, .. grid, .. values, .. "7777"u8];
    }
}
