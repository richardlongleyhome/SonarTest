namespace Sonar.Core.Tracking;

public enum Outcome { Good, Unsolvable, SearchMissed, MissedManoeuvre, FalseManoeuvre, Ambiguous }

/// <summary>Outcome says why the track as a whole was right or wrong; Position covers only where the ship ended up.</summary>
/// <param name="IntervalStretch">How much the range interval would have to be stretched to just reach the real range.</param>
/// <param name="TrackErrorPercent">Average distance between real and estimated ship, as a percentage of real range.</param>
public sealed record Result(
    Scenario Scenario, TrackEstimate Estimate, double TrackErrorPercent, PositionError Position,
    bool RangeInsideInterval, double IntervalStretch, Outcome Outcome)
{
    public bool IsTrackGood => TrackErrorPercent < Success.TrackPercent;
}

/// <summary>An estimate made from the first part of a run, marked against the truth at that moment.</summary>
public sealed record Judged(Scenario Scenario, double Fraction, TrackEstimate Estimate, double TrackErrorPercent, PositionError Position)
{
    public bool IsTrackGood => TrackErrorPercent < Success.TrackPercent;
}

/// <summary>Compares estimates with the truth. This is the only tracking code that sees the real ship.</summary>
public static class Evaluator
{
    /// <summary>Errors are capped at this in averages, so a few hopeless cases cannot dominate.</summary>
    public const double ErrorCap = 100;

    public static Result[] Run(IReadOnlyList<Scenario> scenarios, TrackerSettings settings, bool diagnose = true,
        Action<Result>? onResult = null, CancellationToken cancel = default)
    {
        var tracker = new Tracker(settings);
        var results = new Result[scenarios.Count];
        // Two cores are left free so the computer stays usable.
        var options = new ParallelOptions { MaxDegreeOfParallelism = Math.Max(1, Environment.ProcessorCount - 2), CancellationToken = cancel };
        Parallel.ForEach(System.Collections.Concurrent.Partitioner.Create(Enumerable.Range(0, scenarios.Count).ToList(), true), options,
            i =>
            {
                results[i] = Evaluate(scenarios[i], tracker, diagnose);
                onResult?.Invoke(results[i]);
            });
        return results;
    }

    public static Result Evaluate(Scenario s, Tracker tracker, bool diagnose = true)
    {
        TrackingInput input = s.ToTrackingInput();
        TrackEstimate estimate = tracker.Estimate(input);
        // The estimate's final range is at the last reading, which can be a few seconds before the end.
        int last = (int)input.Observations[^1].Time;
        VesselState[] ship = s.ShipTrack(), sub = s.SubmarineTrack();
        double error = TrackError(estimate.Motion, ship, sub, ship.Length);
        Fix real = RealFix(ship, sub, last);
        return new Result(s, estimate, error, FixError(estimate, real, last),
            real.Range >= estimate.RangeLow && real.Range <= estimate.RangeHigh, Stretch(estimate, real.Range),
            diagnose ? Diagnose(s, tracker, input, estimate, error) : error < Success.TrackPercent ? Outcome.Good : Outcome.Ambiguous);
    }

    /// <summary>Marks what the tracker would have said after each given fraction of every run.</summary>
    public static List<Judged> JudgePartWay(IReadOnlyList<Scenario> scenarios, TrackerSettings settings, double[] fractions, CancellationToken cancel = default)
    {
        var tracker = new Tracker(settings);
        var jobs = scenarios.SelectMany(s => fractions.Select(f => (Scenario: s, Fraction: f))).ToList();
        var judged = new Judged[jobs.Count];
        var options = new ParallelOptions { MaxDegreeOfParallelism = Math.Max(1, Environment.ProcessorCount - 2), CancellationToken = cancel };
        Parallel.For(0, jobs.Count, options, i =>
        {
            var (s, fraction) = jobs[i];
            TrackingInput input = s.ToTrackingInput();
            Observation[] heard = input.Observations.TakeWhile(o => o.Time <= fraction * s.DurationSeconds).ToArray();
            TrackEstimate estimate = tracker.Estimate(input with { Observations = heard });
            int last = (int)heard[^1].Time;
            VesselState[] ship = s.ShipTrack(), sub = s.SubmarineTrack();
            judged[i] = new Judged(s, fraction, estimate, TrackError(estimate.Motion, ship, sub, last + 1), FixError(estimate, RealFix(ship, sub, last), last));
        });
        return [.. judged];
    }

    /// <summary>Average distance between real and estimated ship over the first so many seconds, as a percentage of real range.</summary>
    private static double TrackError(ShipMotion motion, VesselState[] ship, VesselState[] sub, int seconds)
    {
        double[] times = Enumerable.Range(0, seconds).Select(t => (double)t).ToArray();
        double[] x = new double[seconds], y = new double[seconds];
        motion.Positions(times, x, y);
        double error = 0;
        for (int t = 0; t < seconds; t++)
            error += Units.Distance(x[t], y[t], ship[t].X, ship[t].Y) / Units.Distance(sub[t].X, sub[t].Y, ship[t].X, ship[t].Y);
        return 100 * error / seconds;
    }

    private static Fix RealFix(VesselState[] ship, VesselState[] sub, int time) =>
        new(Units.Distance(sub[time].X, sub[time].Y, ship[time].X, ship[time].Y), ship[time].Heading, ship[time].Speed);

    private static PositionError FixError(TrackEstimate estimate, Fix real, int time)
    {
        var (_, _, course, speed) = estimate.Motion.At(time);
        return PositionError.Between(new Fix(estimate.FinalRange, course, speed), real);
    }

    private static double Stretch(TrackEstimate e, double range)
    {
        double edge = range > e.RangeMedian ? e.RangeHigh : e.RangeLow;
        return Math.Log(range / e.RangeMedian) / Math.Log(edge / e.RangeMedian);
    }

    private static Outcome Diagnose(Scenario s, Tracker tracker, TrackingInput input, TrackEstimate estimate, double error)
    {
        if (error < Success.TrackPercent) return Outcome.Good;
        if (s.Solvability == Solvability.Unsolvable) return Outcome.Unsolvable;
        if (tracker.ScoreOf(input, TrueMotion(s.Ship)) < estimate.Score - 1) return Outcome.SearchMissed;
        int real = s.Ship.Orders.Count, found = estimate.Motion.Manoeuvres.Count;
        return found < real ? Outcome.MissedManoeuvre : found > real ? Outcome.FalseManoeuvre : Outcome.Ambiguous;
    }

    private static ShipMotion TrueMotion(VesselPlan plan)
    {
        double speed = plan.StartSpeed;
        var manoeuvres = new List<Manoeuvre>();
        foreach (Order o in plan.Orders)
        {
            double newSpeed = o.NewSpeed ?? speed;
            double length = o.TurnDegrees != 0 ? Math.Abs(o.TurnDegrees) / o.TurnRate : Math.Abs(newSpeed - speed) / (o.Acceleration ?? plan.Acceleration);
            ManoeuvreKind kind = (o.TurnDegrees != 0 ? ManoeuvreKind.Turn : 0) | (o.NewSpeed is not null ? ManoeuvreKind.Speed : 0);
            manoeuvres.Add(new Manoeuvre(kind, o.Time + length / 2, o.TurnDegrees, o.TurnDegrees != 0 ? o.TurnRate : 1, newSpeed / speed));
            speed = newSpeed;
        }
        return new ShipMotion(plan.StartX, plan.StartY, plan.StartHeading, plan.StartSpeed, plan.Acceleration, manoeuvres);
    }
}
