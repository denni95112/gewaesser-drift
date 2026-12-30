using System.Globalization;
using FlightTime.Core;
using WaterDrift.Core;
using Xunit.Abstractions;

namespace WaterDrift.Core.Tests;

public class RiverTests(ITestOutputHelper output)
{
    private const double Hour = 3600;
    private static readonly Waterways Waters = Waterways.EastFrisia;
    private static readonly TidalSearch River = new(Waters);

    /// <summary>High water at 0 h, low water at 7.3 h and so on, a little later upstream, as measured in December 2026.</summary>
    private static List<TideGauge> Gauges(double start = 0) =>
    [
        Gauge("Emden", 40.45, start), Gauge("Leerort", 14.79, start + 0.3 * Hour), Gauge("Papenburg", 0.39, start + 0.1 * Hour, 1.5), Gauge("Leda", 14.79, start + 0.35 * Hour)
    ];

    private static TideGauge Gauge(string name, double km, double high, double lowLater = 0) => new(name, km, 350,
        [.. Enumerable.Range(-4, 9).SelectMany(i => new TideEvent[] { new(high + i * 12.42 * Hour, true, 680), new(high + (i * 12.42 + 6.4 + lowLater) * Hour, false, 330) })]);

    private static Spot At(string name, double latitude, double longitude) => Waters.Near(Waterways.ToMetres(new(latitude, longitude)), 2500).First(spot => spot.Reach.Name == name && River.Contains(spot.Reach));

    private static LastSeen Seen(Spot spot, double time, double span = 0, string what = "person") => new(spot.Place, 100, time - span, time, DriftObject.ById(what)!, false, CanalFlow.All[0], false);

    private static double Speed(TidalResult result) => result.Velocity.Length * (result.IsEbb ? 1 : -1);

    private TidalResult Find(LastSeen seen, double now, Vec? wind = null, Measurement? measured = null)
    {
        var result = River.Find(seen, new(wind ?? Vec.Zero), Gauges(), null, measured, now, now + 1200)!;
        output.WriteLine($"km {result.Kilometre:F1}, {Speed(result):F2} m/s, kentert {(result.Turns - now) / Hour:F1} h, zuerst {result.River.Length(Zone.First):F0} m, danach {result.River.Length(Zone.Then):F0} m, im Fluss {result.InRiver:P0}, {result.River.Stretches.Count} Stücke");
        return result;
    }

    [Theory]
    [InlineData("Ems", 53.10833, 7.36556, 0.39)] // Papenburg
    [InlineData("Ems", 53.1650, 7.3705, 6.85)] // Weener
    [InlineData("Ems", 53.2152, 7.4261, 14.79)] // Leerort
    [InlineData("Ems", 53.2930, 7.3960, 24.67)] // Terborg
    [InlineData("Ems", 53.3215, 7.2620, 35.3)] // Pogum
    public void Kilometres_fit_the_gauges(string name, double latitude, double longitude, double expected)
    {
        var spot = At(name, latitude, longitude);
        output.WriteLine($"{expected}: {River.Kilometre(spot.Reach, spot.Along):F2}");
        Assert.Equal(expected, River.Kilometre(spot.Reach, spot.Along), 1.3);
    }

    /// <summary>
    /// Measured surface current at Jemgum, 19 h in November 2014. The series stays on the development computer because of its
    /// licence, elsewhere there is nothing to compare.
    /// </summary>
    [Fact]
    public void Current_at_Jemgum()
    {
        const string file = "/data/drift-tests/jemgum.csv";
        if (!File.Exists(file)) return;
        var rows = File.ReadLines(file).Select(line => line.Split(',')).Select(part => (Time: double.Parse(part[0], CultureInfo.InvariantCulture), Speed: double.Parse(part[1], CultureInfo.InvariantCulture))).ToList();
        var zero = rows[0].Time;
        // Water levels of that day as far as the record shows them, the others with the usual distance
        TideEvent[] events = [new(zero - 6.1 * Hour, true, null), new(zero + 0.5 * Hour, false, null), new(zero + 6.1 * Hour, true, null), new(zero + 12.9 * Hour, false, null), new(zero + 18.6 * Hour, true, null), new(zero + 26 * Hour, false, null)];
        var gauge = new TideGauge("Jemgum", 20.7, null, events);
        const double bin = 300;
        var measured = rows.GroupBy(row => (int)((row.Time - zero) / bin)).ToDictionary(group => group.Key, group => group.Average(row => row.Speed));
        var last = measured.Keys.Max();
        var errors = new Dictionary<int, List<double>> { [1] = [], [3] = [] };
        foreach (var (hours, list) in errors)
            for (var i = 0; i + hours * 12 < last; i++)
                list.Add(Math.Abs(Enumerable.Range(i, hours * 12).Sum(k => (measured.GetValueOrDefault(k, double.NaN) is var value && double.IsNaN(value) ? 0 : value - TidalRiver.Speed([gauge], 20.7, zero + (k + 0.5) * bin)!.Value) * bin)));
        double Part(int hours, double share) => errors[hours].Order().ElementAt((int)(errors[hours].Count * share)) / 1000;
        output.WriteLine($"1 h: {Part(1, 0.5):F2} / {Part(1, 0.9):F2} km, 3 h: {Part(3, 0.5):F2} / {Part(3, 0.9):F2} km");
        // The spread that the search assumes must cover 90 % of the errors
        Assert.True(Part(1, 0.9) < 1.645 * TidalRiver.SpeedError * 3.6, $"{Part(1, 0.9)}");
        Assert.True(Part(3, 0.9) < 1.645 * TidalRiver.SpeedError * 3 * 3.6, $"{Part(3, 0.9)}");
    }

