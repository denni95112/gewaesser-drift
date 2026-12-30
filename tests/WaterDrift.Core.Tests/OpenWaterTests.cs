using FlightTime.Core;
using WaterDrift.Core;
using Xunit.Abstractions;

namespace WaterDrift.Core.Tests;

public class OpenWaterTests(ITestOutputHelper output)
{
    private const double Hour = 3600;
    private static readonly TidalSearch Search = new(Waterways.EastFrisia);
    private static readonly GeoPoint Knock = new(53.3288, 7.0076);
    private static readonly GeoPoint Dollard = new(53.2900, 7.1100);

    private static List<TideGauge> Gauges(double high = 0) => [Gauge("Emden", 40.45, high), Gauge("Leerort", 14.79, high + 0.3 * Hour), Gauge("Papenburg", 0.39, high + 0.1 * Hour, 1.5), Gauge("Leda", 14.79, high + 0.35 * Hour)];
    private static TideGauge Gauge(string name, double kilometre, double high, double later = 0) =>
        new(name, kilometre, 350, [.. Enumerable.Range(-4, 9).SelectMany(i => new TideEvent[] { new(high + i * 12.42 * Hour, true, 680), new(high + (i * 12.42 + 6.4 + later) * Hour, false, 330) })]);

    /// <summary>High water at Helgoland 41 min before Emden.</summary>
    private static SeaState Sea(double high = 0) => new([.. Enumerable.Range(-4, 9).Select(i => high - 0.68 * Hour + i * 12.42 * Hour)], 1, []);

    private static LastSeen Seen(GeoPoint place, double time, double radius = 100, string what = "person", double span = 0) =>
        new(Waterways.ToMetres(place), radius, time - span, time, DriftObject.ById(what)!, false, CanalFlow.All[0], false);

    private TidalResult Find(LastSeen seen, double now, Vec? wind = null, Measurement? measured = null, SeaState? sea = null)
    {
        var result = Search.Find(seen, new(wind ?? Vec.Zero), Gauges(), sea ?? Sea(), measured, now, now + 900)!;
        output.WriteLine($"{(result.Centre - seen.Place).Length / 1000:F1} km nach {DriftWords.Towards(result.Centre - seen.Place)}, {result.Velocity.Length:F2} m/s, {(result.IsEbb ? "Ebbe" : "Flut")}, dreht in {(result.Turns - now) / Hour:F1} h, zuerst {result.FirstArea / 1e6:F1} km², alles {result.WholeArea / 1e6:F1} km², am Ufer {result.Ashore:P0}, Fluss {result.InRiver:P0}, hinaus {result.Left:P0}, {result.Areas.Sum(area => area.Rings.Count)} Ringe, {result.Shores.Count} Uferstücke");
        return result;
    }

    private static bool Inside(Vec place, IReadOnlyList<IReadOnlyList<Vec>> rings)
    {
        var inside = false;
        foreach (var ring in rings)
            for (int i = 0, k = ring.Count - 1; i < ring.Count; k = i++)
                if (ring[i].Y > place.Y != ring[k].Y > place.Y && place.X < (ring[k].X - ring[i].X) * (place.Y - ring[i].Y) / (ring[k].Y - ring[i].Y) + ring[i].X) inside = !inside;
        return inside;
    }

