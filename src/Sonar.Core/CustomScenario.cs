namespace Sonar.Core;

public enum TurnSide { Shortest, Starboard, Port }

/// <summary>A change of heading, speed or both, as a person would describe it. Times are whole seconds.</summary>
/// <param name="NewHeading">Degrees, or null to hold the course.</param>
/// <param name="NewKnots">Knots, or null to hold the speed.</param>
public sealed record Change(int Start, int Length, double? NewHeading, double? NewKnots, TurnSide Side = TurnSide.Shortest)
{
    public int End => Start + Length;
}

/// <summary>One vessel's movements, as entered. Changes can be in any order.</summary>
public sealed record VesselDraft(double Heading, double Knots, IReadOnlyList<Change> Changes);

/// <summary>Turns hand-entered movements into a scenario like any other.</summary>
public static class CustomScenario
{
    public const int MinDuration = 600, MaxDuration = 7_200, ReadingInterval = 8;
    public const double MaxSubmarineKnots = 40, MinShipKnots = 1, MaxShipKnots = 40;
    public const double MinDistance = 500, MaxDistance = 50_000;
    /// <summary>Marks scenarios that did not come from a generated batch. Real seeds are never negative.</summary>
    public const int NoSeed = -1;
    private const double ClosestApproach = 200;

    public static VesselPlan Plan(VesselDraft draft, double x = 0, double y = 0)
    {
        double heading = draft.Heading, knots = draft.Knots;
        var orders = new List<Order>();
        foreach (Change c in draft.Changes.OrderBy(c => c.Start))
        {
            double turn = c.NewHeading is { } to ? TurnDegrees(heading, to, c.Side) : 0;
            double newKnots = c.NewKnots ?? knots;
            orders.Add(new Order(c.Start, turn, Math.Abs(turn) / c.Length,
                c.NewKnots is null ? null : Units.KnotsToMs(newKnots),
                c.NewKnots is null ? null : Units.KnotsToMs(Math.Abs(newKnots - knots)) / c.Length));
            heading = c.NewHeading ?? heading;
            knots = newKnots;
        }
        return new VesselPlan(x, y, Units.Wrap360(draft.Heading), Units.KnotsToMs(draft.Knots), Movements.SubmarineAcceleration, orders);
    }

    /// <summary>Signed turn from one heading to another: positive is starboard.</summary>
    public static double TurnDegrees(double from, double to, TurnSide side)
    {
        double starboard = Units.Wrap360(to - from);
        return side switch
        {
            _ when starboard == 0 => 0,
            TurnSide.Starboard => starboard,
            TurnSide.Port => starboard - 360,
            _ => starboard <= 180 ? starboard : starboard - 360,
        };
    }

    /// <summary>The first thing wrong with one vessel's movements, in plain words, or null if there is nothing.</summary>
    public static string? Problem(VesselDraft draft, int duration, bool isShip)
    {
        if (duration is < MinDuration or > MaxDuration) return $"The tracking time must be {MinDuration / 60} to {MaxDuration / 60} minutes.";
        double least = isShip ? MinShipKnots : 0, most = isShip ? MaxShipKnots : MaxSubmarineKnots;
        if (draft.Changes.Select(c => c.NewKnots).OfType<double>().Append(draft.Knots).Any(k => !(k >= least && k <= most)))
            return $"Speeds must be {least:0} to {most:0} knots.";

        double heading = draft.Heading, knots = draft.Knots;
        int free = 0;
        foreach (Change c in draft.Changes.OrderBy(c => c.Start))
        {
            string at = Clock(c.Start);
            if (c.Start < 0 || c.Length < 1) return $"The change at {at} must take at least a second.";
            if (c.Start < free) return $"The change at {at} starts before the one before it has finished, at {Clock(free)}.";
            if (c.End > duration) return $"The change at {at} would finish at {Clock(c.End)}, after tracking ends.";
            if (c.NewHeading is null && c.NewKnots is null) return $"The change at {at} needs a new heading or speed.";
            if (c.NewHeading is { } h && TurnDegrees(heading, h, c.Side) == 0) return $"At {at} it is already heading {h:000}°.";
            if (c.NewKnots is { } k && k == knots) return $"At {at} it is already doing {k:0.#} knots.";
            heading = c.NewHeading ?? heading;
            knots = c.NewKnots ?? knots;
            free = c.End;
        }
        if (!isShip)
        {
            VesselPlan plan = Plan(draft);
            int heard = Enumerable.Range(0, duration / ReadingInterval + 1)
                .Count(i => Scenario.CanHear(plan, ScenarioGenerator.SettlingSeconds, i * ReadingInterval));
            if (heard < Tracking.Tracker.FewestReadings) return "With so many turns the sonar never settles, so there would be nothing to track.";
        }
        return null;
    }