    [Fact]
    public void Ebb_carries_to_the_sea_and_flood_back()
    {
        var spot = At("Ems", 53.2550, 7.3947);
        var start = River.Kilometre(spot.Reach, spot.Along);
        var ebb = Find(Seen(spot, 3 * Hour), 4 * Hour);
        Assert.True(Speed(ebb) > 0.8);
        Assert.InRange(ebb.Kilometre!.Value, start + 2.5, start + 6);
        Assert.InRange(ebb.Turns, 7 * Hour, 8.2 * Hour);
        var flood = Find(Seen(spot, 8 * Hour), 9 * Hour);
        Assert.True(Speed(flood) < -0.6);
        Assert.InRange(flood.Kilometre!.Value, start - 6, start - 1.5);
        // After a whole tide it can be near the start again, a fixed direction would be wrong
        var both = Find(Seen(spot, 4 * Hour), 11.5 * Hour);
        Assert.InRange(both.Kilometre!.Value, start - 8, 42); // without the currents outside it waits at the mouth
        Assert.True(both.River.Length(Zone.First) + both.River.Length(Zone.Then) > ebb.River.Length(Zone.First) + ebb.River.Length(Zone.Then));
    }

    [Fact]
    public void Area_has_the_size_of_the_known_errors()
    {
        var spot = At("Ems", 53.2550, 7.3947);
        // One hour in the middle of the ebb: 90 % within 1.5 km to both sides, and the area moves for another 20 min
        var result = Find(Seen(spot, 3 * Hour), 4 * Hour);
        var all = result.River.Length(Zone.First) + result.River.Length(Zone.Then);
        Assert.InRange(all, 3000, 6500);
        // Half of all cases: 1.2 km, and 1.8 km because the water moves on during these 20 min
        Assert.InRange(result.River.Length(Zone.First), 1000, 4000);
        var fresh = Find(Seen(spot, 3.9 * Hour), 4 * Hour);
        Assert.True(fresh.River.Length(Zone.First) < result.River.Length(Zone.First));
    }

    [Fact]
    public void Measured_drift_corrects_the_calculation()
    {
        var spot = At("Ems", 53.2550, 7.3947);
        var without = Find(Seen(spot, 3 * Hour), 4 * Hour);
        var u = spot.Reach.Direction(spot.Along);
        // Half as fast as calculated, just measured
        var sea = without.Centre - spot.Place;
        var direction = u * (u.X * sea.X + u.Y * sea.Y > 0 ? 1 : -1);
        var with = Find(Seen(spot, 3 * Hour), 4 * Hour, null, new(3.9 * Hour, 4 * Hour, spot.Place, spot.Place + direction * (0.65 * 360)));
        Assert.True(with.Kilometre < without.Kilometre - 0.8);
        Assert.True(with.River.Length(Zone.First) + with.River.Length(Zone.Then) < without.River.Length(Zone.First) + without.River.Length(Zone.Then));
    }

    [Fact]
    public void Leaves_the_river_at_Emden_and_says_so()
    {
        var spot = At("Ems", 53.3235, 7.2700);
        Assert.True(Find(Seen(spot, 2.5 * Hour), 5.5 * Hour).InRiver < 0.7);
        Assert.Equal(1, Find(Seen(At("Ems", 53.1650, 7.3705), 3 * Hour), 4 * Hour).InRiver);
    }