    /// <summary>
    /// An imagined drifter between the measuring points: at every place the measured currents around it count by their
    /// distance. Nobody has measured a real one here. At Eemshaven there is only one point, so only for a short way.
    /// </summary>
    [Theory]
    [InlineData(2018, 1.0, 0.85, "edom_GAT", "edom_KNO", "edom_GEI", "edom_DOL", "edom_EFW")]
    [InlineData(2018, 2.0, 0.8, "edom_GAT", "edom_KNO", "edom_GEI", "edom_DOL", "edom_EFW")]
    [InlineData(2018, 3.0, 0.8, "edom_GAT", "edom_KNO", "edom_GEI", "edom_DOL", "edom_EFW")]
    [InlineData(2026, 1.0, 0.9, "eemshaven")]
    public void Area_holds_a_drifter_in_the_measured_current(int year, double hours, double expected, params string[] names)
    {
        if (!File.Exists($"/data/drift-tests/{names[0]}.csv")) return;
        const double step = 300;
        var series = names.Select(name => AtlasTests.Series(name + ".csv")).Select(entry => (Place: Waterways.ToMetres(entry.Place), Values: entry.Values.GroupBy(value => (long)(value.Time / 600)).ToDictionary(group => group.Key, group => group.First().Current))).ToList();
        var high = AtlasTests.HighWaters(year);
        var sea = new SeaState(high, 1, []);
        Vec? Truth(Vec place, double time)
        {
            var sum = Vec.Zero;
            double weights = 0;
            foreach (var (station, values) in series)
            {
                if (!values.TryGetValue((long)(time / 600), out var current)) return null;
                var weight = 1 / Math.Pow(Math.Max(100, station.DistanceTo(place)), 2);
                sum += current * weight;
                weights += weight;
            }
            return series.Min(entry => entry.Place.DistanceTo(place)) < 5000 ? sum * (1 / weights) : null;
        }

        int inside = 0, half = 0, count = 0;
        double size = 0;
        var begin = series.Max(entry => entry.Values.Keys.Min()) * 600.0;
        var end = series.Min(entry => entry.Values.Keys.Max()) * 600.0;
        foreach (var (station, _) in series)
            for (var start = begin; start < end - hours * Hour; start += (end - begin) / (names.Length == 1 ? 60 : 24))
            {
                var position = station;
                var isKnown = true;
                for (var time = start; time < start + hours * Hour && isKnown; time += step)
                {
                    var now = Truth(position, time);
                    isKnown = now is { } current && Coast.EastFrisia.Crossing(position, position + current * step) is null;
                    position += (now ?? Vec.Zero) * step;
                }
                if (!isKnown || !OpenWater.Contains(Waterways.ToPlace(position))) continue;
                var seen = new LastSeen(station, 50, start, start, new("water", "Nur Wasser", 0, 0, 0, false), false, CanalFlow.All[0], false);
                if (Search.Find(seen, new(Vec.Zero), Gauges(high.MinBy(time => Math.Abs(time - start)) + 0.68 * Hour), sea, null, start + hours * Hour, start + hours * Hour + 1) is not { } result) continue;
                count++;
                size += result.WholeArea / 1e6;
                if (result.Areas.FirstOrDefault(area => area.Zone == Zone.Then) is { } all && Inside(position, all.Rings)) inside++;
                if (result.Areas.FirstOrDefault(area => area.Zone == Zone.First) is { } first && Inside(position, first.Rings)) half++;
            }
        output.WriteLine($"{year}, {hours} h: {inside} von {count} im Gebiet ({100.0 * inside / count:F0} %), {100.0 * half / count:F0} % im ersten, im Mittel {size / count:F0} km²");
        Assert.True(count > 15, $"{count}");
        Assert.True(inside >= expected * count, $"{inside} / {count}");
    }

    [Fact]
    public void Ebb_carries_to_the_north_west_and_flood_back()
    {
        var ebb = Find(Seen(Knock, 2.5 * Hour), 3.5 * Hour);
        Assert.True(ebb.IsEbb);
        Assert.True(ebb.Centre.X < Waterways.ToMetres(Knock).X - 1000);
        Assert.InRange(ebb.Turns, 5.5 * Hour, 8.5 * Hour);
        Assert.InRange(ebb.WholeArea, 3e6, 25e6);
        var flood = Find(Seen(Knock, 8.5 * Hour), 9.5 * Hour);
        Assert.False(flood.IsEbb);
        Assert.True(flood.Centre.X > Waterways.ToMetres(Knock).X + 800);
    }

    [Fact]
    public void Grows_with_time_and_uncertainty()
    {
        var one = Find(Seen(Knock, 2.5 * Hour), 3 * Hour);
        var two = Find(Seen(Knock, 2.5 * Hour), 4.5 * Hour);
        Assert.True(two.WholeArea > one.WholeArea);
        Assert.True(Find(Seen(Knock, 2.5 * Hour, 1000), 3 * Hour).WholeArea > one.WholeArea);
        Assert.True(Find(Seen(Knock, 2.5 * Hour, span: 1.5 * Hour), 3 * Hour).WholeArea > one.WholeArea);
        Assert.True(Find(Seen(Knock, 2.5 * Hour, what: "board"), 4.5 * Hour, Wind.Vector(8, 240)).Ashore > two.Ashore + 0.25);
    }

