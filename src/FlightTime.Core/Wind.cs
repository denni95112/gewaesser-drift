namespace FlightTime.Core;

public static class Air
{
    public const double Standard = 1.225;

    /// <summary>Density in kg/m³.</summary>
    public static double Density(double celsius, double hectopascal = 1013.25) => hectopascal * 100 / (287.05 * (celsius + 273.15));
}

/// <summary>
/// Wind at flight height. Vectors point to where the air moves. The first one is the place of the drone, the others are
/// neighbouring places, heights and the next hour: the worst one counts.
/// </summary>
public sealed record Wind(IReadOnlyList<Vec> Vectors, double AgeHours, double? Temperature = null, double? Pressure = null)
{
    /// <summary>Speed in m/s and the direction it comes from, as in every forecast.</summary>
    public static Vec Vector(double speed, double fromDegrees)
    {
        var angle = fromDegrees * Math.PI / 180;
        return new(-speed * Math.Sin(angle), -speed * Math.Cos(angle));
    }

    /// <summary>Direction the wind comes from, 0 to 360 degrees.</summary>
    public static double DirectionFrom(Vec wind) => (Math.Atan2(-wind.X, -wind.Y) * 180 / Math.PI + 360) % 360;
}

/// <summary>Values of one place for every hour. Time = seconds since 1970.</summary>
public sealed record ForecastPoint(
    IReadOnlyList<double> Time, IReadOnlyList<double?> Temperature, IReadOnlyList<double?> Pressure,
    IReadOnlyList<double?> Speed80, IReadOnlyList<double?> From80,
    IReadOnlyList<double?> Speed120, IReadOnlyList<double?> From120,
    IReadOnlyList<double?> Speed180, IReadOnlyList<double?> From180);

/// <param name="Run">Start of the model run, seconds since 1970. The age counts from here.</param>
public sealed record Forecast(double Run, IReadOnlyList<ForecastPoint> Points)
{
    private readonly Dictionary<(int, bool), Hour> hours = [];

    private sealed record Hour(IReadOnlyList<Vec> Vectors, double Gap, double? Temperature, double? Pressure);

    /// <summary>All places and heights count, now and in an hour. Null if there is no value at all.</summary>
    public Wind? At(double time, double returnHeight = 100)
    {
        if (Points.Count == 0) return null;
        var high = returnHeight > 120;
        var times = Points[0].Time;
        var i = times.Count - 1;
        while (i > 0 && times[i] > time) i--;
        Hour? hour;
        lock (hours)
        {
            if (!hours.TryGetValue((i, high), out hour)) hours[(i, high)] = hour = Read(i, high);
        }
        if (hour.Vectors.Count == 0) return null;
        var age = Math.Max(hour.Gap, Math.Max((time - Run) / 3600, (time - times[^1]) / 3600));
        return new(hour.Vectors, age, hour.Temperature, hour.Pressure);
    }

    private Hour Read(int i, bool high)
    {
        var last = Points[0].Time.Count - 1;
        // An hour without values: the nearest one that has some, and it counts as older
        var k = i;
        while (k > 0 && Vectors(k, high).Count == 0) k--;
        if (Vectors(k, high).Count == 0) for (k = i; k < last && Vectors(k, high).Count == 0;) k++;
        var point = Points[0];
        return new(Vectors(k, high), Math.Abs(point.Time[i] - point.Time[k]) / 3600,
            Value(point.Temperature, i) ?? Value(point.Temperature, k), Value(point.Pressure, k));
    }

    private List<Vec> Vectors(int i, bool high)
    {
        var vectors = new List<Vec>();
        var next = Math.Min(Points[0].Time.Count - 1, i + 1);
        foreach (var point in Points)
        {
            Add(point.Speed80, point.From80);
            Add(point.Speed120, point.From120);
            if (high) Add(point.Speed180, point.From180);
        }
        return vectors;

        void Add(IReadOnlyList<double?> speed, IReadOnlyList<double?> from)
        {
            foreach (var k in new[] { i, next })
                if (Value(speed, k) is { } s && Value(from, k) is { } f) vectors.Add(Wind.Vector(s, f));
        }
    }

    private static double? Value(IReadOnlyList<double?> values, int i) =>
        i < values.Count && values[i] is { } value && double.IsFinite(value) ? value : null;
}
