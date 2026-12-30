namespace Sonar.Core;

/// <summary>A named kind of movement, and how to make a random example of it.</summary>
/// <param name="CreateOrders">Given a random source, duration (s) and starting speed (m/s), returns the orders.</param>
/// <param name="CreateAimedOrders">For movements that depend on where the other vessel is: takes duration and aspect.</param>
/// <param name="CreateHeading">Given a random source and the bearing to the other vessel, returns a starting heading.</param>
public sealed record Movement(
    string Key, string Phrase, double MinKnots, double MaxKnots,
    Func<Random, double, double, IReadOnlyList<Order>> CreateOrders,
    Func<Random, double, double>? CreateHeading = null,
    Func<Random, double, double, IReadOnlyList<Order>>? CreateAimedOrders = null)
{
    /// <param name="aspect">Starting heading minus the bearing to the other vessel, in degrees.</param>
    public IReadOnlyList<Order> Orders(Random r, double duration, double speed, double aspect) =>
        CreateAimedOrders?.Invoke(r, duration, aspect) ?? CreateOrders(r, duration, speed);
}

/// <summary>The movement lists. Adding an entry here adds it to every newly generated set.</summary>
public static class Movements
{
    // Ship figures come from published data on destroyers and frigates:
    // - Speed: about 47% of time at 8 knots or less and under 0.5% above 28 (MIT study of DDG-51 deck logs, 2013).
    // - Turning: tactical diameters of 700-1,200 yards, so radii of roughly 320-550 m (USNI Proceedings; destroyerhistory.org).
    //   Gentle turns are wider.
    // - Speed changes: stopping distances for a gas turbine ship from 21.5 knots imply 0.025-0.05 m/s per second (DTIC, 1978).
    public const double TypicalShipKnots = 8.4, ShipSpeedSpread = 0.47;
    public const double MinShipAcceleration = 0.025, MaxShipAcceleration = 0.08; // m/s per second
    public const double MinShipTurnRadius = 330, MaxShipTurnRadius = 1_100;     // metres
    public const double SubmarineAcceleration = 0.05;

    public static readonly IReadOnlyList<Movement> Ship =
    [
        new("steady", "Frigate holds steady course", 5, 28, (_, _, _) => []),
        new("slow", "Frigate patrols slowly", 5, 9, (_, _, _) => []),
        new("fast", "Frigate transits at high speed", 22, 30, (_, _, _) => []),
        new("starboard", "Frigate turns starboard", 5, 28, (r, d, v) => [Turn(r, d, .3, .6, Pick(r, 30, 110), ShipRate(r, v))]),
        new("port", "Frigate turns port", 5, 28, (r, d, v) => [Turn(r, d, .3, .6, -Pick(r, 30, 110), ShipRate(r, v))]),
        new("reverse", "Frigate reverses course", 5, 28, (r, d, v) => [Turn(r, d, .3, .6, Side(r) * Pick(r, 160, 200), ShipRate(r, v))]),
        new("zigzag", "Frigate zigzags", 10, 28, (r, d, v) => Zigzag(r, d, Pick(r, 240, 420), Pick(r, 40, 80), ShipRate(r, v))),
        new("dogleg", "Frigate doglegs", 5, 28, (r, d, v) => ShipDogleg(r, d, Pick(r, 35, 80), ShipRate(r, v))),
        new("gradual", "Frigate makes a long gradual turn", 5, 28, (r, d, _) => [Turn(r, d, .2, .4, Side(r) * Pick(r, 60, 120), Pick(r, .12, .25))]),
        new("speed", "Frigate changes speed", 5, 28, (r, d, v) => [new Order(Pick(r, .3, .6) * d, 0, 0, ChangeSpeed(r, v, 5, 10, 5, 30))]),
        new("turn-speed", "Frigate turns and changes speed", 5, 28, (r, d, v) =>
            [new Order(Pick(r, .3, .6) * d, Side(r) * Pick(r, 40, 120), ShipRate(r, v), ChangeSpeed(r, v, 5, 10, 5, 30))]),
    ];

