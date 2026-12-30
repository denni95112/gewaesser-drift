using System.Globalization;
using FlightTime.Core;
using WaterDrift.Core;
using Xunit.Abstractions;

namespace WaterDrift.Core.Tests;

/// <summary>
/// The atlas against measured currents: Eemshaven in December 2026 and five points between Gatjebogen and Emden in August
/// 2018. The series stay on the development computer because of their licence (made by /data/drift-tests/export.py).
/// </summary>
public class AtlasTests(ITestOutputHelper output)
{
    private const string Folder = "/data/drift-tests";

    private static double Number(string text) => double.Parse(text, CultureInfo.InvariantCulture);

    internal static (GeoPoint Place, List<(double Time, Vec Current)> Values) Series(string name)
    {
        var rows = File.ReadLines(Path.Combine(Folder, name)).Select(line => line.Split(',')).ToList();
        return (new(Number(rows[0][0]), Number(rows[0][1])), rows.Skip(1).Select(row => (Number(row[0]), new Vec(Number(row[1]), Number(row[2])))).ToList());
    }

    internal static List<double> HighWaters(int year) => File.ReadLines(Path.Combine(Folder, $"hw_helgoland_{year}.csv")).Select(Number).ToList();

    /// <summary>Error of the position in km after so many hours, from the error of the current at one place.</summary>
    internal static (double Median, double Ninety) Errors(List<(double Time, Vec Current)> values, Func<double, Vec?> model, double hours)
    {
        var errors = new List<double>();
        for (var i = 0; i < values.Count; i += 3)
        {
            var sum = Vec.Zero;
            var k = i;
            for (; k < values.Count - 1 && values[k].Time < values[i].Time + hours * 3600; k++)
            {
                if (values[k + 1].Time - values[k].Time > 1800 || model(values[k].Time) is not { } current) break;
                sum += (values[k].Current - current) * (values[k + 1].Time - values[k].Time);
            }
            if (k < values.Count - 1 && values[k].Time >= values[i].Time + hours * 3600) errors.Add(sum.Length / 1000);
        }
        errors.Sort();
        return (errors[errors.Count / 2], errors[(int)(errors.Count * 0.9)]);
    }

    [Theory]
    [InlineData("eemshaven", 2026, 1.2, 3.0)]
    [InlineData("edom_GAT", 2018, 2.0, 5.0)]
    [InlineData("edom_KNO", 2018, 2.0, 5.0)]
    [InlineData("edom_GEI", 2018, 2.0, 5.0)]
    [InlineData("edom_DOL", 2018, 2.0, 5.0)]
    [InlineData("edom_EFW", 2018, 2.0, 5.0)]
    public void Fits_the_measurements(string name, int year, double afterOne, double afterThree)
    {
        if (!File.Exists(Path.Combine(Folder, name + ".csv"))) return;
        var (place, values) = Series(name + ".csv");
        var high = HighWaters(year);
        Vec? Model(double time) => TidalAtlas.Coast.At(place, time, high);
        var (one, three) = (Errors(values, Model, 1), Errors(values, Model, 3));
        var pairs = values.Select(value => (value.Current, Model: Model(value.Time))).Where(pair => pair.Model is not null).ToList();
        output.WriteLine($"{name}: 1 h {one.Median:F2} / {one.Ninety:F2} km, 3 h {three.Median:F2} / {three.Ninety:F2} km, {pairs.Count} Werte, gemessen {pairs.Average(pair => pair.Current.Length):F2}, Atlas {pairs.Average(pair => pair.Model!.Value.Length):F2} m/s, "
            + string.Join(", ", new[] { -3600, -1800, 1800, 3600 }.Select(shift => $"{shift / 60} min: {Errors(values, time => TidalAtlas.Coast.At(place, time + shift, high), 3).Ninety:F1}")));
        Assert.True(one.Ninety < afterOne, $"{one.Ninety}");
        Assert.True(three.Ninety < afterThree, $"{three.Ninety}");
    }

    [Fact]
    public void Nothing_on_land_and_without_a_high_water()
    {
        var sea = new GeoPoint(53.474, 6.822);
        Assert.NotNull(TidalAtlas.Coast.At(sea, 0, [0]));
        Assert.Null(TidalAtlas.Coast.At(sea, 0, []));
        Assert.Null(TidalAtlas.Coast.At(sea, 0, [-3 * 86400]));
        Assert.Null(TidalAtlas.Coast.At(new(53.45, 7.4), 0, [0]));
        Assert.Null(TidalAtlas.Coast.At(new(50, 7), 0, [0]));
    }
}
