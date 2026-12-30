using System.Text.Json.Serialization;

namespace FlightTime.Core;

/// <summary>Metres or metres per second: X to the east, Y to the north.</summary>
public readonly record struct Vec(double X, double Y)
{
    public static readonly Vec Zero = new(0, 0);
    [JsonIgnore]
    public double Length => Hypot(X, Y);
    public static Vec operator +(Vec a, Vec b) => new(a.X + b.X, a.Y + b.Y);
    public static Vec operator -(Vec a, Vec b) => new(a.X - b.X, a.Y - b.Y);
    public static Vec operator *(Vec a, double factor) => new(a.X * factor, a.Y * factor);
    public double DistanceTo(Vec other) => (this - other).Length;

    /// <summary>Clockwise by these degrees.</summary>
    public Vec Turned(double degrees)
    {
        var (sin, cos) = Math.SinCos(degrees * Math.PI / 180);
        return new(X * cos + Y * sin, Y * cos - X * sin);
    }

    /// <summary>Direction as a vector of length 1.</summary>
    public Vec Unit() => this * (1 / Length);

    public static double Hypot(double a, double b) => Math.Sqrt(a * a + b * b);
}

/// <summary>Latitude and longitude in degrees.</summary>
public readonly record struct GeoPoint(double Latitude, double Longitude)
{
    private const double EarthRadius = 6371000;
    private const double Rad = Math.PI / 180;

    /// <summary>Metres from a reference point.</summary>
    public Vec From(GeoPoint reference) => new(
        (Longitude - reference.Longitude) * Rad * Math.Cos(reference.Latitude * Rad) * EarthRadius,
        (Latitude - reference.Latitude) * Rad * EarthRadius);

    /// <summary>The point that lies these metres away.</summary>
    public GeoPoint Move(Vec metres) => new(
        Latitude + metres.Y / Rad / EarthRadius,
        Longitude + metres.X / Rad / EarthRadius / Math.Cos(Latitude * Rad));
}

public static class Statistics
{
    public static double? Median(IEnumerable<double> values)
    {
        var sorted = values.ToArray();
        if (sorted.Length == 0) return null;
        Array.Sort(sorted);
        var middle = sorted.Length / 2;
        return sorted.Length % 2 == 1 ? sorted[middle] : (sorted[middle - 1] + sorted[middle]) / 2;
    }

    /// <summary>One decimal, null for a value that does not exist.</summary>
    internal static double? Rounded(double? value) =>
        value is { } v && double.IsFinite(v) ? Math.Floor(v * 10 + 0.5) / 10 : null;
}
