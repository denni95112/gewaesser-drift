using System.Collections.Concurrent;
using FlightTime.Core;
using WaterDrift.Core;

namespace WaterDrift.Server;

/// <param name="Age">Seconds, null without any data.</param>
public sealed record DroneView(string Id, string Name, string? Type, double[]? Place, double? Battery, double? Height, double? Age);

/// <summary>Where are the drones? Asks UAV-BOS only while a page wants to know it or something is measured.</summary>
public sealed class DroneService(IUavBos uavBos, Clock clock, ILogger<DroneService> log) : BackgroundService
{
    private const double ListEvery = 300;
    private const double AskedFor = 20; // so long after the last question of a page
    private const double Straight = 12; // metres beside the line on average: the drone did not stay above the object
    /// <summary>Longer ones are forgotten measurements, seconds.</summary>
    private const double LongestMeasuring = 1800;

    private sealed record Running(Drone Drone, double Since, double SteadySince, List<(double Time, Vec Place)> Track);

    private readonly ConcurrentDictionary<string, RawSample> latest = new();
    private IReadOnlyList<Drone> list = [];
    private double listAt = double.NegativeInfinity;
    private double askedAt = double.NegativeInfinity;
    private readonly Dictionary<string, double> next = []; // steady clock, by drone
    private double pause; // steady clock
    /// <summary>UAV-BOS answers about 60 times a minute, and the drawing needs some of them.</summary>
    private const double MostInAMinute = 30, Idle = 60;
    private volatile Running? running;
    public string? Problem { get; private set; }

    public IReadOnlyList<DroneView> Views()
    {
        askedAt = Clock.Steady;
        var now = clock.Now;
        return list.Select(drone =>
        {
            var sample = latest.GetValueOrDefault(drone.Id);
            return new DroneView(drone.Id, drone.Name, drone.Type?.Id, sample?.Place is { } place ? [place.Latitude, place.Longitude] : null, sample?.Percent, sample?.Height, sample is null ? null : Math.Max(0, now - sample.Time));
        }).ToList();
    }

    protected override async Task ExecuteAsync(CancellationToken stop)
    {
        using var timer = new PeriodicTimer(TimeSpan.FromSeconds(2));
        try
        {
            while (await timer.WaitForNextTickAsync(stop))
            {
                if (running is { } old && Clock.Steady - old.SteadySince > LongestMeasuring)
                {
                    running = null;
                    Ended = "Die Messung wurde nach 30 Minuten beendet. Bitte neu beginnen.";
                }
                if (!uavBos.IsConfigured || (running is null && Clock.Steady - askedAt > AskedFor) || pause > Clock.Steady) continue;
                try
                {
                    await Read(stop);
                    Problem = null;
                }
                catch (ServiceException error)
                {
                    if (Problem != error.Message) log.LogWarning("Drohnen: {Message}", error.Message);
                    Problem = error.Message;
                    if (error.Status == 429) pause = Clock.Steady + Math.Max(20, error.Wait);
                }
                catch (Exception error) when (error is not OperationCanceledException)
                {
                    // The drones are only an extra, they must never take the search away from everybody
                    log.LogError(error, "Drohnen");
                    Problem = "Die Antwort von UAV-BOS ist nicht lesbar";
                }
            }
        }
        catch (OperationCanceledException)
        {
            // The program ends
        }
    }

    private async Task Read(CancellationToken stop)
    {
        if (list.Count == 0 || Clock.Steady - listAt > ListEvery)
        {
            list = await uavBos.Drones(stop);
            listAt = Clock.Steady;
        }
        var measured = running;
        // One that does not fly is only asked now and then
        bool Flies(Drone drone) => latest.TryGetValue(drone.Id, out var sample) && clock.Now - sample.Time < 600;
        var every = Math.Max(5, list.Count(Flies) * 60 / MostInAMinute);
        foreach (var drone in measured is null ? list : [measured.Drone])
        {
            if (measured is null && next.GetValueOrDefault(drone.Id) > Clock.Steady) continue;
            if (await uavBos.Latest(drone.Id, stop) is { } sample) latest[drone.Id] = sample;
            next[drone.Id] = Clock.Steady + (Flies(drone) ? every : Idle);
        }
        if (measured is null || !latest.TryGetValue(measured.Drone.Id, out var newest) || newest.Place is not { } place) return;
        lock (measured.Track)
            if (newest.Time >= measured.Since - 5 && (measured.Track.Count == 0 || newest.Time > measured.Track[^1].Time)) measured.Track.Add((newest.Time, Waterways.ToMetres(place)));
    }

    // ---- Measuring the drift ----
    /// <summary>Why the last measurement ended by itself, null if it did not.</summary>
    public string? Ended { get; private set; }

    public void StartMeasuring(string id)
    {
        var drone = list.FirstOrDefault(drone => drone.Id == id) ?? throw new InputException("Diese Drohne gibt es nicht.");
        if (running is { } other) throw new InputException($"Es läuft schon eine Messung mit {other.Drone.Name}. Beende sie zuerst.");
        Ended = null;
        running = new(drone, clock.Now, Clock.Steady, []);
    }

    public void StopMeasuring() => (running, Ended) = (null, null);

    /// <summary>The measured drift. The measurement goes on if it can not be used yet.</summary>
    public Measurement Finish()
    {
        var measured = running ?? throw new InputException("Es läuft keine Messung.");
        List<(double, Vec)> track;
        lock (measured.Track) track = [.. measured.Track];
        if (ProblemOf(track) is { } problem) throw new InputException(problem);
        running = null;
        return Measurement.Of(track)!;
    }

    public MeasuringView? Measuring
    {
        get
        {
            if (running is not { } measured) return null;
            List<(double Time, Vec Place)> track;
            lock (measured.Track) track = [.. measured.Track];
            return new(measured.Drone.Name, measured.Since, track.Count > 1 ? track[^1].Place.DistanceTo(track[0].Place) : 0, track.Count, ProblemOf(track));
        }
    }

    private static string? ProblemOf(List<(double Time, Vec Place)> track)
    {
        if (Measurement.Of(track) is not { } line) return track.Count == 0 ? "Es kommen noch keine Positionen der Drohne." : "Noch zu kurz, mindestens eine Minute, besser fünf.";
        var beside = Math.Sqrt(track.Average(point =>
        {
            var expected = line.From + line.Velocity * (point.Time - line.Start);
            return Math.Pow(expected.DistanceTo(point.Place), 2);
        }));
        return beside > Straight + 0.1 * line.From.DistanceTo(line.To) ? "Die Drohne ist nicht gleichmäßig mitgeflogen. Halte den Gegenstand in der Bildmitte und beginne neu." : null;
    }
}
