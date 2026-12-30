using FlightTime.Core;
using WaterDrift.Core;

namespace WaterDrift.Core.Tests;

public class CanalTests
{
    private const double Now = 1_800_000_000;
    private static readonly DriftObject Person = DriftObject.ById("person")!;

    /// <summary>A canal of 10 km from west to east, a lock at 8 km, a branch to the north at 5 km.</summary>
    private static Waterways Simple()
    {
        Vec[] nodes = [new(0, 0), new(5000, 0), new(8000, 0), new(10000, 0), new(5000, 3000)];
        Reach Make(int id, int a, int b, double width = 24) => new(id, a, b, $"Kanal {id}", width, true, false, [nodes[a], (nodes[a] + nodes[b]) * 0.5, nodes[b]]);
        return new("Test", nodes, [Make(0, 0, 1), Make(1, 1, 2), Make(2, 2, 3), Make(3, 1, 4, 10)], [new(2, nodes[2], StructureKind.Lock, "Schleuse Test")],
            [new(0, 1000, new(1000, 0), "Westbrücke"), new(1, 2500, new(7500, 0), "Ostbrücke"), new(3, 1500, new(5000, 1500), "Nordbrücke")]);
    }

    private static LastSeen Seen(double x, double hours = 1, string what = "person", string flow = "calm", bool? under = false, double radius = 20, bool sheltered = false) =>
        new(new(x, 0), radius, Now - hours * 3600, Now - hours * 3600, DriftObject.ById(what)!, under, CanalFlow.ById(flow), sheltered);

    private static CanalResult Find(LastSeen seen, Vec? wind, Measurement? measured = null) =>
        new CanalSearch(Simple()).Find(seen, new(wind), measured, Now, Now + 1800)!;

    private static (double West, double East) Span(CanalResult result, Zone zone, int reach = 0)
    {
        var parts = result.Stretches.Where(stretch => stretch.Zone <= zone && stretch.Reach.Id == reach).ToList();
        return (parts.Min(part => part.From), parts.Max(part => part.To));
    }

    [Fact]
    public void Wind_along_the_canal_moves_the_area_with_it()
    {
        var calm = Span(Find(Seen(2500), new(0, 0)), Zone.Then);
        var windy = Span(Find(Seen(2500), new(8, 0)), Zone.Then);
        Assert.Equal(2500 - calm.West, calm.East - 2500, 1.0); // the same to both sides
        Assert.True(windy.East > calm.East + 500);
        // The other direction stays possible: the water can move against the wind
        Assert.InRange(windy.West, calm.West - 1, calm.West + 1);
        Assert.True(calm.West < 2500 - 300);
    }

    [Fact]
    public void Fastest_case_is_as_calculated_in_the_basics()
    {
        // Wind of 10 m/s along, almost still water: 0.12 + 10 * (0.0096 + 0.005) + 0.12 = 0.386 m/s for 1.5 h
        var (_, east) = Span(Find(Seen(500), new(10, 0)), Zone.Then);
        Assert.Equal(520 + 0.386 * 5400, east, 5.0);
        // Usual: (0.03 + 10 * 0.0096 * 0.7) m/s for 1 h
        (_, east) = Span(Find(Seen(500), new(10, 0)), Zone.First);
        Assert.Equal(520 + 0.0972 * 3600, east, 5.0);
    }

    [Fact]
    public void Locks_stop_it_and_branches_do_not()
    {
        var result = Find(Seen(4500, hours: 6, flow: "pumping"), new(6, 0));
        Assert.DoesNotContain(result.Stretches, stretch => stretch.Reach.Id == 2); // behind the lock
        Assert.Contains(result.Stretches, stretch => stretch.Reach.Id == 3 && stretch.Zone != Zone.Rest);
        var end = Assert.Single(result.Ends);
        Assert.Equal("Schleuse Test", end.Structure.Name);
        Assert.Equal(3500, end.Distance, 1.0);
    }

    [Fact]
    public void Everything_up_to_the_lock_is_shown_as_rest()
    {
        var result = Find(Seen(4500, hours: 0.2), new(0, 0));
        Assert.Equal(new[] { Zone.First, Zone.Then, Zone.Rest }, result.Stretches.Where(stretch => stretch.Reach.Id == 0).Select(stretch => stretch.Zone).Distinct().Order());
        Assert.True(result.GoesOn is false);
        Assert.Equal(8000, result.Stretches.Where(stretch => stretch.Reach.Id == 1).Max(stretch => 5000 + stretch.To), 1.0);
        Assert.Equal(0, result.Stretches.Min(stretch => stretch.Reach.Id == 0 ? stretch.From : 9999), 1.0);
        // No piece twice, no gap
        foreach (var group in result.Stretches.GroupBy(stretch => stretch.Reach.Id))
        {
            var list = group.OrderBy(stretch => stretch.From).ToList();
            for (var i = 1; i < list.Count; i++) Assert.Equal(list[i - 1].To, list[i].From, 0.02);
        }
    }

