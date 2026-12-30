using System.Globalization;
using FlightTime.Core;

namespace WaterDrift.Core;

/// <summary>What the crew reads.</summary>
/// <param name="Details">What to do.</param>
/// <param name="Basis">With what it was calculated.</param>
/// <param name="Warnings">Shown above everything else.</param>
public sealed record Report(string Title, string Value, IReadOnlyList<string> Details, IReadOnlyList<string> Basis, IReadOnlyList<string> Warnings)
{
    /// <summary>Only for whoever sits in front of the page, not for the control centre.</summary>
    public IReadOnlyList<string> Hints { get; init; } = [];
    /// <summary>Where it is, for everybody without the map.</summary>
    public IReadOnlyList<string> Where { get; init; } = [];
}

/// <summary>Why there is no result on the river.</summary>
public enum RiverProblem { NoTide, Barrier, TooLong, Surge }

/// <summary>A flight plan with what was assumed for it.</summary>
/// <param name="IsPlaceKnown">False: nobody has entered a place to take off, it is calculated from the last known place.</param>
public sealed record PlannedFlight(FlightPlan Plan, string Aircraft, double Battery, bool IsPlaceKnown);

public static class DriftWords
{
    private static readonly CultureInfo German = Create();
    private static readonly string[] Directions = ["Norden", "Nordosten", "Osten", "Südosten", "Süden", "Südwesten", "Westen", "Nordwesten"];
    private static readonly string[] From = ["Nord", "Nordost", "Ost", "Südost", "Süd", "Südwest", "West", "Nordwest"];

    private static CultureInfo Create()
    {
        var culture = (CultureInfo)CultureInfo.InvariantCulture.Clone();
        culture.NumberFormat.NumberDecimalSeparator = ",";
        culture.NumberFormat.NumberGroupSeparator = ".";
        return culture;
    }

    public static string Number(double value, int digits = 0) => value.ToString("N" + digits, German);

    /// <summary>Metres rounded so that nobody takes them for exact.</summary>
    public static string Length(double metres) => metres < 950 ? $"{Number(Math.Max(1, Math.Round(metres / 50)) * 50)} m" : $"{Number(metres / 1000, 1)} km";

    private static int Sector(Vec direction) => (int)Math.Round(Math.Atan2(direction.X, direction.Y) * 4 / Math.PI + 8) % 8;

    /// <summary>"nach Norden"</summary>
    public static string Towards(Vec direction) => Directions[Sector(direction)];

    /// <summary>"Nordost" for a wind that blows to the south-west.</summary>
    public static string WindFrom(Vec wind) => From[Sector(wind * -1)];

    public static string Shore(Vec direction) => $"{From[Sector(direction)]}ufer";

    private static string Kind(StructureKind kind) => kind switch { StructureKind.Lock => "Schleuse", StructureKind.Weir => "Wehr", StructureKind.Siel => "Siel", StructureKind.Pump => "Schöpfwerk", _ => "Durchlass" };

    /// <summary>Names of the map, without anything in brackets and never without the kind.</summary>
    public static string NameOf(Structure structure)
    {
        var name = structure.Name.Split('(')[0].Trim();
        var kind = Kind(structure.Kind);
        if (name == "") return kind;
        return new[] { "schleuse", "wehr", "siel", "schöpfwerk", "pumpwerk", "tor", "kammer" }.Any(word => name.Contains(word, StringComparison.OrdinalIgnoreCase)) ? name : $"{kind} {name}";
    }

    private static string List(IEnumerable<string> parts) => parts.ToList() switch { [] => "", [var one] => one, var list => $"{string.Join(", ", list.SkipLast(1))} und {list[^1]}" };

    /// <summary>"53° 19,3′ N, 7° 0,4′ O"</summary>
    public static string Position(Vec metres) => Waterways.ToPlace(metres) is var place ? $"{Degrees(place.Latitude)} N, {Degrees(place.Longitude)} O" : "";
    private static string Degrees(double value) => Math.Round(value * 600) / 10 is var minutes ? $"{(int)(minutes / 60)}° {Number(minutes - (int)(minutes / 60) * 60, 1)}′" : "";