    [Fact]
    public void Leda_runs_into_the_Ems()
    {
        var spot = At("Leda", 53.2190, 7.4792);
        var result = Find(Seen(spot, 1.5 * Hour), 6 * Hour);
        Assert.Contains(result.River.Stretches, stretch => stretch.Reach.Name == "Ems");
        // On the flood both ways upstream are possible at the mouth
        var flood = Find(Seen(At("Ems", 53.2235, 7.4284), 7.6 * Hour), 10 * Hour);
        Assert.Contains(flood.River.Stretches, stretch => stretch.Reach.Name == "Leda");
        Assert.Contains(flood.River.Stretches, stretch => stretch.Reach.Name == "Ems");
    }

    [Fact]
    public void Less_certain_is_larger()
    {
        double All(TidalResult result) => result.River.Length(Zone.First) + result.River.Length(Zone.Then);
        var spot = At("Ems", 53.2550, 7.3947);
        var seen = Seen(spot, 3 * Hour);
        // The place: also across the ends of the pieces of which the network consists
        Assert.True(All(Find(seen with { Radius = 1000 }, 3.5 * Hour)) > All(Find(seen, 3.5 * Hour)) + 300);
        Assert.True(All(Find(seen with { Radius = 3000 }, 3.5 * Hour)) > All(Find(seen with { Radius = 1000 }, 3.5 * Hour)) + 1500);
        // The wind: a board with an unknown one
        var board = Seen(spot, 3 * Hour, what: "board");
        var calm = Find(board, 4.5 * Hour);
        var unknown = River.Find(board, new(null), Gauges(), null, null, 4.5 * Hour, 4.8 * Hour)!;
        Assert.True(All(unknown) > All(calm) + 1500, $"{All(unknown)} {All(calm)}");
    }

    [Fact]
    public void Wind_across_the_river_presses_ashore()
    {
        var spot = At("Ems", 53.2644, 7.3962);
        var board = Seen(spot, 2.5 * Hour, what: "board");
        var ashore = Find(board, 3.5 * Hour, Wind.Vector(10, 270));
        Assert.InRange(ashore.Aground, 0.4, 0.5); // of the half that can stay there
        Assert.True(Math.Abs(ashore.Stranded!.Kilometre!.Value - River.Kilometre(spot.Reach, spot.Along)) < 2); // and not carried away with the ebb
        Assert.True(ashore.Kilometre > ashore.Stranded.Kilometre + 2);
        Assert.True(ashore.Bank is { X: > 0.7 }); // the wind comes from the west
        Assert.NotNull(ashore.Drift); // across the river the wind does not make the direction unclear
        Assert.Equal(0, Find(board, 3.5 * Hour).Aground);
        // Along the river it goes on
        Assert.True(Find(board, 3.5 * Hour, Wind.Vector(10, 180)).Aground < ashore.Aground);
        // Without wind nothing strands, also where the river gets narrower
        Assert.Equal(0, Find(Seen(At("Ems", 53.3235, 7.2700), 8 * Hour), 11.5 * Hour).Aground);
    }

    /// <summary>Nobody knows how much stays ashore: the zones must hold for what does and for what drifts on.</summary>
    [Theory]
    [InlineData("person", 0.0)]
    [InlineData("person", 0.3)]
    [InlineData("person", 2.0)]
    [InlineData("person", 6.0)]
    [InlineData("motionless", 5.0)]
    [InlineData("board", 10.0)]
    public void Zones_hold_ashore_and_adrift(string what, double speed)
    {
        foreach (var from in new[] { 0.0, 270.0 })
        {
            var result = Find(Seen(At("Ems", 53.1650, 7.3705), 2.5 * Hour, what: what), 5 * Hour, Wind.Vector(speed, from));
            foreach (var isFloating in new[] { true, false })
                foreach (var (zone, least) in new[] { (Zone.First, 0.45), (Zone.Then, 0.85) })
                {
                    var half = result.Drifters.Where(drifter => drifter.IsFloating == isFloating).ToList();
                    var inside = half.Count(drifter => result.River.Stretches.Any(stretch => stretch.Zone <= zone && stretch.Reach.Id == drifter.Reach && drifter.Along >= stretch.From - 1 && drifter.Along <= stretch.To + 1)) / (double)half.Count;
                    Assert.True(inside > least, $"{what} {speed} m/s from {from}, floating {isFloating}, {zone}: {inside:F2}");
                }
        }
    }

