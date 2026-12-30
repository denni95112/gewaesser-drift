using FlightTime.Core;
using WaterDrift.Core;

namespace WaterDrift.Server;

/// <summary>Made-up wind and a drone above floating oranges on the Ems-Jade-Kanal. Nothing leaves the computer.</summary>
public sealed class Demo(Clock clock) : IUavBos, IWindSource, ITideSource, ICurrentSource
{
    /// <summary>In the middle of nowhere between Emden and Aurich.</summary>
    private static readonly Spot Oranges = Waterways.EastFrisia.Near(Waterways.ToMetres(new(53.405, 7.31)), 3000).First(spot => spot.Reach.Name == "Ems-Jade-Kanal");
    private const double Drift = 0.13; // m/s towards Aurich
    private const double WindSpeed = 7;
    private const double WindDirection = 235;
    private readonly double begin = clock.Now;

    public bool IsConfigured => true;

    public Task<IReadOnlyList<Drone>> Drones(CancellationToken stop) => Task.FromResult<IReadOnlyList<Drone>>([new("demo-1", "Drohne 1", "Matrice 30T")]);

    public Task<RawSample?> Latest(string device, CancellationToken stop)
    {
        var now = clock.Now;
        // Every 20 minutes the oranges begin again
        var along = Oranges.Along + Drift * ((now - begin) % 1200);
        var place = Waterways.ToPlace(Oranges.Reach.At(along) + new Vec(Math.Sin(now / 3), Math.Cos(now / 4)) * 0.8);
        return Task.FromResult<RawSample?>(new(now - 1, 78, place.Latitude, place.Longitude, 30));
    }

    public Task<IReadOnlyList<RawSample>> History(string device, double from, double to, CancellationToken stop) => Task.FromResult<IReadOnlyList<RawSample>>([]);
    public Task<IReadOnlyList<Mission>> Missions(CancellationToken stop) => Task.FromResult<IReadOnlyList<Mission>>([new("11111111-1111-4111-8111-111111111111", "Übung Personensuche, Musterstadt")]);
    public Task<IReadOnlyList<string>> Draw(string mission, IReadOnlyList<Shape> shapes, string description, CancellationToken stop) => Task.FromResult<IReadOnlyList<string>>([.. shapes.Select((_, i) => $"demo-{i}")]);
    public Task<IReadOnlyList<string>> Find(string mission, string mark, CancellationToken stop) => Task.FromResult<IReadOnlyList<string>>([]);
    public Task Remove(string mission, string element, CancellationToken stop) => Task.CompletedTask;

    /// <summary>No forecast: the atlas alone shows how it works.</summary>
    public Task<IReadOnlyList<string>> List(CancellationToken stop) => Task.FromResult<IReadOnlyList<string>>([]);
    public Task<byte[]> Load(string name, CancellationToken stop) => throw new ServiceException("In der Vorführung gibt es keine Vorhersage");

    /// <summary>A usual tide: high water in Emden two hours before the start of the demo.</summary>
    public Task<IReadOnlyList<TideGauge>> Load(CancellationToken stop) => Task.FromResult<IReadOnlyList<TideGauge>>(Tides(begin - 2 * 3600));

    public static IReadOnlyList<TideGauge> Tides(double high) =>
    [
        Gauge("Emden", 40.45, high, 6.2), Gauge("Leerort", 14.79, high + 1000, 7.4), Gauge("Papenburg", 0.39, high + 200, 8.8), Gauge("Leda", 14.79, high + 1200, 7.2), Gauge(TideTable.Clock, 0, high - 41 * 60, 6.6)
    ];

    private static TideGauge Gauge(string name, double km, double high, double fall) => new(name, km, 350,
        [.. Enumerable.Range(-6, 14).SelectMany(i => new TideEvent[] { new(high + i * 44700, true, 680) { Highest = 680 }, new(high + i * 44700 + fall * 3600, false, 330) })], 680);

    public Task<WindForecast> Load(Cell cell, double now, CancellationToken stop)
    {
        var time = Enumerable.Range(-48, 97).Select(hour => Math.Floor(now / 3600) * 3600 + hour * 3600).ToList();
        List<double?> Every(double value) => time.Select(_ => (double?)value).ToList();
        return Task.FromResult(new WindForecast(new(Math.Floor(now / 10800) * 10800 - 7200, [new(time, Every(9), Every(1012), Every(9), Every(WindDirection), Every(9.5), Every(WindDirection), Every(10), Every(WindDirection))]),
            new(time, Every(WindSpeed), Every(WindDirection))));
    }
}
