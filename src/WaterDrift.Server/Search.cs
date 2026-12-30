using FlightTime.Core;
using WaterDrift.Core;

namespace WaterDrift.Server;

/// <summary>What was entered for a search, as it is kept. Times in seconds since 1970.</summary>
public sealed record SearchInput
{
    public required GeoPoint Place { get; init; }
    public double Radius { get; init; } = 50;
    public required double Earliest { get; init; }
    public required double Latest { get; init; }
    public string What { get; init; } = "person";
    public bool? WentUnder { get; init; }
    public string Flow { get; init; } = "unknown";
    public bool IsSheltered { get; init; }
    /// <summary>Emssperrwerk or Ledasperrwerk closed: no usual tide above it.</summary>
    public bool IsBarrierClosed { get; init; }
    /// <summary>Wind entered by the crew, m/s and the direction it comes from. It replaces the forecast.</summary>
    public double? WindSpeed { get; init; }
    public double? WindFrom { get; init; }
    /// <summary>Place to take off. Null: at the last known place.</summary>
    public GeoPoint? Pilot { get; init; }
    public string Aircraft { get; init; } = "M30T";
    public double Battery { get; init; } = 95;
    /// <summary>The times were entered before anybody had compared the clock of this computer.</summary>
    public EnteredAt? NotCompared { get; init; }
}

/// <summary>Both clocks at the entry: the one of the computer can be set by anybody, the other one by nobody.</summary>
/// <param name="Run">Of the program, the second clock begins again with the computer.</param>
public sealed record EnteredAt(string Run, double Now, double Steady);

public sealed record LinePart(string Zone, string Name, double Width, IReadOnlyList<double[]> Line);
/// <param name="Rings">Outlines, the inner ones are holes.</param>
public sealed record AreaView(string Zone, IReadOnlyList<IReadOnlyList<double[]>> Rings);
public sealed record StructureView(double[] Place, string Kind, string Name, double Distance);
public sealed record TakeOffView(double[] Place, string Road, double Metres, double Minutes, int Batteries);
public sealed record MeasurementView(double[] From, double[] To, double Speed, string Towards, double Age, double Weight);

/// <summary>Everything the page shows. Places are latitude, longitude.</summary>
/// <param name="Version">Counts the changes of the input.</param>
/// <param name="CalculatedAt">The area belongs to this time.</param>
/// <param name="NextAt">When it is calculated again by itself.</param>
/// <param name="Kind">canal, river, tidal (no result) or none.</param>
/// <param name="Banks">Banks to which the wind pushes.</param>
public sealed record SearchView(
    long Id, long Version, SearchInput Input, double Now, double CalculatedAt, double NextAt, double Until, string Kind, Report Report, IReadOnlyList<LinePart> Stretches, IReadOnlyList<LinePart> Banks,
    IReadOnlyList<StructureView> Ends, IReadOnlyList<TakeOffView> TakeOffs, MeasurementView? Measured, MeasuringView? Measuring, string Handover)
{
    /// <summary>Where the area is drawn, null: nowhere.</summary>
    public DrawingView? Drawing { get; init; }
    /// <summary>Why a measurement ended by itself.</summary>
    public string? MeasuringEnded { get; init; }
    /// <summary>On open water.</summary>
    public IReadOnlyList<AreaView> Areas { get; init; } = [];
    /// <summary>Shores on which it can lie.</summary>
    public IReadOnlyList<LinePart> Shores { get; init; } = [];
}

/// <summary>A measurement that is running.</summary>
/// <param name="Problem">Why it can not be used yet, null if all is well.</param>
public sealed record MeasuringView(string Drone, double Since, double Metres, int Positions, string? Problem);

/// <summary>The search on which everybody in the vehicle works. There is only one at a time.</summary>
public sealed class SearchService(Database database, SettingsStore settings, WindService winds, DroneService drones, TideService tides, CurrentService currents, Clock clock, IConfiguration configuration)
{
    /// <summary>So long a result is valid, seconds.</summary>
    public const double Valid = 1800;
    /// <summary>On the Ems everything moves by 4 km in an hour.</summary>
    public const double ValidOnRiver = 900;

    /// <summary>In between the area stays as it is, so that a drone can fly it. Every change of the input counts at once.</summary>
    private readonly double every = configuration.GetValue("UpdateEvery", 300.0);
    private readonly CanalSearch canals = new(Waterways.EastFrisia);
    private readonly TidalSearch tidal = new(Waterways.EastFrisia);
    private readonly FlightPlanner planner = new(Waterways.EastFrisia);
    private readonly Lock gate = new();
    private (string Key, SearchView View)? last;
    /// <summary>Counts everything that changes the area at once.</summary>
    public int Changes { get; private set; }
    private static readonly string Program = Guid.NewGuid().ToString("N");

