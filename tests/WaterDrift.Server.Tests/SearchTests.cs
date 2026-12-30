using System.Net.Http.Json;
using System.Text.Json;
using FlightTime.Core;
using Microsoft.Extensions.DependencyInjection;
using WaterDrift.Core;

namespace WaterDrift.Server.Tests;

public class SearchTests
{
    [Fact]
    public async Task Nothing_without_the_password()
    {
        await using var station = new Station();
        var client = station.NewClient();
        foreach (var path in new[] { "/api/search", "/api/settings", "/api/drones", "/api/options" }) await client.GetAsync(path).Refused(401);
        Assert.Contains("mindestens 8", await client.PostAsJsonAsync("/api/setup", new { password = "kurz" }).Refused());
        await client.Post("/api/setup", new { password = Station.Password });
        Assert.Equal(JsonValueKind.Undefined, (await client.Get("/api/search")).ValueKind); // empty: no search
        await station.NewClient().PostAsJsonAsync("/api/setup", new { password = "anderes Passwort" }).Refused();
        // Other pages can not send the header
        var other = station.CreateClient();
        await other.PostAsJsonAsync("/api/login", new { password = Station.Password }).Refused(403);
    }

    [Fact]
    public async Task Search_from_the_first_tap_to_the_end()
    {
        await using var station = new Station();
        var client = await station.Ready();
        await Station.Save(client, Station.Input());
        var search = await client.Get("/api/search");
        Assert.Equal("canal", search.Text("kind"));
        var report = search.GetProperty("report");
        Assert.Contains("Ems-Jade-Kanal", report.All());
        Assert.Contains("Wind 6 m/s aus Südwest", report.All());
        Assert.Contains("Strömung unbekannt", report.All());
        Assert.Contains("Landung mit mindestens 25 %", report.All());
        Assert.Empty(report.GetProperty("warnings").EnumerateArray());
        // Places as the map needs them
        var place = search.GetProperty("input").GetProperty("place");
        Assert.InRange(place[0].GetDouble(), 53, 54);
        Assert.InRange(place[1].GetDouble(), 7, 8);
        Assert.Contains(search.GetProperty("stretches").EnumerateArray(), part => part.Text("zone") == "first");
        // Valid for a time, never without an end
        Assert.InRange(search.GetProperty("until").GetDouble() - search.GetProperty("now").GetDouble(), 1700, 1801);
        Assert.Contains("kein amtliches Suchgebiet", search.Text("handover"));
        // Somebody else sees the same and changes it
        var second = await station.Ready();
        var changed = Station.Input();
        changed["wentUnder"] = true;
        changed["what"] = "person";
        await Station.Save(second, changed);
        var now = await client.Get("/api/search");
        Assert.Equal(search.GetProperty("id").GetInt64(), now.GetProperty("id").GetInt64());
        Assert.Contains("Taucher oder Sonar", now.GetProperty("report").All());
        await client.DeleteAsync("/api/search");
        Assert.Equal(JsonValueKind.Undefined, (await second.Get("/api/search")).ValueKind); // empty: no search
    }

    [Fact]
    public async Task Area_stays_for_five_minutes_and_changes_at_once_with_the_input()
    {
        await using var station = new Station();
        var client = await station.Ready();
        await Station.Save(client, Station.Input());
        var first = await client.Get("/api/search");
        Assert.Equal(300, first.GetProperty("nextAt").GetDouble() - first.GetProperty("calculatedAt").GetDouble(), 0.01);
        await Task.Delay(1500);
        var same = await client.Get("/api/search");
        Assert.Equal(first.GetProperty("calculatedAt").GetDouble(), same.GetProperty("calculatedAt").GetDouble());
        Assert.True(same.GetProperty("now").GetDouble() > first.GetProperty("now").GetDouble() + 1);
        await Station.Save(client, Station.Input(2));
        Assert.True((await client.Get("/api/search")).GetProperty("calculatedAt").GetDouble() > first.GetProperty("calculatedAt").GetDouble() + 1);
    }