    /// <summary>Two hours of wind to one bank and two back are no calm: what was washed ashore in the first ones still lies there.</summary>
    [Theory]
    [InlineData("person", 3, 180, 4, 0)]
    [InlineData("person", 4, 270, 4, 90)]
    [InlineData("motionless", 4, 270, 4, 90)]
    [InlineData("lifejacket", 3, 180, 4, 0)]
    [InlineData("motionless", 7, 270, 6, 45)]
    public void Wind_that_has_turned(string what, double before, double from, double after, double then)
    {
        var seen = Seen(At("Ems", 53.1650, 7.3705), 2.5 * Hour, what: what);
        var hours = new[] { Wind.Vector(before, from), Wind.Vector(before, from), Wind.Vector(after, then), Wind.Vector(after, then) };
        var turning = SurfaceWind.Of(hours) with { Series = [.. hours.Select((wind, i) => ((2.5 + i + 0.5) * Hour, wind)), (7 * Hour, hours[^1])] };
        // Stranded in the first two hours, with the wind of these hours
        var early = River.Find(seen, new(hours[0]), Gauges(), null, null, 4.5 * Hour, 4.75 * Hour, seed: 7)!.Drifters.Where(drifter => drifter is { IsAshore: true }).ToList();
        var result = River.Find(seen, turning, Gauges(), null, null, 6.5 * Hour, 6.75 * Hour)!;
        double Part(IReadOnlyList<Drifter> drifters) => drifters.Count(drifter => result.River.Stretches.Any(stretch => stretch.Reach.Id == drifter.Reach && drifter.Along >= stretch.From - 1 && drifter.Along <= stretch.To + 1)) / (double)drifters.Count;
        output.WriteLine($"{early.Count} früh gestrandet, davon {Part(early):P0} im Gebiet, jetzt am Ufer {result.Aground:P0}");
        Assert.True(early.Count > 200);
        Assert.True(Part(early) > 0.85, $"{Part(early)}");
    }

    /// <summary>The stranded ones in the Leda, the others in the Ems: both are told.</summary>
    [Fact]
    public void Tells_both_places_with_their_water()
    {
        string Told(LastSeen seen, double now, Vec wind)
        {
            var result = Find(seen, now, wind);
            var report = DriftWords.Describe(seen, result, new(wind), null, null, SearchCamera.Of(Aircraft.M30T), now, now + 900, time => $"{time}", "");
            return string.Join('\n', [.. report.Details, .. report.Hints, .. report.Basis, .. report.Warnings]);
        }
        var leda = Told(Seen(At("Leda", 53.2116, 7.4632), 2.5 * Hour, what: "motionless"), 5.5 * Hour, Wind.Vector(6, 0));
        Assert.Matches(@"Bleibt sie am Ufer hängen: am ehesten in der Leda\. Treibt sie weiter: bei Ems-Kilometer \d+\.", leda);
        Assert.Contains("grobe Schätzung", leda);
        // Drifted out into the estuary: no kilometre for the few that are left in the river
        var mouth = Told(Seen(At("Ems", 53.3214, 7.3098), 3 * Hour, what: "motionless"), 5.5 * Hour, Wind.Vector(8, 180));
        Assert.Matches(@"Bleibt sie am Ufer hängen: am ehesten bei Ems-Kilometer 3\d\. Treibt sie weiter: (im Dollard|in der Emsmündung)\.", mouth);
        var soeste = Told(Seen(At("Soeste", 53.1468, 7.7569), 5 * Hour), 6.9 * Hour, Wind.Vector(7, 180));
        Assert.Contains("in der Soeste", soeste);
        Assert.Contains("grobe Schätzung", soeste);
        Assert.DoesNotContain("Jemgum", soeste);
    }

    /// <summary>A forecast is never exactly 0, so a breath of wind must not change anything.</summary>
    [Fact]
    public void Breath_of_wind_changes_nothing()
    {
        var seen = Seen(At("Ems", 53.1650, 7.3705), 2.5 * Hour);
        var (calm, breath) = (Find(seen, 5.5 * Hour), Find(seen, 5.5 * Hour, Wind.Vector(0.3, 270)));
        Assert.True(breath.Aground < 0.05);
        Assert.Equal(calm.Kilometre!.Value, breath.Kilometre!.Value, 1.5);
        Assert.Equal(calm.Kilometres!.Value.From, breath.Kilometres!.Value.From, 1.5);
    }

    [Fact]
    public void Both_arms_at_the_fork_of_Leda_and_Juemme()
    {
        var result = Find(Seen(At("Leda", 53.2190, 7.4792), 8.4 * Hour), 12 * Hour);
        double Part(string name) => result.Drifters.Count(drifter => drifter.Reach is { } id && Waters.Reaches[id].Name == name) / (double)result.Drifters.Count;
        Assert.True(Part("Jümme") > 0.05, $"{Part("Jümme")}");
        // From the Ems, too: at the first fork only a part gets into the Leda, and that divides again
        var ems = Find(Seen(At("Ems", 53.2235, 7.4284), 7.6 * Hour), 12 * Hour);
        Assert.Contains(ems.Drifters, drifter => drifter.Reach is { } id && Waters.Reaches[id].Name == "Jümme");
    }

