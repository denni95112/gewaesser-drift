using FlightTime.Core;
using WaterDrift.Core;
using Xunit.Abstractions;

namespace WaterDrift.Core.Tests;

public class FlightPlanTests(ITestOutputHelper output)
{
    private const double Now = 1_800_000_000;
    private static readonly Waterways Waters = Waterways.EastFrisia;
    private static readonly Vec Riepe = Waters.Near(Waterways.ToMetres(new(53.4, 7.3)), 1500).First(spot => spot.Reach.Name == "Ems-Jade-Kanal").Place;

    private static CanalResult Result(double hours = 3) =>
        new CanalSearch(Waters).Find(new(Riepe, 50, Now - hours * 3600, Now - hours * 3600, DriftObject.All[0], false, CanalFlow.All[0], false), new(Wind.Vector(5, 240)), null, Now, Now + 1800)!;

    private static FlightInput Input(double wind = 6, double battery = 95, double most = 2000, Aircraft? type = null) =>
        new(Riepe, type ?? Aircraft.M30T, battery, new([Wind.Vector(wind, 240)], 2, 12), null, new(), most);

    private FlightPlan Plan(FlightInput input, double hours = 3)
    {
        var result = Result(hours);
        var plan = new FlightPlanner(Waters).Plan(result, input);
        output.WriteLine($"{result.Length(Zone.First):F0} m zuerst, {result.Length(Zone.Then):F0} m danach, Lücke {plan.Missed:F0} m, {plan.Limit}, {string.Join("; ", plan.Places.Select(place => $"{place.Road} {place.Metres:F0} m {place.Minutes:F0} min {place.Batteries} Akkus"))}");
        return plan;
    }

    [Fact]
    public void Distance_from_the_pilot_is_kept()
    {
        var result = Result();
        Assert.True(result.Length(Zone.First) + result.Length(Zone.Then) > 5000);
        var plan = Plan(Input(most: 1500));
        Assert.Equal(RangeLimit.Distance, plan.Limit);
        // From the middle of a canal at most 1.5 km to both sides, a little more because of bends and side arms is not possible either
        Assert.InRange(plan.Places[0].Metres, 2500, 4500);
        Assert.True(plan.Places.Count > 1);
        Assert.All(plan.Places.Skip(1), place => Assert.True(place.Metres > 0));
    }

    [Fact]
    public void More_wind_and_less_battery_shorten_the_range()
    {
        double Reached(FlightInput input) => Plan(input, 8).Places[0].Metres;
        var calm = Reached(Input(wind: 2, most: 20000));
        var windy = Reached(Input(wind: 11, most: 20000));
        Assert.True(windy < calm);
        Assert.True(Reached(Input(battery: 60, most: 20000)) < Reached(Input(most: 20000)));
        Assert.Equal(0, Reached(Input(battery: 30)));
        Assert.Equal(0, Reached(Input(wind: 25)));
    }

    [Fact]
    public void Without_a_forecast_strong_wind_is_assumed()
    {
        var plan = Plan(Input(most: 20000) with { Wind = null }, 8);
        Assert.False(plan.WindKnown);
        Assert.True(plan.Reserve >= 25);
        Assert.True(plan.Places[0].Metres < Plan(Input(wind: 3, most: 20000), 8).Places[0].Metres);
    }

    /// <summary>A straight canal, flown in the order of the plan: every flight lands with the reserve.</summary>
    [Fact]
    public void Number_of_batteries_is_enough_for_whole_flights()
    {
        Vec[] nodes = [new(0, 0), new(6000, 0)];
        var canal = new Reach(0, 0, 1, "Kanal", 20, true, false, nodes);
        var result = new CanalResult([new(canal, 3000, 0)], [new(canal, 400, 5600, Zone.First, Bank.Both, 0)], [], [], 0, 0);
        var input = new FlightInput(new(3000, 0), Aircraft.M30T, 95, new([Wind.Vector(3, 240)], 2, 12), null, new(), 20000);
        var plan = new FlightPlanner(new("Test", nodes, [canal], [], [])).Plan(result, input);
        Assert.Equal(5200, plan.Places[0].Metres, 60.0);
        // One battery searches 5.2 km and flies 2.6 km twice: 11 % at the landing. The careful bound needs at least two
        Assert.InRange(plan.Places[0].Batteries, 2, 4);
    }

    /// <summary>Beside the canal the way home is possible, but nothing can be searched against the wind: the battery is not the reason.</summary>
    [Theory]
    [InlineData(12, 95, RangeLimit.Wind)]
    [InlineData(3, 30, RangeLimit.Battery)]
    public void Too_much_wind_for_the_search_is_not_blamed_on_the_battery(double wind, double battery, RangeLimit expected)
    {
        Vec[] nodes = [new(0, 0), new(600, 0)];
        var canal = new Reach(0, 0, 1, "Kanal", 20, true, false, nodes);
        var result = new CanalResult([new(canal, 300, 0)], [new(canal, 290, 310, Zone.First, Bank.Both, 0)], [], [], 0, 0);
        var input = new FlightInput(new(300, 100), Aircraft.M30T, battery, new([Wind.Vector(wind, 270)], 2, 12), null, new(), 20000);
        var plan = new FlightPlanner(new("Test", nodes, [canal], [], [])).Plan(result, input);
        Assert.False(plan.IsPossible);
        Assert.Equal(expected, plan.Limit);
    }

    /// <summary>
    /// The way home is as careful as in the flight time program: from the farthest point that is planned, the battery at the
    /// landing is at least the reserve, with headwind on the way home.
    /// </summary>
    [Fact]
    public void Nothing_is_planned_from_which_the_drone_does_not_come_home()
    {
        foreach (var type in Aircraft.All)
            foreach (var wind in new[] { 0.0, 5, 9, 12 })
            {
                var input = Input(wind: wind, most: 20000, type: type);
                var conditions = HomeConditions.For(type, input.Settings, input.Wind, null);
                var hover = type.Hover * type.Margin * type.Payload;
                var way = conditions.Way with { Hover = hover };
                foreach (var angle in Enumerable.Range(0, 8).Select(i => i * Math.PI / 4))
                {
                    var u = new Vec(Math.Sin(angle), Math.Cos(angle));
                    var farthest = FlightPlanner.Farthest(input, u);
                    if (farthest == 0) continue;
                    var home = Way.CostPerMetre(type, u * -1, way) * farthest + Way.LandingPoints(hover, 50, 100, farthest);
                    var there = hover / 60 * (farthest / 15); // at least so much is used on the way out, even with the best wind
                    Assert.True(type.ToPoints(95) - there * 0.85 - home > type.ToPoints(conditions.Floor), $"{type.Id} {wind} m/s {farthest:F0} m");
                }
                output.WriteLine($"{type.Id} {wind} m/s: gegen den Wind hinaus {FlightPlanner.Farthest(input, Wind.Vector(1, 240) * -1):F0} m, mit dem Wind hinaus {FlightPlanner.Farthest(input, Wind.Vector(1, 240)):F0} m");
            }
    }
}
