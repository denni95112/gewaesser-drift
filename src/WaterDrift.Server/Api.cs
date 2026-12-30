using System.Reflection;
using FlightTime.Core;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Authentication.Cookies;
using WaterDrift.Core;

namespace WaterDrift.Server;

/// <summary>Is this the demo with made-up drones?</summary>
public sealed record Mode(bool IsDemo);

public sealed record PasswordBody(string? Password, string? Old);
public sealed record MeasureBody(string? Drone);
public sealed record DrawBody(string? Mission);
/// <summary>Measured from the bank: metres in a minute to this direction, degrees.</summary>
public sealed record ManualBody(double? MetresPerMinute, double? Towards);
public sealed record ConnectionBody(string? UavBosUrl, string? UavBosKey);
public sealed record OptionsBody(double? Floor, double? ReturnHeight, double? MinHeadwind, bool? ColdFloor, double? MaxDistance, string? Leitstelle, string? UnitName);

/// <summary>Everything can be missing, whatever is wrong is told.</summary>
/// <param name="Id">Search that was open in the form, null for a new one.</param>
public sealed record SearchBody(long? Id, long? Version, double[]? Place, double? Radius, double? Earliest, double? Latest, string? What, bool? WentUnder, string? Flow, bool? IsSheltered, bool? IsBarrierClosed,
    double? WindSpeed, double? WindFrom, double[]? Pilot, string? Aircraft, double? Battery, bool? IsTimeEntered);

/// <summary>Something the user can correct.</summary>
public class InputException(string message) : Exception(message);

/// <summary>Somebody else was faster.</summary>
public sealed class ConflictException(string message) : InputException(message);

public static class Api
{
    public static readonly string Version = typeof(Api).Assembly.GetCustomAttribute<AssemblyInformationalVersionAttribute>()!.InformationalVersion.Split('+')[0];

    /// <summary>Why the program must not be stopped right now, null if it may.</summary>
    private static string? Busy(Database database) => database.First("SELECT COUNT(*) FROM search WHERE ended_at IS NULL", row => row.GetInt64(0)) == 0 ? null : "Es läuft eine Suche. Beende sie, bevor du aktualisierst.";

    public static void Map(WebApplication app)
    {
        var open = app.MapGroup("/api");
        open.MapGet("/session", (HttpContext context, Login login, Mode mode, Updates updates) =>
            new { version = Version, demo = mode.IsDemo, setUp = login.IsSetUp || mode.IsDemo, loggedIn = context.User.Identity?.IsAuthenticated == true, hasUpdate = !mode.IsDemo && context.User.Identity?.IsAuthenticated == true && updates.HasNew });
        open.MapPost("/setup", async (PasswordBody body, Login login, HttpContext context) =>
        {
            if (login.IsSetUp) throw new InputException("Es gibt schon ein Passwort. Melde dich damit an.");
            login.SetPassword(NewPassword(body.Password));
            await login.SignIn(context);
        });
        open.MapPost("/login", async (PasswordBody body, Login login, HttpContext context) =>
        {
            if (login.Check(context.Connection.RemoteIpAddress?.ToString() ?? "", body.Password ?? "") is { } problem) throw new InputException(problem);
            await login.SignIn(context);
        });
        open.MapPost("/logout", (HttpContext context) => context.SignOutAsync(CookieAuthenticationDefaults.AuthenticationScheme));

        open.MapGet("/beschaeftigt", (HttpContext context, Database database) => Updates.Busy(context, Busy(database)));

        var api = app.MapGroup("/api").RequireAuthorization();
        MapSearch(api);
        MapSettings(api);
        api.MapGet("/update", (Updates updates) => Results.Json(updates.View, Json.Options));
        // The restart takes a minute: never in the middle of an operation
        api.MapPost("/update", (UpdateBody body, Updates updates, Database database) => updates.Ask(body.Action, Busy(database)));
        api.MapFallback("{**path}", () => Results.Json(new { error = "Diese Abfrage gibt es nicht." }, statusCode: 404));
    }

    private static double Between(double? value, double lowest, double highest, string name) =>
        value >= lowest && value <= highest ? value.Value : throw new InputException($"{name}: Der Wert muss zwischen {DriftWords.Number(lowest)} und {DriftWords.Number(highest)} liegen.");

    private static string NewPassword(string? password) => password is { Length: >= 8 } ? password : throw new InputException("Das Passwort braucht mindestens 8 Zeichen.");

    private static GeoPoint Place(double[]? place, string name) =>
        place is [>= 52.5 and <= 54.5, >= 6 and <= 9] ? new(place[0], place[1]) : throw new InputException($"{name}: Tippe einen Ort in Ostfriesland auf der Karte an.");

