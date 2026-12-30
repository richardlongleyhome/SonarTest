using System.Numerics;

namespace Sonar.Core.Tracking;

/// <summary>Scores and refines hypotheses against one set of bearings (Levenberg-Marquardt least squares).</summary>
internal sealed class Fitter
{
    private const double HeadingSpread = 104, BearingSpread = 10; // degrees; 104 is the spread of "any direction"
    private const double Step = 1e-5;

    private readonly TrackerSettings _s;
    private readonly double[] _times, _subX, _subY, _bearing, _weight;
    private readonly double _duration, _firstBearing, _originX, _originY;
    private readonly double[] _x, _y, _x2, _y2;
    private readonly double[] _excess = new double[64], _excess2 = new double[64];

    public Fitter(TrackerSettings settings, TrackingInput input, double blockSeconds)
    {
        _s = settings;
        IReadOnlyList<Observation> o = input.Observations;
        double interval = double.MaxValue;
        for (int i = 1; i < o.Count; i++) interval = Math.Min(interval, o[i].Time - o[i - 1].Time);
        int block = Math.Max(1, (int)Math.Round(blockSeconds / interval));
        // Bearings are averaged in blocks, but never across a gap when the sonar was deaf.
        var starts = new List<int>();
        for (int i = 0; i < o.Count; i++)
            if (i == 0 || i - starts[^1] == block || o[i].Time - o[i - 1].Time > 1.5 * interval) starts.Add(i);
        int n = starts.Count;
        _times = new double[n]; _subX = new double[n]; _subY = new double[n]; _bearing = new double[n]; _weight = new double[n];
        for (int b = 0; b < n; b++)
        {
            int from = starts[b], count = (b + 1 < n ? starts[b + 1] : o.Count) - from;
            double offset = 0;
            for (int i = from; i < from + count; i++)
            {
                _times[b] += o[i].Time / count; _subX[b] += o[i].SubX / count; _subY[b] += o[i].SubY / count;
                offset += Units.Wrap180(o[i].Bearing - o[from].Bearing) / count;
            }
            _bearing[b] = Units.ToRadians(o[from].Bearing + offset);
            _weight[b] = Math.Sqrt(count) / Units.ToRadians(input.BearingSigma);
        }
        _duration = o[^1].Time;
        _originX = o[0].SubX; _originY = o[0].SubY;
        // Averaging the first minute or so gives a steadier centre than one reading.
        int early = Math.Min(o.Count, 10);
        _firstBearing = o[0].Bearing + Enumerable.Range(0, early).Average(i => Units.Wrap180(o[i].Bearing - o[0].Bearing));
        _x = new double[n]; _y = new double[n]; _x2 = new double[n]; _y2 = new double[n];
    }

    public double Duration => _duration;
    /// <summary>Number of (averaged) bearings being fitted.</summary>
    public int Count => _times.Length;

    // Conversions between physical values and scaled unknowns.
    public double RangeU(double range) => Math.Log(range / _s.TypicalRange) / _s.RangeSpread;
    public double SpeedU(double ms) => Math.Log(Units.MsToKnots(ms) / _s.TypicalSpeedKnots) / _s.SpeedSpread;
    public double HeadingU(double degrees) => degrees / HeadingSpread;
    public double TimeU(double t) => (t / _duration - .5) * Math.Sqrt(12);
    public double TurnU(double degrees) => degrees / _s.TurnSpread;
    public double RadiusU(double metres) => Math.Log(metres / _s.TypicalTurnRadius) / _s.TurnRadiusSpread;
    public double TurnScale => _s.TurnSpread;
    public double ReturnScale => _s.ReturnSpread;
    public double LegU(double seconds) => Math.Log(seconds / _s.TypicalZigzagLeg) / _s.ZigzagLegSpread;
    public double RatioU(double ratio) => Math.Log(ratio) / _s.SpeedChangeSpread;
    public double BearingU(double bearing) => Units.Wrap180(bearing - _firstBearing) / BearingSpread;

