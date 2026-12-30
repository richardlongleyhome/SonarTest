namespace Sonar.Core.Tracking;

[Flags]
public enum ManoeuvreKind
{
    Turn = 1, Speed = 2, TurnAndSpeed = 3,
    /// <summary>A regular weave: a half turn, then full turns to alternate sides, one per leg.</summary>
    Zigzag = 4,
    /// <summary>A regular weave whose last expected turn has not happened.</summary>
    ZigzagEnded = 8,
    /// <summary>A turn that undoes the turn before it, back to roughly the earlier course.</summary>
    Return = 16,
}

/// <summary>A believed manoeuvre. MidTime is halfway through the turn, or through the speed change if there is no turn.</summary>
public readonly record struct Manoeuvre(ManoeuvreKind Kind, double MidTime, double TurnDegrees, double TurnRate, double SpeedRatio);

/// <summary>A complete candidate for what the ship did.</summary>
public sealed record ShipMotion(double StartX, double StartY, double Heading, double Speed, double Acceleration, IReadOnlyList<Manoeuvre> Manoeuvres)
{
    /// <summary>Positions at the given times, which must be in ascending order.</summary>
    public void Positions(ReadOnlySpan<double> times, Span<double> xs, Span<double> ys)
    {
        var path = new Path { X = StartX, Y = StartY, Heading = Units.ToRadians(Heading), Speed = Speed };
        for (int k = 0; k < Manoeuvres.Count; k++)
        {
            Manoeuvre m = Manoeuvres[k];
            double turn = Units.ToRadians(m.TurnDegrees), change = path.Speed * (m.SpeedRatio - 1);
            double turning = turn == 0 ? 0 : Math.Abs(m.TurnDegrees) / m.TurnRate;
            double changing = Math.Abs(change) / Acceleration;
            double swing = turning > 0 ? turn / turning : 0, push = changing > 0 ? change / changing : 0;

            path.Advance(m.MidTime - (turning > 0 ? turning : changing) / 2 - path.Time, 0, 0, times, xs, ys);
            path.Advance(Math.Min(turning, changing), push, swing, times, xs, ys);
            if (turning > changing) path.Advance(turning - changing, 0, swing, times, xs, ys);
            else path.Advance(changing - turning, push, 0, times, xs, ys);
        }
        path.Advance(double.PositiveInfinity, 0, 0, times, xs, ys);
    }

    /// <summary>Position, course and speed at a time of at least one second.</summary>
    public (double X, double Y, double Course, double Speed) At(double time)
    {
        Span<double> x = stackalloc double[2], y = stackalloc double[2];
        Positions([time - 1, time], x, y);
        return (x[1], y[1], Units.Bearing(x[0], y[0], x[1], y[1]), Units.Distance(x[0], y[0], x[1], y[1]));
    }

    /// <summary>Follows the ship through stretches of steady acceleration and steady turning.</summary>
    private struct Path
    {
        public double X, Y, Heading, Speed, Time;
        private int _next;

        /// <param name="a">Acceleration in m/s per second.</param>
        /// <param name="w">Turn rate in radians per second.</param>
        public void Advance(double length, double a, double w, ReadOnlySpan<double> times, Span<double> xs, Span<double> ys)
        {
            if (length <= 0) return;
            double sin = Math.Sin(Heading), cos = Math.Cos(Heading), end = Time + length;
            if (w == 0)
            {
                for (; _next < times.Length && times[_next] < end; _next++)
                {
                    double s = times[_next] - Time, along = (Speed + a * s / 2) * s;
                    xs[_next] = X + along * sin;
                    ys[_next] = Y + along * cos;
                }
                if (double.IsInfinity(length)) return;
                X += (Speed + a * length / 2) * length * sin;
                Y += (Speed + a * length / 2) * length * cos;
            }
            else
            {
                // Exact integrals of (v + a s) sin(h + w s) and (v + a s) cos(h + w s).
                double h = Heading, v = Speed, p = v / w, q = a / (w * w);
                double x0 = X + p * cos - q * sin, y0 = Y - p * sin - q * cos;
                for (; _next < times.Length && times[_next] < end; _next++) At(times[_next] - Time, out xs[_next], out ys[_next]);
                At(length, out X, out Y);

                void At(double s, out double x, out double y)
                {
                    (double sn, double cs) = Math.SinCos(h + w * s);
                    double r = (v + a * s) / w;
                    x = x0 - r * cs + q * sn;
                    y = y0 + r * sn + q * cs;
                }
            }
            Heading += w * length;
            Speed += a * length;
            Time = end;
        }
    }
}

/// <summary>
/// A candidate held as a vector of scaled unknowns: each is measured in standard deviations from its typical value.
/// Order: bearing, ln range, heading, ln speed, then for each manoeuvre time, [turn, ln radius], [ln speed ratio].
/// A return holds its difference from the old course in place of the turn.
/// A zigzag is a single entry: time of first turn, full turn, ln radius, ln leg length.
/// </summary>
internal sealed class Hypothesis(ManoeuvreKind[] kinds, double[] u)
{
    public readonly ManoeuvreKind[] Kinds = kinds;
    public double[] U = u;
    public double Cost = double.MaxValue;   // misfit plus implausibility
    public double Score = double.MaxValue;  // Cost plus the charge for complexity
    public double LnFinalRange, LnFinalRangeSigma;
    public double FinalCourse, FinalCourseSigma; // degrees

    public static bool IsZigzag(ManoeuvreKind kind) => kind is ManoeuvreKind.Zigzag or ManoeuvreKind.ZigzagEnded;

    public static int Size(ManoeuvreKind kind) => IsZigzag(kind) ? 4 : kind == ManoeuvreKind.Return ? 3 :
        1 + (kind.HasFlag(ManoeuvreKind.Turn) ? 2 : 0) + (kind.HasFlag(ManoeuvreKind.Speed) ? 1 : 0);
}
