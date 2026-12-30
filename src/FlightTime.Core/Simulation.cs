namespace FlightTime.Core;

/// <summary>Random numbers, the same ones for the same seed on every machine.</summary>
public sealed class Dice(uint seed)
{
    private uint state = seed;

    public double Next()
    {
        unchecked
        {
            state += 0x6D2B79F5;
            var t = state;
            t = (t ^ (t >> 15)) * (t | 1);
            t ^= t + (t ^ (t >> 7)) * (t | 61);
            return (t ^ (t >> 14)) / 4294967296.0;
        }
    }

    public double Normal() => Math.Sqrt(-2 * Math.Log(1 - Next())) * Math.Cos(2 * Math.PI * Next());
}

/// <summary>What the simulated drone shall do for the next two seconds. Without a target it hovers.</summary>
public readonly record struct Order(Vec? To = null, double Speed = 15, bool Land = false);

public readonly record struct SimulationState(double Time, double Percent, Vec Position, double Height, double Distance);

public sealed record Stop(Vec To, double Speed = 15, double Hold = 0);

public sealed record SimulationOptions(Aircraft Type)
{
    /// <summary>Battery at take-off.</summary>
    public double Percent { get; init; } = 97;
    public double Height { get; init; } = 60;
    /// <summary>The real wind.</summary>
    public Vec Wind { get; init; }
    /// <summary>Factor of this battery.</summary>
    public double Consumption { get; init; } = 1;
    /// <summary>Real speed with the longest range, m/s.</summary>
    public double? BestSpeed { get; init; }
    public uint Seed { get; init; } = 1;
    public double Start { get; init; } = 1000000;
}

/// <param name="Landed">False: the battery was empty in the air.</param>
public sealed record SimulatedFlight(List<Sample> Samples, bool Landed, double Percent, double Distance);

/// <summary>
/// Made-up flights for tests, for the demo and for training. Nothing in here comes from a real flight. The telemetry looks
/// like the one from UAV-BOS.
/// </summary>
public static class Simulation
{
    /// <param name="plan">Asked every two seconds.</param>
    public static SimulatedFlight Fly(SimulationOptions options, Func<SimulationState, Order> plan)
    {
        const double dt = 2;
        var type = options.BestSpeed is { } best ? options.Type with { BestSpeed = best } : options.Type;
        var dice = new Dice(options.Seed);
        var points = type.ToPoints(options.Percent);
        var position = Vec.Zero;
        double height = 0;
        var rate = type.Hover;
        var landing = false;
        var samples = new List<Sample>();
        for (double t = 0; t < 7200; t += dt)
        {
            var percent = type.ToPercent(points);
            samples.Add(new(
                options.Start + t, Math.Max(0, Whole(percent)), height > 2 ? Math.Max(1, Whole(60 * percent / (rate * type.WeightAt(percent)))) : null,
                position, Whole(height * 10) / 10, Whole(position.Length * 10) / 10));
            if (percent <= 0) return new(samples, false, 0, position.Length);
            if (t < 30) continue; // on the ground before take-off
            if (landing && height <= 0)
            {
                if (samples.Count > 15 && samples[^15].Height == 0) break;
                continue;
            }
            var ground = Vec.Zero;
            double climb = 0;
            if (!landing && height < options.Height && t < 30 + options.Height / 4)
            {
                climb = 4;
            }
            else
            {
                var order = landing ? new Order(Land: true) : plan(new(t - 30, percent, position, height, position.Length));
                if (order.Land)
                {
                    landing = true;
                    climb = height > 5 ? -3 : -0.5;
                }
                if (order.To is { } to && to.DistanceTo(position) is > 1 and var d)
                {
                    var u = (to - position) * (1 / d);
                    var along = u.X * options.Wind.X + u.Y * options.Wind.Y;
                    var across = u.X * options.Wind.Y - u.Y * options.Wind.X;
                    // The drone holds the speed over ground as long as its speed through the air allows it
                    var possible = Math.Sqrt(Math.Max(0, type.Fast * type.Fast - across * across)) + along;
                    ground = u * Math.Min(order.Speed, Math.Min(possible, d / dt));
                }
            }
            var now = type.Hover * options.Consumption * type.Power((ground - options.Wind).Length) * (1 + 0.08 * Math.Max(0, climb)) * (1 + 0.03 * dice.Normal());
            points -= now * dt / 60;
            rate += (now - rate) * dt / 12; // the reported remaining time follows with a delay
            position += ground * dt;
            height = Math.Max(0, height + climb * dt);
        }
        return new(samples, true, type.ToPercent(points), position.Length);
    }