    public ShipMotion ToMotion(ManoeuvreKind[] kinds, double[] u)
    {
        double bearing = Units.ToRadians(_firstBearing + u[0] * BearingSpread);
        double range = _s.TypicalRange * Math.Exp(u[1] * _s.RangeSpread);
        var manoeuvres = new List<Manoeuvre>(kinds.Length);
        double startSpeed = Units.KnotsToMs(_s.TypicalSpeedKnots * Math.Exp(u[3] * _s.SpeedSpread)), speed = startSpeed, previousTurn = 0;
        int k = 4;
        for (int i = 0; i < kinds.Length; i++)
        {
            double time = (u[k++] / Math.Sqrt(12) + .5) * _duration, turn = 0, rate = 1, ratio = 1;
            if (Hypothesis.IsZigzag(kinds[i]))
            {
                AddZigzag(manoeuvres, kinds[i], time, u[k++] * _s.TurnSpread, Rate(u[k++], speed),
                    Math.Max(60, _s.TypicalZigzagLeg * Math.Exp(u[k++] * _s.ZigzagLegSpread)));
                continue;
            }
            if (kinds[i].HasFlag(ManoeuvreKind.Turn) || kinds[i] == ManoeuvreKind.Return)
            {
                turn = kinds[i] == ManoeuvreKind.Return ? u[k++] * _s.ReturnSpread - previousTurn : u[k++] * _s.TurnSpread;
                rate = Rate(u[k++], speed);
                previousTurn = turn;
            }
            if (kinds[i].HasFlag(ManoeuvreKind.Speed)) ratio = Math.Exp(u[k++] * _s.SpeedChangeSpread);
            speed *= ratio;
            manoeuvres.Add(new Manoeuvre(kinds[i], time, turn, rate, ratio));
        }
        return new ShipMotion(
            _originX + range * Math.Sin(bearing), _originY + range * Math.Cos(bearing), u[2] * HeadingSpread,
            startSpeed, _s.Acceleration, manoeuvres);
    }

    /// <summary>Turn rate in degrees per second, from a scaled turning radius and a speed.</summary>
    private double Rate(double radiusU, double speed) =>
        Units.ToDegrees(speed / (_s.TypicalTurnRadius * Math.Exp(radiusU * _s.TurnRadiusSpread)));

    private static int LimitCount(ManoeuvreKind[] kinds) => 1 + 2 * kinds.Length;

    /// <summary>
    /// How far a candidate is beyond what a ship can do: zero within the limits, then rising steeply.
    /// One entry for the starting speed, then a speed and a turning radius for each manoeuvre.
    /// </summary>
    private void Limits(ManoeuvreKind[] kinds, double[] u, double[] excess)
    {
        const double SpeedMargin = .03, RadiusMargin = .05; // fractions beyond a limit that cost one unit
        double lnSpeed = Math.Log(_s.TypicalSpeedKnots / _s.MaxSpeedKnots) + u[3] * _s.SpeedSpread;
        excess[0] = Math.Max(0, lnSpeed) / SpeedMargin;
        for (int i = 0, at = 4; i < kinds.Length; at += Hypothesis.Size(kinds[i++]))
        {
            if (kinds[i].HasFlag(ManoeuvreKind.Speed)) lnSpeed += u[at + Hypothesis.Size(kinds[i]) - 1] * _s.SpeedChangeSpread;
            excess[2 * i + 1] = Math.Max(0, lnSpeed) / SpeedMargin;
            excess[2 * i + 2] = kinds[i] == ManoeuvreKind.Speed ? 0
                : Math.Max(0, Math.Log(_s.MinTurnRadius / _s.TypicalTurnRadius) - u[at + 2] * _s.TurnRadiusSpread) / RadiusMargin;
        }
    }

    private void AddZigzag(List<Manoeuvre> list, ManoeuvreKind kind, double first, double turn, double rate, double leg)
    {
        double end = kind == ManoeuvreKind.ZigzagEnded ? _duration - leg / 2 : _duration;
        int side = 1;
        for (double t = first; t < end; t += leg, side = -side)
            list.Add(new Manoeuvre(ManoeuvreKind.Turn, t, side * (t == first ? turn / 2 : turn), rate, 1));
    }

    /// <summary>True where a scaled unknown has a preferred value. Heading and time do not: all are equally likely.</summary>
    private static bool[] HasPreference(ManoeuvreKind[] kinds, int n)
    {
        var result = new bool[n];
        Array.Fill(result, true);
        result[2] = false;
        for (int i = 0, k = 4; i < kinds.Length; k += Hypothesis.Size(kinds[i++])) result[k] = false;
        return result;
    }

    private double Cost(ManoeuvreKind[] kinds, double[] u, bool[] preference)
    {
        ToMotion(kinds, u).Positions(_times, _x, _y);
        double cost = 0;
        for (int i = 0; i < _times.Length; i++)
        {
            double r = Residual(i);
            cost += r * r;
        }
        for (int k = 0; k < u.Length; k++) if (preference[k]) cost += u[k] * u[k];
        Limits(kinds, u, _excess);
        for (int j = 0; j < LimitCount(kinds); j++) cost += _excess[j] * _excess[j];
        return cost;
    }