    [Fact]
    public async Task Area_moves_on_by_itself()
    {
        await using var station = new Station(updateEvery: 2);
        var client = await station.Ready();
        await Station.Save(client, Station.Input());
        var first = (await client.Get("/api/search")).GetProperty("calculatedAt").GetDouble();
        await Task.Delay(2500);
        var second = await client.Get("/api/search");
        Assert.InRange(second.GetProperty("calculatedAt").GetDouble() - first, 2, 6);
        Assert.InRange(second.GetProperty("until").GetDouble() - second.GetProperty("calculatedAt").GetDouble(), 1799, 1801);
    }

    [Fact]
    public async Task Nobody_overwrites_what_somebody_else_has_entered()
    {
        await using var station = new Station();
        var (one, two) = (await station.Ready(), await station.Ready());
        await Station.Save(one, Station.Input());
        var open = await one.Get("/api/search");
        // The other one corrects the time meanwhile
        await Station.Save(two, Station.Input(3));
        var old = Station.Input();
        (old["id"], old["version"], old["battery"]) = (open.GetProperty("id").GetInt64(), open.GetProperty("version").GetInt64(), 80);
        Assert.Contains("inzwischen", await one.PutAsJsonAsync("/api/search", old).Refused(409));
        Assert.InRange((await one.Get("/api/search")).GetProperty("input").GetProperty("latest").GetDouble(), Station.Now - 3 * 3600 - 30, Station.Now - 3 * 3600 + 30);
        // Two new searches at the same time, and one that has been ended
        Assert.Contains("läuft schon", await two.PutAsJsonAsync("/api/search", Station.Input()).Refused(409));
        await two.DeleteAsync("/api/search");
        Assert.Contains("beendet", await one.PutAsJsonAsync("/api/search", old).Refused(409));
        Assert.Equal(JsonValueKind.Undefined, (await one.Get("/api/search")).ValueKind);
        // Ended by mistake
        await one.Post("/api/search/reopen", new { });
        Assert.Equal(open.GetProperty("id").GetInt64(), (await two.Get("/api/search")).GetProperty("id").GetInt64());
        await two.PostAsJsonAsync("/api/search/reopen", new { }).Refused(409);
    }

    [Fact]
    public async Task Forecast_that_ends_too_early_is_told_and_makes_it_larger()
    {
        async Task<string> Text(int ends)
        {
            await using var station = new Station(new World { WindEnds = ends });
            var client = await station.Ready();
            await Station.Save(client, Station.Input(8));
            return (await client.Get("/api/search")).GetProperty("report").All();
        }

        Assert.DoesNotContain("Lücke", await Text(-48));
        Assert.Contains("deckt nicht die ganze Zeit ab", await Text(5));
        Assert.Contains("Wind unbekannt", await Text(20));
    }

    [Fact]
    public async Task Handover_names_both_days()
    {
        await using var station = new Station();
        var client = await station.Ready();
        var input = Station.Input();
        input["earliest"] = (double)input["latest"]! - 86400;
        await Station.Save(client, input);
        var line = (await client.Get("/api/search")).Text("handover").Split('\n').Single(line => line.StartsWith("Zuletzt gesehen"));
        Assert.Matches(@"zwischen \d\d\.\d\d\.\d{4} \d\d:\d\d Uhr und \d\d\.\d\d\.\d{4} \d\d:\d\d Uhr", line);
    }

    [Fact]
    public async Task Strange_answers_about_the_drones_do_not_stop_the_search()
    {
        await using var station = new Station(new World { DronesBreak = true });
        var client = await station.Ready();
        await Station.Save(client, Station.Input());
        for (var i = 0; i < 50 && (await client.Get("/api/drones")).GetProperty("problem").ValueKind == JsonValueKind.Null; i++) await Task.Delay(100);
        Assert.Contains("nicht lesbar", (await client.Get("/api/drones")).Text("problem"));
        await Task.Delay(2500);
        Assert.Equal("canal", (await client.Get("/api/search")).Text("kind"));
    }

    [Fact]
    public async Task Gauge_that_is_missing_in_an_answer_keeps_its_tides()
    {
        var world = new World();
        string folder;
        await using (var station = new Station(world))
        {
            folder = station.Folder;
            var client = await station.Ready();
            for (var i = 0; i < 50 && (await OnWater(client, 53.1066, 7.3630)).Text("kind") != "river"; i++) await Task.Delay(100);
        }
        world.Gauges = ["Emden"];
        await using var again = new Station(world, folder);
        await again.Ready();
        await Task.Delay(1500);
        var table = again.Services.GetRequiredService<TideService>().Table!;
        Assert.Contains(table.Gauges, gauge => gauge.Name == "Papenburg");
        Assert.True(table.KnowsSurge(Station.Now));
        // Without any other gauge Emden says nothing about Papenburg
        await using var alone = new Station(world);
        var last = await alone.Ready();
        await Task.Delay(1000);
        Assert.Contains("Tidezeiten fehlen", (await OnWater(last, 53.1066, 7.3630)).GetProperty("report").All());
    }