    private sealed record Kept(long Id, long Version, SearchInput Input);

    private Kept? Current => database.First("SELECT id, version, value FROM search WHERE ended_at IS NULL ORDER BY id DESC LIMIT 1", row => new Kept(row.GetInt64(0), row.GetInt64(1), Json.Read<SearchInput>(row.GetString(2))!));

    /// <summary>Changes the running search or begins a new one.</summary>
    /// <param name="id">Search that was open in the form, null for a new one.</param>
    /// <param name="version">Its version. Somebody else must not lose what was entered in the meantime.</param>
    /// <param name="isTimeEntered">Somebody has entered the time in this form, even if it is the same.</param>
    public void Set(SearchInput input, long? id, long? version, bool isTimeEntered = true)
    {
        lock (gate)
        {
            var running = Current;
            if (id is null && running is not null) throw new ConflictException("Auf einem anderen Gerät läuft schon eine Suche. Ihre Angaben werden jetzt angezeigt.");
            if (id is not null && running?.Id != id) throw new ConflictException("Diese Suche wurde auf einem anderen Gerät beendet.");
            if (running is not null && running.Version != version) throw new ConflictException("Jemand hat die Angaben inzwischen auf einem anderen Gerät geändert. Prüfe sie und trage deine Änderung noch einmal ein.");
            // It stays noted until the times are entered again, not only a place to take off
            var isSame = running is not null && Math.Abs(running.Input.Earliest - input.Earliest) < 1 && Math.Abs(running.Input.Latest - input.Latest) < 1;
            input = input with { NotCompared = isSame && !isTimeEntered ? running!.Input.NotCompared : clock.IsObserved ? null : new(Program, clock.Now, Clock.Steady) };
            if (running is not null) database.Execute("UPDATE search SET value = @0, version = version + 1 WHERE id = @1", Json.Write(input), running.Id);
            else database.Execute("INSERT INTO search (started_at, value) VALUES (@0, @1)", clock.Now, Json.Write(input));
            Changed();
        }
    }

    private void Changed()
    {
        last = null;
        Changes++;
    }

    public void End()
    {
        drones.StopMeasuring();
        database.Execute("UPDATE search SET ended_at = @0 WHERE ended_at IS NULL", clock.Now);
        Changed();
    }

    /// <summary>Ended by mistake: the last search goes on.</summary>
    public void Reopen()
    {
        lock (gate)
        {
            if (Current is not null) throw new ConflictException("Es läuft schon eine neue Suche.");
            if (database.Execute("UPDATE search SET ended_at = NULL WHERE id = (SELECT MAX(id) FROM search) AND ended_at > @0", clock.Now - 3600) == 0) throw new InputException("Die letzte Suche ist schon zu lange beendet.");
            Changed();
        }
    }

    public void Add(Measurement measured)
    {
        if (Current is not { } running) throw new InputException("Es läuft keine Suche.");
        database.Execute("INSERT INTO measurement (search, value) VALUES (@0, @1)", running.Id, Json.Write(measured));
        Changed();
    }

    public void RemoveMeasurement()
    {
        if (Current is { } running) database.Execute("DELETE FROM measurement WHERE search = @0", running.Id);
        Changed();
    }

    public GeoPoint? Place => Current?.Input.Place;

    /// <summary>
    /// Measured from the bank, taken for the last known place. Only on a canal: at the edge of the Ems the water almost stands,
    /// and that would be counted as the current in the middle.
    /// </summary>
    public async Task AddFromBank(Vec velocity)
    {
        if (await View() is not { } view) throw new InputException("Es läuft keine Suche.");
        if (view.Kind != "canal") throw new InputException("Vom Ufer aus geht das nur am Kanal. Auf Tidegewässern steht das Wasser am Rand fast. Dort mit der Drohne in der Mitte messen.");
        var from = Waterways.ToMetres(view.Input.Place);
        Add(new(view.Now - 60, view.Now, from, from + velocity * 60));
    }