    [Fact]
    public void Measured_drift_moves_and_shrinks_the_area()
    {
        var without = Find(Seen(Knock, 2.5 * Hour), 3.5 * Hour);
        var start = Waterways.ToMetres(Knock);
        // Twice as fast as calculated to the north
        var with = Find(Seen(Knock, 2.5 * Hour), 3.5 * Hour, null, new(3.4 * Hour, 3.5 * Hour, start, start + new Vec(-0.9, 1.2) * 360));
        Assert.True(with.WholeArea < without.WholeArea);
        Assert.True(with.Centre.Y > without.Centre.Y + 500);
    }

    [Fact]
    public void Lands_on_the_shore_and_names_the_strips()
    {
        // Close to the dyke of the Rheiderland with a strong wind onto it
        var result = Find(Seen(Dollard, 1 * Hour, what: "board"), 5 * Hour, Wind.Vector(12, 290));
        Assert.True(result.Ashore > 0.15, $"{result.Ashore}");
        Assert.NotEmpty(result.Shores);
        Assert.InRange(result.Shores.Sum(shore => shore.Share), 0.7, 1.01);
        Assert.All(result.Shores, shore => Assert.True(shore.Line.Count > 1));
    }

    [Fact]
    public void River_and_open_water_belong_together()
    {
        // In the river before Emden at the beginning of the ebb: out into the estuary
        var spot = Waterways.EastFrisia.Near(Waterways.ToMetres(new(53.3235, 7.27)), 2500).First(spot => spot.Reach.Name == "Ems");
        var outside = Find(new(spot.Place, 100, 1.5 * Hour, 1.5 * Hour, DriftObject.All[0], false, CanalFlow.All[0], false), 5 * Hour);
        Assert.True(outside.InRiver < 0.3);
        Assert.True(outside.Centre.X < spot.Place.X - 6000);
        // With the flood from the Knock into the river
        var inside = Find(Seen(new(53.3300, 7.15), 7.5 * Hour), 11 * Hour);
        Assert.True(inside.InRiver > 0.3, $"{inside.InRiver}");
    }

    private static string Text(LastSeen seen, TidalResult result, double now, SurfaceWind wind, Measurement? measured = null) =>
        DriftWords.Describe(seen, result, wind, measured, null, SearchCamera.Of(Aircraft.M30T), now, now + 900, time => $"{time / Hour:F1}", "") is var report ? string.Join('\n', [report.Title, report.Value, .. report.Details, .. report.Basis, .. report.Warnings]) : "";

    /// <summary>Lies on something that the map shows.</summary>
    private static bool IsShown(Drifter drifter, TidalResult result)
    {
        static double Distance(Vec place, Vec a, Vec b)
        {
            var side = b - a;
            return place.DistanceTo(a + side * (side.Length > 0 ? Math.Clamp(((place.X - a.X) * side.X + (place.Y - a.Y) * side.Y) / (side.Length * side.Length), 0, 1) : 0));
        }
        if (drifter.IsLeft) return false;
        if (drifter.Reach is { } reach) return result.River.Stretches.Any(stretch => stretch.Reach.Id == reach && drifter.Along >= stretch.From - 1 && drifter.Along <= stretch.To + 1);
        if (drifter.IsAshore) return result.Shores.Any(shore => shore.Line.Zip(shore.Line.Skip(1)).Any(pair => Distance(drifter.Place, pair.First, pair.Second) < 15));
        return result.Areas.FirstOrDefault(area => area.Zone == Zone.Then) is { } all && Inside(drifter.Place, all.Rings);
    }

    /// <summary>"In 9 von 10 Fällen" must be what lies on the map, also ashore, in the river and when a part has left.</summary>
    [Fact]
    public void Told_share_is_on_the_map()
    {
        var random = new Random(7);
        var count = 0;
        while (count < 80)
        {
            var place = new GeoPoint(53.2 + random.NextDouble() * 0.4, 6.5 + random.NextDouble() * 0.75);
            if (!OpenWater.Contains(place) || !Coast.EastFrisia.IsWater(Waterways.ToMetres(place))) continue;
            var seen = Seen(place, random.NextDouble() * 12 * Hour, what: count++ % 3 == 0 ? "board" : "person");
            var now = seen.Latest + (0.5 + random.NextDouble() * 2.5) * Hour;
            var wind = new SurfaceWind(Wind.Vector(count % 4 * 3, random.NextDouble() * 360));
            var result = Search.Find(seen, wind, Gauges(), Sea(), null, now, now + 900)!;
            var shown = result.Drifters.Count(drifter => IsShown(drifter, result)) / (double)result.Drifters.Count;
            var told = System.Text.RegularExpressions.Regex.Match(Text(seen, result, now, wind), @"in (\d+) von 10 Fällen im markierten") is { Success: true } match ? int.Parse(match.Groups[1].Value) / 10.0 : 0;
            Assert.True(shown > told - 0.04, $"{place}: {shown:F2}, told {told}");
            Assert.All(result.Drifters, drifter => Assert.True(drifter.IsLeft || drifter.IsAshore || drifter.Reach is not null || Coast.EastFrisia.IsWater(drifter.Place)));
        }
    }