    [Fact]
    public async Task Search_and_wind_survive_a_restart_without_a_connection()
    {
        var world = new World();
        string folder;
        await using (var station = new Station(world))
        {
            folder = station.Folder;
            var client = await station.Ready();
            await Station.Save(client, Station.Input());
            Assert.Contains("aus Südwest", (await client.Get("/api/search")).GetProperty("report").All());
        }
        world.WindFails = true;
        await using var again = new Station(world, folder);
        var search = await (await again.Ready()).Get("/api/search");
        Assert.Contains("aus Südwest", search.GetProperty("report").All());
    }

    [Fact]
    public async Task Without_any_forecast_the_area_is_larger_and_says_so()
    {
        async Task<(double Length, string Text)> Area(bool fails)
        {
            await using var station = new Station(new World { WindFails = fails });
            var client = await station.Ready();
            await Station.Save(client, Station.Input());
            var search = await client.Get("/api/search");
            double length = 0;
            foreach (var part in search.GetProperty("stretches").EnumerateArray().Where(part => part.Text("zone") != "rest"))
            {
                var line = part.GetProperty("line").EnumerateArray().Select(point => Waterways.ToMetres(new(point[0].GetDouble(), point[1].GetDouble()))).ToList();
                for (var i = 1; i < line.Count; i++) length += line[i].DistanceTo(line[i - 1]);
            }
            return (length, search.GetProperty("report").All());
        }

        var known = await Area(false);
        var unknown = await Area(true);
        Assert.True(unknown.Length > known.Length);
        Assert.Contains("Wind unbekannt", unknown.Text);
    }

    private static async Task<JsonElement> OnWater(HttpClient client, double latitude, double longitude, double hours = 1, bool barrier = false)
    {
        var input = Station.Input(hours);
        input["place"] = new[] { latitude, longitude };
        input["earliest"] = input["latest"];
        input["isBarrierClosed"] = barrier;
        await Station.Save(client, input);
        return await client.Get("/api/search");
    }

    [Fact]
    public async Task Tidal_Ems_with_direction_and_short_validity()
    {
        await using var station = new Station();
        var client = await station.Ready();
        await client.Put("/api/settings", new { leitstelle = "Regionalleitstelle 04941 000" });
        for (var i = 0; i < 50 && (await OnWater(client, 53.2550, 7.3947)).Text("kind") != "river"; i++) await Task.Delay(100);
        var ebb = await OnWater(client, 53.2550, 7.3947);
        Assert.Equal("river", ebb.Text("kind"));
        var text = ebb.GetProperty("report").All();
        Assert.Contains("Ebbe: Das Wasser läuft zur See", text);
        Assert.Contains("Dreht gegen", text);
        Assert.Contains("0421 53687-0", ebb.GetProperty("report").GetProperty("warnings")[0].GetString());
        Assert.Contains("04941 000", text);
        Assert.InRange(ebb.GetProperty("until").GetDouble() - ebb.GetProperty("now").GetDouble(), 850, 901);
        Assert.Contains(ebb.GetProperty("stretches").EnumerateArray(), part => part.Text("zone") == "first" && part.Text("name") == "Ems");

        // Nothing where the calculation does not hold
        Assert.Contains("geschlossenen Sperrwerks", (await OnWater(client, 53.2550, 7.3947, barrier: true)).GetProperty("report").All());
        Assert.Contains("zwölf Stunden", (await OnWater(client, 53.2550, 7.3947, hours: 14)).GetProperty("report").All());
        // Below the barrier the tide runs on
        var below = (await OnWater(client, 53.3288, 7.0076, hours: 0.7, barrier: true)).GetProperty("report").All();
        Assert.Matches("Zuerst .* absuchen", below);
        Assert.Contains("Oberhalb von Gandersum ist nichts gerechnet", below);
        // The canal beside the river stays a canal
        Assert.Equal("canal", (await OnWater(client, 53.39652, 7.28213)).Text("kind"));
    }