    public async Task<SearchView?> View()
    {
        if (Current is not { } running) return null;
        var now = clock.Now;
        var measured = Json.Read<Measurement>(database.First("SELECT value FROM measurement WHERE search = @0 ORDER BY id DESC LIMIT 1", row => row.GetString(0), running.Id));
        var wind = await winds.For(running.Input.Place);
        var key = $"{Json.Write(running)}|{Json.Write(measured)}|{wind?.LoadedAt}|{tides.Table?.LoadedAt}|{currents.Version}|{WrongClock(running.Input)}|{Json.Write(settings.Current with { PasswordHash = "", UavBosKey = "" })}";
        SearchView view;
        lock (gate)
        {
            // A time in the future was noted with a wrong clock
            if (last is not { } known || known.Key != key || now >= known.View.NextAt || now < known.View.CalculatedAt - 60) last = known = (key, Calculate(running, measured, wind, now) with { NextAt = now + every });
            view = known.View;
        }
        return view with { Now = now, Measuring = drones.Measuring, MeasuringEnded = drones.Ended };
    }

    private SearchView Calculate(Kept running, Measurement? measured, (WindForecast Forecast, double LoadedAt)? known, double now)
    {
        var input = running.Input;
        var seen = new LastSeen(Waterways.ToMetres(input.Place), input.Radius, input.Earliest, input.Latest, DriftObject.ById(input.What) ?? DriftObject.All[0], input.WentUnder, CanalFlow.ById(input.Flow), input.IsSheltered);
        var until = now + Valid;
        var forecast = known?.Forecast;
        SurfaceWind wind;
        // A typed speed without a direction can push everywhere
        if (input.WindSpeed is { } speed) wind = input.WindFrom is { } from ? new(Wind.Vector(speed, from)) : new(null, null, speed);
        else if (forecast?.Surface.Between(input.Earliest, now) is { } hours) wind = SurfaceWind.Of(hours.Hours, hours.Missing) with { Series = forecast.Surface.Every(input.Earliest - 7200, until + 7200) };
        else wind = new(null);

        SearchView Nothing(string kind, Report report)
        {
            if (WrongClock(input) is { } warning) report = report with { Warnings = [warning, .. report.Warnings] };
            return new(running.Id, running.Version, input, now, now, 0, until, kind, report, [], [], [], [], View(measured, now), null, Handover.Text(input, seen, report, settings.Current, now, null));
        }
        if (input.Latest > now + 90) return Nothing("none", DriftWords.Future());

        var type = Aircraft.ById(input.Aircraft) ?? Aircraft.M30T;
        PlannedFlight Plan(CanalResult area, IReadOnlyList<Vec>? cells = null, IReadOnlyList<IReadOnlyList<Vec>>? shores = null, IReadOnlyList<Vec>? outer = null) => new(planner.Plan(area, new(input.Pilot is { } pilot ? Waterways.ToMetres(pilot) : seen.Place, type, input.Battery, forecast?.Height.At(now, settings.Current.Flight.ReturnHeight),
            input.WindSpeed, settings.Current.Flight, settings.Current.MaxDistance ?? double.PositiveInfinity), cells, TidalSearch.Size, shores, outer), type.Name, input.Battery, input.Pilot is not null);

        // The nearer water decides: harbours lie directly beside the Ems
        var nearest = Waterways.EastFrisia.Near(seen.Place, CanalSearch.Snap * 4).Where(spot => spot.Distance <= Math.Max(CanalSearch.Snap, spot.Reach.Width)).OrderBy(spot => Math.Max(0, spot.Distance - spot.Reach.Width / 2)).Select(spot => spot.Reach).FirstOrDefault();
        if (nearest is null or { IsTidal: true } && tidal.Covers(seen.Place, seen.Radius))
        {
            until = now + ValidOnRiver;
            // Below the barrier the tide runs on
            var problem = input.IsBarrierClosed && tidal.IsAboveBarrier(seen.Place, seen.Radius) ? RiverProblem.Barrier : now - input.Earliest > TidalSearch.Longest ? RiverProblem.TooLong
                : tides.Table?.Gauges.Any(gauge => gauge.HasSurge(input.Earliest, until)) == true ? RiverProblem.Surge : RiverProblem.NoTide;
            var found = problem == RiverProblem.NoTide && tides.Table is { } table ? tidal.Find(seen, wind, table.River, table.Sea(now, currents.Fields), measured, now, until, isClosed: input.IsBarrierClosed) : null;
            if (found is null) return Nothing("tidal", DriftWords.NoRiver(problem, settings.Current.Leitstelle));
            // In the middle of the water nobody takes off
            var plan = !found.IsRiver && input.Pilot is null || found.FirstArea > DriftWords.MostArea ? null : Plan(found.River, found.Cells, [.. found.Shores.Where(shore => shore.Zone == Zone.First).Select(shore => shore.Line)], found.Outer);
            var report = Aged(DriftWords.Describe(seen, found, wind, measured, plan, SearchCamera.Of(type), now, until, Clock.TimeOfDay, settings.Current.Leitstelle), known, input, true, now, found.ForecastRun);
            return View(running, seen, now, until, "river", report, found.River, plan, measured) with
            {
                Areas = [.. found.Areas.Select(area => new AreaView(area.Zone.ToString().ToLowerInvariant(), [.. area.Rings.Select(Places)]))],
                Shores = [.. found.Shores.Select(shore => new LinePart(shore.Zone == Zone.First ? "shore" : "shore-then", "", 0, Places(shore.Line)))]
            };
        }

        var result = canals.Find(seen, wind, measured, now, until);
        if (result is null)
        {
            // The sea is no missing canal
            var isTidal = nearest is { IsTidal: true } || nearest is null && Coast.EastFrisia.IsWater(seen.Place);
            return Nothing(isTidal ? "tidal" : "none", isTidal ? DriftWords.Tidal(settings.Current.Leitstelle) : DriftWords.NoWater());
        }
        var flights = Plan(result);
        return View(running, seen, now, until, "canal", Aged(DriftWords.Describe(seen, result, wind, measured, flights, SearchCamera.Of(type), now, settings.Current.Leitstelle), known, input, false, now), result, flights, measured);
    }