    [Fact]
    public void Flood_carries_up_the_river_and_not_into_the_harbour()
    {
        // Out with the ebb and back again
        var back = Find(Seen(new(53.3214, 7.3098), 5.5 * Hour), 11 * Hour);
        Assert.InRange(back.Kilometre!.Value, 20, 34);
        Assert.True(back.River.Length(Zone.First) > 4000);
        Assert.True(back.InRiver > 0.85); // some get over the dam into the Dollard
        var mouth = Find(Seen(new(53.3250, 7.10), 8 * Hour), 11 * Hour);
        Assert.InRange(mouth.InRiver, 0.15, 0.7);
        Assert.InRange(mouth.River.Stretches.Min(stretch => Search.Kilometre(stretch.Reach, stretch.From)), 25, 36);
        Assert.DoesNotContain(mouth.River.Stretches, stretch => stretch.Reach.Name == "" && stretch.Reach.Length < 300);
    }

    [Fact]
    public void Dollard_is_calculated_up_to_its_shore()
    {
        foreach (var place in new GeoPoint[] { new(53.27, 7.20), new(53.295, 7.205), new(53.25, 7.21), new(53.315, 7.235) }) Assert.True(Search.Covers(Waterways.ToMetres(place), 50), $"{place}");
        // Nobody gets from the south of the Dollard into the Ems at Emden
        var flood = Find(Seen(new(53.27, 7.16), 8 * Hour), 10 * Hour, Wind.Vector(6, 270));
        Assert.True(flood.InRiver < 0.02, $"{flood.InRiver}");
        Assert.True(flood.Areas.SelectMany(area => area.Rings).SelectMany(ring => ring).Max(point => Waterways.ToPlace(point).Longitude) > 7.19);
        // The fairway beside it is still the river
        Assert.NotNull(Find(Seen(new(53.3290, 7.21), 3 * Hour), 3.2 * Hour).Kilometre);
    }

    [Fact]
    public void Only_the_wind_presses_something_ashore()
    {
        var fairway = new GeoPoint(53.3325, 7.165); // 300 m to the dyke
        Assert.Equal(0, Find(Seen(fairway, 3 * Hour), 5 * Hour).Ashore);
        var onto = Find(Seen(fairway, 3 * Hour), 5 * Hour, Wind.Vector(8, 190)).Ashore;
        Assert.InRange(onto, 0.04, 0.3);
        Assert.True(Find(Seen(fairway, 3 * Hour), 5 * Hour, Wind.Vector(8, 10)).Ashore < 0.05);
        // Almost everything ashore: then the shore comes first, and no square of water without anything in it
        var seen = Seen(new(53.336, 7.05), 2 * Hour, what: "board");
        var wind = Wind.Vector(12, 200);
        var board = Find(seen, 3.5 * Hour, wind);
        Assert.InRange(board.Ashore, 0.4, 0.5); // almost all of the half that can stay there
        Assert.Contains(board.Shores, shore => shore.Zone == Zone.First);
        Assert.Matches(@"^Zuerst [\d,]+ k?m Ufer( und 0,\d km² Wasser)? absuchen", Text(seen, board, 3.5 * Hour, new(wind)));
    }

    [Fact]
    public void Gone_to_the_sea_is_told_first()
    {
        var seen = Seen(new(53.592, 6.51), 1 * Hour, what: "board");
        var wind = Wind.Vector(14, 90);
        var result = Find(seen, 5 * Hour, wind);
        Assert.True(result.Left > 0.5);
        Assert.StartsWith("Wahrscheinlich schon auf See\nSeenotleitung führt", Text(seen, result, 5 * Hour, new(wind)));
    }

