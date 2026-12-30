using System.Net.Http.Json;
using System.Text.Json;
using FlightTime.Core;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using WaterDrift.Core;

namespace WaterDrift.Server.Tests;

/// <summary>Stand-in for UAV-BOS and Open-Meteo.</summary>
public sealed class World : IUavBos, IWindSource, ITideSource, ICurrentSource
{
    /// <summary>On the Ems-Jade-Kanal between Emden and Aurich.</summary>
    public static readonly Spot Canal = Waterways.EastFrisia.Near(Waterways.ToMetres(new(53.4, 7.3)), 1500).First(spot => spot.Reach.Name == "Ems-Jade-Kanal");

    public bool IsConfigured { get; set; } = true;
    public bool WindFails { get; set; }
    /// <summary>The forecast ends so many hours before now.</summary>
    public int WindEnds { get; set; } = -48;
    public (double Speed, double From) Wind { get; set; } = (6, 240);
    /// <summary>Position of the drone at this time, seconds since 1970.</summary>
    public Func<double, Vec> Drone { get; set; } = _ => Canal.Place;
    private static double Now => DateTimeOffset.UtcNow.ToUnixTimeMilliseconds() / 1000.0;

    /// <summary>An answer that nobody expects.</summary>
    public bool DronesBreak { get; set; }

    public Task<IReadOnlyList<Drone>> Drones(CancellationToken stop) => DronesBreak ? throw new InvalidDataException("no gzip") : Task.FromResult<IReadOnlyList<Drone>>([new("drone-1", "Florian 1", "Matrice 30T")]);

    public Task<RawSample?> Latest(string device, CancellationToken stop)
    {
        var place = Waterways.ToPlace(Drone(Now));
        return Task.FromResult<RawSample?>(new(Now, 80, place.Latitude, place.Longitude, 30));
    }

    public Task<IReadOnlyList<RawSample>> History(string device, double from, double to, CancellationToken stop) => Task.FromResult<IReadOnlyList<RawSample>>([]);
    public const string Mission = "11111111-1111-4111-8111-111111111111";
    /// <summary>What stands on the map of the mission: id, title, description.</summary>
    public System.Collections.Concurrent.ConcurrentDictionary<string, (string Title, string Description, bool IsArea)> Map { get; } = new();
    /// <summary>Status with which UAV-BOS refuses to draw, 0: it draws but does not answer.</summary>
    public int? DrawingFails { get; set; }
    public bool RemovingFails { get; set; }
    public bool FindingFails { get; set; }
    /// <summary>So many can be removed before UAV-BOS says that it is too much (429).</summary>
    public int MostRemoved { get; set; } = int.MaxValue;
    /// <summary>So many of the first shapes are not taken.</summary>
    public int NotTaken { get; set; }
    public TimeSpan DrawingTakes { get; set; }
    public TimeSpan RemovingTakes { get; set; }
    /// <summary>The import never arrives at UAV-BOS.</summary>
    public bool DrawingIsLost { get; set; }
    /// <summary>The answer does not come, and the elements appear one after the other.</summary>
    public TimeSpan? AppearsSlowly { get; set; }
    public int Drawings { get; private set; }
    public const string OtherMission = "22222222-2222-4222-8222-222222222222";
    public List<string> Running { get; } = [Mission, OtherMission];

    public TimeSpan MissionsTake { get; set; }
    /// <summary>The next removal works, but its answer gets lost.</summary>
    public bool RemovalAnswerIsLost { get; set; }

    public async Task<IReadOnlyList<Mission>> Missions(CancellationToken stop)
    {
        await Task.Delay(MissionsTake, stop);
        return Open();
    }
    private IReadOnlyList<Mission> Open() => ([.. Running.Select(id => new Mission(id, id == Mission ? "Übung" : "Andere"))]);