    /// <summary>The corners of an area. More is not needed to find it on another map.</summary>
    private static string Box(string name, IEnumerable<Vec> points)
    {
        var places = points.Select(Waterways.ToPlace).ToList();
        return places.Count == 0 ? "" : $"{name}: zwischen {Degrees(places.Min(place => place.Latitude))} und {Degrees(places.Max(place => place.Latitude))} Nord, {Degrees(places.Min(place => place.Longitude))} und {Degrees(places.Max(place => place.Longitude))} Ost.";
    }

    private static IEnumerable<Vec> Points(IEnumerable<Stretch> stretches) => stretches.SelectMany(stretch => stretch.Reach.Part(stretch.From, stretch.To));

    private const string UnclearTide = "Unklar, ob die Person noch schwimmt: Drohne ins markierte Gebiet, Boot mit Sonar oder Taucher an die letzte Stelle.";
    private const string Unclear = "Unklar, ob die Person noch schwimmt: Die letzte Stelle zuerst und gründlich absuchen. Die Drohne sieht nur, was an der Oberfläche ist.";

    private static string WindText(SurfaceWind wind) => wind switch
    {
        { Direction: null } => $"{(wind.Typed is null ? "Wind unbekannt" : "Windrichtung unbekannt")}. Gerechnet mit {(wind.Typed is null ? "bis zu " : "")}{Number(wind.Speed)} m/s in jede Richtung.",
        { Hours: null or { Count: 0 }, Direction: { } typed } => $"Wind {Number(typed.Length)} m/s aus {WindFrom(typed)}, von euch eingetragen.",
        { Direction: { } mean } => (mean.Length < 1 ? "Wind: im Mittel fast still, seit der letzten Sichtung." : $"Wind {Number(mean.Length)} m/s aus {WindFrom(mean)}, im Mittel seit der letzten Sichtung.")
            // With a wind that has turned the mean says little
            + (wind.Hours is { Count: > 1 } hours && (hours[^1] - mean).Length > 2 ? hours[^1].Length < 1 ? " Zuletzt fast still." : $" Zuletzt {Number(hours[^1].Length)} m/s aus {WindFrom(hours[^1])}." : "")
            + (wind.HasGaps ? $" Die Vorhersage deckt nicht die ganze Zeit ab, für die Lücke sind bis zu {Number(SurfaceWind.Unknown)} m/s in jede Richtung gerechnet." : "")
    };

