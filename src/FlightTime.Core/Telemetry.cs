using System.Text.Json.Serialization;

namespace FlightTime.Core;

/// <summary>
/// One message of a drone. Missing values are null, never 0.
/// </summary>
/// <param name="Time">Time of receipt, seconds since 1970.</param>
/// <param name="Remaining">Time until about 0 % at the present consumption, seconds. It says nothing about the way home.</param>
/// <param name="Position">Metres from a reference point.</param>
/// <param name="Height">Above the take-off point, m.</param>
/// <param name="HomeDistance">Distance to the take-off point as the drone reports it, m.</param>
/// <param name="Measured">Null if UAV-BOS does not deliver it.</param>
public sealed record Sample(
    double Time, double? Percent, double? Remaining, Vec? Position, double? Height, double? HomeDistance,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] Measured? Measured = null);

/// <summary>Further values of the drone, available since 2026-12-24.</summary>
/// <param name="Wind">Where the air moves at the drone, m/s. The direction is only known to one of eight sectors.</param>
/// <param name="HomeNeed">Percent that the way home and the landing cost as calculated by the drone.</param>
/// <param name="Temperature">Of the coldest battery, degrees Celsius.</param>
/// <param name="PairGap">Difference between the two batteries of a pair, points.</param>
/// <param name="Battery">Serial numbers, the same text for the same battery or pair.</param>
/// <param name="Cycles">Charging cycles of the older battery.</param>
public sealed record Measured(Vec? Wind, double? HomeNeed, double? Temperature, double? PairGap, string? Battery, int? Cycles);

/// <summary>Part of the telemetry from a take-off to the landing.</summary>
public sealed class Flight
{
    /// <summary>Samples before the take-off, needed for the take-off point.</summary>
    public required IReadOnlyList<Sample> Ground { get; init; }
    public List<Sample> Samples { get; init; } = [];
    /// <summary>Low, not moving, and close to the take-off point or with the motors off.</summary>
    public bool Landed { get; set; }
    public bool Ended { get; set; }
    internal int LastAirborne { get; set; }
}

public static class Telemetry
{
    /// <summary>
    /// After bad reception old samples arrive in a burst, less than a second apart. They are dropped, single jumps and single
    /// low battery values, too.
    /// </summary>
    public static List<Sample> Clean(IEnumerable<Sample> raw)
    {
        var sorted = raw.Where(sample => double.IsFinite(sample.Time) && sample.Percent is { } p && double.IsFinite(p)).OrderBy(sample => sample.Time).ToList();
        var result = new List<Sample>(sorted.Count);
        var refused = 0;
        for (var i = 0; i < sorted.Count; i++)
        {
            var sample = sorted[i];
            if (i > 0 && sample.Time - sorted[i - 1].Time <= 1) continue;
            if (result.Count > 0 && result[^1] is { Position: { } from } last && sample.Position is { } to && sample.Time - last.Time < 20)
            {
                // A single jump is an old or wrong position, several ones in a row are the truth
                if (from.DistanceTo(to) / (sample.Time - last.Time) > 35 && refused < 4)
                {
                    refused++;
                    continue;
                }
            }
            refused = 0;
            result.Add(sample);
        }
        // A battery does not fill up in the air: up to three low values between higher ones are wrong
        for (var i = 1; i < result.Count - 1; i++)
        {
            var before = result[i - 1];
            // On the ground one battery of the pair is changed after the other
            if (result[i].Percent > before.Percent - 5 || !(before.Remaining > 0 || before.Height > 2)) continue;
            for (var wrong = 1; wrong <= 3 && i + wrong < result.Count && result[i + wrong].Time - before.Time < 60; wrong++)
            {
                if (result[i + wrong].Percent < before.Percent - 2) continue;
                result.RemoveRange(i, wrong);
                break;
            }
        }
        return result;
    }

    /// <summary>
    /// Start of a flight. The height is measured from the take-off point. The remaining time is only reported while the motors
    /// run: that also tells it for a drone that is low over the water or sends no height.
    /// </summary>
    private static bool IsAirborne(Sample sample) => sample.Height > 2 || (sample.Remaining > 0 && sample.HomeDistance > 100);

    /// <summary>
    /// Low alone is not landed: after a take-off from a dike the drone can fly below that point. Older data have no height and
    /// no remaining time on the ground.
    /// </summary>
    private static bool IsLanded(Sample sample, Sample? before, IReadOnlyList<Sample> ground)
    {
        if (sample.Height > 2 || sample.Remaining > 0) return false;
        var distance = DistanceFromStart(sample, ground);
        // Somewhere else only with a known height, and not with an almost empty battery: then the remaining time is 0 in the air, too
        if (distance is null || (distance > 100 && (sample.Height is null || sample.Percent < 15))) return false;
        if (before?.Position is not { } from || sample.Position is not { } to) return true;
        return from.DistanceTo(to) <= Math.Max(3, sample.Time - before.Time);
    }