    /// <summary>The border of the checked area is no end: with the next tide most come back, and the wind carries to the islands.</summary>
    [Fact]
    public void Drifts_on_beyond_the_checked_area()
    {
        var back = Find(Seen(new(53.57, 6.60), 1 * Hour, 50), 9.9 * Hour);
        Assert.True(back.Left < 0.1);
        Assert.InRange(Waterways.ToPlace(back.Centre).Latitude, 53.45, 53.6);
        var seen = Seen(new(53.57, 7.02), 4 * Hour, what: "board");
        var wind = Wind.Vector(10, 180);
        var island = Find(seen, 6.5 * Hour, wind);
        Assert.True(island.Beyond > 0.5 && island.Left < 0.1);
        Assert.Contains(island.Shores, shore => shore.Line.All(point => Waterways.ToPlace(point) is { Latitude: > 53.65 and < 53.70, Longitude: > 6.85 and < 7.12 })); // Juist
        var text = Text(seen, island, 6.5 * Hour, new(wind));
        Assert.Contains("bei den Inseln", text);
        Assert.DoesNotContain("auf See", text);
    }

    [Fact]
    public void Harbour_basin_stays_in_the_area()
    {
        var harbour = new GeoPoint(53.4483, 6.8322); // Eemshaven
        foreach (var hours in new[] { 0.5, 1.0, 2.0, 3.0 })
        {
            var result = Find(Seen(harbour, 2.5 * Hour, 50), (2.5 + hours) * Hour);
            Assert.True(Inside(Waterways.ToMetres(harbour), result.Areas.Single(area => area.Zone == Zone.First).Rings), $"{hours}");
            Assert.True(result.WholeArea > 4e5); // and it can have got out
        }
        Assert.False(Coast.EastFrisia.IsEnclosed(Waterways.ToMetres(Knock)) || Coast.EastFrisia.IsEnclosed(Waterways.ToMetres(new(53.3325, 7.165))) || Coast.EastFrisia.IsEnclosed(Waterways.ToMetres(Dollard)));
    }

    /// <summary>In the fairway of Emden the river begins, but it is the same water.</summary>
    [Fact]
    public void Measurement_counts_on_both_sides_of_the_river_end()
    {
        void Check(GeoPoint seen, GeoPoint measured, double time, double east)
        {
            var from = Waterways.ToMetres(measured);
            var without = Find(Seen(seen, time, 50), time + Hour);
            var with = Find(Seen(seen, time, 50), time + Hour, null, new(time + 0.7 * Hour, time + 0.8 * Hour, from, from + new Vec(east, 0) * 360));
            Assert.True(with.IsMeasured);
            Assert.True(Math.Abs(with.Drifters.Average(drifter => drifter.Place.X) - without.Drifters.Average(drifter => drifter.Place.X)) > 400);
        }
        Check(new(53.332, 7.165), new(53.332, 7.19), 3 * Hour, -1.8);
        Check(new(53.332, 7.19), new(53.332, 7.17), 8.5 * Hour, 1.8);
    }

    /// <summary>The still water of a basin says nothing about the current outside, and the other way round.</summary>
    [Fact]
    public void Measurement_in_a_harbour_does_not_count_outside()
    {
        var basin = Waterways.ToMetres(new(53.4483, 6.8322)); // Eemshaven
        Measurement Still(double end) => new(end - 360, end, basin, basin + new Vec(0, 7));
        var outside = Seen(new(53.4700, 6.8200), 2.5 * Hour, 50);
        var (without, with) = (Find(outside, 3.5 * Hour), Find(outside, 3.5 * Hour, null, Still(3.4 * Hour)));
        Assert.False(with.IsMeasured);
        Assert.Equal(without.WholeArea, with.WholeArea);
        Assert.True(Find(Seen(new(53.4483, 6.8322), 2.5 * Hour, 50), 3.5 * Hour, null, Still(3.4 * Hour)).IsMeasured);
    }