    private double Residual(int i)
    {
        double angle = _bearing[i] - Math.Atan2(_x[i] - _subX[i], _y[i] - _subY[i]);
        return (angle - 2 * Math.PI * Math.Round(angle / (2 * Math.PI))) * _weight[i];
    }

    /// <summary>Sum of products, several at a time. This is where most of the fitting time goes.</summary>
    private static double Dot(double[] a, double[] b)
    {
        Vector<double> total = Vector<double>.Zero;
        int i = 0;
        for (; i <= a.Length - Vector<double>.Count; i += Vector<double>.Count) total += new Vector<double>(a, i) * new Vector<double>(b, i);
        double sum = Vector.Sum(total);
        for (; i < a.Length; i++) sum += a[i] * b[i];
        return sum;
    }

    /// <summary>Change in weighted bearing for a given movement of the ship.</summary>
    private double BearingSlope(int i, double moveX, double moveY)
    {
        double dx = _x[i] - _subX[i], dy = _y[i] - _subY[i];
        return (dy * moveX - dx * moveY) / (dx * dx + dy * dy + 1) * _weight[i];
    }

    /// <summary>Builds the curvature matrix and downhill direction at u. Leaves positions for u in _x, _y.</summary>
    private void Linearise(ManoeuvreKind[] kinds, double[] u, bool[] preference, double[,] h, double[] g, double[][] slopes)
    {
        int n = u.Length, m = _times.Length, limits = LimitCount(kinds);
        ShipMotion motion = ToMotion(kinds, u);
        motion.Positions(_times, _x, _y);
        Limits(kinds, u, _excess);
        for (int k = 0; k < n; k++)
        {
            double keep = u[k];
            u[k] = keep + Step;
            double[] slope = slopes[k];
            if (k < 2) // bearing and range slide the whole track
            {
                ShipMotion moved = ToMotion([], u);
                double shiftX = (moved.StartX - motion.StartX) / Step, shiftY = (moved.StartY - motion.StartY) / Step;
                for (int i = 0; i < m; i++) slope[i] = BearingSlope(i, shiftX, shiftY);
            }
            else if (k == 2) // heading swings the whole track about its start
            {
                double angle = Units.ToRadians(HeadingSpread);
                for (int i = 0; i < m; i++) slope[i] = BearingSlope(i, (_y[i] - motion.StartY) * angle, (motion.StartX - _x[i]) * angle);
            }
            else
            {
                ToMotion(kinds, u).Positions(_times, _x2, _y2);
                for (int i = 0; i < m; i++) slope[i] = BearingSlope(i, (_x2[i] - _x[i]) / Step, (_y2[i] - _y[i]) / Step);
            }
            Limits(kinds, u, _excess2);
            for (int j = 0; j < limits; j++) slope[m + j] = (_excess2[j] - _excess[j]) / Step;
            u[k] = keep;
        }
        var residuals = new double[m + limits];
        for (int i = 0; i < m; i++) residuals[i] = Residual(i);
        for (int j = 0; j < limits; j++) residuals[m + j] = -_excess[j];
        for (int k = 0; k < n; k++) g[k] = Dot(slopes[k], residuals);
        for (int a = 0; a < n; a++)
        {
            for (int b = 0; b <= a; b++)
                h[a, b] = h[b, a] = Dot(slopes[a], slopes[b]);
            h[a, a] += 1;
            if (preference[a]) g[a] -= u[a];
        }
    }

    /// <summary>Improves a hypothesis in place.</summary>
    public void Refine(Hypothesis hyp, int iterations)
    {
        int n = hyp.U.Length;
        bool[] preference = HasPreference(hyp.Kinds, n);
        var h = new double[n, n]; var l = new double[n, n];
        var g = new double[n]; var step = new double[n]; var trial = new double[n];
        double[][] slopes = NewSlopes(n, hyp.Kinds);
        double cost = Cost(hyp.Kinds, hyp.U, preference), damping = 1e-2;

        for (int iteration = 0; iteration < iterations; iteration++)
        {
            Linearise(hyp.Kinds, hyp.U, preference, h, g, slopes);
            bool improved = false;
            double gain = 0;
            for (int attempt = 0; attempt < 6 && !improved; attempt++)
            {
                if (Factorise(h, damping, l))
                {
                    Solve(l, g, step);
                    for (int k = 0; k < n; k++) trial[k] = hyp.U[k] + Math.Clamp(step[k], -1, 1);
                    KeepTimesInside(hyp.Kinds, trial);
                    double trialCost = Cost(hyp.Kinds, trial, preference);
                    if (trialCost < cost)
                    {
                        gain = cost - trialCost;
                        cost = trialCost;
                        Array.Copy(trial, hyp.U, n);
                        damping = Math.Max(damping / 8, 1e-9);
                        improved = true;
                        break;
                    }
                }
                damping *= 8;
            }
            if (!improved || gain < 1e-3) break;
        }
        hyp.Cost = cost;
    }