    public static readonly IReadOnlyList<Movement> Submarine =
    [
        new("steady", "submarine holds steady course", 4, 10, (_, _, _) => []),
        new("creep", "submarine creeps on a steady course", 1, 2, (_, _, _) => []),
        new("starboard", "submarine turns starboard", 5, 12, (r, d, _) => [Turn(r, d, .25, .5, Pick(r, 30, 70), SubRate(r))]),
        new("port", "submarine turns port", 5, 12, (r, d, _) => [Turn(r, d, .25, .5, -Pick(r, 30, 70), SubRate(r))]),
        new("zigzag", "submarine zigzags", 5, 12, (r, d, _) => Zigzag(r, d, Pick(r, 480, 720), Pick(r, 40, 70), SubRate(r))),
        new("dogleg", "submarine doglegs", 5, 12, (r, d, _) => Dogleg(r, d, Pick(r, 30, 70), SubRate(r))),
        new("reverse", "submarine reverses course", 5, 12, (r, d, _) => [Turn(r, d, .3, .5, Side(r) * Pick(r, 160, 200), SubRate(r))]),
        // A leg to one side of the line of sight and then a leg to the other: the textbook way to reveal range.
        new("lead-lag", "submarine crosses the line of sight both ways", 6, 12,
            (_, _, _) => [],
            (r, bearing) => bearing + Side(r) * Pick(r, 40, 70),
            (r, d, aspect) => [Turn(r, d, .35, .5, Units.Wrap180(-Math.Sign(Units.Wrap180(aspect)) * Pick(r, 40, 70) - aspect), SubRate(r))]),
        new("speed", "submarine changes speed only", 4, 8, (r, d, v) => [new Order(Pick(r, .3, .5) * d, 0, 0, ChangeSpeed(r, v, 4, 8, 3, 15))]),
    ];

    internal static double Pick(Random r, double min, double max) => min + r.NextDouble() * (max - min);
    private static int Side(Random r) => r.Next(2) == 0 ? -1 : 1;
    /// <summary>Turn rate in degrees per second for a random turning radius at the given speed (m/s).</summary>
    private static double ShipRate(Random r, double speed) => Units.ToDegrees(speed / Pick(r, MinShipTurnRadius, MaxShipTurnRadius));

    /// <summary>A ship speed in knots with the real spread of speeds, kept within the movement's limits.</summary>
    internal static double ShipKnots(Random r, double min, double max)
    {
        while (true)
        {
            double knots = TypicalShipKnots * Math.Exp(ShipSpeedSpread * Gaussian(r));
            if (knots >= min && knots <= max) return knots;
        }
    }

    internal static double Gaussian(Random r) =>
        Math.Sqrt(-2 * Math.Log(1 - r.NextDouble())) * Math.Cos(2 * Math.PI * r.NextDouble());
    private static double SubRate(Random r) => Pick(r, .4, 1.0);

    private static Order Turn(Random r, double duration, double earliest, double latest, double degrees, double rate) =>
        new(Pick(r, earliest, latest) * duration, degrees, rate);

    private static List<Order> Dogleg(Random r, double duration, double degrees, double rate)
    {
        int side = Side(r);
        return
        [
            new(Pick(r, .2, .35) * duration, side * degrees, rate),
            new(Pick(r, .55, .7) * duration, -side * degrees, rate),
        ];
    }

    /// <summary>
    /// Ships usually come back to roughly their old course after a dogleg, but not always.
    /// If they always did, a tracker could score well just by assuming it.
    /// </summary>
    private static List<Order> ShipDogleg(Random r, double duration, double degrees, double rate)
    {
        List<Order> orders = Dogleg(r, duration, degrees, rate);
        double back = orders[1].TurnDegrees;
        back = r.NextDouble() < .6 ? back + Pick(r, -5, 5) : back * Pick(r, .4, 1.5);
        return [orders[0], orders[1] with { TurnDegrees = back }];
    }

    private static List<Order> Zigzag(Random r, double duration, double legSeconds, double degrees, double rate)
    {
        var orders = new List<Order>();
        int side = Side(r);
        // The first turn is half size so the zigzag weaves about the original course.
        for (double t = legSeconds; t < duration - legSeconds / 2; t += legSeconds)
        {
            orders.Add(new Order(t, side * (orders.Count == 0 ? degrees / 2 : degrees), rate));
            side = -side;
        }
        return orders;
    }

    /// <summary>Changes speed up or down by a random amount, going the other way if a limit would be broken.</summary>
    private static double ChangeSpeed(Random r, double speed, double minChange, double maxChange, double minKnots, double maxKnots)
    {
        double knots = Units.MsToKnots(speed), change = Side(r) * Pick(r, minChange, maxChange);
        if (knots + change < minKnots || knots + change > maxKnots) change = -change;
        return Units.KnotsToMs(Math.Clamp(knots + change, minKnots, maxKnots));
    }
}