    [Fact]
    public void Closed_barrier_only_ends_the_river_above_it()
    {
        Assert.True(Search.IsAboveBarrier(Waterways.ToMetres(new(53.255, 7.3947)), 50));
        Assert.False(Search.IsAboveBarrier(Waterways.ToMetres(new(53.3235, 7.27)), 50) || Search.IsAboveBarrier(Waterways.ToMetres(Dollard), 50));
        var seen = Seen(new(53.3325, 7.16), 7.5 * Hour);
        double Highest(bool isClosed) => Search.Find(seen, new(Vec.Zero), Gauges(), Sea(), null, 11.5 * Hour, 11.75 * Hour, isClosed: isClosed)!.Kilometres!.Value.From;
        Assert.True(Highest(false) < 29);
        Assert.InRange(Highest(true), 31.5, 33);
    }

    [Fact]
    public void Text_says_where_it_is_without_a_map()
    {
        var seen = Seen(Knock, 2.5 * Hour);
        var result = Find(seen, 3.5 * Hour);
        var report = DriftWords.Describe(seen, result, new(Vec.Zero), null, null, SearchCamera.Of(Aircraft.M30T), 3.5 * Hour, 3.75 * Hour, time => $"{time}", "");
        output.WriteLine(string.Join('\n', report.Where));
        Assert.Matches(@"^Zuerst absuchen: zwischen 53° \d+,\d′ und 53° \d+,\d′ Nord, 6° \d+,\d′ und [67]° \d+,\d′ Ost\.$", report.Where[0]);
        Assert.StartsWith("Ganzes Gebiet", report.Where[1]);
        Assert.Equal("53° 19,7′ N, 7° 0,5′ O", DriftWords.Position(Waterways.ToMetres(Knock)));
        Assert.Equal("54° 0,0′ N, 7° 0,0′ O", DriftWords.Position(Waterways.ToMetres(new(53.99999, 6.99999))));
        // One order, not two: the drone into the area, the boat to the last place
        report = DriftWords.Describe(seen with { WentUnder = null }, result, new(Vec.Zero), null, null, SearchCamera.Of(Aircraft.M30T), 3.5 * Hour, 3.75 * Hour, time => $"{time}", "");
        Assert.Contains(report.Warnings, line => line.Contains("Drohne ins markierte Gebiet, Boot"));
        report = DriftWords.Describe(seen with { WentUnder = true }, result, new(Vec.Zero), null, null, SearchCamera.Of(Aircraft.M30T), 3.5 * Hour, 3.75 * Hour, time => $"{time}", "");
        Assert.Equal("Zuerst die letzte Stelle absuchen", report.Title);
        Assert.Contains("Für die Drohne", report.Value);
    }

    [Fact]
    public void Old_measurement_is_named_as_long_as_it_counts()
    {
        var place = Waterways.ToMetres(Knock);
        Measurement At(double end) => new(end - 360, end, place, place + new Vec(-0.3, 0.4) * 360);
        var seen = Seen(Knock, 2 * Hour);
        var with = Find(seen, 6.1 * Hour, null, At(4 * Hour));
        Assert.True(with.IsMeasured);
        Assert.Contains("vor 2,1 Stunden", Text(seen, with, 6.1 * Hour, new(Vec.Zero), At(4 * Hour)));
        // Long before the last sighting: neither counted nor told as counting
        var without = Find(seen with { Earliest = 11 * Hour, Latest = 11 * Hour }, 12 * Hour, null, At(4 * Hour));
        Assert.False(without.IsMeasured);
        Assert.Contains("zählt hier nicht", Text(seen with { Earliest = 11 * Hour, Latest = 11 * Hour }, without, 12 * Hour, new(Vec.Zero), At(4 * Hour)));
    }

    [Fact]
    public void Wind_is_part_of_the_told_direction()
    {
        var place = new GeoPoint(53.40, 6.95);
        string Told(double speed, string what) => Text(Seen(place, 3 * Hour, what: what), Find(Seen(place, 3 * Hour, what: what), 4 * Hour, Wind.Vector(speed, 315)), 4 * Hour, new(Wind.Vector(speed, 315)));
        Assert.Matches("Das Wasser läuft nach Nord", Told(12, "board"));
        Assert.Contains("ist unklar", Told(12, "board")); // against the water, both nearly the same
        Assert.Contains("Mit dem Wind treibt es nach", Told(12, "kayak"));
        Assert.DoesNotContain("Mit dem Wind", Told(3, "person"));
    }

