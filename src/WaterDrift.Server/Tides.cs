using System.Globalization;
using System.Text.Json;
using FlightTime.Core;
using WaterDrift.Core;

namespace WaterDrift.Server;

/// <summary>High and low waters of a gauge as they were loaded.</summary>
public sealed record TideTable(double LoadedAt, IReadOnlyList<TideGauge> Gauges)
{
    public const string Clock = "Helgoland";
    /// <summary>Older than this, a storm can have come that is not in it, seconds.</summary>
    public const double Old = 6 * 3600;
    /// <summary>The usual tide says nothing about a storm: the next high water needs a real forecast.</summary>
    public bool KnowsSurge(double now) => Gauges.Any(gauge => gauge.MeanHigh is not null && gauge.Events.FirstOrDefault(tide => tide.IsHigh && tide.Time > now) is { Highest: not null });
    private const double EmdenLater = 41 * 60; // seconds after Helgoland, median of a month

    /// <summary>Without Helgoland, whose high waters are the clock of the atlas.</summary>
    public IReadOnlyList<TideGauge> River => [.. Gauges.Where(gauge => gauge.Name != Clock)];

    /// <summary>What the atlas needs. Without Helgoland the high waters of Emden count.</summary>
    public SeaState? Sea(double now, IReadOnlyList<CurrentField> forecast)
    {
        var gauge = Gauges.FirstOrDefault(gauge => gauge.Name == Clock) ?? Gauges.FirstOrDefault(gauge => gauge.Name == "Emden");
        if (gauge is null) return null;
        var later = gauge.Name == Clock ? 0 : EmdenLater;
        // Range of the tide that runs now
        var before = gauge.Events.LastOrDefault(tide => tide.Time <= now);
        var after = gauge.Events.FirstOrDefault(tide => tide.Time > now);
        var range = before.Level is { } a && after.Level is { } b && gauge.MeanRange is > 0 and var mean ? Math.Clamp(Math.Abs(a - b) / mean, 0.7, 1.35) : 1;
        return new([.. gauge.Events.Where(tide => tide.IsHigh).Select(tide => tide.Time - later)], range, forecast);
    }
}

public interface ITideSource
{
    Task<IReadOnlyList<TideGauge>> Load(CancellationToken stop);
}

/// <summary>Water level forecast of the BSH, six days ahead, CC BY 4.0. The hours before come with the measured level.</summary>
public sealed class BshTides(HttpClient http, IConfiguration configuration, Clock clock) : ITideSource
{
    // Name at the BSH -> own name and kilometre of the waterway
    private static readonly (string Label, string Name, double Km)[] Known =
        [("Knock", "Knock", 50.85), ("Emden", "Emden", 40.45), ("Leerort", "Leerort", 14.79), ("Papenburg", "Papenburg", 0.39), ("Leda-Sperrwerk", "Leda", 14.79), ("Helgoland", TideTable.Clock, 0)];
    private const double Window = 75 * 60; // seconds around the predicted time in which the measured one is searched

    private readonly string address = configuration["Bsh"] ?? "https://gdi.bsh.de";

    public async Task<IReadOnlyList<TideGauge>> Load(CancellationToken stop)
    {
        // The Ems and Helgoland, two small answers instead of the whole coast
        var gauges = new List<TideGauge>();
        foreach (var box in new[] { "6.9,53.0,7.6,53.5", "7.8,54.1,8.0,54.3" }) gauges.AddRange(Read(await Get(box, stop)));
        // The answer for the Leda begins hours later than that for Leerort, where nearly the same tide runs
        if (gauges.Find(gauge => gauge.Name == "Leda") is { } leda && gauges.Find(gauge => gauge.Name == "Leerort") is { } leer)
        {
            var later = (from tide in leda.Events from other in leer.Events where tide.IsHigh == other.IsHigh && Math.Abs(tide.Time - other.Time) < 2 * 3600 select tide.Time - other.Time).DefaultIfEmpty(0).Average();
            gauges[gauges.IndexOf(leda)] = leda with { Events = [.. leer.Events.Where(tide => tide.Time + later < leda.Events[0].Time - 3 * 3600).Select(tide => tide with { Time = tide.Time + later }), .. leda.Events] };
        }
        return gauges.Any(gauge => gauge.Name == "Emden") ? gauges : throw new ServiceException("BSH liefert keine Wasserstände", 422);
    }

    private async Task<JsonElement> Get(string box, CancellationToken stop)
    {
        using var limit = CancellationTokenSource.CreateLinkedTokenSource(stop);
        limit.CancelAfter(TimeSpan.FromSeconds(25));
        try
        {
            var watch = System.Diagnostics.Stopwatch.StartNew();
            using var response = await http.GetAsync($"{address}/ldproxy/rest/services/WaterLevelForecast/collections/waterlevelforecastdata/items?lang=en&f=json&limit=50&bbox={box}", limit.Token);
            if (response.Headers.Date is { } date && response.Headers.Age is null) clock.Observe(date, watch.Elapsed);
            if (!response.IsSuccessStatusCode) throw new ServiceException($"BSH antwortet mit HTTP {(int)response.StatusCode}", (int)response.StatusCode);
            using var document = await JsonDocument.ParseAsync(await response.Content.ReadAsStreamAsync(limit.Token), cancellationToken: limit.Token);
            return document.RootElement.Clone();
        }
        catch (Exception error) when (error is HttpRequestException or JsonException or IOException or InvalidDataException or InvalidOperationException || (error is OperationCanceledException && !stop.IsCancellationRequested))
        {
            throw new ServiceException("BSH antwortet nicht");
        }
    }

