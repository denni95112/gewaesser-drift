using System.Diagnostics;
using FlightTime.Core;
using WaterDrift.Core;

namespace WaterDrift.Core.Tests;

public class CurrentTests
{
    private const string Archive = "/data/drift-archiv/2026-12-25/Current_ofi_2026122500_00.grb.bz2";

    /// <summary>A real file of the BSH against the reader that was used for the research. The archive only exists on the development computer.</summary>
    [Fact]
    public void Reads_the_forecast_of_the_BSH()
    {
        if (!File.Exists(Archive)) return;
        using var unpack = Process.Start(new ProcessStartInfo("bzip2", ["-dc", Archive]) { RedirectStandardOutput = true })!;
        using var data = new MemoryStream();
        unpack.StandardOutput.BaseStream.CopyTo(data);
        var fields = Grib1.Read(data.ToArray());
        Assert.Equal(96, fields.Count); // a day in steps of 15 minutes
        Assert.All(fields.Zip(fields.Skip(1)), pair => Assert.Equal(900, pair.Second.Time - pair.First.Time));
        var six = fields.Single(field => field.Time == new DateTimeOffset(2026, 12, 25, 6, 0, 0, TimeSpan.Zero).ToUnixTimeSeconds());
        Assert.Equal((114, 123), (six.Columns, six.Rows));
        // Beside the measuring pole of Eemshaven, exactly on a grid point
        var pole = six.At(new(53.4707459, 6.8265929))!.Value;
        Assert.Equal(-0.076, pole.X, 0.002);
        Assert.Equal(0.041, pole.Y, 0.002);
        Assert.Equal(4036, six.East.Count(float.IsNaN));
        var part = six.Crop(new(53.2, 6.5), new(53.6, 7.2));
        Assert.True(part.East.Length < six.East.Length / 2);
        Assert.Equal(pole.X, part.At(new(53.4707459, 6.8265929))!.Value.X, 0.0001);
        Assert.Equal(six.At(new(53.36, 6.98))!.Value.Y, part.At(new(53.36, 6.98))!.Value.Y, 0.0001);
        Assert.Null(six.At(new(53.4, 7.5))); // on land
        Assert.Null(six.At(new(52.0, 7.0))); // outside
    }

    [Fact]
    public void Between_the_points_only_water_counts()
    {
        var field = new CurrentField(0, new(53, 7), new(54, 8), 2, 2, [1, float.NaN, 0, 0], [0, float.NaN, 1, 1]);
        Assert.Equal(1, field.At(new(53, 7))!.Value.X, 3);
        Assert.Null(field.At(new(53, 8)));
        Assert.Equal(0.5, field.At(new(53.5, 7))!.Value.X, 3);
        Assert.Equal(1.0 / 3, field.At(new(53.5, 7.5))!.Value.X, 3); // three of four
    }

    [Fact]
    public void Broken_files_are_refused()
    {
        Assert.Empty(Grib1.Read("no such file"u8));
        Assert.Throws<InvalidDataException>(() => Grib1.Read([.. "GRIB"u8, 0, 1, 0, 1, 0, 0]));
        Assert.Throws<InvalidDataException>(() => Grib1.Read([.. "GRIB"u8, 0, 0, 10, 2, 0, 0]));
    }
}
