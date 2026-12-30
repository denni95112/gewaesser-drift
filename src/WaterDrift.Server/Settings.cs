using FlightTime.Core;

namespace WaterDrift.Server;

/// <summary>Everything that is entered on the settings page. Password and key never leave the server again.</summary>
public sealed record Settings
{
    public string PasswordHash { get; init; } = "";
    public string UavBosUrl { get; init; } = "";
    public string UavBosKey { get; init; } = "";
    /// <summary>For the way home, the same values as in the flight time program.</summary>
    public FlightSettings Flight { get; init; } = new();
    /// <summary>Farthest distance from the pilot that the unit allows, metres. Null: only the battery decides.</summary>
    public double? MaxDistance { get; init; }
    /// <summary>Name and number, shown first on all tidal waters.</summary>
    public string Leitstelle { get; init; } = "";
    public string UnitName { get; init; } = "";
}

public sealed class SettingsStore(Database database)
{
    private readonly Lock gate = new();
    private volatile Settings current = Json.Read<Settings>(database.First("SELECT value FROM setting WHERE name = 'settings'", row => row.GetString(0))) ?? new();

    public Settings Current => current;

    public Settings Update(Func<Settings, Settings> change)
    {
        lock (gate)
        {
            var after = change(current);
            database.Execute("INSERT OR REPLACE INTO setting (name, value) VALUES ('settings', @0)", Json.Write(after));
            return current = after;
        }
    }
}