    [Theory]
    [InlineData(0, 6, Bank.Left)] // to the north, canal runs east
    [InlineData(0, -6, Bank.Right)]
    [InlineData(6, 1, Bank.Both)] // almost along
    [InlineData(0, 1, Bank.Both)] // hardly any wind
    public void Bank_downwind_first(double x, double y, Bank expected) =>
        Assert.All(Find(Seen(2500), new(x, y)).Stretches.Where(stretch => stretch.Reach.Id == 0), stretch => Assert.Equal(expected, stretch.Bank));

    [Fact]
    public void Unknown_makes_it_larger_never_smaller()
    {
        double Length(CanalResult result) => result.Length(Zone.First) + result.Length(Zone.Then);
        var known = Length(Find(Seen(2500), new(5, 0)));
        Assert.True(Length(Find(Seen(2500), null)) > known); // wind
        Assert.True(Length(Find(Seen(2500, flow: "unknown"), new(5, 0))) > known);
        Assert.True(Length(Find(Seen(2500, radius: 300), new(5, 0))) > known + 500);
        var early = Seen(2500) with { Earliest = Now - 7200 };
        Assert.True(Length(Find(early, new(5, 0))) > known);
    }

    [Fact]
    public void Typed_wind_without_a_direction_counts_in_every_direction()
    {
        CanalResult With(double speed) => new CanalSearch(Simple()).Find(Seen(2500), new(null, null, speed), null, Now, Now + 1800)!;
        var strong = Span(With(16), Zone.Then);
        Assert.True(strong.East > Span(Find(Seen(2500), null), Zone.Then).East); // more than the 10 m/s of an unknown wind
        Assert.Equal(2500 - strong.West, strong.East - 2500, 1.0);
    }

    [Fact]
    public void A_board_gets_much_farther_than_a_person() =>
        Assert.True(Span(Find(Seen(500, what: "board"), new(6, 0)), Zone.Then).East > 2 * Span(Find(Seen(500), new(6, 0)), Zone.Then).East);

    [Fact]
    public void Measured_drift_decides_the_direction_and_fades()
    {
        // 0.2 m/s to the west although nothing was known about the direction
        Measurement Measured(double age) => new(Now - age - 300, Now - age, new(2500, 0), new(2440, 0));
        var seen = Seen(2500, flow: "rain");
        var without = Span(Find(seen, new(0, 0)), Zone.Then);
        var fresh = Span(Find(seen, new(0, 0), Measured(0)), Zone.Then);
        var old = Span(Find(seen, new(0, 0), Measured(3600)), Zone.Then);
        Assert.True(fresh.West < without.West); // it is faster than assumed
        Assert.True(fresh.East < without.East - 500); // and hardly moves to the east
        Assert.True(old.East > fresh.East + 200);
        Assert.Equal(without, Span(Find(seen, new(0, 0), Measured(9000)), Zone.Then));
        // Measured somewhere else
        var far = new Measurement(Now - 300, Now, new(9500, 0), new(9440, 0));
        Assert.Equal(without, Span(Find(seen, new(0, 0), far), Zone.Then));
    }

    [Fact]
    public void Measured_drift_follows_the_bends_of_the_canal()
    {
        // A canal that turns by 90 degrees and then runs back
        Vec[] nodes = [new(0, 0), new(1000, 0), new(1000, 1000), new(0, 1000)];
        Reach Make(int id, int a, int b) => new(id, a, b, "Kanal", 20, true, false, [nodes[a], nodes[b]]);
        // The second one is drawn against the first
        var waters = new Waterways("Test", nodes, [Make(0, 0, 1), Make(1, 2, 1), Make(2, 2, 3)], [], []);
        var seen = Seen(900, hours: 1, flow: "calm");
        var measured = new Measurement(Now - 300, Now, new(900, 0), new(960, 0)); // 0.2 m/s to the east
        var result = new CanalSearch(waters).Find(seen, new(Vec.Zero), measured, Now, Now + 1800)!;
        double Reached(int reach) => result.Stretches.Where(stretch => stretch.Reach.Id == reach && stretch.Zone != Zone.Rest).Sum(stretch => stretch.Length);
        Assert.Equal(1000, Reached(1), 1.0);
        Assert.True(Reached(2) > 150, $"{Reached(2)}");
        Assert.True(Reached(0) < 600, $"{Reached(0)}"); // not back to the west
    }

    [Fact]
    public void Fresh_measurement_says_little_about_ten_hours()
    {
        double Length(double hours, Measurement? measured) => Find(Seen(2500, hours: hours, flow: "unknown"), new(0, 0), measured) is var result ? result.Length(Zone.First) + result.Length(Zone.Then) : 0;
        var slow = new Measurement(Now - 300, Now, new(2500, 0), new(2503, 0));
        Assert.True(Length(1, slow) < 0.6 * Length(1, null));
        Assert.True(Length(10, slow) > 0.8 * Length(10, null));
    }

