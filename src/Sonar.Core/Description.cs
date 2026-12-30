namespace Sonar.Core;

/// <summary>
/// Works out what kind of movement a plan is. Recognised kinds get the same key and wording as generated scenarios,
/// so the filters find them. Anything else is described change by change.
/// </summary>
public static class Description
{
    /// <summary>Key for a combination of changes that is not one of the named movements.</summary>
    public const string Other = "other";

    public static (string Key, string Phrase) OfShip(VesselPlan plan)
    {
        double knots = Units.MsToKnots(plan.StartSpeed);
        string key = plan.Orders.Count == 0 ? knots <= 9 ? "slow" : knots >= 22 ? "fast" : "steady"
            : plan.Orders is [{ TurnDegrees: not 0, NewSpeed: not null }] ? "turn-speed"
            // Slower than any ordinary ship turn at a sensible speed.
            : plan.Orders is [{ NewSpeed: null } o] && Math.Abs(o.TurnDegrees) is >= 60 and < 160 && o.TurnRate <= .25 ? "gradual"
            : Common(plan.Orders);
        return Describe("Frigate", key, plan, Movements.Ship);
    }

    /// <param name="bearing">Direction of the ship at the start.</param>
    public static (string Key, string Phrase) OfSubmarine(VesselPlan plan, double bearing)
    {
        string key = plan.Orders.Count == 0 ? Units.MsToKnots(plan.StartSpeed) <= 2 ? "creep" : "steady"
            : CrossesLineOfSight(plan, bearing) ? "lead-lag"
            : Common(plan.Orders);
        return Describe("submarine", key, plan, Movements.Submarine);
    }

    private static string Common(IReadOnlyList<Order> orders)
    {
        if (orders is [{ TurnDegrees: 0 }]) return "speed";
        if (orders.Any(o => o.NewSpeed is not null)) return Other;
        double[] turns = orders.Select(o => o.TurnDegrees).ToArray();
        if (turns.Length == 1)
            return Math.Abs(turns[0]) switch
            {
                < 160 => turns[0] > 0 ? "starboard" : "port",
                <= 200 => "reverse",
                _ => Other,
            };
        bool alternating = turns.Zip(turns.Skip(1)).All(p => p.First * p.Second < 0);
        if (!alternating) return Other;
        // The second turn of a weave takes it as far past its first course as it was before; a dogleg only comes back.
        if (turns.Length == 2)
            return Math.Abs(turns[1] / turns[0]) switch { >= .4 and <= 1.5 => "dogleg", > 1.7 and < 2.3 => "zigzag", _ => Other };
        return IsRegular(turns.Skip(1).Select(Math.Abs)) && IsRegular(orders.Zip(orders.Skip(1), (a, b) => b.Time - a.Time)) ? "zigzag" : Other;
    }

    private static bool IsRegular(IEnumerable<double> values)
    {
        double[] v = values.ToArray();
        double mean = v.Average();
        return v.All(x => Math.Abs(x - mean) <= .3 * mean);
    }

    /// <summary>One leg well to one side of the ship's direction, then one well to the other.</summary>
    private static bool CrossesLineOfSight(VesselPlan plan, double bearing)
    {
        if (plan.Orders is not [{ NewSpeed: null } o]) return false;
        double before = Units.Wrap180(plan.StartHeading - bearing), after = Units.Wrap180(plan.StartHeading + o.TurnDegrees - bearing);
        return before * after < 0 && Math.Abs(before) is >= 30 and <= 80 && Math.Abs(after) is >= 30 and <= 80 && Math.Abs(o.TurnDegrees) < 180;
    }

    private static (string, string) Describe(string vessel, string key, VesselPlan plan, IReadOnlyList<Movement> named) =>
        named.FirstOrDefault(m => m.Key == key) is { } match ? (key, match.Phrase) : (Other, $"{vessel} {Steps(plan.Orders, plan.StartSpeed)}");

    /// <summary>For example "turns port, speeds up, then reverses course".</summary>
    private static string Steps(IReadOnlyList<Order> orders, double speed)
    {
        const int Most = 4;
        var steps = new List<string>();
        foreach (Order o in orders)
        {
            string turn = o.TurnDegrees == 0 ? "" : Math.Abs(o.TurnDegrees) switch
            {
                < 160 => o.TurnDegrees > 0 ? "turns starboard" : "turns port",
                <= 200 => "reverses course",
                _ => $"turns {Math.Abs(o.TurnDegrees):0}° to {(o.TurnDegrees > 0 ? "starboard" : "port")}",
            };
            string change = o.NewSpeed is null ? "" : o.NewSpeed > speed ? "speeds up" : "slows down";
            speed = o.NewSpeed ?? speed;
            steps.Add(turn != "" && change != "" ? $"{turn} and {change}" : turn + change);
        }
        if (steps.Count > Most) return $"makes {steps.Count} changes of course or speed";
        return steps.Count == 1 ? steps[0] : $"{string.Join(", ", steps.SkipLast(1))}, then {steps[^1]}";
    }
}