    // ---- Search ----
    private static void MapSearch(RouteGroupBuilder api)
    {
        api.MapGet("/options", (Clock clock) => new
        {
            now = clock.Now,
            objects = DriftObject.All.Select(item => new { item.Id, item.Name, item.IsPerson }), flows = CanalFlow.All.Select(flow => new { flow.Id, flow.Name }),
            aircraft = Aircraft.All.Select(type => new { type.Id, type.Name }), source = Waterways.EastFrisia.Source
        });
        api.MapGet("/waters", (double south, double west, double north, double east) =>
        {
            // Lines of the map section, so that everybody sees where the program knows a canal
            var (a, b) = (Waterways.ToMetres(new(south, west)), Waterways.ToMetres(new(north, east)));
            if (b.X - a.X > 40000 || b.Y - a.Y > 40000) return [];
            return Waterways.EastFrisia.Reaches.Where(reach => reach.Line.Any(point => point.X >= a.X && point.X <= b.X && point.Y >= a.Y && point.Y <= b.Y))
                .Select(reach => new { reach.IsTidal, line = reach.Line.Select(Waterways.ToPlace).Select(place => new[] { Math.Round(place.Latitude, 5), Math.Round(place.Longitude, 5) }) }).ToArray<object>();
        });
        api.MapGet("/search", async (SearchService search, Drawer drawer) => Results.Json(await search.View() is { } view ? view with { Drawing = drawer.View } : null, Json.Options));
        api.MapGet("/missions", async (IUavBos uavBos, CancellationToken stop) =>
        {
            if (!uavBos.IsConfigured) throw new InputException("UAV-BOS ist noch nicht eingetragen.");
            try
            {
                return await uavBos.Missions(stop);
            }
            catch (ServiceException error)
            {
                throw new InputException(error.Status == 403 ? "Dem Key fehlt das Recht missions:read." : $"{error.Message}.");
            }
        });
        // Also without a search: an old area can still stand there
        api.MapGet("/drawing", (Drawer drawer) => Results.Json(drawer.View));
        api.MapPut("/drawing", async (DrawBody body, Drawer drawer, CancellationToken stop) =>
        {
            try
            {
                await drawer.Start(body.Mission ?? "", stop);
            }
            catch (ServiceException error)
            {
                throw new InputException($"{error.Message}.");
            }
        });
        api.MapDelete("/drawing", (Drawer drawer) => drawer.Stop());
        api.MapPut("/search", (SearchBody body, SearchService search, Clock clock) =>
        {
            var latest = body.Latest ?? throw new InputException("Trage ein, wann die Person oder der Gegenstand zuletzt gesehen wurde.");
            var earliest = body.Earliest ?? latest;
            if (latest > clock.Now + 90) throw new InputException("Die Uhrzeit liegt in der Zukunft.");
            if (earliest > latest) throw new InputException("Die früheste Uhrzeit liegt nach der spätesten.");
            if (clock.Now - earliest > 30 * 86400) throw new InputException("Die Sichtung ist über einen Monat her. Dafür ist das Programm nicht gemacht.");
            if (body.WindFrom is not null && body.WindSpeed is null) throw new InputException("Eigener Wind: Trage zur Richtung auch die Stärke in m/s ein.");
            search.Set(new()
            {
                Place = Place(body.Place, "Letzte Position"), Radius = Between(body.Radius ?? 50, 5, 3000, "Genauigkeit in Metern"), Earliest = earliest, Latest = Math.Min(latest, clock.Now),
                What = DriftObject.ById(body.What)?.Id ?? throw new InputException("Wähle, wer oder was gesucht wird."), WentUnder = body.WentUnder, Flow = CanalFlow.ById(body.Flow).Id, IsSheltered = body.IsSheltered == true, IsBarrierClosed = body.IsBarrierClosed == true,
                WindSpeed = body.WindSpeed is null ? null : Between(body.WindSpeed, 0, 40, "Wind in m/s"), WindFrom = body.WindFrom is null ? null : Between(body.WindFrom, 0, 360, "Windrichtung"),
                Pilot = body.Pilot is null ? null : Place(body.Pilot, "Startplatz"), Aircraft = Aircraft.ById(body.Aircraft ?? "M30T")?.Id ?? throw new InputException("Diesen Drohnentyp gibt es nicht."),
                Battery = Between(body.Battery ?? 95, 10, 100, "Akku in Prozent")
            }, body.Id, body.Version, body.IsTimeEntered != false);
        });
        api.MapDelete("/search", (SearchService search) => search.End());
        api.MapPost("/search/reopen", (SearchService search) => search.Reopen());

        api.MapGet("/drones", (DroneService drones, IUavBos uavBos) => new { list = drones.Views(), problem = uavBos.IsConfigured ? drones.Problem : "UAV-BOS ist noch nicht eingetragen." });
        api.MapPost("/measure/start", (MeasureBody body, DroneService drones) => drones.StartMeasuring(body.Drone ?? ""));
        api.MapPost("/measure/finish", (DroneService drones, SearchService search) => search.Add(drones.Finish()));
        api.MapPost("/measure/cancel", (DroneService drones) => drones.StopMeasuring());
        api.MapPost("/measure/manual", async (ManualBody body, SearchService search) =>
        {
            var speed = Between(body.MetresPerMinute, 0, 200, "Meter in der Minute") / 60;
            var towards = Between(body.Towards, 0, 360, "Richtung") * Math.PI / 180;
            await search.AddFromBank(new Vec(Math.Sin(towards), Math.Cos(towards)) * speed);
        });
        api.MapDelete("/measure", (SearchService search) => search.RemoveMeasurement());
    }