    [Fact]
    public void Measurement_far_away_makes_it_hardly_smaller()
    {
        double Size(TidalResult result) => result.River.Length(Zone.First) + result.River.Length(Zone.Then);
        var spot = At("Ems", 53.18, 7.38);
        Measurement Slow(Spot place) => new(3.4 * Hour, 3.5 * Hour, place.Place, place.Place + place.Reach.Direction(place.Along) * (0.3 * 360));
        var (without, near, far) = (Find(Seen(spot, 2.5 * Hour), 3.5 * Hour), Find(Seen(spot, 2.5 * Hour), 3.5 * Hour, null, Slow(spot)), Find(Seen(spot, 2.5 * Hour), 3.5 * Hour, null, Slow(At("Ems", 53.273, 7.395))));
        Assert.True(near.IsMeasured && !far.IsMeasured);
        Assert.True(Size(near) < Size(without) * 0.75 && Size(far) > Size(without) * 0.75, $"{Size(without)} {Size(near)} {Size(far)}");
    }

    [Fact]
    public void Missing_gauge_is_no_standing_water()
    {
        // At the start the tide is known, on the way it is not
        var seen = Seen(At("Ems", 53.1197, 7.3750), 3 * Hour);
        Assert.NotNull(River.Find(seen, new(Vec.Zero), Gauges(), null, null, 6 * Hour, 6.25 * Hour));
        Assert.Null(River.Find(seen, new(Vec.Zero), [.. Gauges().Where(gauge => gauge.Name != "Leerort")], null, null, 6 * Hour, 6.25 * Hour));
    }

    [Fact]
    public void Measurement_from_other_water_does_not_count()
    {
        var spot = At("Ems", 53.2255, 7.4230);
        var seen = Seen(spot, 3 * Hour);
        var harbour = Waters.Near(Waterways.ToMetres(new(53.2268, 7.4540)), 500).First(near => !near.Reach.IsTidal).Place;
        var leda = At("Leda", 53.2190, 7.4792).Place;
        var without = Find(seen, 4 * Hour);
        foreach (var place in new[] { harbour, leda })
        {
            var with = Find(seen, 4 * Hour, null, new(3.9 * Hour, 4 * Hour, place, place + new Vec(5, 0)));
            Assert.False(with.IsMeasured);
            Assert.Equal(without.Kilometre, with.Kilometre);
        }
    }

    [Fact]
    public void Harbour_of_Leer_is_no_tidal_water()
    {
        var place = Waterways.ToMetres(new(53.2268, 7.4540));
        Assert.False(River.Covers(place, 50) && Waters.Near(place, 200)[0].Reach.IsTidal);
        var result = new CanalSearch(Waters).Find(new(place, 50, 0, 0, DriftObject.All[0], false, CanalFlow.All[0], false), new(Vec.Zero), null, Hour, 1.5 * Hour);
        Assert.NotNull(result);
        Assert.Contains(result.Ends, end => end.Structure.Name.Contains("Leer"));
    }

    [Fact]
    public void One_gauge_far_away_is_not_enough()
    {
        var spot = At("Ems", 53.10833, 7.36556);
        Assert.Null(River.Find(Seen(spot, 3 * Hour), new(Vec.Zero), [Gauges()[0]], null, null, 4 * Hour, 4.3 * Hour));
        Assert.NotNull(River.Find(Seen(At("Ems", 53.3215, 7.2620), 3 * Hour), new(Vec.Zero), [Gauges()[0]], null, null, 4 * Hour, 4.3 * Hour));
    }

    [Fact]
    public void Without_the_tide_there_is_no_result()
    {
        var spot = At("Ems", 53.2550, 7.3947);
        Assert.Null(River.Find(Seen(spot, 3 * Hour), new(Vec.Zero), [], null, null, 4 * Hour, 4.3 * Hour));
        Assert.Null(River.Find(Seen(spot, 200 * Hour), new(Vec.Zero), Gauges(), null, null, 201 * Hour, 201.3 * Hour));
        // An event is missing: better nothing than a wrong direction
        var gauges = Gauges().Select(gauge => gauge with { Events = [.. gauge.Events.Where(tide => !(tide.IsHigh is false && Math.Abs(tide.Time - 6.4 * Hour) < 3 * Hour))] }).ToList();
        Assert.Null(River.Find(Seen(spot, 3 * Hour), new(Vec.Zero), gauges, null, null, 4 * Hour, 4.3 * Hour));
    }
}
