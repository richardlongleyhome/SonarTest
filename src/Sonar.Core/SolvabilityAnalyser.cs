namespace Sonar.Core;

/// <summary>
/// Works out the best range accuracy that the geometry allows (the Cramer-Rao lower bound).
/// It assumes the algorithm already knows when the ship manoeuvred and what kind of manoeuvre it was,
/// but not the ship's position, course, speed, or the size of each change. A real algorithm knows less,
/// so this is optimistic: "Unsolvable" is a firm verdict, "Solvable" is not a promise.
/// </summary>
public static class SolvabilityAnalyser
{
    public const double SolvableBelowPercent = 10;
    public const double UnsolvableAbovePercent = 30;

    public static Solvability Classify(double rangeErrorPercent) =>
        rangeErrorPercent < SolvableBelowPercent ? Solvability.Solvable
        : rangeErrorPercent <= UnsolvableAbovePercent ? Solvability.Marginal
        : Solvability.Unsolvable;

    public static double BestCaseRangeErrorPercent(
        VesselPlan ship, VesselState[] submarine, int duration, int interval, double sigmaDegrees,
        Func<int, bool>? canHear = null)
    {
        // Each unknown: how to nudge it, the nudge size, and a very loose prior that only keeps the maths finite.
        var unknowns = new List<(Func<VesselPlan, double, VesselPlan> Nudge, double Step, double Prior)>
        {
            ((p, d) => p with { StartX = p.StartX + d }, 1, 50_000),
            ((p, d) => p with { StartY = p.StartY + d }, 1, 50_000),
            ((p, d) => p with { StartHeading = p.StartHeading + d }, .01, 360),
            ((p, d) => p with { StartSpeed = p.StartSpeed + d }, .001, 20),
        };
        for (int i = 0; i < ship.Orders.Count; i++)
        {
            int index = i;
            if (ship.Orders[i].TurnDegrees != 0)
                unknowns.Add(((p, d) => WithOrder(p, index, o => o with { TurnDegrees = o.TurnDegrees + d }), .01, 360));
            if (ship.Orders[i].NewSpeed is not null)
                unknowns.Add(((p, d) => WithOrder(p, index, o => o with { NewSpeed = o.NewSpeed + d }), .001, 20));
        }

        int n = unknowns.Count;
        int[] heard = Enumerable.Range(0, duration / interval + 1).Select(i => i * interval).Where(t => canHear?.Invoke(t) ?? true).ToArray();
        var bearingSlopes = new double[n][];
        var rangeSlope = new double[n];
        for (int k = 0; k < n; k++)
        {
            var (nudge, step, prior) = unknowns[k];
            VesselState[] plus = VesselSimulator.Run(nudge(ship, step), duration);
            VesselState[] minus = VesselSimulator.Run(nudge(ship, -step), duration);
            // Unknowns are scaled by their priors so the matrix is well behaved.
            bearingSlopes[k] = heard.Select(t =>
                Units.Wrap180(BearingAt(plus, t) - BearingAt(minus, t)) / (2 * step) * prior / sigmaDegrees).ToArray();
            rangeSlope[k] = (RangeAt(plus, duration) - RangeAt(minus, duration)) / (2 * step) * prior;
        }

        var information = new double[n, n];
        for (int a = 0; a < n; a++)
        {
            for (int b = 0; b < n; b++)
                information[a, b] = bearingSlopes[a].Zip(bearingSlopes[b], (p, q) => p * q).Sum();
            information[a, a] += 1; // the prior
        }

        double variance = InverseQuadraticForm(information, rangeSlope);
        double finalRange = RangeAt(VesselSimulator.Run(ship, duration), duration);
        return 100 * Math.Sqrt(variance) / finalRange;

        double BearingAt(VesselState[] s, int t) => Units.Bearing(submarine[t].X, submarine[t].Y, s[t].X, s[t].Y);
        double RangeAt(VesselState[] s, int t) => Units.Distance(submarine[t].X, submarine[t].Y, s[t].X, s[t].Y);
    }

    private static VesselPlan WithOrder(VesselPlan plan, int index, Func<Order, Order> change)
    {
        Order[] orders = plan.Orders.ToArray();
        orders[index] = change(orders[index]);
        return plan with { Orders = orders };
    }

    /// <summary>Computes g' M^-1 g for a symmetric positive definite M, by Cholesky factorisation.</summary>
    private static double InverseQuadraticForm(double[,] m, double[] g)
    {
        int n = g.Length;
        var l = new double[n, n];
        double total = 0;
        var z = new double[n];
        for (int i = 0; i < n; i++)
        {
            for (int j = 0; j <= i; j++)
            {
                double sum = m[i, j];
                for (int k = 0; k < j; k++) sum -= l[i, k] * l[j, k];
                if (i != j) l[i, j] = sum / l[j, j];
                else if (sum > 0) l[i, i] = Math.Sqrt(sum);
                else throw new InvalidOperationException("Information matrix is not positive definite.");
            }
            z[i] = g[i];
            for (int k = 0; k < i; k++) z[i] -= l[i, k] * z[k];
            z[i] /= l[i, i];
            total += z[i] * z[i];
        }
        return total;
    }
}
