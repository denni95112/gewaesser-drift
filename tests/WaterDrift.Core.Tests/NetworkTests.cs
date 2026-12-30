using System.Security.Cryptography;
using FlightTime.Core;
using WaterDrift.Core;

namespace WaterDrift.Core.Tests;

/// <summary>The real network of East Frisia.</summary>
public class NetworkTests
{
    private static readonly Waterways Waters = Waterways.EastFrisia;
    private const double Now = 1_800_000_000;

    private static CanalResult Find(double latitude, double longitude, double hours, Vec? wind = null) =>
        new CanalSearch(Waters).Find(new(Waterways.ToMetres(new(latitude, longitude)), 50, Now - hours * 3600, Now - hours * 3600, DriftObject.All[0], false, CanalFlow.All[0], false), new(wind), null, Now, Now + 1800)!;

    [Fact]
    public void Ems_Jade_Kanal_is_as_wide_as_in_the_official_report()
    {
        // 23 to 24 m near Riepe, OpenStreetMap itself says 8 m
        var spot = Waters.Near(Waterways.ToMetres(new(53.4, 7.3)), 1500).First(spot => spot.Reach.Name == "Ems-Jade-Kanal");
        Assert.InRange(spot.Reach.Width, 21, 27);
        Assert.True(spot.Reach.IsMeasured);
    }

    [Fact]
    public void Section_near_Riepe_ends_at_locks()
    {
        var spot = Waters.Near(Waterways.ToMetres(new(53.4, 7.3)), 1500).First(spot => spot.Reach.Name == "Ems-Jade-Kanal");
        var place = Waterways.ToPlace(spot.Place);
        var result = Find(place.Latitude, place.Longitude, 24);
        var locks = result.Ends.Where(end => end.Structure.Kind == StructureKind.Lock).Select(end => end.Structure.Name).ToList();
        Assert.Contains("Schleuse Rahe", locks);
        Assert.Contains("Kesselschleuse Emden", locks);
        Assert.All(result.Stretches, stretch => Assert.False(stretch.Reach.IsTidal));
    }

    [Fact]
    public void Places_and_metres_belong_together()
    {
        var place = new GeoPoint(53.3671, 7.2059);
        var back = Waterways.ToPlace(Waterways.ToMetres(place));
        Assert.Equal(place.Latitude, back.Latitude, 6);
        Assert.Equal(place.Longitude, back.Longitude, 6);
    }

    [Fact]
    public void Core_of_the_flight_time_program_is_unchanged()
    {
        // Both programs must calculate the same. Take over a new version with tools/kern-uebernehmen.sh
        var folder = AppContext.BaseDirectory;
        while (!File.Exists(Path.Combine(folder, "WaterDrift.slnx"))) folder = Path.GetDirectoryName(folder)!;
        folder = Path.Combine(folder, "src", "FlightTime.Core");
        foreach (var line in File.ReadAllLines(Path.Combine(folder, "HERKUNFT.txt")).Where(line => line.Contains(".cs")))
        {
            var (hash, name) = (line[..64], line[66..]);
            Assert.Equal(hash, Convert.ToHexStringLower(SHA256.HashData(File.ReadAllBytes(Path.Combine(folder, name)))));
        }
    }
}