    // ---- Canal ----
    public static Report Describe(LastSeen seen, CanalResult result, SurfaceWind wind, Measurement? measured, PlannedFlight? flight, SearchCamera camera, double now, string leitstelle)
    {
        var first = result.Stretches.Where(stretch => stretch.Zone == Zone.First).OrderBy(stretch => stretch.Distance).ToList();
        var then = result.Length(Zone.Then);
        var details = new List<string>();
        var names = first.Concat(result.Stretches.OrderBy(stretch => stretch.Distance)).Select(stretch => stretch.Reach.Name).Where(name => name != "").Distinct().Take(1).ToList();
        var length = first.Sum(stretch => stretch.Length);
        var minutes = first.Sum(stretch => stretch.Length * camera.Passes(stretch.Reach.Width)) / SearchCamera.Speed / 60;
        var title = $"Zuerst {Length(length)} absuchen";
        var value = $"{(names.Count > 0 ? names[0] : "Kanal ohne Namen")}, {(flight?.Plan.IsPossible == false ? "kein sicherer Flug" : $"etwa {Number(Math.Max(1, Math.Ceiling(minutes)))} min Flugzeit")}";
        if (seen.What.IsPerson && seen.WentUnder == true) (title, value) = (LastPlace, $"Taucher oder Sonar. Für die Drohne: {Length(length)} {value}");

        // To which side it is longer
        var start = result.Start[0].Place;
        var weight = first.Aggregate(Vec.Zero, (sum, stretch) => sum + (stretch.Reach.At((stretch.From + stretch.To) / 2) - start) * stretch.Length);
        var centre = length > 0 ? weight * (1 / length) : Vec.Zero;
        details.Add(centre.Length > Math.Max(30, length * 0.08)
            ? $"Von der letzten Stelle aus, mehr nach {Towards(centre)}."
            : "Von der letzten Stelle aus in beide Richtungen gleich weit.");

        var banked = first.Where(stretch => stretch.Bank != Bank.Both).Sum(stretch => stretch.Length);
        if (wind.Direction is not { } w) details.Add("Beide Ufer: Der Wind ist nicht bekannt.");
        else if (banked > length / 2) details.Add($"Zuerst das {Shore(wind.Each.Last())}: Dorthin drückt der Wind.");
        else details.Add(w.Length < 1.5 ? "Beide Ufer: Es ist fast windstill." : "Beide Ufer: Der Wind weht eher längs als quer.");

        if (then > 100) details.Add($"Danach insgesamt {Length(then)} in alle Richtungen.{(result.Openings.Any(opening => opening.IsReached) ? "" : $" Weiter weg als {Length(result.Stretches.Where(stretch => stretch.Zone == Zone.Then).Max(stretch => stretch.Distance + stretch.Length))} kann es auch im schnellsten Fall nicht sein.")}");
        var ends = result.Ends.Where(end => end.Structure.Kind != StructureKind.Culvert).DistinctBy(end => NameOf(end.Structure)).Take(3).ToList();
        if (ends.Count > 0) details.Add($"{(result.Openings.Count == 0 && !result.GoesOn ? "Weiter als bis hier treibt nichts" : "Hier ist Schluss")}: {List(ends.Select(end => $"{NameOf(end.Structure)} ({Length(end.Distance)})"))}.");
        if (result.GoesOn) details.Add($"{(ends.Count > 0 ? "In anderer Richtung geht das Wasser" : "Das Wasser geht")} noch weiter, als die Karte zeigt.");
        details.Add("Kurven, Schilf, Brücken, Boote und Schleusentore genau ansehen, dort bleibt das meiste hängen.");
        if (flight is not null) details.AddRange(Describe(flight));

        var basis = new List<string>();
        basis.Add(WindText(wind));
        var isMeasured = measured is not null && measured.Weight(now) > 0 && measured.From.DistanceTo(seen.Place) <= Measurement.Reach;
        basis.Add(isMeasured
            ? $"Drift vor Ort gemessen, {(now - measured!.End < 90 ? "gerade eben" : $"vor {Number((now - measured.End) / 60)} min")}: {Number(measured.Velocity.Length * 60)} m in der Minute nach {Towards(measured.Velocity)}."
            : seen.Flow.Id == "unknown" ? "Strömung unbekannt, darum in beide Richtungen gerechnet. Eine Messung vor Ort macht das Gebiet kleiner." : $"Strömung: {seen.Flow.Name}. In beide Richtungen gerechnet.");
        if (measured is not null && !isMeasured) basis.Add(measured.Weight(now) > 0 ? "Die Driftmessung liegt zu weit weg und zählt hier nicht." : "Die Driftmessung ist über zwei Stunden alt und zählt nicht mehr.");
        basis.Add($"Zeit: „zuerst“ so weit, wie es bis jetzt gewöhnlich treibt. „Danach“ der schnellste Fall in den nächsten 30 Minuten, gerechnet ab der frühesten Uhrzeit.");
        if (seen.IsSheltered) basis.Add("Bäume oder Häuser halten einen Teil des Windes ab.");
        if (first.Any(stretch => !stretch.Reach.IsMeasured)) basis.Add("Die Breite des Kanals ist hier nur angenommen.");
        return new(title, value, details, basis, Warnings(seen, result, now, leitstelle))
        {
            Where = [Box("Zuerst absuchen", Points(first)), Box("Ganzes Gebiet", Points(result.Stretches.Where(stretch => stretch.Zone != Zone.Rest)))]
        };
    }