    [Fact]
    public async Task Dollard_and_Ems_mouth_as_an_area()
    {
        await using var station = new Station();
        var client = await station.Ready();
        JsonElement search = default;
        for (var i = 0; i < 50 && (search.ValueKind == JsonValueKind.Undefined || search.Text("kind") != "river"); i++)
        {
            search = await OnWater(client, 53.3288, 7.0076, 0.5);
            await Task.Delay(100);
        }
        var text = search.GetProperty("report").All();
        Assert.Matches("Zuerst [0-9],[0-9] km² absuchen", text);
        // The control centre has no map and nothing to click
        var handover = search.Text("handover");
        Assert.Matches(@"Zuerst absuchen: zwischen 53° [\d,]+′ und 53° [\d,]+′ Nord", handover);
        foreach (var word in new[] { "informiert?", "Angaben ändern", "ausgefüllt", "markiert" }) Assert.DoesNotContain(word, handover);
        // At the edge the water almost stands: from the bank nothing is measured here
        Assert.Contains("nur am Kanal", await client.PostAsJsonAsync("/api/measure/manual", new { metresPerMinute = 3, towards = 0 }).Refused());
        Assert.Contains("Emsmündung, gilt", text);
        Assert.Contains("Das Wasser läuft nach Nord", text);
        Assert.Contains("nur der Gezeitenstromatlas", text);
        Assert.Contains("Startplatz an Land", text); // in the middle of the water nobody takes off
        Assert.Empty(search.GetProperty("takeOffs").EnumerateArray());
        var areas = search.GetProperty("areas").EnumerateArray().ToList();
        Assert.Equal(["then", "first"], areas.Select(area => area.Text("zone")));
        Assert.All(areas, area => Assert.True(area.GetProperty("rings")[0].GetArrayLength() > 10));

        // With a place on the dyke the range counts
        var input = Station.Input(0.5);
        input["place"] = new[] { 53.3288, 7.0076 };
        input["pilot"] = new[] { 53.3345, 7.0310 };
        await Station.Save(client, input);
        search = await client.Get("/api/search");
        Assert.Contains("Von eurem Startplatz", search.GetProperty("report").All());
        // After three hours it is too large for one drone, and that is said
        await OnWater(client, 53.3288, 7.0076, 3);
        Assert.Contains("Zu groß für eine Drohne", (await client.Get("/api/search")).GetProperty("report").All());
        // On land there is no water
        Assert.Equal("none", (await OnWater(client, 53.4000, 7.0500)).Text("kind"));
    }

    [Fact]
    public async Task Current_forecast_is_read_and_kept_as_files()
    {
        const string archive = "/data/drift-archiv/2026-12-25";
        if (!Directory.Exists(archive)) return; // only on the development computer
        var world = new World();
        foreach (var file in Directory.GetFiles(archive, "Current_ofi_2026122500_*.bz2")) world.Currents[Path.GetFileName(file)] = File.ReadAllBytes(file);
        world.Currents["Current_ofi_2026122412_00.grb.bz2"] = [1, 2, 3]; // an older run does not count
        string folder;
        await using (var station = new Station(world))
        {
            folder = station.Folder;
            await station.Ready();
            var currents = station.Services.GetRequiredService<CurrentService>();
            for (var i = 0; i < 150 && currents.Fields.Count == 0; i++) await Task.Delay(100);
            Assert.InRange(currents.Fields.Count, 280, 290); // three days
        }
        Assert.Equal(3, Directory.GetFiles(Path.Combine(folder, "stroemung")).Length);
        // A broken file is thrown away and the others go on
        world.Currents.Clear();
        File.WriteAllBytes(Directory.GetFiles(Path.Combine(folder, "stroemung")).Order().Last(), [66, 90, 104, 57, 1, 2]);
        await using var again = new Station(world, folder);
        await again.Ready();
        await Task.Delay(1500);
        Assert.Equal(2, Directory.GetFiles(Path.Combine(folder, "stroemung")).Length);
    }

