namespace WaterDrift.Core;

/// <summary>
/// Who or what is searched for. Shares of the wind in 10 m height. Measured on the open sea, so on a canal the fast value is
/// only the upper limit and no drift at all the lower one. Sources: docs/GRUNDLAGEN.md, section 3.
/// </summary>
/// <param name="Usual">Mean drift with the wind.</param>
/// <param name="Fast">Highest expected drift with the wind ...</param>
/// <param name="Spread">... plus this speed in m/s from a wind of 5 m/s on, less below.</param>
/// <param name="IsPerson">Can have gone under.</param>
public sealed record DriftObject(string Id, string Name, double Usual, double Fast, double Spread, bool IsPerson)
{
    public static readonly IReadOnlyList<DriftObject> All =
    [
        new("person", "Person, Zustand unbekannt", 0.0096, 0.0096, 0.12, true),
        new("lifejacket", "Person mit Rettungsweste", 0.0109, 0.016, 0.04, true),
        new("suit", "Person im Überlebens- oder Neoprenanzug", 0.0171, 0.0187, 0.05, true),
        new("motionless", "Regungslose Person an der Oberfläche", 0.0226, 0.0226, 0.04, true),
        // Paddle boards 4 to 16 % depending on the posture, an open rubber raft 5 to 7 %
        new("board", "Brett, Luftmatratze oder Schlauchboot", 0.08, 0.16, 0, false),
        new("kayak", "Kajak oder Kanu", 0.03, 0.045, 0.05, false),
        new("boat", "Kleines offenes Boot", 0.033, 0.055, 0.05, false),
        new("ship", "Motor- oder Segelboot", 0.035, 0.065, 0.05, false)
    ];

    public static DriftObject? ById(string? id) => All.FirstOrDefault(item => item.Id == id);
}

/// <summary>What moves the water of a canal. The direction is not known, both count.</summary>
/// <param name="Usual">m/s</param>
/// <param name="Fast">m/s</param>
public sealed record CanalFlow(string Id, string Name, double Usual, double Fast)
{
    // Ems-Jade-Kanal: mean 0.04 m/s, a wet month 0.13 m/s, strongest reverse flow 0.21 m/s; near a running siel or pump 0.2 to 0.55 m/s
    public static readonly IReadOnlyList<CanalFlow> All =
    [
        new("unknown", "Weiß ich nicht", 0.04, 0.25),
        new("calm", "Wasser steht fast", 0.03, 0.12),
        new("rain", "Viel Regen, Wasser läuft sichtbar", 0.10, 0.25),
        new("pumping", "Siel oder Schöpfwerk läuft", 0.30, 0.55)
    ];

    public static CanalFlow ById(string? id) => All.FirstOrDefault(flow => flow.Id == id) ?? All[0];
}
