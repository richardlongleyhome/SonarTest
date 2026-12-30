using System.Globalization;

namespace Sonar.Core;

/// <summary>Crosses every ship movement with every submarine movement. The same seed always gives the same set.</summary>
public static class ScenarioGenerator
{
    public const double MinRange = 1_000, MaxRange = 35_000;
    /// <summary>A towed sonar swings out of line in a turn; this is how long it is assumed to need to straighten.</summary>
    public const int SettlingSeconds = 180;
    private const int MaxAttempts = 5_000;

    internal static readonly (string Name, double Min, double Max)[] StartRanges =
        [("close", 3_000, 7_000), ("medium range", 7_000, 13_000), ("long range", 13_000, 22_000)];
    private static readonly double[] BearingSigmas = [0.5, 1.0, 2.0];

    /// <param name="variations">Examples of each ship/submarine pairing; start range cycles close, medium, long.</param>
    /// <param name="firstNumber">Number used for the first scenario's id.</param>
    public static List<Scenario> Generate(int seed, int variations = 3, int firstNumber = 1)
    {
        var random = new Random(seed);
        var scenarios = new List<Scenario>();
        for (int s = 0; s < Movements.Ship.Count; s++)
            for (int u = 0; u < Movements.Submarine.Count; u++)
                for (int v = 0; v < variations; v++)
                {
                    // Cycling noise (3) and held-out (4) at different periods keeps them independent of each other.
                    int cycle = s + u + v;
                    scenarios.Add(Create(
                        new Random(random.Next()), seed, firstNumber + scenarios.Count,
                        Movements.Ship[s], Movements.Submarine[u],
                        StartRanges[v % StartRanges.Length], BearingSigmas[cycle % BearingSigmas.Length],
                        cycle % 4 == 0 ? Purpose.HeldOut : Purpose.Training));
                }
        return scenarios;
    }

    /// <summary>Returns the existing scenarios followed by a new batch. A seed can only be used once in a set.</summary>
    public static List<Scenario> Extend(IReadOnlyList<Scenario> existing, int seed, int variations)
    {
        if (existing.Any(s => s.BatchSeed == seed))
            throw new ArgumentException($"Seed {seed} is already in this set and would create duplicates. Use another seed.");
        return [.. existing, .. Generate(seed, variations, existing.Count + 1)];
    }

    private static Scenario Create(
        Random r, int seed, int number, Movement shipMove, Movement subMove,
        (string Name, double Min, double Max) startRange, double sigma, Purpose purpose)
    {
        for (int attempt = 0; attempt < MaxAttempts; attempt++)
        {
            int duration = r.Next(20, 41) * 60;
            int interval = r.Next(5, 11);
            double bearing = r.NextDouble() * 360;
            double range = Movements.Pick(r, startRange.Min, startRange.Max);

            VesselPlan sub = CreatePlan(r, subMove, 0, 0, bearing, duration, Movements.SubmarineAcceleration, Movements.Pick);
            VesselPlan ship = CreatePlan(r, shipMove,
                range * Math.Sin(Units.ToRadians(bearing)), range * Math.Cos(Units.ToRadians(bearing)),
                bearing + 180, duration, Movements.Pick(r, Movements.MinShipAcceleration, Movements.MaxShipAcceleration), Movements.ShipKnots);
            if (!OrdersFit(sub, duration, SettlingSeconds) || !OrdersFit(ship, duration)) continue;

            VesselState[] subTrack = VesselSimulator.Run(sub, duration);
            VesselState[] shipTrack = VesselSimulator.Run(ship, duration);
            if (!RangesAreRealistic(subTrack, shipTrack)) continue;

            double[] errors = BearingErrors(r, duration / interval + 1, sigma);
            return Build($"S{number:D4}", seed, (shipMove.Key, shipMove.Phrase), (subMove.Key, subMove.Phrase), startRange.Name, purpose, duration, interval, sigma, ship, sub, errors, SettlingSeconds);
        }
        throw new InvalidOperationException(
            $"No realistic geometry found for '{shipMove.Key}' with '{subMove.Key}' after {MaxAttempts} attempts.");
    }

    /// <summary>
    /// Makes groups of scenarios that differ only in what the submarine does. Within a group the ship's track, both
    /// starting positions, the submarine's starting course and speed, and every sonar error are the same.
    /// Each group shares the first part of its id, for example M0001-steady and M0001-zigzag.
    /// </summary>
    public static List<Scenario> GenerateMatched(int seed, int groupsPerShipMovement, IReadOnlyList<string> submarineMovements,
        int settling = SettlingSeconds)
    {
        Movement[] subMoves = submarineMovements.Select(key => Movements.Submarine.Single(m => m.Key == key)).ToArray();
        var random = new Random(seed);
        var scenarios = new List<Scenario>();
        int group = 0;
        foreach (Movement shipMove in Movements.Ship)
            for (int v = 0; v < groupsPerShipMovement; v++)
                scenarios.AddRange(CreateGroup(new Random(random.Next()), seed, ++group, shipMove, subMoves,
                    StartRanges[v % StartRanges.Length], BearingSigmas[v / StartRanges.Length % BearingSigmas.Length], settling));
        return scenarios;
    }