    private static async Task<IReadOnlyList<CurrentField>> Fields(Station station, Func<IReadOnlyList<CurrentField>, bool> isReady)
    {
        var currents = station.Services.GetRequiredService<CurrentService>();
        for (var i = 0; i < 100 && !isReady(currents.Fields); i++) await Task.Delay(100);
        return currents.Fields;
    }

    private static bool Covers(IReadOnlyList<CurrentField> fields, double from, double to) => new SeaState([], 1, fields).HasForecast(Station.Now + from * 3600, Station.Now + to * 3600);

    [Fact]
    public async Task Broken_off_download_leaves_no_gap()
    {
        var hour = DateTime.UtcNow.Date.AddHours(DateTime.UtcNow.Hour);
        var world = new World();
        foreach (var day in Enumerable.Range(0, 3)) world.Add(GribFile.Of(hour.AddHours(-14), day));
        string folder;
        await using (var station = new Station(world))
        {
            folder = station.Folder;
            await station.Ready();
            Assert.True(Covers(await Fields(station, fields => fields.Count > 0), -13, 40));
        }
        // The next run: its second file does not come
        world.Currents.Clear();
        foreach (var day in Enumerable.Range(0, 3)) world.Add(GribFile.Of(hour.AddHours(-2), day, 0.6));
        world.CurrentsBreak.Add(world.Currents.Keys.Order().ElementAt(1));
        await using (var station = new Station(world, folder))
        {
            await station.Ready();
            for (var i = 0; i < 100 && Directory.GetFiles(Path.Combine(folder, "stroemung"), "*.bz2").Length < 4; i++) await Task.Delay(100);
        }
        // Started again without a connection
        world.Currents.Clear();
        await using (var station = new Station(world, folder))
        {
            await station.Ready();
            var fields = await Fields(station, fields => fields.Count > 0);
            Assert.True(Covers(fields, -13, 40));
            Assert.Equal(0.6, fields.Last(field => field.Time < Station.Now).At(new(53.4, 7))!.Value.X, 2); // the newer one counts
            Assert.Equal(0.3, fields[0].At(new(53.4, 7))!.Value.X, 2);
        }
    }

    [Fact]
    public async Task Missing_file_and_old_forecast_are_told()
    {
        var hour = DateTime.UtcNow.Date.AddHours(DateTime.UtcNow.Hour);
        async Task<string> Text(World world, Func<IReadOnlyList<CurrentField>, bool> isReady)
        {
            await using var station = new Station(world);
            var client = await station.Ready();
            await Fields(station, isReady);
            JsonElement search = default;
            for (var i = 0; i < 50 && (search.ValueKind == JsonValueKind.Undefined || search.Text("kind") != "river"); i++)
            {
                search = await OnWater(client, 53.3288, 7.0076, 0.5);
                await Task.Delay(100);
            }
            return search.GetProperty("report").All();
        }
        // The BSH has the first and the third day, now is in the second one: only the atlas, and no nonsense between the two
        var gap = new World();
        foreach (var day in new[] { 0, 2 }) gap.Add(GribFile.Of(hour.AddHours(-30), day));
        Assert.Contains("nur der Gezeitenstromatlas", await Text(gap, fields => fields.Count > 100));
        // Complete, but 30 hours old
        var old = new World();
        foreach (var day in Enumerable.Range(0, 3)) old.Add(GribFile.Of(hour.AddHours(-30), day));
        var text = await Text(old, fields => fields.Count > 200);
        Assert.Contains("je zur Hälfte", text);
        Assert.Contains($"Rechnung des BSH vom {Clock.Day(Station.Now - 30 * 3600)}", text);
        Assert.Matches(@"Strömungsvorhersage ist 3[01] Stunden alt", text);
    }

    [Theory]
    [InlineData(53.7200, 7.1000)] // off Norderney
    [InlineData(53.6400, 7.1500)] // Wadden Sea off Norddeich
    [InlineData(53.6200, 6.7000)] // north of Borkum
    [InlineData(53.5500, 8.1800)] // Jade
    public async Task Sea_is_no_missing_canal(double latitude, double longitude)
    {
        await using var station = new Station();
        var client = await station.Ready();
        var search = await OnWater(client, latitude, longitude);
        Assert.Equal("tidal", search.Text("kind"));
        Assert.Contains("0421 53687-0", search.GetProperty("report").All());
        Assert.DoesNotContain("Kanal", search.GetProperty("report").Text("title"));
        // Something to read out also without an area
        Assert.Contains("Zuletzt gesehen", search.Text("handover"));
        Assert.Contains("kein Suchgebiet berechnet", search.Text("handover"));
    }