    /// <summary>The page takes "30 min ago" from this clock. If it was wrong, nobody knows whether the entry was meant like that.</summary>
    private string? WrongClock(SearchInput input)
    {
        if (input.NotCompared is not { } entered) return null;
        const string check = "Prüfe die Uhrzeit der letzten Sichtung und trage sie neu ein.";
        if (entered.Run != Program) return clock.IsObserved ? $"Beim Eintragen war die Uhr dieses Computers noch nicht geprüft. {check}" : null;
        // Whoever has set it since then, a service or the system: it went on by more than the time that has passed
        var late = clock.Now - entered.Now - (Clock.Steady - entered.Steady);
        return Math.Abs(late) < 90 ? null : $"Beim Eintragen ging die Uhr dieses Computers {(Math.Abs(late) < 5400 ? $"{DriftWords.Number(Math.Abs(late) / 60)} min" : $"{DriftWords.Number(Math.Abs(late) / 3600, 1)} Stunden")} {(late < 0 ? "vor" : "nach")}. {check}";
    }

    /// <summary>Old data are used, but never without a word.</summary>
    private Report Aged(Report report, (WindForecast Forecast, double LoadedAt)? wind, SearchInput input, bool isTidal, double now, double? currentRun = null)
    {
        var warnings = report.Warnings.ToList();
        if (WrongClock(input) is { } warning) warnings.Insert(0, warning);
        if (isTidal && tides.Table is { } table && (now - table.LoadedAt > TideTable.Old || !table.KnowsSurge(now)))
            warnings.Add($"Wasserstände vom {Clock.Day(table.LoadedAt)}, {Clock.TimeOfDay(table.LoadedAt)} Uhr: Eine Sturmflut ist darin nicht zu erkennen. Bei Sturm gilt das Gebiet nicht, fragt die Leitstelle.");
        var basis = report.Basis.ToList();
        if (input.WindSpeed is null && wind is { } known && now - known.LoadedAt > TideTable.Old) basis.Add($"Windvorhersage vom {Clock.Day(known.LoadedAt)}, {Clock.TimeOfDay(known.LoadedAt)} Uhr. Eine neuere war nicht zu bekommen.");
        if (isTidal && input.IsBarrierClosed) warnings.Add("Sperrwerk geschlossen: Oberhalb von Gandersum ist nichts gerechnet. In der Nähe läuft das Wasser anders als angegeben.");
        if (currentRun is { } run)
        {
            var isOld = now - run > CurrentService.Old;
            basis.Add($"Strömungsvorhersage: Rechnung des BSH vom {Clock.Day(run)}, {Clock.TimeOfDay(run)} Uhr.{(isOld ? " Eine neuere war nicht zu bekommen." : "")}");
            if (isOld) warnings.Add($"Die Strömungsvorhersage ist {DriftWords.Number((now - run) / 3600)} Stunden alt. Bei Wetterwechsel kann das Gebiet falsch liegen.");
        }
        return report with { Warnings = warnings, Basis = basis };
    }

