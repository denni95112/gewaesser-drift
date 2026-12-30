using System.Collections.Concurrent;
using System.Globalization;
using System.Text.Json;
using FlightTime.Core;
using WaterDrift.Core;

namespace WaterDrift.Server;

/// <summary>A place rounded to 0.1 degrees. Nothing more exact leaves the server.</summary>
public readonly record struct Cell(double Latitude, double Longitude)
{
    // + 0.0 turns -0.0 into 0.0
    public static Cell Of(GeoPoint place) => new(Math.Round(place.Latitude, 1) + 0.0, Math.Round(place.Longitude, 1) + 0.0);
    public Cell Next(double north, double east) => Of(new(Latitude + north, Longitude + east));
    public override string ToString() => string.Create(CultureInfo.InvariantCulture, $"{Latitude:F1},{Longitude:F1}");
}

/// <summary>Wind in 10 m height for every hour. Times in seconds since 1970.</summary>
public sealed record SurfaceSeries(IReadOnlyList<double> Time, IReadOnlyList<double?> Speed, IReadOnlyList<double?> From)
{
    /// <summary>The known hours of this span with their time.</summary>
    public IReadOnlyList<(double Time, Vec Wind)> Every(double start, double end) =>
        [.. Enumerable.Range(0, Time.Count).Where(i => Time[i] >= start && Time[i] <= end && Speed[i] is not null && From[i] is not null).Select(i => (Time[i], Wind.Vector(Speed[i]!.Value, From[i]!.Value)))];

    /// <summary>Every hour that touches this time, the last one is the newest.</summary>
    /// <returns>Missing: share of the hours without a value.</returns>
    public (IReadOnlyList<Vec> Hours, double Missing) Between(double start, double end)
    {
        var list = new List<Vec>();
        for (var i = 0; i < Time.Count; i++)
            if (Time[i] > start - 1800 && Time[i] <= end + 1800 && Speed[i] is { } speed && From[i] is { } from) list.Add(Wind.Vector(speed, from));
        // One value for every full hour, rounded to the nearest
        var expected = (int)(Math.Floor((end + 1800) / 3600) - Math.Floor((start - 1800) / 3600));
        return (list, expected > 0 ? Math.Clamp(1 - list.Count / (double)expected, 0, 1) : 0);
    }
}

/// <param name="Height">Wind at flight height, for the range of the drone.</param>
/// <param name="Surface">Wind above the water.</param>
public sealed record WindForecast(Forecast Height, SurfaceSeries Surface);

public interface IWindSource
{
    Task<WindForecast> Load(Cell cell, double now, CancellationToken stop);
}

/// <summary>ICON-D2 of the German weather service from Open-Meteo.</summary>
public sealed class OpenMeteo(HttpClient http, IConfiguration configuration, Clock clock) : IWindSource
{
    private static readonly int[] Heights = [80, 120, 180];
    // Wind over the sea and over land differs, so the neighbours count, too
    private static readonly (double North, double East)[] Neighbours = [(0, 0), (0.1, 0), (-0.1, 0), (0, 0.1), (0, -0.1)];
    private readonly string live = configuration["OpenMeteo"] ?? "https://api.open-meteo.com";

    public async Task<WindForecast> Load(Cell cell, double now, CancellationToken stop)
    {
        var places = Neighbours.Select(offset => cell.Next(offset.North, offset.East)).ToList();
        string Join(Func<Cell, double> value) => string.Join(',', places.Select(place => value(place).ToString("F1", CultureInfo.InvariantCulture)));
        var fields = string.Join(',', Heights.Prepend(10).SelectMany(height => new[] { $"wind_speed_{height}m", $"wind_direction_{height}m" }).Prepend("surface_pressure").Prepend("temperature_2m"));
        var answer = await Get($"{live}/v1/forecast?latitude={Join(place => place.Latitude)}&longitude={Join(place => place.Longitude)}&hourly={fields}&models=dwd_icon_d2&wind_speed_unit=ms&timezone=GMT&timeformat=unixtime&forecast_hours=48&past_hours=48", 10, stop);
        double run = 0;
        try
        {
            run = (await Get($"{live}/data/dwd_icon_d2/static/meta.json", 5, stop)).Number("last_run_initialisation_time") ?? 0;
        }
        catch (ServiceException)
        {
            // Unknown: the usual delay is assumed
        }
        var points = new List<ForecastPoint>();
        SurfaceSeries? surface = null;
        foreach (var place in answer.ValueKind == JsonValueKind.Array ? answer.EnumerateArray().ToList() : [answer])
        {
            var hourly = place.At("hourly");
            var time = Values(hourly, "time").OfType<double>().ToList();
            if (time.Count == 0) continue;
            surface ??= new(time, Values(hourly, "wind_speed_10m"), Values(hourly, "wind_direction_10m"));
            points.Add(new(time, Values(hourly, "temperature_2m"), Values(hourly, "surface_pressure"),
                Values(hourly, "wind_speed_80m"), Values(hourly, "wind_direction_80m"), Values(hourly, "wind_speed_120m"), Values(hourly, "wind_direction_120m"),
                Values(hourly, "wind_speed_180m"), Values(hourly, "wind_direction_180m")));
        }
        if (surface is null || surface.Speed.All(speed => speed is null)) throw new ServiceException("Open-Meteo liefert keinen Wind", 422);
        return new(new(run > 0 && run <= now ? run : now - 4 * 3600, points), surface);
    }