    [Theory]
    [InlineData(53.4000, 7.0500)] // Krummhoern
    [InlineData(53.2200, 7.6000)]
    [InlineData(53.5000, 7.7000)]
    public async Task Land_is_no_sea(double latitude, double longitude)
    {
        await using var station = new Station();
        var client = await station.Ready();
        Assert.Contains((await OnWater(client, latitude, longitude)).Text("kind"), new[] { "none", "canal" });
    }

    /// <summary>The clock was an hour ahead when "30 min ago" was entered, and is corrected afterwards.</summary>
    [Fact]
    public async Task Wrong_clock_at_the_entry_is_told()
    {
        await using var station = new Station();
        var client = await station.Ready();
        var clock = station.Services.GetRequiredService<Clock>();
        // Not in the future after the correction, so it could pass as right
        await Station.Save(client, Station.Input(2));
        clock.Observe(DateTimeOffset.UtcNow.AddHours(-1), TimeSpan.Zero);
        var search = await client.Get("/api/search");
        Assert.Matches("ging die Uhr dieses Computers 60 min vor", search.GetProperty("report").GetProperty("warnings")[0].GetString());
        // Only the place to take off is new: the time is still the one of the wrong clock
        var same = Station.Input(2);
        (same["earliest"], same["latest"]) = (search.GetProperty("input").GetProperty("earliest").GetDouble(), search.GetProperty("input").GetProperty("latest").GetDouble());
        (same["pilot"], same["isTimeEntered"]) = (same["place"], false);
        await Station.Save(client, same);
        search = await client.Get("/api/search");
        Assert.Contains("60 min vor", search.GetProperty("report").All());
        Assert.Contains("60 min vor", search.Text("handover"));
        // Also where nothing is calculated
        same["place"] = new[] { 53.72, 7.10 };
        await Station.Save(client, same);
        Assert.Contains("60 min vor", (await client.Get("/api/search")).Text("handover"));
        // Entered again, even if it is the same: all is well
        same["isTimeEntered"] = true;
        await Station.Save(client, same);
        Assert.DoesNotContain("Uhr dieses Computers", (await client.Get("/api/search")).GetProperty("report").All());
    }

    /// <summary>The system sets the clock before the first service has answered. The service then finds nothing wrong with it.</summary>
    [Fact]
    public async Task Clock_set_by_the_system_is_told_too()
    {
        var wrong = TimeSpan.FromHours(-3);
        var clock = new Clock(() => DateTimeOffset.UtcNow + wrong);
        await using var station = new Station(clock: clock);
        var client = await station.Ready();
        var input = Station.Input();
        (input["latest"], input["earliest"]) = (clock.Now - 1800, clock.Now - 1800);
        await Station.Save(client, input);
        Assert.DoesNotContain("Uhr dieses Computers", (await client.Get("/api/search")).GetProperty("report").All());
        wrong = TimeSpan.Zero;
        clock.Observe(DateTimeOffset.UtcNow, TimeSpan.Zero);
        var search = await client.Get("/api/search");
        Assert.Contains("ging die Uhr dieses Computers 3,0 Stunden nach", search.GetProperty("report").All());
        Assert.Contains("3,0 Stunden nach", search.Text("handover"));
    }

    [Fact]
    public async Task Sighting_in_the_future_gives_no_area()
    {
        await using var station = new Station();
        var client = await station.Ready();
        await Station.Save(client, Station.Input(0.5));
        station.Services.GetRequiredService<Clock>().Observe(DateTimeOffset.UtcNow.AddHours(-1), TimeSpan.Zero);
        var search = await client.Get("/api/search");
        Assert.Equal("none", search.Text("kind"));
        Assert.Contains("Uhrzeit der Sichtung prüfen", search.GetProperty("report").All());
        Assert.Empty(search.GetProperty("stretches").EnumerateArray());
    }