    public static IReadOnlyList<TideGauge> Read(JsonElement answer)
    {
        var gauges = new List<TideGauge>();
        foreach (var feature in answer.List("features"))
        {
            var values = feature.At("properties");
            if (Known.FirstOrDefault(known => values.Text("gauge_label")?.StartsWith(known.Label, StringComparison.Ordinal) == true) is not { Name: not null } gauge) continue;
            var curve = values.List("curve").Select(point => (Time: Time(point, "timestamp"), Level: Level(point, "measurement"))).Where(point => point is { Time: not null, Level: not null }).Select(point => (Time: point.Time!.Value, Level: point.Level!.Value)).ToList();
            var events = new List<TideEvent>();
            foreach (var tide in values.List("high_water_low_water"))
            {
                if (Time(tide, "event_timestamp") is not { } time || tide.Text("event") is not ("HW" or "NW")) continue;
                var isHigh = tide.Text("event") == "HW";
                // What was measured counts more than what was predicted
                var near = curve.Where(point => Math.Abs(point.Time - time) <= Window).ToList();
                if (near.Count > 0 && near[^1].Time > time + Window - 900 && near[0].Time < time - Window + 900)
                {
                    var best = isHigh ? near.MaxBy(point => point.Level) : near.MinBy(point => point.Level);
                    var same = near.Where(point => Math.Abs(point.Level - best.Level) < 1.5).ToList();
                    events.Add(new(same.Average(point => point.Time), isHigh, best.Level) { Highest = best.Level });
                }
                else
                {
                    // The official one, and the last seven of the computer model, the newest first. For a storm surge the highest of them counts
                    var official = Level(tide, "forecast_value");
                    var computed = Enumerable.Range(0, 7).Select(i => Level(tide, $"mos_forecast_r{i}_value")).OfType<double>().ToList();
                    events.Add(new(time, isHigh, computed.Count > 0 ? computed[0] : official ?? Level(tide, "tidal_prediction_value")) { Highest = computed.Append(official ?? double.NegativeInfinity).Max() is var highest && double.IsFinite(highest) ? highest : null });
                }
            }
            var range = Level(values, "mean_high_water") - Level(values, "mean_low_water");
            if (events.Count > 1) gauges.Add(new(gauge.Name, gauge.Km, range, [.. events.OrderBy(tide => tide.Time)], Level(values, "mean_high_water")));
        }
        return gauges;
    }

    private static double? Time(JsonElement element, string name) => DateTimeOffset.TryParse(element.Text(name), CultureInfo.InvariantCulture, DateTimeStyles.AssumeUniversal, out var time) ? Clock.Seconds(time) : null;

    /// <summary>Centimetres, written as a number or as a text.</summary>
    private static double? Level(JsonElement element, string name) => element.Number(name) ?? (double.TryParse(element.Text(name), NumberStyles.Float, CultureInfo.InvariantCulture, out var value) ? value : null);
}

/// <summary>
/// Keeps the tides on the computer, always for the next days: the connection of the vehicle can fail when they are needed.
/// </summary>
public sealed class TideService(ITideSource source, Database database, Clock clock, ILogger<TideService> log) : BackgroundService
{
    private const double Every = 3600;
    private const double Retry = 120;
    private const double Keep = 3 * 86400;

    private volatile TideTable? table = Json.Read<TideTable>(database.First("SELECT value FROM setting WHERE name = 'tides'", row => row.GetString(0)));

    public TideTable? Table => table;

    protected override async Task ExecuteAsync(CancellationToken stop)
    {
        try
        {
            while (!stop.IsCancellationRequested)
            {
                var wait = Retry;
                try
                {
                    var loaded = await source.Load(stop);
                    // The answer begins some hours ago, for an older sighting the events before are needed. And a gauge that is
                    // missing in the answer keeps what is known: another one instead of it can mean the wrong direction
                    var before = (table?.Gauges ?? []).DistinctBy(gauge => gauge.Name).ToDictionary(gauge => gauge.Name);
                    var gauges = loaded.DistinctBy(gauge => gauge.Name).Select(gauge => gauge with
                    {
                        Events = [.. (before.GetValueOrDefault(gauge.Name)?.Events ?? []).Where(tide => tide.Time > clock.Now - Keep && tide.Time < gauge.Events[0].Time - 3 * 3600), .. gauge.Events],
                        MeanHigh = gauge.MeanHigh ?? before.GetValueOrDefault(gauge.Name)?.MeanHigh, MeanRange = gauge.MeanRange ?? before.GetValueOrDefault(gauge.Name)?.MeanRange
                    }).ToList();
                    gauges.AddRange(before.Values.Where(gauge => gauges.All(other => other.Name != gauge.Name)).ToList());
                    table = new(clock.Now, gauges);
                    database.Execute("INSERT OR REPLACE INTO setting (name, value) VALUES ('tides', @0)", Json.Write(table));
                    wait = Every;
                }
                catch (ServiceException error)
                {
                    log.LogWarning("Wasserstände: {Message}", error.Message);
                }
                catch (Exception error) when (error is not OperationCanceledException)
                {
                    log.LogError(error, "Wasserstände");
                }
                await Task.Delay(TimeSpan.FromSeconds(wait), stop);
            }
        }
        catch (OperationCanceledException)
        {
            // The program ends
        }
    }
}