    private static List<string> Warnings(LastSeen seen, CanalResult result, double now, string leitstelle)
    {
        var warnings = new List<string>();
        foreach (var opening in result.Openings.Where(opening => opening.IsReached || opening.Distance < 1000))
            warnings.Add($"Offen zur {(opening.River is "Leda" or "Jümme" or "Ems" ? opening.River : "Tide")} ({Length(opening.Distance)}): {(opening.IsReached ? "Dort kann es schon hinausgetrieben sein" : "Im schnellsten Fall treibt es bald hinaus")}. {Centres(leitstelle)} informieren und auch dort suchen, mit der Stelle an der Mündung als letzter Position.");
        if (seen.What.IsPerson && seen.WentUnder == true)
            warnings.Add("Untergegangen: Im Süßwasser sinken die meisten an der letzten Stelle. Die markierte Strecke gilt nur, wenn die Person doch an der Oberfläche treibt.");
        else if (seen.What.IsPerson && seen.WentUnder is null && seen.What.Id != "lifejacket")
            warnings.Add(Unclear);
        var pull = result.Ends.Concat(result.Beside).OrderBy(end => end.Distance).Where(end => end.Structure.Kind is StructureKind.Siel or StructureKind.Pump && end.Distance < 1500 + result.Length(Zone.First)).DistinctBy(end => NameOf(end.Structure)).ToList();
        if (pull.Count > 0) warnings.Add($"{List(pull.Select(end => NameOf(end.Structure)))}: Läuft die Anlage, zieht sie an. Boote und Taucher halten Abstand, beim Betreiber nachfragen.");
        if (now - seen.Earliest > 86400) warnings.Add("Die letzte Sichtung ist über einen Tag her. Die Rechnung sagt dann kaum noch etwas, sucht den ganzen Abschnitt ab.");
        return warnings;
    }

    /// <param name="isArea">Squares and shores: metres would mean nothing, so the part of the work is told.</param>
    private static IEnumerable<string> Describe(PlannedFlight flight, bool isArea = false)
    {
        static string Part(double share) => share >= 0.995 ? "alles" : share < 0.005 ? "nichts" : $"{Number(Math.Clamp(Math.Round(share * 20) * 5, 5, 95))} %";
        var plan = flight.Plan;
        var own = plan.Places[0];
        var from = $"{(flight.IsPlaceKnown ? "Von eurem Startplatz" : "Bei Start an der letzten Stelle (angenommen)")}, {flight.Aircraft}, Akku {Number(flight.Battery)} %";
        yield return own.Metres > 0
            ? $"{from}: {(isArea ? $"vom Gebiet „zuerst“ {Part(own.Share)} erreichbar, höchstens {Length(own.Farthest)} weit weg" : $"{Length(own.Metres)} erreichbar")}, {(own.Batteries == 1 ? "1 Akkuladung" : $"{own.Batteries} Akkuladungen")}. Landung mit mindestens {Number(plan.Reserve)} %{(plan.WindKnown ? "" : ", Wind unbekannt und darum hoch angenommen")}."
            : plan.Limit switch
            {
                RangeLimit.Wind => $"{from}: kein Flug. In Flughöhe ist zu viel Wind für die Suche oder einen sicheren Heimweg.",
                RangeLimit.Distance => $"{from}: zu weit weg.",
                _ => $"{from}: Der Akku reicht nicht."
            };
        if (own.Outer is < 0.995 and var outer) yield return $"Vom Gebiet „danach“ {(outer < 0.005 ? "ist nichts" : $"sind nur {Part(outer)}")} in Reichweite dieses Startplatzes.";
        if (plan.Places.Count > 1) yield return $"Danach umsetzen: {string.Join(", ", plan.Places.Skip(1).Select((place, i) => $"{i + 2}. {(place.Road == "" ? "Brücke" : place.Road)} ({(isArea ? Part(place.Share) : Length(place.Metres))})"))}.";
        if (isArea ? plan.MissedShare >= 0.005 : plan.Missed > 100) yield return $"Nicht erreichbar: {(isArea ? $"{Part(plan.MissedShare)} vom Gebiet „zuerst“" : Length(plan.Missed))}. Dort vom Ufer oder vom Boot aus suchen.";
    }

    // ---- Tidal Ems ----
    private const string LastPlace = "Zuerst die letzte Stelle absuchen";
    /// <summary>The first line on every tidal water. In the text for the control centre it has no place.</summary>
    public static string Informed(string leitstelle) => $"{Centres(leitstelle)} informiert? Ihr Suchgebiet gilt immer.";
    private static string Centres(string leitstelle) => $"Leitstelle ({(leitstelle == "" ? "112" : leitstelle)}) und Seenotleitung Bremen (0421 53687-0)";

    /// <summary>More than this is no area for a drone any more, square metres: it needs eight hours for it. Reached after two to three hours.</summary>
    public const double MostArea = 8e6;

    private static string Area(double metres) => $"{Number(Math.Max(0.1, metres / 1e6), metres < 10e6 ? 1 : 0)} km²";
    private static string Floats(LastSeen seen) => seen.What.IsPerson ? "Wenn die Person an der Oberfläche treibt und die Angaben stimmen," : "Wenn die Angaben stimmen,";
    private static string TenCases(double share) => $"{Number(Math.Clamp(Math.Round(share * 10), 1, 10))} von 10 Fällen";