    /// <summary>Only the official forecast sees the storm, or there is no forecast at all.</summary>
    [Theory]
    [InlineData("\"tidal_prediction_value\": \"650\", \"forecast_value\": 860, \"mos_forecast_r0_value\": 700", true, true)]
    [InlineData("\"tidal_prediction_value\": \"650\", \"forecast_value\": 700, \"mos_forecast_r0_value\": 860", true, true)]
    [InlineData("\"tidal_prediction_value\": \"650\", \"forecast_value\": 700, \"mos_forecast_r0_value\": 710", false, true)]
    [InlineData("\"tidal_prediction_value\": \"650\"", false, false)]
    public void Highest_forecast_decides_about_a_storm_surge(string levels, bool isSurge, bool isKnown)
    {
        var tides = string.Join(',', Enumerable.Range(0, 4).Select(i => $$"""{"event_timestamp": "2026-12-25T{{i * 6:00}}:00:00+00:00", "event": "{{(i % 2 == 0 ? "HW" : "NW")}}", {{levels}}}"""));
        var gauge = BshTides.Read(JsonDocument.Parse($$"""{"features": [{"properties": {"gauge_label": "Emden, Große Seeschleuse", "mean_high_water": 670, "mean_low_water": 330, "high_water_low_water": [{{tides}}] } }] }""").RootElement).Single();
        var now = new DateTimeOffset(2026, 12, 25, 3, 0, 0, TimeSpan.Zero).ToUnixTimeSeconds();
        Assert.Equal(isSurge, gauge.HasSurge(now, now + 900));
        Assert.Equal(isKnown, new TideTable(now, [gauge]).KnowsSurge(now));
    }

    [Fact]
    public async Task Without_tides_only_the_control_centres_are_named()
    {
        await using var station = new Station(new World { HighWaterAgo = null });
        var client = await station.Ready();
        var search = await OnWater(client, 53.2550, 7.3947);
        Assert.Equal("tidal", search.Text("kind"));
        Assert.Contains("Tidezeiten fehlen", search.GetProperty("report").All());
        Assert.Contains("0421 53687-0", search.GetProperty("report").All());
        Assert.Empty(search.GetProperty("stretches").EnumerateArray());
    }

    [Theory]
    [InlineData(140, "river")]
    [InlineData(160, "tidal")]
    public async Task In_a_storm_surge_the_usual_tide_does_not_count(double surge, string kind)
    {
        await using var station = new Station(new World { Surge = surge });
        var client = await station.Ready();
        JsonElement search = default;
        for (var i = 0; i < 50 && (search.ValueKind == JsonValueKind.Undefined || search.GetProperty("report").All().Contains("Tidezeiten fehlen")); i++)
        {
            search = await OnWater(client, 53.2550, 7.3947);
            await Task.Delay(100);
        }
        Assert.Equal(kind, search.Text("kind"));
        if (kind == "tidal") Assert.Contains("Sturmflut", search.GetProperty("report").All());
    }

    [Fact]
    public async Task Tides_are_kept_for_a_time_without_a_connection()
    {
        var world = new World();
        string folder;
        await using (var station = new Station(world))
        {
            folder = station.Folder;
            var client = await station.Ready();
            for (var i = 0; i < 50 && (await OnWater(client, 53.2550, 7.3947)).Text("kind") != "river"; i++) await Task.Delay(100);
        }
        world.HighWaterAgo = null;
        await using var again = new Station(world, folder);
        Assert.Equal("river", (await (await again.Ready()).Get("/api/search")).Text("kind"));
    }

    [Fact]
    public async Task Wrong_input_is_explained()
    {
        await using var station = new Station();
        var client = await station.Ready();
        async Task<string> With(string name, object? value)
        {
            var input = Station.Input();
            input[name] = value;
            return await client.PutAsJsonAsync("/api/search", input).Refused();
        }

        Assert.Contains("Zukunft", await With("latest", Station.Now + 3600));
        Assert.Contains("nach der spätesten", await With("earliest", Station.Now));
        Assert.Contains("Monat", await With("earliest", Station.Now - 40 * 86400));
        Assert.Contains("wann", await With("latest", null));
        Assert.Contains("Karte", await With("place", new[] { 48.1, 11.5 }));
        Assert.Contains("Karte", await With("place", null));
        Assert.Contains("wer oder was", await With("what", "unicorn"));
        Assert.Contains("Akku", await With("battery", 5));
        Assert.Contains("Stärke", await With("windFrom", 45));
        Assert.Equal(JsonValueKind.Undefined, (await client.Get("/api/search")).ValueKind); // empty: no search
    }