    // ---- Settings ----
    private static string Address(string text, string name)
    {
        var address = text.Trim().TrimEnd('/');
        if (address == "") return "";
        if (!address.Contains("://")) address = "https://" + address;
        return Uri.TryCreate(address, UriKind.Absolute, out var uri) && uri.Scheme is "https" or "http" && uri.UserInfo == "" && uri.Query == "" ? address : throw new InputException($"{name}: Das ist keine gültige Adresse.");
    }

    private static string Short(string? text, int length) => text?.Trim() is { } value ? value[..Math.Min(length, value.Length)] : "";

    private static void MapSettings(RouteGroupBuilder api)
    {
        // The key is only shown as "entered"
        api.MapGet("/settings", (SettingsStore settings) => new
        {
            settings.Current.UavBosUrl, hasUavBosKey = settings.Current.UavBosKey != "", settings.Current.Flight, settings.Current.MaxDistance, settings.Current.Leitstelle, settings.Current.UnitName
        });
        api.MapPut("/settings", (OptionsBody body, SettingsStore settings) =>
        {
            settings.Update(current => current with
            {
                Flight = current.Flight with
                {
                    Floor = body.Floor is null ? current.Flight.Floor : Between(body.Floor, FlightSettings.LowestFloor, 60, "Mindestakku"),
                    ReturnHeight = body.ReturnHeight is null ? current.Flight.ReturnHeight : Between(body.ReturnHeight, 20, 500, "Rückkehrhöhe"),
                    MinHeadwind = body.MinHeadwind is null ? current.Flight.MinHeadwind : Between(body.MinHeadwind, 5, 15, "Gegenwind"),
                    ColdFloor = body.ColdFloor ?? current.Flight.ColdFloor
                },
                MaxDistance = body.MaxDistance switch { null => current.MaxDistance, 0 => null, var metres => Between(metres, 100, 20000, "Entfernung vom Piloten") }, // 0 = no limit
                Leitstelle = body.Leitstelle is null ? current.Leitstelle : Short(body.Leitstelle, 80), UnitName = body.UnitName is null ? current.UnitName : Short(body.UnitName, 80)
            });
        });
        api.MapPut("/connection", (ConnectionBody body, SettingsStore settings, Mode mode) =>
        {
            if (mode.IsDemo) throw new InputException("In der Vorführung lassen sich keine Verbindungen eintragen.");
            settings.Update(current =>
            {
                var url = body.UavBosUrl is null ? current.UavBosUrl : System.Text.RegularExpressions.Regex.Replace(Address(body.UavBosUrl, "UAV-BOS"), "/(v1|docs)$", "");
                // The key is never sent to another address than the one for which it was entered
                if (url != "" && url != current.UavBosUrl && current.UavBosKey != "" && string.IsNullOrWhiteSpace(body.UavBosKey)) throw new InputException("Die Adresse ist neu. Trage auch den Key noch einmal ein.");
                return current with { UavBosUrl = url, UavBosKey = !string.IsNullOrWhiteSpace(body.UavBosKey) ? body.UavBosKey.Trim() : url == current.UavBosUrl ? current.UavBosKey : "" };
            });
        });
        api.MapPost("/connection/test", async (IUavBos uavBos, CancellationToken stop) =>
        {
            if (!uavBos.IsConfigured) throw new InputException("Trage Adresse und Key ein.");
            try
            {
                var drones = await uavBos.Drones(stop);
                foreach (var drone in drones.Take(1)) await uavBos.Latest(drone.Id, stop);
                return new { ok = drones.Count > 0, text = drones.Count > 0 ? $"Verbunden, {drones.Count} Drohnen: {string.Join(", ", drones.Select(drone => drone.Name))}." : "Verbunden, aber es kommen keine Drohnen. Prüfe die Rechte des Keys." };
            }
            catch (ServiceException error)
            {
                return new { ok = false, text = error.Status switch { 401 => "UAV-BOS nimmt den Key nicht an.", 403 => "Dem Key fehlt ein Recht: devices:read und telemetry:read.", _ => $"{error.Message}." } };
            }
        });
        api.MapPut("/password", async (PasswordBody body, Login login, HttpContext context, Mode mode) =>
        {
            if (mode.IsDemo) throw new InputException("In der Vorführung gibt es kein Passwort.");
            if (login.Check(context.Connection.RemoteIpAddress?.ToString() ?? "", body.Old ?? "") is { } problem) throw new InputException($"Bisheriges Passwort: {problem}");
            login.SetPassword(NewPassword(body.Password));
            await login.SignIn(context);
        });
    }
}