    /// <summary>Cleaned samples -> flights. The battery is only changed on the ground, then the percentage rises.</summary>
    public static List<Flight> SplitFlights(IReadOnlyList<Sample> samples)
    {
        var flights = new List<Flight>();
        var ground = new List<Sample>();
        Flight? current = null;
        double? landedAt = null;
        var stood = 0; // samples in a row on the ground
        Sample? still = null; // since then far away without motors and without any movement, whatever the height
        var motors = false; // this drone reports a remaining time while it flies
        for (var i = 0; i < samples.Count; i++)
        {
            var sample = samples[i];
            var before = i > 0 ? samples[i - 1] : null;
            // A flight that goes on after a long gap in the reception is still the same one
            var goesOn = current is { Landed: false } && IsAirborne(sample) && sample.Percent <= before!.Percent;
            if (before is not null && sample.Time - before.Time > 300 && !goesOn)
            {
                Close();
                ground = [];
            }
            var landed = false;
            if (current is not null && !IsAirborne(sample) && sample.Percent >= before!.Percent + 2)
            {
                Close();
            }
            else if (current is not null)
            {
                motors |= sample.Remaining > 0;
                landed = IsLanded(sample, before, current.Ground);
                stood = landed ? stood + 1 : 0;
                if (landed && !(IsNear(sample, current.Ground) || (motors && stood >= 3))) landed = false;
                // The place can lie higher than the take-off point. In the air the remaining time is only missing while it climbs
                if (!motors || !IsStill(sample, current.Ground)) still = null;
                else if (still is null || Math.Abs(sample.Height!.Value - still.Height!.Value) > 0.5 || sample.Position!.Value.DistanceTo(still.Position!.Value) > 3) still = sample;
                landed |= still is not null && sample.Time - still.Time >= 30;
                if (!landed) landedAt = null;
                else landedAt ??= sample.Time;
                if (landed && sample.Time - landedAt > 60) Close();
            }
            if (current is null && IsAirborne(sample))
            {
                // Without samples on the ground the take-off point is unknown
                current = new Flight { Ground = ground.TakeLast(60).ToList() };
                flights.Add(current);
                ground = [];
            }
            if (current is not null)
            {
                current.Landed = landed;
                if (!landed) current.LastAirborne = current.Samples.Count;
                current.Samples.Add(sample);
            }
            // Low far away is no take-off point
            if (!IsAirborne(sample) && (current is null || landed)) ground.Add(sample);
        }
        return flights;

        void Close()
        {
            if (current is not null)
            {
                current.Samples.RemoveRange(current.LastAirborne + 1, current.Samples.Count - current.LastAirborne - 1);
                current.Ended = true;
            }
            current = null;
            landedAt = null;
            stood = 0;
            motors = false;
            still = null;
        }
    }

    private static double? DistanceFromStart(Sample sample, IReadOnlyList<Sample> ground) => sample.HomeDistance
        ?? (sample.Position is { } here && ground.LastOrDefault(item => item.Position is not null)?.Position is { } start ? here.DistanceTo(start) : null);

    private static bool IsStill(Sample sample, IReadOnlyList<Sample> ground) =>
        sample is { Remaining: null, Height: not null, Position: not null, Percent: >= 15 } && DistanceFromStart(sample, ground) > 100;

    private static bool IsNear(Sample sample, IReadOnlyList<Sample> ground) => DistanceFromStart(sample, ground) <= 100;

    /// <summary>
    /// Take-off point or null. The candidates are compared with the distance the drone reports itself, after a gap in the
    /// reception they can be far away from the real point.
    /// </summary>
    public static Vec? FindHome(IReadOnlyList<Sample> ground, IReadOnlyList<Sample> flight)
    {
        var located = flight.Where(sample => sample.Position is not null).ToList();
        if (located.Count == 0) return null;
        var start = ground.LastOrDefault(sample => sample.Position is not null)?.Position;
        var candidates = new List<Vec>();
        if (start is { } point) candidates.Add(point);
        candidates.Add(located[0].Position!.Value);
        var known = located.Where(sample => sample.HomeDistance is not null).ToList();
        if (known.Count == 0) return start;
        var closest = known.MinBy(sample => sample.HomeDistance)!;
        if (closest.HomeDistance < 10) candidates.Add(closest.Position!.Value);
        (double Error, Vec Point)? best = null;
        foreach (var candidate in candidates)
        {
            var error = Statistics.Median(known.Select(sample => Math.Abs(sample.Position!.Value.DistanceTo(candidate) - sample.HomeDistance!.Value)))!.Value;
            if (best is null || error < best.Value.Error - 5) best = (error, candidate);
        }
        if (best!.Value.Error > 30) return null;
        var home = best.Value.Point;
        // DJI sets the home point anew with every take-off, also after a landing somewhere else: the newest samples decide
        bool Off(Sample sample) => Math.Abs(sample.Position!.Value.DistanceTo(home) - sample.HomeDistance!.Value) > 30;
        var from = known.Count;
        while (from > 0 && Off(known[from - 1])) from--;
        if (known.Count - from < 3 || known[^1].Time - known[from].Time < 10) return home;
        var since = known[from..];
        foreach (var candidate in new[] { since[0], since.MinBy(sample => sample.HomeDistance)! })
        {
            // It can only have taken off there if it was low. A distance of 0 high in the air is a wrong value
            var error = Statistics.Median(since.Select(sample => Math.Abs(sample.Position!.Value.DistanceTo(candidate.Position!.Value) - sample.HomeDistance!.Value)));
            if (candidate is { HomeDistance: < 10, Height: null or <= 5 } && error <= 30) return candidate.Position;
        }
        // Which one is right is unknown: the longer way counts. Null: only the reported distance is known
        return since[^1].HomeDistance > since[^1].Position!.Value.DistanceTo(home) ? null : home;
    }
}