    /// <summary>Works out the complexity charge and the uncertainty in final range.</summary>
    public void Assess(Hypothesis hyp)
    {
        int n = hyp.U.Length, last = _times.Length - 1;
        var h = new double[n, n]; var l = new double[n, n]; var g = new double[n];
        Linearise(hyp.Kinds, hyp.U, HasPreference(hyp.Kinds, n), h, g, NewSlopes(n, hyp.Kinds));
        if (!Factorise(h, 1e-9, l)) { hyp.Score = double.MaxValue; return; }

        double logDeterminant = 0;
        for (int k = 0; k < n; k++) logDeterminant += 2 * Math.Log(l[k, k]);
        double penalty = 0;
        foreach (ManoeuvreKind kind in hyp.Kinds)
            penalty += Hypothesis.IsZigzag(kind) ? _s.ZigzagPenalty : kind == ManoeuvreKind.Return ? _s.ReturnPenalty : (kind.HasFlag(ManoeuvreKind.Turn) ? _s.TurnPenalty : 0) + (kind.HasFlag(ManoeuvreKind.Speed) ? _s.SpeedChangePenalty : 0);
        hyp.Score = hyp.Cost + _s.ComplexityWeight * logDeterminant + penalty;

        var (lnRange, course) = AtEnd(hyp.U);
        var rangeSlope = new double[n]; var courseSlope = new double[n];
        for (int k = 0; k < n; k++)
        {
            double keep = hyp.U[k];
            hyp.U[k] = keep + Step;
            var (movedRange, movedCourse) = AtEnd(hyp.U);
            hyp.U[k] = keep;
            rangeSlope[k] = (movedRange - lnRange) / Step;
            courseSlope[k] = Units.Wrap180(movedCourse - course) / Step;
        }
        hyp.LnFinalRange = lnRange;
        hyp.LnFinalRangeSigma = Spread(l, rangeSlope);
        hyp.FinalCourse = course;
        hyp.FinalCourseSigma = Spread(l, courseSlope);

        (double LnRange, double Course) AtEnd(double[] u)
        {
            ShipMotion motion = ToMotion(hyp.Kinds, u);
            motion.Positions(_times, _x2, _y2);
            Span<double> x = stackalloc double[2], y = stackalloc double[2];
            motion.Positions([_duration - 1, _duration], x, y);
            return (Math.Log(Units.Distance(_subX[last], _subY[last], _x2[last], _y2[last]) + 1), Units.Bearing(x[0], y[0], x[1], y[1]));
        }
    }

    /// <summary>Standard deviation of a quantity, given how it changes with each unknown and the factorised curvature.</summary>
    private static double Spread(double[,] l, double[] slope)
    {
        double variance = 0;
        var z = new double[slope.Length];
        for (int i = 0; i < z.Length; i++) // z = L^-1 slope, so z'z = slope' H^-1 slope
        {
            double sum = slope[i];
            for (int k = 0; k < i; k++) sum -= l[i, k] * z[k];
            z[i] = sum / l[i, i];
            variance += z[i] * z[i];
        }
        return Math.Sqrt(variance);
    }

    /// <summary>
    /// The same track reversed along the line of sight: a ship closing becomes one opening, and the other way round.
    /// Movement across the line of sight, which is what bearings show best, is kept.
    /// </summary>
    public Hypothesis Mirror(Hypothesis hyp)
    {
        ShipMotion motion = ToMotion(hyp.Kinds, hyp.U);
        motion.Positions(_times, _x2, _y2);
        int mid = _times.Length / 2;
        double sight = Units.Bearing(_subX[mid], _subY[mid], _x2[mid], _y2[mid]), a = Units.ToRadians(sight);
        // Reflect the start in the line through the middle of the track, square to the line of sight.
        double along = (motion.StartX - _x2[mid]) * Math.Sin(a) + (motion.StartY - _y2[mid]) * Math.Cos(a);
        double x = motion.StartX - 2 * along * Math.Sin(a), y = motion.StartY - 2 * along * Math.Cos(a);

        var u = (double[])hyp.U.Clone();
        u[0] = BearingU(Units.Bearing(_originX, _originY, x, y));
        u[1] = RangeU(Math.Max(500, Units.Distance(_originX, _originY, x, y)));
        u[2] = HeadingU(2 * sight + 180 - motion.Heading);
        for (int i = 0, at = 4; i < hyp.Kinds.Length; at += Hypothesis.Size(hyp.Kinds[i++]))
            if (hyp.Kinds[i] != ManoeuvreKind.Speed) u[at + 1] = -u[at + 1];
        return new Hypothesis(hyp.Kinds, u);
    }