    /// <summary>A problem that depends on both vessels, or null if there is none.</summary>
    public static string? Problem(VesselDraft submarine, VesselDraft ship, double distance, double bearing, int duration)
    {
        if (Problem(submarine, duration, false) is { } a) return a;
        if (Problem(ship, duration, true) is { } b) return b;
        if (!(distance >= MinDistance && distance <= MaxDistance)) return $"The distance must be {MinDistance / 1000:0.#} to {MaxDistance / 1000:0} km.";
        VesselState[] sub = VesselSimulator.Run(Plan(submarine), duration), other = VesselSimulator.Run(ShipPlan(ship, distance, bearing), duration);
        for (int t = 0; t <= duration; t++)
            if (Units.Distance(sub[t].X, sub[t].Y, other[t].X, other[t].Y) < ClosestApproach)
                return $"The vessels come within {ClosestApproach:0} m of each other at {Clock(t)}.";
        return null;
    }

    /// <summary>Things a real frigate could not do. They are allowed, but the tracker assumes they do not happen.</summary>
    public static IReadOnlyList<string> ShipWarnings(VesselDraft ship)
    {
        var limits = new Tracking.TrackerSettings();
        var warnings = new List<string>();
        VesselPlan plan = Plan(ship);
        double speed = plan.StartSpeed;
        if (ship.Changes.Select(c => c.NewKnots).OfType<double>().Append(ship.Knots).Max() is var top && top > limits.MaxSpeedKnots)
            warnings.Add($"{top:0.#} knots is faster than a frigate can go (about {limits.MaxSpeedKnots:0}).");
        foreach (Order o in plan.Orders)
        {
            double fastest = Math.Max(speed, o.NewSpeed ?? speed);
            if (o.TurnDegrees != 0 && fastest / Units.ToRadians(o.TurnRate) < limits.MinTurnRadius)
                warnings.Add($"The turn at {Clock((int)o.Time)} is tighter than a frigate can make. Allow about {Math.Ceiling(Units.ToRadians(Math.Abs(o.TurnDegrees)) * limits.MinTurnRadius / fastest / 10) * 10:0} seconds.");
            if (o.Acceleration > Movements.MaxShipAcceleration)
                warnings.Add($"The speed change at {Clock((int)o.Time)} is quicker than a frigate can manage. Allow about {Math.Ceiling(Math.Abs(o.NewSpeed!.Value - speed) / Movements.MaxShipAcceleration / 10) * 10:0} seconds.");
            speed = o.NewSpeed ?? speed;
        }
        return warnings;
    }

    /// <param name="distance">Metres from the submarine to the ship at the start.</param>
    /// <param name="bearing">Direction of the ship from the submarine at the start.</param>
    /// <param name="seed">Decides the random sonar errors.</param>
    public static Scenario Create(string id, VesselDraft submarine, VesselDraft ship, double distance, double bearing, int duration, double sigma, int seed)
    {
        if (Problem(submarine, ship, distance, bearing, duration) is { } problem) throw new ArgumentException(problem);
        VesselPlan sub = Plan(submarine), other = ShipPlan(ship, distance, bearing);
        string range = ScenarioGenerator.StartRanges.FirstOrDefault(r => distance < r.Max, ScenarioGenerator.StartRanges[^1]).Name;
        double[] errors = ScenarioGenerator.BearingErrors(new Random(seed), duration / ReadingInterval + 1, sigma);
        return ScenarioGenerator.Build(id, NoSeed, Description.OfShip(other), Description.OfSubmarine(sub, bearing), range, Purpose.Custom,
            duration, ReadingInterval, sigma, other, sub, errors, ScenarioGenerator.SettlingSeconds);
    }

    /// <summary>The next unused number for a custom scenario, for example C0003.</summary>
    public static string NextId(IEnumerable<Scenario> existing) =>
        $"C{existing.Where(s => s.Purpose == Purpose.Custom).Select(s => int.Parse(s.Id[1..])).DefaultIfEmpty(0).Max() + 1:D4}";

    public static VesselPlan ShipPlan(VesselDraft ship, double distance, double bearing) =>
        Plan(ship, distance * Math.Sin(Units.ToRadians(bearing)), distance * Math.Cos(Units.ToRadians(bearing)));

    public static string Clock(int seconds) => $"{seconds / 60}:{Math.Abs(seconds % 60):00}";
}
