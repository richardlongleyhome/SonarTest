namespace Sonar.Core.Tracking;

/// <summary>
/// Corrects a raw confidence so that, for example, answers given 70% turn out right about 70% of the time.
/// Works on log odds: an offset of 0 and a slope of 1 change nothing.
/// </summary>
public readonly record struct Calibration(double Offset, double Slope)
{
    public static readonly Calibration None = new(0, 1);

    public double Apply(double raw) => 1 / (1 + Math.Exp(-Offset - Slope * LogOdds(raw)));

    private static double LogOdds(double p)
    {
        p = Math.Clamp(p, .01, .99); // raw figures come from a limited number of trials, so none is truly certain
        return Math.Log(p / (1 - p));
    }

    /// <summary>Finds the correction that best explains which answers were right (logistic regression by Newton's method).</summary>
    public static Calibration Fit(IReadOnlyList<(double Raw, bool Right)> answers)
    {
        const double Caution = 1; // holds the correction near "none" when there is little to learn from
        double a = 0, b = 1;
        for (int i = 0; i < 50; i++)
        {
            double ga = -Caution * a, gb = -Caution * (b - 1), haa = Caution, hab = 0, hbb = Caution;
            foreach (var (raw, right) in answers)
            {
                double x = LogOdds(raw), p = 1 / (1 + Math.Exp(-a - b * x)), miss = (right ? 1 : 0) - p, w = p * (1 - p);
                ga += miss; gb += miss * x;
                haa += w; hab += w * x; hbb += w * x * x;
            }
            double det = haa * hbb - hab * hab, da = (hbb * ga - hab * gb) / det, db = (haa * gb - hab * ga) / det;
            a += Math.Clamp(da, -1, 1); b += Math.Clamp(db, -1, 1);
            if (Math.Abs(da) + Math.Abs(db) < 1e-9) break;
        }
        return new Calibration(a, Math.Max(b, 0)); // more raw confidence must never mean less
    }

    /// <summary>
    /// Sets both confidence corrections from scenarios with known answers. Each is judged part way through as well as
    /// at the end, because the viewer shows confidence throughout a run.
    /// </summary>
    public static TrackerSettings Learn(TrackerSettings settings, IReadOnlyList<Scenario> training, CancellationToken cancel = default)
    {
        TrackerSettings raw = settings with { PositionCalibration = None, TrackCalibration = None };
        List<Judged> judged = Evaluator.JudgePartWay(training, raw, [.25, .5, .75, 1], cancel);
        return settings with
        {
            PositionCalibration = Fit(judged.Select(j => (j.Estimate.PositionConfidence, j.Position.IsGood)).ToList()),
            TrackCalibration = Fit(judged.Select(j => (j.Estimate.TrackConfidence, j.IsTrackGood)).ToList()),
        };
    }
}