    [Fact]
    public async Task Drone_measures_the_drift()
    {
        // The object drifts 0.5 m/s to the north. A minute is the shortest measurement
        var world = new World();
        var begin = Station.Now;
        world.Drone = now => World.Canal.Place + new Vec(0, 0.5 * (now - begin));
        await using var station = new Station(world);
        var client = await station.Ready();
        await Station.Save(client, Station.Input());
        await client.Get("/api/drones");
        for (var i = 0; i < 60 && (await client.Get("/api/drones")).GetProperty("list").GetArrayLength() == 0; i++) await Task.Delay(200);
        await client.Post("/api/measure/start", new { drone = "drone-1" });
        Assert.Contains("Diese Drohne", await client.PostAsJsonAsync("/api/measure/start", new { drone = "other" }).Refused());
        Assert.Contains("schon eine Messung", await client.PostAsJsonAsync("/api/measure/start", new { drone = "drone-1" }).Refused());
        await Task.Delay(6000);
        var measuring = (await client.Get("/api/search")).GetProperty("measuring");
        Assert.Equal("Florian 1", measuring.Text("drone"));
        Assert.Contains("Noch zu kurz", measuring.Text("problem"));
        Assert.Contains("Noch zu kurz", await client.PostAsJsonAsync("/api/measure/finish", new { }).Refused());
        await Task.Delay(58000);
        await client.Post("/api/measure/finish", new { });
        var search = await client.Get("/api/search");
        Assert.Equal(0.5, search.GetProperty("measured").GetProperty("speed").GetDouble(), 0.03);
        Assert.Equal("Norden", search.GetProperty("measured").Text("towards"));
        Assert.Contains("30 m in der Minute nach Norden", search.GetProperty("report").All());
        await client.DeleteAsync("/api/measure");
        Assert.Equal(JsonValueKind.Null, (await client.Get("/api/search")).GetProperty("measured").ValueKind);
    }

    [Fact]
    public async Task Drift_measured_from_the_bank()
    {
        await using var station = new Station();
        var client = await station.Ready();
        Assert.Contains("keine Suche", await client.PostAsJsonAsync("/api/measure/manual", new { metresPerMinute = 6, towards = 90 }).Refused());
        await Station.Save(client, Station.Input());
        await client.Post("/api/measure/manual", new { metresPerMinute = 6, towards = 90 });
        Assert.Contains("6 m in der Minute nach Osten", (await client.Get("/api/search")).GetProperty("report").All());
        Assert.Contains("Meter in der Minute", await client.PostAsJsonAsync("/api/measure/manual", new { metresPerMinute = 900, towards = 90 }).Refused());
    }

    [Fact]
    public async Task Only_the_battery_limits_the_range_unless_the_unit_sets_a_distance()
    {
        await using var station = new Station();
        var client = await station.Ready();
        await Station.Save(client, Station.Input(8));
        async Task<double> Reached() => (await client.Get("/api/search")).GetProperty("takeOffs")[0].GetProperty("metres").GetDouble();
        var free = await Reached();
        await client.Put("/api/settings", new { maxDistance = 1000 });
        var limited = await Reached();
        Assert.True(limited < free, $"{limited} {free}");
        // An empty field takes the limit away, other settings do not touch it
        await client.Put("/api/settings", new { floor = 25 });
        Assert.Equal(limited, await Reached(), 1.0);
        await client.Put("/api/settings", new { maxDistance = 0 });
        Assert.Equal(free, await Reached(), 1.0);
    }

    [Fact]
    public async Task Key_never_leaves_the_server()
    {
        await using var station = new Station();
        var client = await station.Ready();
        await client.Put("/api/connection", new { uavBosUrl = "customer-api.test/v1/", uavBosKey = "lic_live_secret" });
        var settings = await client.Get("/api/settings");
        Assert.Equal("https://customer-api.test", settings.Text("uavBosUrl"));
        Assert.True(settings.GetProperty("hasUavBosKey").GetBoolean());
        Assert.DoesNotContain("secret", settings.ToString());
        Assert.Contains("Key noch einmal", await client.PutAsJsonAsync("/api/connection", new { uavBosUrl = "https://evil.test" }).Refused());
    }
}
