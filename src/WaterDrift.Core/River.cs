using FlightTime.Core;

namespace WaterDrift.Core;

/// <summary>High or low water at a gauge.</summary>
/// <param name="Time">Seconds since 1970.</param>
/// <param name="Level">Centimetres above the zero of the gauge, null if only the time is known.</param>
public readonly record struct TideEvent(double Time, bool IsHigh, double? Level)
{
    /// <summary>The highest that any forecast expects, or what was measured. Null: only the usual tide is known, without the weather.</summary>
    public double? Highest { get; init; }
}

/// <summary>A gauge with its high and low waters, the oldest first.</summary>
/// <param name="MeanRange">Mean difference between high and low water, centimetres.</param>
/// <param name="MeanHigh">Mean high water, centimetres above the zero of the gauge.</param>
public sealed record TideGauge(string Name, double Kilometre, double? MeanRange, IReadOnlyList<TideEvent> Events, double? MeanHigh = null)
{
    /// <summary>Official limit of a storm surge on this coast: so many centimetres above the mean high water.</summary>
    private const double Surge = 150;

    /// <summary>Is there a storm surge at any time in this span? The high waters just before and after count, too.</summary>
    public bool HasSurge(double from, double to) => MeanHigh is { } mean && Events.Any(tide => tide.IsHigh && Math.Max(tide.Highest ?? 0, tide.Level ?? 0) >= mean + Surge && tide.Time > from - 6 * 3600 && tide.Time < to + 6 * 3600);
}

/// <summary>
/// Current at the surface of the tidal Ems from Papenburg to Emden. Peak speeds per kilometre from a river model (Herrling et
/// al. 2014), shape and surface factor from the measurement at Jemgum in 2014. Kilometres of the waterway, they grow towards
/// the sea. See docs/GRUNDLAGEN.md, section 1.
/// </summary>
public static class TidalRiver
{
    /// <summary>After low water the river still runs out for a while, after high water hardly.</summary>
    private const double LagLow = 0.75 * 3600;
    private const double LagHigh = 0;
    /// <summary>
    /// Lasting error of the speed, m/s, standard deviation. At Jemgum 90 % of the errors were below 1.5 km after 1 h and 4.4 km
    /// after 3 h with the simpler shape; the better one still waits for a second measurement.
    /// </summary>
    public const double SpeedError = 0.25;
    /// <summary>
    /// Towards Emden the sources do not agree. The river model says 1.4 m/s for the ebb, three kilometres west of the harbour
    /// 0.9 to 1.0 were measured in August 2018, and the flood fits. So the value in the table lies between them, with a larger error.
    /// </summary>
    public static double Error(double km) => SpeedError + 0.12 * Math.Clamp((km - 33) / 7, 0, 1);
    /// <summary>Longest gap between two events, otherwise one is missing.</summary>
    private const double LongestPhase = 10.5 * 3600;
    /// <summary>So far from the last gauge its tide still counts, kilometres.</summary>
    private const double Farthest = 14;

    // Kilometre, peak of flood and ebb, depth averaged
    private static readonly (double Km, double Flood, double Ebb)[] Peaks =
        [(-10, 0.8, 1.0), (0.4, 0.55, 0.9), (6.85, 1.1, 0.9), (14.8, 1.5, 1.0), (24.7, 1.4, 1.0), (35.3, 1.4, 1.4), (40.5, 1.35, 1.2), (50.9, 1.2, 1.2)];

    private static double Between(double km, Func<(double Km, double Flood, double Ebb), double> value)
    {
        if (km <= Peaks[0].Km) return value(Peaks[0]);
        for (var i = 1; i < Peaks.Length; i++)
            if (km <= Peaks[i].Km) return value(Peaks[i - 1]) + (value(Peaks[i]) - value(Peaks[i - 1])) * (km - Peaks[i - 1].Km) / (Peaks[i].Km - Peaks[i - 1].Km);
        return value(Peaks[^1]);
    }