    [Fact]
    public void Fast_things_are_not_cut_off()
    {
        // A board with 12 m/s along: more than 1 m/s
        var result = Find(Seen(100, hours: 1, what: "board"), new(12, 0));
        var (_, east) = Span(result, Zone.Then);
        Assert.Equal(5000, east, 1.0);
        Assert.Contains(result.Stretches, stretch => stretch.Reach.Id == 1 && stretch.Zone == Zone.Then && stretch.To > 2900);
    }

    /// <summary>A flat limit in the text must hold for everything that is marked, also with a large circle.</summary>
    [Theory]
    [InlineData(53.40118, 7.35857, 1500)]
    [InlineData(53.37027, 7.26884, 1500)]
    [InlineData(53.37027, 7.26884, 500)]
    [InlineData(53.2897, 7.4216, 500)]
    public void Told_limit_holds_for_the_marked_area(double latitude, double longitude, double radius)
    {
        var seen = new LastSeen(Waterways.ToMetres(new(latitude, longitude)), radius, Now - 1200, Now - 1200, Person, false, CanalFlow.All[0], false);
        var wind = new SurfaceWind(Wind.Vector(4, 225));
        var result = new CanalSearch(Waterways.EastFrisia).Find(seen, wind, null, Now, Now + 1800)!;
        var text = string.Join(' ', DriftWords.Describe(seen, result, wind, null, null, SearchCamera.Of(Aircraft.M30T), Now, "").Details);
        var told = System.Text.RegularExpressions.Regex.Match(text, @"Weiter weg als ([\d,]+) (k?)m");
        Assert.True(told.Success, text);
        var limit = double.Parse(told.Groups[1].Value.Replace(',', '.'), System.Globalization.CultureInfo.InvariantCulture) * (told.Groups[2].Value == "k" ? 1000 : 1);
        var farthest = result.Stretches.Where(stretch => stretch.Zone != Zone.Rest).SelectMany(stretch => stretch.Reach.Part(stretch.From, stretch.To)).Max(point => point.DistanceTo(seen.Place));
        Assert.True(limit > farthest - 100, $"{limit} {farthest}");
    }

    [Fact]
    public void Gaps_in_the_wind_make_it_larger()
    {
        var known = SurfaceWind.Of([new(3, 0), new(3, 0)]);
        var gaps = SurfaceWind.Of([new(3, 0)], 0.5);
        double Length(SurfaceWind wind) => new CanalSearch(Simple()).Find(Seen(2500), wind, null, Now, Now + 1800)! is var result ? result.Length(Zone.First) + result.Length(Zone.Then) : 0;
        Assert.True(Length(gaps) > Length(known));
        Assert.Equal(Bank.Both, CanalSearch.BankAt(Simple().Reaches[0], 0, SurfaceWind.Of([new(0, 6)], 0.5)));
    }

    [Fact]
    public void Openings_to_the_tide_are_told()
    {
        Vec[] nodes = [new(0, 0), new(500, 0), new(500, 2000), new(-300, 0)];
        Reach Make(int id, int a, int b, bool tidal, string name) => new(id, a, b, name, 20, true, tidal, [nodes[a], nodes[b]]);
        var waters = new Waterways("Test", nodes, [Make(0, 0, 1, false, "Hafen"), Make(1, 1, 2, true, "Ems"), Make(2, 3, 0, false, "Hafen")], [], []);
        var result = new CanalSearch(waters).Find(Seen(100, hours: 2), new(Vec.Zero), null, Now, Now + 1800)!;
        var opening = Assert.Single(result.Openings);
        Assert.Equal("Ems", opening.River);
        Assert.Equal(400, opening.Distance, 1.0);
        Assert.True(opening.IsReached);
        Assert.False(result.GoesOn);
    }

    [Fact]
    public void Track_of_the_drone_becomes_a_drift()
    {
        // 0.3 m/s to the east with a GPS that jumps by 2 m
        var track = Enumerable.Range(0, 61).Select(i => (Now + 5 * i, new Vec(100 + 1.5 * i + (i % 2 == 0 ? 2 : -2), i % 3))).ToList();
        var measured = Measurement.Of(track)!;
        Assert.Equal(0.3, measured.Velocity.X, 0.01);
        Assert.Equal(0, measured.Velocity.Y, 0.01);
        Assert.Equal(300, measured.Seconds);
        Assert.Null(Measurement.Of(track.Take(8).ToList())); // too short
    }

    [Fact]
    public void Far_from_any_water_there_is_no_result()
    {
        Assert.Null(new CanalSearch(Simple()).Find(Seen(2500) with { Place = new(2500, 800) }, new(null), null, Now, Now));
        Assert.NotNull(new CanalSearch(Simple()).Find(Seen(2500) with { Place = new(2500, 100) }, new(null), null, Now, Now));
    }
}