    /// <summary>The ship's position relative to the submarine at up to 40 moments.</summary>
    public double[,] RelativeTrack(Hypothesis hyp)
    {
        ToMotion(hyp.Kinds, hyp.U).Positions(_times, _x, _y);
        int points = Math.Min(40, _times.Length);
        var track = new double[points, 2];
        for (int p = 0; p < points; p++)
        {
            int i = p * (_times.Length - 1) / Math.Max(1, points - 1);
            track[p, 0] = _x[i] - _subX[i];
            track[p, 1] = _y[i] - _subY[i];
        }
        return track;
    }

    /// <summary>The ship's position, course and speed when last heard, relative to the submarine.</summary>
    public Fix FinalFix(ManoeuvreKind[] kinds, double[] u)
    {
        var (x, y, course, speed) = ToMotion(kinds, u).At(_duration);
        return new Fix(Units.Distance(_subX[^1], _subY[^1], x, y), course, speed);
    }

    /// <summary>Random variations on a refined hypothesis, spread as widely as the bearings leave it uncertain.</summary>
    public List<Hypothesis> Variations(Hypothesis hyp, Random random, int count)
    {
        int n = hyp.U.Length;
        var h = new double[n, n]; var l = new double[n, n];
        Linearise(hyp.Kinds, hyp.U, HasPreference(hyp.Kinds, n), h, new double[n], NewSlopes(n, hyp.Kinds));
        if (!Factorise(h, 1e-9, l)) return [hyp];
        var found = new List<Hypothesis>(count);
        for (int c = 0; c < count; c++)
        {
            var step = new double[n];
            for (int i = n - 1; i >= 0; i--) // solves L' step = z, so the steps have covariance H^-1
            {
                double sum = Movements.Gaussian(random);
                for (int k = i + 1; k < n; k++) sum -= l[k, i] * step[k];
                step[i] = sum / l[i, i];
            }
            for (int i = 0; i < n; i++) step[i] += hyp.U[i];
            KeepTimesInside(hyp.Kinds, step);
            found.Add(new Hypothesis(hyp.Kinds, step));
        }
        return found;
    }

    private double[][] NewSlopes(int n, ManoeuvreKind[] kinds)
    {
        var slopes = new double[n][];
        for (int k = 0; k < n; k++) slopes[k] = new double[_times.Length + LimitCount(kinds)];
        return slopes;
    }

    private static void KeepTimesInside(ManoeuvreKind[] kinds, double[] u)
    {
        double limit = Math.Sqrt(3);
        for (int i = 0, k = 4; i < kinds.Length; k += Hypothesis.Size(kinds[i++])) u[k] = Math.Clamp(u[k], -limit, limit);
    }

    private static bool Factorise(double[,] h, double damping, double[,] l)
    {
        int n = h.GetLength(0);
        for (int i = 0; i < n; i++)
            for (int j = 0; j <= i; j++)
            {
                double sum = i == j ? h[i, i] * (1 + damping) : h[i, j];
                for (int k = 0; k < j; k++) sum -= l[i, k] * l[j, k];
                if (i != j) l[i, j] = sum / l[j, j];
                else if (sum > 0) l[i, i] = Math.Sqrt(sum);
                else return false; // also catches NaN
            }
        return true;
    }

    private static void Solve(double[,] l, double[] g, double[] x)
    {
        int n = g.Length;
        for (int i = 0; i < n; i++)
        {
            double sum = g[i];
            for (int k = 0; k < i; k++) sum -= l[i, k] * x[k];
            x[i] = sum / l[i, i];
        }
        for (int i = n - 1; i >= 0; i--)
        {
            double sum = x[i];
            for (int k = i + 1; k < n; k++) sum -= l[k, i] * x[k];
            x[i] = sum / l[i, i];
        }
    }
}