    private SearchView View(Kept kept, LastSeen seen, double now, double until, string kind, Report report, CanalResult result, PlannedFlight? flight, Measurement? measured) =>
        new(kept.Id, kept.Version, kept.Input, now, now, 0, until, kind, report,
            [.. result.Stretches.OrderByDescending(stretch => stretch.Zone).Select(stretch => new LinePart(stretch.Zone.ToString().ToLowerInvariant(), stretch.Reach.Name, stretch.Reach.Width, Places(stretch.Reach.Part(stretch.From, stretch.To))))],
            [.. result.Stretches.Where(stretch => stretch.Zone == Zone.First && stretch.Bank != Bank.Both).Select(stretch => new LinePart("bank", stretch.Reach.Name, stretch.Reach.Width, Places(Beside(stretch))))],
            [.. result.Ends.Where(end => end.Structure.Kind != StructureKind.Culvert).DistinctBy(end => end.Structure.Place).Select(end => new StructureView(Pair(end.Structure.Place), end.Structure.Kind.ToString().ToLowerInvariant(), DriftWords.NameOf(end.Structure), end.Distance))],
            [.. (flight?.Plan.Places ?? []).Select(place => new TakeOffView(Pair(place.Place), place.Road, place.Metres, place.Minutes, place.Batteries))],
            View(measured, now), null, Handover.Text(kept.Input, seen, report, settings.Current, now, until));

    private static MeasurementView? View(Measurement? measured, double now) => measured is null ? null
        : new(Pair(measured.From), Pair(measured.To), measured.Velocity.Length, DriftWords.Towards(measured.Velocity), Math.Max(0, now - measured.End), measured.Weight(now));

    private static double[] Pair(Vec metres) => Waterways.ToPlace(metres) is var place ? [Math.Round(place.Latitude, 6), Math.Round(place.Longitude, 6)] : [];

    private static List<double[]> Places(IEnumerable<Vec> line) => line.Select(Pair).ToList();

    /// <summary>The edge of the water on this side.</summary>
    private static List<Vec> Beside(Stretch stretch)
    {
        var line = stretch.Reach.Part(stretch.From, stretch.To);
        var side = (stretch.Bank == Bank.Left ? -1 : 1) * Math.Max(5, stretch.Reach.Width / 2);
        var result = new List<Vec>();
        for (var i = 0; i < line.Count; i++)
        {
            var step = line[Math.Min(line.Count - 1, i + 1)] - line[Math.Max(0, i - 1)];
            if (step.Length <= 0) continue;
            var u = step.Unit();
            result.Add(line[i] + new Vec(u.Y, -u.X) * side);
        }
        return result;
    }
}

/// <summary>Text for the control centre, to read out or to send.</summary>
public static class Handover
{
    public static string Text(SearchInput input, LastSeen seen, Report report, Settings settings, double now, double? until)
    {
        var place = FormattableString.Invariant($"{input.Place.Latitude:F5}, {input.Place.Longitude:F5}");
        static string Moment(double time) => $"{Clock.Day(time)} {Clock.TimeOfDay(time)}";
        var time = seen.Latest - seen.Earliest < 60 ? $"{Moment(seen.Latest)} Uhr"
            : Clock.Day(seen.Earliest) == Clock.Day(seen.Latest) ? $"{Clock.Day(seen.Latest)} zwischen {Clock.TimeOfDay(seen.Earliest)} und {Clock.TimeOfDay(seen.Latest)} Uhr" : $"zwischen {Moment(seen.Earliest)} Uhr und {Moment(seen.Latest)} Uhr";
        var lines = new List<string>
        {
            $"Suche im Wasser, Stand {Clock.Day(now)} {Clock.TimeOfDay(now)} Uhr{(settings.UnitName == "" ? "" : $", {settings.UnitName}")}",
            $"Gesucht: {seen.What.Name}{(input.WentUnder == true ? ", untergegangen" : "")}",
            $"Zuletzt gesehen: {time}, {place} (auf {DriftWords.Number(input.Radius)} m genau)",
            $"{report.Title}: {report.Value}",
        };
        lines.AddRange(report.Where);
        lines.AddRange(report.Warnings.Where(line => line != DriftWords.Informed(settings.Leitstelle)));
        lines.AddRange(report.Details);
        lines.AddRange(report.Basis);
        lines.Add(until is { } end ? $"Gilt bis {Clock.TimeOfDay(end)} Uhr. Erste Einschätzung aus Wind und angenommener Strömung, kein amtliches Suchgebiet." : "Das Programm hat dafür kein Suchgebiet berechnet.");
        // Nobody there has the map
        return string.Join('\n', lines).Replace("markierte", "genannte");
    }
}
