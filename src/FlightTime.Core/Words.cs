using System.Globalization;

namespace FlightTime.Core;

public enum Level
{
    Grey,
    Normal,
    Warning,
    Alarm
}

/// <summary>What the crew reads. Every state is told in words, the colour only comes on top.</summary>
public sealed record Statement(Level Level, string Title, string Value, IReadOnlyList<string> Details);

public static class Words
{
    private const string Locked = "Dieser Typ ist gesperrt. Kein Alarm heißt nicht, dass der Heimweg reicht.";

    /// <param name="locked">
    /// The calculation of this type was wrong once. Nothing calming is shown until somebody has found the reason, alarms stay.
    /// </param>
    public static Statement Describe(FlightStatus? status, bool locked = false)
    {
        var statement = Tell(status, locked);
        if (!locked || status is null || statement.Level == Level.Alarm) return statement;
        var details = new List<string>();
        if (status.State != FlightState.Unknown) details.Add(BatteryText(status));
        if (status.Age > 10) details.Add(AgeText(status));
        details.Add("Ein früherer Heimflug hat mehr verbraucht als gerechnet. Die Ursache wird unter „Auswertung“ eingetragen.");
        details.Add(Locked);
        return new(Level.Grey, "Für diesen Typ gesperrt", "Es gilt die Umkehrkarte", details);
    }

    private static Statement Tell(FlightStatus? status, bool locked)
    {
        var details = new List<string>();
        if (status is null || status.State == FlightState.Unknown)
        {
            details.Add(status is null || status.Percent <= 0 ? "Noch keine Messwerte." : "Der Startpunkt ist nicht bekannt.");
            return new(Level.Grey, "Keine Aussage möglich", "", details);
        }
        // A locked type gets no numbers of the calculation, only measured ones
        var arrival = locked && status.State != FlightState.Home ? null : status.Arrival;
        var home = arrival is null || double.IsInfinity(arrival.Value) ? "" : $"Zuhause noch {Percent(arrival.Value)}";
        details.Add(BatteryText(status));
        if (locked) details.Add(Locked);
        if (status.Age > 10) details.Add(AgeText(status));

        if (status.State == FlightState.Failure)
        {
            details.Insert(0, status.PairGap > 0 ? $"Die beiden Akkus liegen {Number(status.PairGap)} Punkte auseinander." : $"Die Anzeige ist in wenigen Sekunden um {Number(status.Drop)} Punkte gefallen.");
            return new(Level.Alarm, "Akku-Ausfall möglich", "Sofort landen", details);
        }
        if (status.State == FlightState.Home)
        {
            if (status.Arrival is not { } measured) return new(Level.Normal, "Heimflug", "Verbrauch wird gemessen", details);
            var value = $"Ankunft mit etwa {Percent(measured)}";
            if (measured < 0) return new(Level.Alarm, "Heimflug: Akku reicht voraussichtlich nicht", value, details);
            return measured < status.Floor ? new(Level.Warning, "Heimflug: knapp", value, details) : new(Level.Normal, "Heimflug", value, details);
        }
        details.Add($"{(status.WindKnown ? "Heimweg" : "Wind unbekannt,")} mit {Number(status.Headwind ?? 0)} m/s Gegenwind gerechnet");
        if (status.MeasuredWind is { } air) details.Add($"Wind laut Drohne {Number(air.Length)} m/s aus {Direction(Wind.DirectionFrom(air))}");
        if (status.HomeNeed is { } need) details.Add($"Rückflug laut Drohne {Number(need)} % Akku");
        var cold = status.ColdPoints > 0 ? $" (davon {Number(status.ColdPoints)} {(status.TemperatureKnown ? "wegen Kälte" : "weil die Temperatur unbekannt ist")})" : "";
        details.Add($"Mindestakku {Number(status.Floor)} %{cold}");
        if (status.Consumption > 1.15) details.Add($"Verbrauch {Number((status.Consumption - 1) * 100)} % höher als üblich");
        switch (status.State)
        {
            case FlightState.Red:
                return new(Level.Alarm, "Jetzt umkehren", home, details);
            case FlightState.NoReturn:
                details.Insert(0, "Zu viel Gegenwind für den Heimweg.");
                return new(Level.Alarm, "Jetzt umkehren", "Kein sicherer Rückweg", details);
            case FlightState.NoData:
                return new(status.TurnBack ? Level.Alarm : Level.Grey, $"Keine Daten seit {Number(status.Age)} s", status.TurnBack ? "Im Zweifel umkehren" : "", details);
            case FlightState.Near:
                return new(Level.Normal, "Landereserve erreicht", home, details);
            case FlightState.Yellow:
                return new(Level.Warning, $"Bald umkehren, {Minutes(status.TurnIn ?? 0)}", home, details);
            default:
                var action = status.TurnDistance <= FlightSettings.NearHome ? "Landen" : "Umkehren";
                return new(Level.Normal, $"{action} {(status.TurnIn is { } seconds ? Minutes(seconds) : "in über 30 min")}", home, details);
        }
    }

    private static string BatteryText(FlightStatus status) =>
        $"Akku {Number(status.Percent)} %{(status.Distance is { } metres ? $", {Distance(metres)} vom Startpunkt" : "")}";

    private static string AgeText(FlightStatus status) => $"Daten {Number(status.Age)} s alt";

    public static string Distance(double metres) =>
        metres < 1000 ? $"{Number(Math.Floor(metres / 10 + 0.5) * 10)} m" : $"{Number(metres / 1000, 1)} km";

    /// <summary>Always rounded to the careful side, never a negative number.</summary>
    public static string Percent(double percent) => percent < 0 ? "unter 0 %" : $"{Number(Math.Floor(percent))} %";

    private static string Minutes(double seconds) => seconds < 60 ? "in weniger als 1 min" : $"in etwa {Number(Math.Floor(seconds / 60))} min";

    /// <summary>With a comma and without the language data of the operating system, which a small server may not have.</summary>
    public static string Number(double value, int digits = 0) => value.ToString($"F{digits}", CultureInfo.InvariantCulture).Replace('.', ',');

    private static readonly string[] Directions = ["Nord", "Nordost", "Ost", "Südost", "Süd", "Südwest", "West", "Nordwest"];

    public static string Direction(double degrees) => Directions[(int)Math.Floor(degrees / 45 + 0.5) % 8];

    /// <summary>Before the take-off the wind is the most useful thing to know.</summary>
    public static IReadOnlyList<string> DescribeWind(Wind? wind, Aircraft type)
    {
        if (wind is null) return ["Keine Windvorhersage. Gerechnet wird mit 10 m/s Gegenwind auf dem Heimweg."];
        var speed = wind.Vectors[0].Length;
        var from = Wind.DirectionFrom(wind.Vectors[0]);
        var lines = new List<string> { $"Wind in Flughöhe: {Number(speed)} m/s aus {Direction(from)}." };
        var ratio = Way.AgainstWithRatio(type, speed);
        if (speed > 12) lines.Add("Das liegt über der Windgrenze von DJI (12 m/s).");
        else if (ratio is null) lines.Add("Gegen diesen Wind gibt es keinen sicheren Rückweg.");
        else if (ratio > 1.2) lines.Add($"Hinflug nach {Direction((from + 180) % 360)} = Rückenwind. Der Heimweg kostet dann etwa {Number(ratio.Value, 1)}-mal so viel Akku wie der Hinweg.");
        return lines;
    }
}
