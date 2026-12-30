namespace Sonar.Core.Tracking;

public sealed record TuningStep(string Change, double MeanError, bool Accepted, TrackerSettings Settings);

/// <summary>
/// Improves the settings by trial and error: change one or two, rerun, and keep the change only if it helps
/// by more than chance would explain. A cheap trial on a third of the scenarios weeds out poor ideas first.
/// </summary>
public sealed class Tuner(IReadOnlyList<Scenario> training, int seed)
{
    private sealed record Knob(string Name, double Min, double Max, Func<TrackerSettings, double> Get, Func<TrackerSettings, double, TrackerSettings> Set);

    private static readonly Knob[] Knobs =
    [
        new("typical range", 4_000, 20_000, s => s.TypicalRange, (s, v) => s with { TypicalRange = v }),
        new("range spread", .3, 1.5, s => s.RangeSpread, (s, v) => s with { RangeSpread = v }),
        new("typical speed", 5, 22, s => s.TypicalSpeedKnots, (s, v) => s with { TypicalSpeedKnots = v }),
        new("speed spread", .2, 1, s => s.SpeedSpread, (s, v) => s with { SpeedSpread = v }),
        new("turn spread", 50, 300, s => s.TurnSpread, (s, v) => s with { TurnSpread = v }),
        new("typical turn radius", 350, 1_500, s => s.TypicalTurnRadius, (s, v) => s with { TypicalTurnRadius = v }),
        new("turn radius spread", .3, 1.2, s => s.TurnRadiusSpread, (s, v) => s with { TurnRadiusSpread = v }),
        new("return spread", 2, 25, s => s.ReturnSpread, (s, v) => s with { ReturnSpread = v }),
        new("return penalty", .3, 25, s => s.ReturnPenalty, (s, v) => s with { ReturnPenalty = v }),
        new("speed change spread", .2, 1, s => s.SpeedChangeSpread, (s, v) => s with { SpeedChangeSpread = v }),
        new("turn penalty", .3, 25, s => s.TurnPenalty, (s, v) => s with { TurnPenalty = v }),
        new("speed change penalty", .3, 25, s => s.SpeedChangePenalty, (s, v) => s with { SpeedChangePenalty = v }),
        new("zigzag penalty", .3, 30, s => s.ZigzagPenalty, (s, v) => s with { ZigzagPenalty = v }),
        new("complexity weight", .3, 2, s => s.ComplexityWeight, (s, v) => s with { ComplexityWeight = v }),
    ];

    public void Run(TrackerSettings start, TimeSpan time, Action<TuningStep> report, CancellationToken cancel = default)
    {
        var random = new Random(seed);
        var clock = System.Diagnostics.Stopwatch.StartNew();
        TrackerSettings best = start;
        double[] bestErrors = Errors(best, training, cancel);
        report(new("starting point", bestErrors.Average(), false, best));

        while (clock.Elapsed < time)
        {
            TrackerSettings trial = best;
            var changes = new List<string>();
            foreach (Knob knob in random.GetItems(Knobs, random.Next(1, 3)).Distinct())
            {
                double factor = Math.Exp((random.Next(2) == 0 ? -1 : 1) * (.1 + .4 * random.NextDouble()));
                double value = Math.Clamp(knob.Get(trial) * factor, knob.Min, knob.Max);
                changes.Add($"{knob.Name} {knob.Get(trial):0.##} -> {value:0.##}");
                trial = knob.Set(trial, value);
            }
            string change = string.Join(", ", changes);

            // Cheap trial on a random third.
            int[] sample = Enumerable.Range(0, training.Count).ToArray();
            random.Shuffle(sample);
            sample = sample[..(training.Count / 3)];
            double[] quick = Errors(trial, sample.Select(i => training[i]).ToList(), cancel);
            if (quick.Average() > sample.Average(i => bestErrors[i]) - .1)
            {
                report(new(change + " (quick trial)", bestErrors.Average() + quick.Average() - sample.Average(i => bestErrors[i]), false, trial));
                continue;
            }

            double[] errors = Errors(trial, training, cancel);
            double[] gains = errors.Zip(bestErrors, (now, before) => before - now).ToArray();
            double gain = gains.Average();
            double standardError = Math.Sqrt(gains.Average(g => (g - gain) * (g - gain)) / gains.Length);
            bool accepted = gain > 0.1 && gain > standardError;
            report(new(change, errors.Average(), accepted, trial));
            if (accepted) { best = trial; bestErrors = errors; }
        }

        // Finally set the reported uncertainty so that about 80% of real ranges fall inside the interval.
        double[] stretches = Evaluator.Run(training, best, diagnose: false, cancel: cancel).Select(r => r.IntervalStretch).Order().ToArray();
        TrackerSettings calibrated = best with
        {
            UncertaintyScale = Math.Clamp(best.UncertaintyScale * stretches[(int)(.8 * stretches.Length)], .5, 5),
        };
        report(new($"uncertainty scale {best.UncertaintyScale:0.##} -> {calibrated.UncertaintyScale:0.##}", bestErrors.Average(), true, calibrated));
        calibrated = Calibration.Learn(calibrated, training, cancel);
        report(new("confidence corrections", bestErrors.Average(), true, calibrated));
    }

    private static double[] Errors(TrackerSettings settings, IReadOnlyList<Scenario> scenarios, CancellationToken cancel) =>
        Evaluator.Run(scenarios, settings, diagnose: false, cancel: cancel).Select(r => Math.Min(r.TrackErrorPercent, Evaluator.ErrorCap)).ToArray();
}