    /// <param name="flight">Null: no place to take off is known, or the area is too large.</param>
    /// <param name="timeOfDay">Writes a time as "14:05".</param>
    public static Report Describe(LastSeen seen, TidalResult result, SurfaceWind wind, Measurement? measured, PlannedFlight? flight, SearchCamera camera, double now, double until, Func<double, string> timeOfDay, string leitstelle)
    {
        var first = result.River.Stretches.Where(stretch => stretch.Zone == Zone.First).ToList();
        var length = first.Sum(stretch => stretch.Length);
        double Along(Func<Shore, bool> which) => result.Shores.Where(which).Sum(shore => shore.Length);
        var shore = Along(strip => strip.Zone == Zone.First);
        var isOpen = !result.IsRiver;
        var isTooLarge = result.FirstArea > MostArea;
        var isUnder = seen.WentUnder == true && seen.What.IsPerson;
        var it = seen.What.IsPerson ? "sie" : "es";
        var minutes = (first.Sum(stretch => stretch.Length * camera.Passes(stretch.Reach.Width)) + result.FirstArea / (camera.ImageWidth * 0.8) + shore) / SearchCamera.Speed / 60;
        static string Names(IEnumerable<Stretch> stretches) => List(stretches.GroupBy(stretch => stretch.Reach.Name is "" or "Eems / Ems" or "Emder Vaarwater / Emder Fahrwasser" or "Ems Nebenarm Bingumer Sand" ? "Ems" : stretch.Reach.Name).OrderByDescending(group => group.Sum(stretch => stretch.Length)).Select(group => group.Key));
        // Everything that belongs to a zone, never only a part of it
        string Parts(double river, double along, double area, IEnumerable<Stretch> stretches)
        {
            var parts = new List<string>();
            if (river > 0) parts.Add($"{Length(river)} {Names(stretches)}");
            if (along > 0) parts.Add($"{Length(along)} Ufer");
            if (area > 0) parts.Add(parts.Count > 0 ? $"{Area(area)} Wasser" : Area(area));
            return List(parts);
        }
        var work = Parts(length, shore, result.FirstArea, first);
        var isGone = result.Left >= 0.5 || work == "";
        var whole = Parts(result.River.Length(Zone.First) + result.River.Length(Zone.Then), Along(_ => true), result.WholeArea, result.River.Stretches);
        var span = $"{timeOfDay(now)} bis {timeOfDay(until)} Uhr";
        var place = isOpen ? Waterways.ToPlace(result.Centre) switch { { Latitude: > OpenWater.North } => "Bei den Inseln, gilt", { Longitude: > 7.04, Latitude: < 53.322 } => "Dollard, gilt", _ => "Emsmündung, gilt" } : "Gilt";
        var speed = result.Velocity.Length;
        var turns = double.IsNaN(result.Turns) ? "" : $" Dreht gegen {timeOfDay(result.Turns)} Uhr.";
        // On open water the direction says nothing about ebb and flood: around Borkum the flood runs to the south-west at first
        var water = speed < 0.2 && result.Turns - now < 1800 ? "Das Wasser steht gerade fast, die Strömung dreht."
            : speed < 0.05 ? $"Das Wasser steht gerade fast.{turns}"
            : $"{(isOpen ? "" : result.IsEbb ? "Ebbe: " : "Flut: ")}Das Wasser läuft {(speed < 0.2 ? "schwach " : "")}{(isOpen ? $"nach {Towards(result.Velocity)}" : result.IsEbb ? "zur See" : "flussauf")}, etwa {Number(speed * 3.6, 1)} km in der Stunde.{turns}";
        // The wind can carry it somewhere else than the water
        if (result.Drift is not { } own) water += $" Wohin {it} mit dem Wind treibt, ist unklar. Das Gebiet deckt die Möglichkeiten ab.";
        else if (own.DistanceTo(result.Velocity) > Math.Max(0.1, speed * 0.2))
            water += own.Length < 0.1 ? $" Mit dem Wind bleibt {it} fast auf der Stelle."
                : $" Mit dem Wind treibt {it} {(isOpen ? $"nach {Towards(own)}" : own.X * result.Velocity.X + own.Y * result.Velocity.Y >= 0 == result.IsEbb ? "zur See" : "flussauf")}, etwa {Number(own.Length * 3.6, 1)} km in der Stunde.";
        var details = new List<string> { water };
        // Two places, if what stays ashore lies somewhere else than what drifts on
        var isApart = result.Stranded is { } stranded && (stranded.Water != result.Drifting.Water || Math.Abs((stranded.Kilometre ?? 0) - (result.Drifting.Kilometre ?? 0)) > 1.5);
        if (isApart) details.Add($"Bleibt {it} am Ufer hängen: am ehesten {In(result.Stranded!)}. Treibt {it} weiter: {In(result.Drifting)}.");
        else if (!isOpen) details.Add($"Am wahrscheinlichsten {In(result.Drifting)}.");
        var tenths = (int)Math.Floor(result.Share * 10 + 0.15);
        details.Add(isUnder ? $"Das markierte Gebiet hat {whole}."
            : whole == "" ? "Im Rechengebiet des Programms ist kaum noch etwas zu erwarten, darum zeigt es kein Gebiet." : tenths < 1 ? $"Im markierten Gebiet liegt {it} nur noch in den wenigsten Fällen."
            : $"{Floats(seen)} liegt {it} {(tenths < 8 ? "nur " : "")}in {tenths} von 10 Fällen im markierten Gebiet: {whole}.");
        var hints = new List<string>();
        // No share of cases here: whether it stays ashore is an assumption, and the area holds for both
        if (result.Aground >= 0.05) details.Add($"Der Wind drückt {(seen.What.IsPerson ? "die Person" : "den Gegenstand")} ans Ufer, {(result.Bank is { } bank ? $"meist ans {Shore(bank)}" : "an beiden Seiten")}. Dort besonders genau nachsehen. Ob {it} hängen bleibt, weiß niemand, darum geht das Gebiet weiter.");
        if (isTooLarge) details.Add($"Schon das wahrscheinlichste Gebiet hat {Area(result.FirstArea)} Wasser. Eine Drohne braucht dafür {Number(Math.Ceiling(minutes / 60))} Stunden, bis dahin ist alles weitergetrieben.");
        else if (minutes > (until - now) / 60)
            hints.Add($"Das dauert länger, als das Gebiet gilt: {(shore > 0 ? "zuerst das markierte Ufer, dann " : "")}{(isApart ? $"am Ufer {In(result.Stranded!)} und " : "")}{(isOpen ? "in der Mitte des ausgefüllten Gebiets" : In(result.Drifting))} anfangen, weitere Drohnen und Boote anfordern. Das Gebiet aktualisiert sich alle fünf Minuten.");
        if (result.Shores.Count > 0) details.Add($"Der Wind drückt {(seen.What.IsPerson ? "die Person" : "den Gegenstand")} ans Ufer: Die markierten Uferstücke absuchen, auch trockengefallenes Watt davor. Ob {it} dort hängen bleibt, weiß niemand, darum gilt auch das {(result.FirstArea > 0 || result.WholeArea > 0 ? "Wasser" : "Ufer daneben")}.");
        else if (isOpen && work != "") details.Add("Ufer in der Nähe mit ansehen, auch trockengefallenes Watt.");
        if (!isOpen) details.Add("Beide Ufer, Buhnen, Schilf, Anleger und Hafeneinfahrten mit ansehen.");
        if (flight is not null) details.AddRange(Describe(flight, result.FirstArea > 0 || shore > 0));
        else if (!isTooLarge && work != "") hints.Add("Wähle unter „Angaben ändern“ einen Startplatz an Land, dann steht hier, ob die Drohne hinkommt.");

        if (result.Upstream.Count > 0) details.Add($"Am oberen Ende geht es weiter: {List(result.Upstream)}. Dort rechnet das Programm nicht, bitte mit absuchen.");
        var warnings = new List<string> { Informed(leitstelle) };
        if (seen.What.IsPerson && seen.WentUnder is null && seen.What.Id != "lifejacket") warnings.Add(UnclearTide);
        // Counted among those that drift on: mixed with the others the number would say nothing
        string Cases(double share) => result.Aground + result.Ashore >= 0.05 ? $"Treibt {it} weiter, ist {it} in {TenCases(share)}" : $"In {TenCases(share)} ist {it}";
        var adrift = result.Adrift;
        if (!isOpen && adrift.Open > 0.05) warnings.Add($"{Cases(adrift.Open)} schon in Dollard oder Emsmündung.");
        if (isOpen && adrift.River > 0.05) warnings.Add($"{Cases(adrift.River)} in der Ems bei Emden oder oberhalb.");
        if (adrift.Left > 0.05) warnings.Add($"{Cases(adrift.Left)} schon weit draußen auf See. Dort rechnet das Programm nicht.");
        if (adrift.Beyond > 0.05) warnings.Add($"{Cases(adrift.Beyond)} schon bei den Inseln oder vor der Küste. Dort ist die Strömung nur grob bekannt: Strände und Watt weiträumig absuchen lassen.");
        if (result.Apart is > 1500 and var apart) warnings.Add($"Die beiden Strömungsquellen liegen {Number(apart / 1000, 1)} km auseinander. Das Gebiet deckt beide ab und ist darum unsicherer als sonst.");
        if (isUnder) warnings.Add("Untergegangen: In der Strömung kann ein Körper am Grund wandern, darum auch rund um die letzte Stelle suchen. Das markierte Gebiet gilt nur, wenn die Person doch an der Oberfläche treibt.");
        var basis = new List<string>
        {
            WindText(wind),
            result.IsMeasured && measured is not null ? $"Drift vor Ort gemessen, {Ago(now - measured.End)}: {Number(measured.Velocity.Length * 3.6, 1)} km in der Stunde nach {Towards(measured.Velocity)}. Sie zählt für die Zeit um die Messung herum, nach zwei Stunden nur noch zu einem Drittel." : measured is null ? "Ohne Messung vor Ort. Eine Driftmessung macht das Gebiet deutlich kleiner."
                : "Die Driftmessung zählt hier nicht: zu weit weg, zu lange her oder in einem anderen Gewässer."
        };
        if (result.Kilometres is not null) basis.Add("Ems: Tidezeiten vom BSH, Geschwindigkeiten aus einem Flussmodell und einer Messung bei Jemgum. Oberwasser und Baggerungen sind nicht enthalten.");
        if (result.InRiver < 0.95) basis.Add(result.ForecastRun is null ? "Dollard und Emsmündung: nur der Gezeitenstromatlas des BSH, die aktuelle Vorhersage fehlt." : "Dollard und Emsmündung: Gezeitenstromatlas und Strömungsvorhersage des BSH, je zur Hälfte. Für das Watt im südlichen Dollard gibt es keine Messung.");
        if (result.Ashore + result.Aground > 0.05) basis.Add("Ufer: Wie viel wirklich hängen bleibt, hat niemand gemessen. Gerechnet sind beide Fälle, hängen geblieben und weitergetrieben. Das Gebiet stimmt für jeden davon.");
        if (result.IsRough) basis.Add("Für Leda, Jümme und ihre Seitengewässer gibt es keine veröffentlichte Strömungsmessung, das ist nur eine grobe Schätzung.");
        var time = flight?.Plan.IsPossible == false ? "kein sicherer Flug" : minutes > 90 ? $"rund {Number(Math.Round(minutes / 60))} Stunden Flugzeit" : $"etwa {Number(Math.Max(1, Math.Ceiling(minutes)))} min Flugzeit";
        var title = isGone ? "Wahrscheinlich schon auf See" : isTooLarge ? "Zu groß für eine Drohne" : $"Zuerst {work} absuchen";
        var value = isGone ? $"Seenotleitung führt die Suche{(work == "" ? "" : $". Hier noch {span}: {work}")}" : isTooLarge ? $"{place} {span}: {(result.Shores.Count > 0 ? "markierte Ufer absuchen, " : "")}Seenotleitung führt" : $"{place} {span}, {time}";
        if (isUnder) (title, value) = (LastPlace, $"Boot mit Sonar oder Taucher. Für die Drohne: {(isGone || isTooLarge ? $"{char.ToLowerInvariant(title[0])}{title[1..]}" : work)}, {(value.StartsWith("Gilt", StringComparison.Ordinal) ? $"g{value[1..]}" : value)}");
        IEnumerable<Vec> Everything(Func<Zone, bool> which) => Points(result.River.Stretches.Where(stretch => which(stretch.Zone))).Concat(result.Areas.Where(area => which(area.Zone)).SelectMany(area => area.Rings).SelectMany(ring => ring)).Concat(result.Shores.Where(strip => which(strip.Zone)).SelectMany(strip => strip.Line));
        var where = new List<string> { Box("Zuerst absuchen", Everything(zone => zone == Zone.First)), Box("Ganzes Gebiet", Everything(_ => true)) };
        if (result.Kilometres is { } ems) where.Add($"Ems-Kilometer {Number(ems.From)} bis {Number(ems.To)}.");
        where.AddRange(result.Shores.Where(strip => strip.Zone == Zone.First).OrderByDescending(strip => strip.Share).Take(4).Select(strip => $"Ufer: von {Position(strip.Line[0])} bis {Position(strip.Line[^1])}."));
        return new(title, value, details, basis, warnings) { Hints = hints, Where = [.. where.Where(line => line != "")] };
    }