    public async Task<IReadOnlyList<string>> Draw(string mission, IReadOnlyList<Shape> shapes, string description, CancellationToken stop)
    {
        Assert.Contains(mission, Running);
        if (DrawingFails is > 0 and var status) throw new ServiceException("refused", status);
        Drawings++;
        await Task.Delay(DrawingTakes, stop);
        if (DrawingIsLost) throw new ServiceException("UAV-BOS antwortet nicht");
        if (AppearsSlowly is { } step)
        {
            _ = Task.Run(async () =>
            {
                foreach (var shape in shapes)
                {
                    Map[$"{mission}/{Guid.NewGuid()}"] = (shape.Title, description, shape.IsArea);
                    await Task.Delay(step);
                }
            }, CancellationToken.None);
            throw new ServiceException("UAV-BOS antwortet nicht");
        }
        var ids = shapes.Skip(NotTaken).Select(shape =>
        {
            var id = $"{mission}/{Guid.NewGuid()}";
            Map[id] = (shape.Title, description, shape.IsArea);
            return id;
        }).ToList();
        return DrawingFails == 0 ? throw new ServiceException("UAV-BOS antwortet nicht") : ids;
    }

    public Task<IReadOnlyList<string>> Find(string mission, string mark, CancellationToken stop) => FindingFails ? throw new ServiceException("UAV-BOS antwortet nicht", 429) : Task.FromResult<IReadOnlyList<string>>([.. Map.Where(item => item.Value.Description.Contains(mark)).Select(item => item.Key)]);

    public async Task Remove(string mission, string element, CancellationToken stop)
    {
        await Task.Delay(RemovingTakes, stop);
        if (RemovingFails) throw new ServiceException("UAV-BOS antwortet nicht");
        if (RemovalAnswerIsLost)
        {
            RemovalAnswerIsLost = false;
            Map.TryRemove(element, out _);
            throw new ServiceException("UAV-BOS antwortet nicht");
        }
        if (MostRemoved-- <= 0) throw new ServiceException("too many", 429, RetryAfter);
        Map.TryRemove(element, out _);
    }
    public double RetryAfter { get; set; }

    /// <summary>Files of the current forecast, by name.</summary>
    public Dictionary<string, byte[]> Currents { get; } = [];
    public void Add(KeyValuePair<string, byte[]> file) => Currents[file.Key] = file.Value;
    /// <summary>These files are named, but can not be loaded.</summary>
    public HashSet<string> CurrentsBreak { get; } = [];
    public Task<IReadOnlyList<string>> List(CancellationToken stop) => Task.FromResult<IReadOnlyList<string>>([.. Currents.Keys]);
    public Task<byte[]> Load(string name, CancellationToken stop) => CurrentsBreak.Contains(name) ? throw new ServiceException("BSH antwortet nicht") : Task.FromResult(Currents[name]);

    /// <summary>Only these gauges answer, null: all.</summary>
    public string[]? Gauges { get; set; }

    /// <summary>High water in Emden so many seconds ago, null: no answer.</summary>
    public double? HighWaterAgo { get; set; } = 3 * 3600;
    /// <summary>Centimetres on top of every high water.</summary>
    public double Surge { get; set; }
    public Task<IReadOnlyList<TideGauge>> Load(CancellationToken stop) => HighWaterAgo is { } ago
        ? Task.FromResult<IReadOnlyList<TideGauge>>([.. Demo.Tides(Now - ago).Where(gauge => Gauges?.Contains(gauge.Name) != false).Select(gauge => gauge with { Events = [.. gauge.Events.Select(tide => tide.IsHigh ? tide with { Level = tide.Level + Surge } : tide)] })])
        : throw new ServiceException("BSH antwortet nicht");

    public Task<WindForecast> Load(Cell cell, double now, CancellationToken stop)
    {
        if (WindFails) throw new ServiceException("Open-Meteo antwortet nicht");
        var time = Enumerable.Range(-48, 49 - WindEnds).Select(hour => Math.Floor(now / 3600) * 3600 + hour * 3600).ToList();
        List<double?> Every(double value) => time.Select(_ => (double?)value).ToList();
        return Task.FromResult(new WindForecast(new(now - 3600, [new(time, Every(12), Every(1010), Every(Wind.Speed), Every(Wind.From), Every(Wind.Speed), Every(Wind.From), Every(Wind.Speed), Every(Wind.From))]),
            new(time, Every(Wind.Speed), Every(Wind.From))));
    }
}