    private static List<Scenario> CreateGroup(Random r, int seed, int group, Movement shipMove, Movement[] subMoves,
        (string Name, double Min, double Max) startRange, double sigma, int settling)
    {
        for (int attempt = 0; attempt < MaxAttempts; attempt++)
        {
            int duration = r.Next(20, 41) * 60, interval = r.Next(5, 11);
            double bearing = r.NextDouble() * 360, range = Movements.Pick(r, startRange.Min, startRange.Max);
            VesselPlan ship = CreatePlan(r, shipMove,
                range * Math.Sin(Units.ToRadians(bearing)), range * Math.Cos(Units.ToRadians(bearing)),
                bearing + 180, duration, Movements.Pick(r, Movements.MinShipAcceleration, Movements.MaxShipAcceleration), Movements.ShipKnots);
            double subHeading = r.NextDouble() * 360, subSpeed = Units.KnotsToMs(Movements.Pick(r, 5, 10));
            VesselPlan[] subs = subMoves.Select(m =>
                new VesselPlan(0, 0, subHeading, subSpeed, Movements.SubmarineAcceleration, m.Orders(r, duration, subSpeed, subHeading - bearing))).ToArray();
            if (!OrdersFit(ship, duration) || !subs.All(s => OrdersFit(s, duration, SettlingSeconds))) continue;
            VesselState[] shipTrack = VesselSimulator.Run(ship, duration);
            if (!subs.All(s => RangesAreRealistic(VesselSimulator.Run(s, duration), shipTrack))) continue;

            double[] errors = BearingErrors(r, duration / interval + 1, sigma);
            return subs.Select((sub, i) => Build($"M{group:D4}-{subMoves[i].Key}", seed, (shipMove.Key, shipMove.Phrase), (subMoves[i].Key, subMoves[i].Phrase), startRange.Name,
                Purpose.Comparison, duration, interval, sigma, ship, sub, errors, settling)).ToList();
        }
        throw new InvalidOperationException($"No realistic geometry found for '{shipMove.Key}' after {MaxAttempts} attempts.");
    }

    internal static double[] BearingErrors(Random r, int count, double sigma) =>
        Enumerable.Range(0, count).Select(_ => sigma * Movements.Gaussian(r)).ToArray();

    internal static Scenario Build(string id, int seed, (string Key, string Phrase) shipMove, (string Key, string Phrase) subMove, string rangeName, Purpose purpose,
        int duration, int interval, double sigma, VesselPlan ship, VesselPlan sub, double[] errors, int settling)
    {
        VesselState[] subTrack = VesselSimulator.Run(sub, duration), shipTrack = VesselSimulator.Run(ship, duration);
        double[] bearings = errors.Select((error, i) =>
        {
            VesselState a = subTrack[i * interval], b = shipTrack[i * interval];
            return Units.Wrap360(Units.Bearing(a.X, a.Y, b.X, b.Y) + error);
        }).ToArray();
        double best = SolvabilityAnalyser.BestCaseRangeErrorPercent(ship, subTrack, duration, interval, sigma,
            t => Scenario.CanHear(sub, settling, t));
        return new Scenario
        {
            Id = id,
            Name = string.Create(CultureInfo.InvariantCulture, $"{shipMove.Phrase}, {subMove.Phrase} ({rangeName}, {sigma:0.0}° error)"),
            BatchSeed = seed,
            ShipMovement = shipMove.Key,
            SubmarineMovement = subMove.Key,
            Purpose = purpose,
            DurationSeconds = duration,
            ReadingIntervalSeconds = interval,
            BearingSigma = sigma,
            SettlingSeconds = settling,
            Ship = ship,
            Submarine = sub,
            MeasuredBearings = bearings,
            Solvability = SolvabilityAnalyser.Classify(best),
            BestCaseRangeErrorPercent = best,
        };
    }

    private static VesselPlan CreatePlan(
        Random r, Movement move, double x, double y, double bearingToOther, int duration, double acceleration,
        Func<Random, double, double, double> pickKnots)
    {
        double speed = Units.KnotsToMs(pickKnots(r, move.MinKnots, move.MaxKnots));
        double heading = move.CreateHeading?.Invoke(r, bearingToOther) ?? r.NextDouble() * 360;
        return new VesselPlan(x, y, Units.Wrap360(heading), speed, acceleration, move.Orders(r, duration, speed, heading - bearingToOther));
    }

    /// <summary>
    /// Each manoeuvre must finish before the next begins, and a minute before the end. A submarine must also have
    /// time to settle and then listen for a while.
    /// </summary>
    private static bool OrdersFit(VesselPlan plan, int duration, int settling = 0)
    {
        double speed = plan.StartSpeed;
        for (int i = 0; i < plan.Orders.Count; i++)
        {
            Order o = plan.Orders[i];
            double turning = o.TurnDegrees == 0 ? 0 : Math.Abs(o.TurnDegrees) / o.TurnRate;
            double newSpeed = o.NewSpeed ?? speed;
            double finished = o.Time + Math.Max(turning, Math.Abs(newSpeed - speed) / plan.Acceleration);
            if (settling > 0 && turning > 0) finished += settling + 120;
            double limit = i + 1 < plan.Orders.Count ? plan.Orders[i + 1].Time : duration - 60;
            if (finished > limit) return false;
            speed = newSpeed;
        }
        return true;
    }

    private static bool RangesAreRealistic(VesselState[] sub, VesselState[] ship)
    {
        for (int t = 0; t < sub.Length; t++)
        {
            double range = Units.Distance(sub[t].X, sub[t].Y, ship[t].X, ship[t].Y);
            if (range is < MinRange or > MaxRange) return false;
        }
        return true;
    }
}