    private static List<double?> Values(JsonElement hourly, string name) =>
        hourly.List(name).Select(value => value.ValueKind == JsonValueKind.Number ? value.GetDouble() : (double?)null).ToList();

    private async Task<JsonElement> Get(string address, int seconds, CancellationToken stop)
    {
        using var limit = CancellationTokenSource.CreateLinkedTokenSource(stop);
        limit.CancelAfter(TimeSpan.FromSeconds(seconds));
        try
        {
            var watch = System.Diagnostics.Stopwatch.StartNew();
            using var response = await http.GetAsync(address, limit.Token);
            if (response.Headers.Date is { } date && response.Headers.Age is null) clock.Observe(date, watch.Elapsed);
            if (!response.IsSuccessStatusCode) throw new ServiceException($"Open-Meteo antwortet mit HTTP {(int)response.StatusCode}", (int)response.StatusCode);
            using var document = await JsonDocument.ParseAsync(await response.Content.ReadAsStreamAsync(limit.Token), cancellationToken: limit.Token);
            return document.RootElement.Clone();
        }
        catch (Exception error) when (error is HttpRequestException or JsonException or IOException or InvalidDataException or InvalidOperationException || (error is OperationCanceledException && !stop.IsCancellationRequested))
        {
            throw new ServiceException("Open-Meteo antwortet nicht");
        }
    }
}

/// <summary>Newest forecast of the places that somebody needs. Loaded in the background, kept for a time without a connection.</summary>
public sealed class WindService(IWindSource source, Database database, Clock clock, IHostApplicationLifetime application, ILogger<WindService> log)
{
    private const double Fresh = 1200;
    private const double Retry = 60;

    private sealed class Entry
    {
        public WindForecast? Value;
        public double LoadedAt;
        public double NextTry;
        public Task Loading = Task.CompletedTask;
    }

    private readonly ConcurrentDictionary<Cell, Entry> cells = new();

    private Entry At(Cell cell) => cells.GetOrAdd(cell, _ =>
        database.First("SELECT value, loaded_at FROM forecast WHERE cell = @0", row => new Entry { Value = Json.Read<WindForecast>(row.GetString(0)), LoadedAt = row.GetDouble(1) }, cell.ToString()) ?? new());

    /// <param name="wait">At most so many seconds for the first forecast of a place.</param>
    /// <returns>Null: there is none. LoadedAt: seconds since 1970.</returns>
    public async Task<(WindForecast Forecast, double LoadedAt)?> For(GeoPoint place, double wait = 6)
    {
        var cell = Cell.Of(place);
        var entry = At(cell);
        Task loading;
        lock (entry)
        {
            var isOld = entry.Value is null || clock.Now - entry.LoadedAt is > Fresh or < -Retry;
            if (isOld && Clock.Steady >= entry.NextTry && entry.Loading.IsCompleted)
            {
                entry.NextTry = Clock.Steady + Retry;
                entry.Loading = Task.Run(() => Load(cell, entry));
            }
            loading = entry.Loading;
        }
        if (entry.Value is null) await Task.WhenAny(loading, Task.Delay(TimeSpan.FromSeconds(wait)));
        return entry.Value is { } value ? (value, entry.LoadedAt) : null;
    }

    private async Task Load(Cell cell, Entry entry)
    {
        try
        {
            var forecast = await source.Load(cell, clock.Now, application.ApplicationStopping);
            (entry.LoadedAt, entry.Value, entry.NextTry) = (clock.Now, forecast, 0);
            database.Execute("INSERT OR REPLACE INTO forecast (cell, loaded_at, value) VALUES (@0, @1, @2)", cell.ToString(), entry.LoadedAt, Json.Write(forecast));
        }
        catch (ServiceException error)
        {
            log.LogWarning("Windvorhersage: {Message}", error.Message);
        }
        catch (OperationCanceledException)
        {
            // The program ends
        }
        catch (Exception error)
        {
            log.LogError(error, "Windvorhersage");
        }
    }
}