/// <summary>The whole program with an empty database.</summary>
public sealed class Station(World? world = null, string? folder = null, double updateEvery = 300, Clock? clock = null) : WebApplicationFactory<Program>
{
    public const string Password = "Testpasswort";
    public World World { get; } = world ?? new();
    public string Folder { get; } = folder ?? Directory.CreateTempSubdirectory("drift-test-").FullName;

    protected override void ConfigureWebHost(IWebHostBuilder builder)
    {
        builder.UseSetting("Data", Folder);
        builder.UseSetting("DrawAgain", "2");
        builder.UseSetting("DrawLost", "12");
        builder.UseSetting("UpdateEvery", updateEvery.ToString(System.Globalization.CultureInfo.InvariantCulture));
        builder.ConfigureLogging(logging => logging.ClearProviders());
        builder.ConfigureTestServices(services => services.AddSingleton<IUavBos>(World).AddSingleton<IWindSource>(World).AddSingleton<ITideSource>(World).AddSingleton<ICurrentSource>(World).AddSingleton(clock ?? new Clock()));
    }

    public HttpClient NewClient()
    {
        var client = CreateClient(new() { AllowAutoRedirect = false });
        client.DefaultRequestHeaders.Add("X-Requested-With", "test");
        return client;
    }

    public async Task<HttpClient> Ready()
    {
        var client = NewClient();
        await client.Post(Services.GetRequiredService<Login>().IsSetUp ? "/api/login" : "/api/setup", new { password = Password });
        return client;
    }

    public static double Now => DateTimeOffset.UtcNow.ToUnixTimeMilliseconds() / 1000.0;

    /// <summary>Enters a search as the page does it: with the id and version that it has seen.</summary>
    public static async Task Save(HttpClient client, Dictionary<string, object?> input)
    {
        var running = await client.Get("/api/search");
        if (running.ValueKind == JsonValueKind.Object) (input["id"], input["version"]) = (running.GetProperty("id").GetInt64(), running.GetProperty("version").GetInt64());
        await client.Put("/api/search", input);
    }

    /// <summary>A person on the Ems-Jade-Kanal, last seen an hour ago.</summary>
    public static Dictionary<string, object?> Input(double hours = 1)
    {
        var place = Waterways.ToPlace(World.Canal.Place);
        return new() { ["place"] = new[] { place.Latitude, place.Longitude }, ["latest"] = Now - hours * 3600, ["earliest"] = Now - hours * 3600 - 600, ["what"] = "person", ["wentUnder"] = false };
    }
}

internal static class ClientExtensions
{
    public static async Task<JsonElement> Read(this Task<HttpResponseMessage> request)
    {
        using var response = await request;
        var text = await response.Content.ReadAsStringAsync();
        Assert.True(response.IsSuccessStatusCode, $"{(int)response.StatusCode} {text}");
        return text == "" ? default : JsonDocument.Parse(text).RootElement;
    }

    public static Task<JsonElement> Get(this HttpClient client, string path) => client.GetAsync(path).Read();
    public static Task<JsonElement> Post(this HttpClient client, string path, object body) => client.PostAsJsonAsync(path, body).Read();
    public static Task<JsonElement> Put(this HttpClient client, string path, object body) => client.PutAsJsonAsync(path, body).Read();

    /// <summary>The request is refused with a text for the user.</summary>
    public static async Task<string> Refused(this Task<HttpResponseMessage> request, int status = 422)
    {
        using var response = await request;
        Assert.Equal(status, (int)response.StatusCode);
        return (await response.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("error").GetString()!;
    }

    public static string Text(this JsonElement element, string name) => element.GetProperty(name).GetString()!;
    public static string All(this JsonElement report) => string.Join('\n', new[] { report.Text("title"), report.Text("value") }.Concat(new[] { "warnings", "details", "hints", "basis" }.SelectMany(name => report.GetProperty(name).EnumerateArray().Select(line => line.GetString()!))));
}