    /// <summary>Flies along points, then home and lands.</summary>
    public static Func<SimulationState, Order> Route(IReadOnlyList<Stop> stops, double homeSpeed = 15)
    {
        var index = 0;
        double? until = null;
        return state =>
        {
            if (index >= stops.Count) return state.Distance < 5 ? new(Land: true) : new(Vec.Zero, homeSpeed);
            var stop = stops[index];
            if (stop.To.DistanceTo(state.Position) > 5) return new(stop.To, stop.Speed);
            until ??= state.Time + stop.Hold;
            if (state.Time < until) return new();
            until = null;
            index++;
            return new();
        };
    }

    private static double Whole(double value) => Math.Floor(value + 0.5);
}

/// <summary>Disturbances of the reception.</summary>
public static class Faults
{
    /// <summary>No data for some time, afterwards the lost samples arrive in one burst.</summary>
    public static List<Sample> Gap(IReadOnlyList<Sample> samples, double from, double seconds)
    {
        var begin = samples[0].Time + from;
        var lost = samples.Where(sample => sample.Time >= begin && sample.Time < begin + seconds);
        var rest = samples.Where(sample => sample.Time < begin || sample.Time >= begin + seconds);
        return rest.Concat(lost.Where((_, i) => i % 5 == 0).Select((sample, i) => sample with { Time = begin + seconds + 0.3 + i * 0.01 })).OrderBy(sample => sample.Time).ToList();
    }

    /// <summary>One battery of the pair fails.</summary>
    public static List<Sample> Battery(IReadOnlyList<Sample> samples, double from, double factor = 0.5) =>
        samples.Select(sample => sample.Time < samples[0].Time + from ? sample : sample with { Percent = Math.Floor(sample.Percent!.Value * factor + 0.5) }).ToList();
}

/// <summary>A flight for the demo.</summary>
/// <param name="Wind">The truth: speed in m/s and direction it comes from.</param>
/// <param name="Forecast">What the display knows, null = the truth.</param>
public sealed record Scenario(
    string Id, string Title, Aircraft Type, double Percent, (double Speed, double From) Wind, IReadOnlyList<Stop> Stops,
    (double Speed, double From)? Forecast = null, Func<IReadOnlyList<Sample>, List<Sample>>? Fault = null)
{
    public static readonly IReadOnlyList<Scenario> All =
    [
        new("tailwind", "M30T: mit Rückenwind hinaus, zu spät umgekehrt", Aircraft.M30T, 88, (8, 300), [new(new(4800 * Math.Sin(2.1), 4800 * Math.Cos(2.1)), 16, 60)]),
        new("upwind", "M30T: zuerst gegen den Wind", Aircraft.M30T, 95, (8, 300), [new(new(-1900, 1100), 12, 240)]),
        new("search", "M4T: Suche in der Nähe, wenig Wind", Aircraft.M4T, 99, (3, 90),
            [new(new(600, 100)), new(new(600, 500)), new(new(-200, 500)), new(new(-200, 800)), new(new(600, 800)), new(new(600, 1100)), new(new(-200, 1100), Hold: 120)]),
        new("crosswind", "M300: Seitenwind, Kontrolle in 3 km Entfernung", Aircraft.M300, 97, (9, 0), [new(new(3000, 0), 12, 180)]),
        new("wrong", "M30T: Vorhersage sagt Windstille, es weht mit 8 m/s", Aircraft.M30T, 88, (8, 300), [new(new(3400 * Math.Sin(2.1), 3400 * Math.Cos(2.1)), 16, 20)], (0, 0)),
        new("gap", "M4T: Datenlücke von 70 Sekunden", Aircraft.M4T, 98, (5, 270), [new(new(2500, 0), 12, 60)], Fault: samples => Faults.Gap(samples, 190, 70)),
        new("battery", "M30T: ein Akku des Paares fällt aus", Aircraft.M30T, 96, (4, 200), [new(new(900, 900), Hold: 300)], Fault: samples => Faults.Battery(samples, 260))
    ];

    /// <summary>The wind the display knows.</summary>
    public Wind Known => new([Core.Wind.Vector((Forecast ?? Wind).Speed, (Forecast ?? Wind).From)], 2, 12);

    /// <param name="start">Time of the first sample, seconds since 1970.</param>
    public SimulatedFlight Fly(double start = 1000000)
    {
        var flight = Simulation.Fly(new(Type) { Percent = Percent, Wind = Core.Wind.Vector(Wind.Speed, Wind.From), Seed = 7, Start = start }, Simulation.Route(Stops));
        return Fault is null ? flight : flight with { Samples = Fault(flight.Samples) };
    }
}