    private static string In(Likely place) => place.Water switch
    {
        Likely.Ems => place.Kilometre < 0.5 ? "in der Ems oberhalb von Papenburg" : $"bei Ems-Kilometer {Number(place.Kilometre ?? 0)}",
        Likely.Dollard => "im Dollard",
        Likely.Islands => "bei den Inseln",
        var name => name.EndsWith("Tief", StringComparison.Ordinal) || name.EndsWith("kanal", StringComparison.Ordinal) ? $"im {name}" : $"in der {name}"
    };

    private static string Ago(double seconds) => seconds < 90 ? "gerade eben" : seconds < 5400 ? $"vor {Number(seconds / 60)} min" : $"vor {Number(seconds / 3600, 1)} Stunden";

    public static Report NoRiver(RiverProblem problem, string leitstelle) => new("Hier gilt die Rechnung nicht", $"{Centres(leitstelle)} informieren",
        [
            problem switch
            {
                RiverProblem.Barrier => "Oberhalb eines geschlossenen Sperrwerks gibt es keine gewöhnliche Tide. Ab der letzten Stelle in beide Richtungen suchen, flussab bis zum Sperrwerk.",
                RiverProblem.Surge => "Sturmflut: Die gewöhnlichen Strömungen gelten nicht, und das Emssperrwerk kann geschlossen sein. Keine Boote und Drohnen ohne Rücksprache mit der Einsatzleitung.",
                RiverProblem.TooLong => "Die früheste mögliche Uhrzeit ist über zwölf Stunden her. Danach kann es überall zwischen Papenburg und der See sein. Zuerst die Ufer absuchen.",
                _ => "Die Tidezeiten fehlen. Sie kommen vom BSH, sobald es eine Verbindung gibt."
            },
            "Die Richtung dreht mit der Tide. Ein Punkt oder Pfeil führt in die Irre."
        ], [], []);