    /// <summary>Highest speed at the surface, m/s.</summary>
    public static double Peak(double km, bool isEbb)
    {
        // The river is layered: the surface runs ahead of the mean, most on the ebb. In the wide estuary hardly
        var share = Math.Clamp((40.5 - km) / 10.5, 0, 1);
        return isEbb ? Between(km, peak => peak.Ebb) * (1.05 + 0.40 * share) : Between(km, peak => peak.Flood) * (1 - 0.15 * share);
    }

    /// <summary>Part of the peak at this part of the phase, 0 to 1. Not a sine: the ebb rises slowly and stays, the flood comes early and fades.</summary>
    public static double Shape(double part, bool isEbb) => Math.Clamp(isEbb ? Math.Min(part / 0.4, (1 - part) / 0.06) : Math.Min(part / 0.2, (1 - part) / 0.75 + 0.1), 0, 1);

    /// <summary>When the current turns, from the events of one gauge.</summary>
    /// <returns>Null: no event is known around this time.</returns>
    public static (bool IsEbb, double Part, double Turns, double Range)? PhaseAt(TideGauge gauge, double time)
    {
        for (var i = 1; i < gauge.Events.Count; i++)
        {
            var (a, b) = (gauge.Events[i - 1], gauge.Events[i]);
            var (from, to) = (a.Time + Lag(a), b.Time + Lag(b));
            if (time < from || time >= to) continue;
            if (a.IsHigh == b.IsHigh || to - from > LongestPhase) return null;
            var range = a.Level is { } x && b.Level is { } y && gauge.MeanRange is > 0 and var mean ? Math.Clamp(Math.Abs(x - y) / mean, 0.7, 1.35) : 1;
            return (a.IsHigh, (time - from) / (to - from), to, range);
        }
        return null;

        static double Lag(TideEvent tide) => tide.IsHigh ? LagHigh : LagLow;
    }

    /// <summary>Speed at the surface towards the sea, negative on the flood. The gauges on both sides count by their distance.</summary>
    /// <returns>Null: the tide is not known.</returns>
    public static double? Speed(IReadOnlyList<TideGauge> gauges, double km, double time)
    {
        double sum = 0, weights = 0;
        foreach (var (gauge, weight) in Around(gauges, km))
        {
            if (weight <= 0 || PhaseAt(gauge, time) is not { } phase) continue;
            sum += weight * (phase.IsEbb ? 1 : -1) * Peak(km, phase.IsEbb) * Shape(phase.Part, phase.IsEbb) * phase.Range;
            weights += weight;
        }
        return weights > 0 ? sum / weights : null;
    }

    private static IEnumerable<(TideGauge Gauge, double Weight)> Around(IReadOnlyList<TideGauge> gauges, double km)
    {
        var sorted = gauges.OrderBy(gauge => gauge.Kilometre).ToList();
        var above = sorted.LastOrDefault(gauge => gauge.Kilometre <= km);
        var below = sorted.FirstOrDefault(gauge => gauge.Kilometre > km);
        // One gauge alone says nothing about a place far away: at Papenburg low water is more than two hours after Emden
        if (above is null || below is null) return (above ?? below) is { } one && Math.Abs(one.Kilometre - km) <= Farthest ? [(one, 1)] : [];
        if (below.Kilometre - above.Kilometre > 2 * Farthest) return Math.Abs(above.Kilometre - km) <= Farthest / 2 ? [(above, 1)] : Math.Abs(below.Kilometre - km) <= Farthest / 2 ? [(below, 1)] : [];
        var part = (km - above.Kilometre) / (below.Kilometre - above.Kilometre);
        return [(above, 1 - part), (below, part)];
    }

    /// <summary>Next time at which the current turns here, seconds since 1970, and what it is now.</summary>
    public static (bool IsEbb, double Turns)? Next(IReadOnlyList<TideGauge> gauges, double km, double time)
    {
        if (Speed(gauges, km, time) is not { } now) return null;
        var isEbb = now >= 0;
        for (var t = time; t < time + LongestPhase; t += 120)
            if (Speed(gauges, km, t) is { } speed && speed >= 0 != isEbb) return (isEbb, t);
        return (isEbb, double.NaN);
    }
}