    [Fact]
    public void Missing_wind_counts_by_its_share()
    {
        double Size(SurfaceWind wind) => Search.Find(Seen(Knock, 2 * Hour, what: "board"), wind, Gauges(), Sea(), null, 5 * Hour, 5.25 * Hour)!.WholeArea;
        var hour = Wind.Vector(2, 270);
        var sizes = new[] { Size(SurfaceWind.Of([hour])), Size(SurfaceWind.Of([hour], 0.3)), Size(SurfaceWind.Of([hour], 0.75)), Size(new(null)) };
        Assert.True(sizes[0] < sizes[1] && sizes[1] < sizes[2] && sizes[2] < sizes[3] * 1.1, string.Join(" ", sizes));
    }

    [Fact]
    public void Radius_counts_in_a_harbour()
    {
        var harbour = new GeoPoint(53.4483, 6.8322); // Eemshaven
        double Size(double radius) => Find(Seen(harbour, 3 * Hour, radius), 3.5 * Hour).WholeArea;
        Assert.True(Size(1000) > Size(50) * 2);
        Assert.True(Size(3000) > Size(1000) * 3);
    }

    /// <summary>Everywhere the same current. A file in the middle is missing.</summary>
    [Fact]
    public void Gap_in_the_forecast_is_no_current()
    {
        CurrentField Field(double time) => new(time, new(53.1, 6.4), new(53.7, 7.4), 2, 2, [0.5f, 0.5f, 0.5f, 0.5f], [0, 0, 0, 0]);
        var whole = Sea() with { Forecast = [.. Enumerable.Range(-40, 160).Select(i => Field(i * 900))] };
        var gap = whole with { Forecast = [.. whole.Forecast.Where(field => field.Time is < 5 * Hour or > 9 * Hour)] };
        Assert.True(whole.HasForecast(0, 24 * Hour));
        Assert.True(gap.HasForecast(0, 4 * Hour) && gap.HasForecast(10 * Hour, 20 * Hour));
        Assert.False(gap.HasForecast(4 * Hour, 6 * Hour) || gap.HasForecast(0, 24 * Hour) || gap.HasForecast(-100 * Hour, Hour) || gap.HasForecast(Hour, 100 * Hour));
        Assert.Equal(0.5, OpenWater.Current(whole, Knock, 3.1 * Hour, true)!.Value.X, 3);
        Assert.Equal(0.5, OpenWater.Current(gap, Knock, 12.1 * Hour, true)!.Value.X, 3);
        // In the gap the atlas counts, not zero
        Assert.Equal(OpenWater.Current(gap, Knock, 7 * Hour, false), OpenWater.Current(gap, Knock, 7 * Hour, true));
        Assert.Null(Find(Seen(Knock, 5.5 * Hour), 6 * Hour, null, null, gap).ForecastRun);
        Assert.NotNull(Find(Seen(Knock, 12 * Hour), 13 * Hour, null, null, gap).ForecastRun);
    }

    [Theory]
    [InlineData(53.3288, 7.0076, true)] // off the Knock
    [InlineData(53.2700, 7.1500, true)] // Dollard
    [InlineData(53.4740, 6.8220, true)] // Eemshaven, measuring pole
    [InlineData(53.4000, 7.0500, false)] // Krummhoern
    [InlineData(53.2200, 7.2500, false)] // Rheiderland
    [InlineData(53.5900, 6.7000, false)] // Borkum
    [InlineData(53.3500, 6.8500, false)] // Netherlands
    public void Water_and_land(double latitude, double longitude, bool isWater) => Assert.Equal(isWater, Coast.EastFrisia.IsWater(Waterways.ToMetres(new(latitude, longitude))));

    [Fact]
    public void Nothing_without_the_tide_or_outside()
    {
        Assert.Null(Search.Find(Seen(Knock, 0), new(Vec.Zero), Gauges(), null, null, Hour, 1.2 * Hour));
        Assert.Null(Search.Find(Seen(Knock, 300 * Hour), new(Vec.Zero), Gauges(), Sea(), null, 301 * Hour, 301.2 * Hour));
        Assert.Null(Search.Find(Seen(new(53.72, 7.3), 0), new(Vec.Zero), Gauges(), Sea(), null, Hour, 1.2 * Hour)); // Norderney
        Assert.True(Search.Covers(Waterways.ToMetres(Knock), 50));
        Assert.False(Search.Covers(Waterways.ToMetres(new(53.72, 7.3)), 50));
    }
}