    // ---- No calculation ----
    public static Report Tidal(string leitstelle) => new("Leitstelle und Seenotleitung informieren", "Tidegewässer: Hier rechnet das Programm noch nicht",
        [
            leitstelle == "" ? "Leitstelle: 112." : $"Leitstelle: {leitstelle}.",
            "Seenotleitung Bremen (MRCC): 0421 53687-0. Ihr Suchgebiet gilt immer.",
            "Die Richtung dreht mit der Tide. Ein Punkt oder Pfeil führt in die Irre.",
            "Zwischen Emden und Borkum rechnet das Programm. Die übrige Küste kommt später.",
            "In einem Hafen an Ems oder Dollard: zuerst das Becken absuchen. Für die Drift nach draußen die Hafeneinfahrt als letzte Stelle antippen."
        ], [], []);

    public static Report Future() => new("Uhrzeit der Sichtung prüfen", "Sie liegt in der Zukunft",
        ["Beim Eintragen ging die Uhr dieses Computers falsch, inzwischen ist sie gestellt.", "Trage unter „Angaben ändern“ neu ein, wann zuletzt gesehen wurde. Vorher rechnet das Programm nicht."], [], []);

    public static Report NoWater() => new("Hier ist kein bekannter Kanal", "Tippe näher an das Wasser",
        ["Kleine Gräben und Seen fehlen im Netz. Dort die ganze Wasserfläche absuchen, zuerst das Ufer, zu dem der Wind weht."], [], []);
}
