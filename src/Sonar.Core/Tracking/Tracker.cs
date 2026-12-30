namespace Sonar.Core.Tracking;

/// <summary>The tracker's answer. RangeLow to RangeHigh should contain the real final range about 80% of the time.</summary>
/// <param name="CourseConfidence">Belief, from 0 to 1, that the ship's final course is within 45 degrees of the estimate.</param>
/// <param name="RivalCourse">The most believable final course more than 90 degrees from the estimate, if worth mentioning.</param>
/// <param name="Score">Score of the best-fitting candidate; lower is better.</param>
/// <param name="PositionConfidence">Belief, from 0 to 1, that the final range, course and speed are all within the limits in <see cref="Success"/>.</param>
/// <param name="TrackConfidence">Belief, from 0 to 1, that the whole track is within the limit in <see cref="Success"/>.</param>
public sealed record TrackEstimate(ShipMotion Motion, double FinalRange, double RangeLow, double RangeMedian, double RangeHigh,
    double CourseConfidence, double? RivalCourse, double Score, double PositionConfidence, double TrackConfidence)
{
    /// <summary>Half the width of the range interval, as a percentage of the estimated range.</summary>
    public double UncertaintyPercent => 50 * (RangeHigh - RangeLow) / FinalRange;
    /// <summary>Never certain while an opposite course remains believable.</summary>
    public bool IsDirectionCertain => CourseConfidence >= .8 && RivalCourse is null;
}

/// <summary>
/// Estimates a ship's track from bearings alone. It sees only <see cref="TrackingInput"/>.
/// Straight tracks are tried first, then manoeuvres are added one at a time while the evidence supports them.
/// </summary>
public sealed class Tracker(TrackerSettings settings)
{
    public const int FewestReadings = 5;
    private const double SearchBlockSeconds = 30;
    private static readonly double[] Ranges = [3_000, 5_500, 9_000, 14_000, 21_000];
    private static readonly double[] TrialTurns = [-360, -160, -60, 60, 160, 360];

    public TrackEstimate Estimate(TrackingInput input)
    {
        if (input.Observations.Count < FewestReadings) throw new ArgumentException($"At least {FewestReadings} readings are needed.");
        var search = new Fitter(settings, input, SearchBlockSeconds);
        List<Hypothesis> level = Best(search, StraightSeeds(search));
        var all = new List<Hypothesis>(level);
        double bestScore = level[0].Score;
        int levelsWithoutGain = 0;

        List<Hypothesis> fromPieces = settings is { JoinPieces: true, MaxManoeuvres: > 0 } ? JoinedSeeds(search, input) : [];
        for (int count = 1; count <= settings.MaxManoeuvres && levelsWithoutGain < 2; count++)
        {
            IEnumerable<Hypothesis> seeds = Expand(search, level);
            if (count == 1) seeds = seeds.Concat(SingleTurnSeeds(search));
            if (count == 2) seeds = seeds.Concat(DoglegSeeds(search));
            seeds = seeds.Concat(fromPieces.Where(h => h.Kinds.Length == count));
            level = Best(search, seeds);
            // Let the most promising turns include a change of speed, or be returns to an earlier course.
            level = Distinct(level.Concat(Best(search, level.SelectMany(AddSpeedChanges).Concat(level.SelectMany(p => AddReturns(search, p))).ToList())));
            if (level.Count == 0) break;
            all.AddRange(level);
            levelsWithoutGain = level[0].Score < bestScore - .5 ? 0 : levelsWithoutGain + 1;
            bestScore = Math.Min(bestScore, level[0].Score);
        }

        if (settings.MaxManoeuvres > 0) all.AddRange(Best(search, ZigzagSeeds(search)));

        if (settings.ChallengeDirection)
        {
            List<Hypothesis> rivals = Distinct(all).Select(search.Mirror).ToList();
            foreach (Hypothesis h in rivals) { search.Refine(h, 25); search.Assess(h); }
            all.AddRange(rivals);
        }

        // Finish the leading candidates using every reading.
        var full = new Fitter(settings, input, 0);
        List<Hypothesis> finalists = all.OrderBy(h => h.Score).Take(settings.BeamWidth * 2).ToList();
        foreach (Hypothesis h in finalists) { full.Refine(h, 20); full.Assess(h); }
        finalists = Distinct(finalists, settings.BeamWidth * 2);
        Hypothesis best = SafestChoice(full, finalists);
        var (low, median, high) = RangeInterval(finalists);
        var (certainty, rival) = JudgeCourse(finalists, best);
        var (position, track) = Confidences(full, finalists, best);
        return new TrackEstimate(full.ToMotion(best.Kinds, best.U), Math.Exp(best.LnFinalRange), low, median, high,
            certainty, rival, finalists[0].Score, settings.PositionCalibration.Apply(position), settings.TrackCalibration.Apply(track));
    }

    /// <summary>
    /// For diagnosis only: the score the tracker would give a supplied motion after polishing it.
    /// If this beats the tracker's own answer, the search missed a better track.
    /// </summary>
    public double ScoreOf(TrackingInput input, ShipMotion motion)
    {
        var fitter = new Fitter(settings, input, 0);
        double speed = motion.Speed;
        Observation first = input.Observations[0];
        var u = new List<double>
        {
            fitter.BearingU(Units.Bearing(first.SubX, first.SubY, motion.StartX, motion.StartY)),
            fitter.RangeU(Units.Distance(first.SubX, first.SubY, motion.StartX, motion.StartY)),
            fitter.HeadingU(motion.Heading), fitter.SpeedU(motion.Speed),
        };
        foreach (Manoeuvre m in motion.Manoeuvres)
        {
            u.Add(fitter.TimeU(m.MidTime));
            if (m.Kind.HasFlag(ManoeuvreKind.Turn)) { u.Add(fitter.TurnU(m.TurnDegrees)); u.Add(fitter.RadiusU(speed / Units.ToRadians(m.TurnRate))); }
            if (m.Kind.HasFlag(ManoeuvreKind.Speed)) u.Add(fitter.RatioU(m.SpeedRatio));
            speed *= m.SpeedRatio;
        }
        var hyp = new Hypothesis(motion.Manoeuvres.Select(m => m.Kind).ToArray(), u.ToArray());
        return AddReturns(fitter, hyp).Append(hyp).Min(h =>
        {
            fitter.Refine(h, 30);
            fitter.Assess(h);
            return h.Score;
        });
    }

    private IEnumerable<Hypothesis> StraightSeeds(Fitter f)
    {
        foreach (double range in Ranges)
            for (int heading = 0; heading < 360; heading += 30)
                foreach (double speed in (double[])[-.7, .7])
                    yield return new Hypothesis([], [0, f.RangeU(range), f.HeadingU(heading), speed]);
    }

    private IEnumerable<Hypothesis> SingleTurnSeeds(Fitter f)
    {
        for (int i = 1; i <= 7; i++)
            foreach (double turn in TrialTurns)
                for (int heading = 0; heading < 360; heading += 45)
                    foreach (double range in (double[])[4_500, 9_000, 17_000])
                        yield return new Hypothesis([ManoeuvreKind.Turn],
                            [0, f.RangeU(range), f.HeadingU(heading), 0, f.TimeU(f.Duration * i / 8), f.TurnU(turn), 0]);
    }

    private static IEnumerable<Hypothesis> DoglegSeeds(Fitter f)
    {
        foreach (double first in (double[])[.2, .35, .5])
            foreach (double second in (double[])[.55, .7, .85])
                foreach (double turn in (double[])[-60, 60])
                    for (int heading = 0; heading < 360; heading += 45)
                        foreach (double range in (double[])[4_500, 9_000, 17_000])
                            yield return new Hypothesis([ManoeuvreKind.Turn, ManoeuvreKind.Turn],
                                [0, f.RangeU(range), f.HeadingU(heading), 0,
                                 f.TimeU(f.Duration * first), f.TurnU(turn), 0, f.TimeU(f.Duration * second), f.TurnU(-turn), 0]);
    }

    private static IEnumerable<Hypothesis> ZigzagSeeds(Fitter f)
    {
        foreach (ManoeuvreKind kind in (ManoeuvreKind[])[ManoeuvreKind.Zigzag, ManoeuvreKind.ZigzagEnded])
            foreach (double leg in (double[])[220, 280, 340, 400])
                foreach (double first in (double[])[.4, .75, 1.1])
                    foreach (double turn in (double[])[-60, 60])
                        for (int heading = 0; heading < 360; heading += 45)
                            foreach (double range in (double[])[4_500, 9_000, 17_000])
                                yield return new Hypothesis([kind],
                                    [0, f.RangeU(range), f.HeadingU(heading), 0, f.TimeU(leg * first), f.TurnU(turn), 0, f.LegU(leg)]);
    }

    /// <summary>One straight stretch at an assumed range. Position is where the ship was at Start.</summary>
    private sealed record Piece(int From, int To, double Start, double End, double X, double Y, double Heading, double Speed, double Cost)
    {
        public (double X, double Y) At(double time)
        {
            double h = Units.ToRadians(Heading), run = Speed * (time - Start);
            return (X + run * Math.Sin(h), Y + run * Math.Cos(h));
        }
    }

    /// <summary>Two stretches that one ship may have sailed, meeting at Time.</summary>
    private sealed record Join(Piece A, Piece B, double Time, double Cost);

    /// <summary>
    /// Joins an earlier stretch to a later one. A stretch alone often fits equally well near-and-slow or far-and-fast,
    /// so each is fitted at several assumed ranges. Only some pairs of ranges let one ship get from the first stretch
    /// to the second without a jump or an unlikely change of speed, and those pairs become starting points.
    /// The whole track is refitted afterwards, so either stretch can still move if that suits the rest.
    /// </summary>
    private List<Hypothesis> JoinedSeeds(Fitter whole, TrackingInput input)
    {
        const int PairsKept = 16;
        List<Piece> pieces = FitPieces(input);
        return Pair(pieces, input.Observations).OrderBy(p => p.Cost).Take(PairsKept).SelectMany(p => SeedsFrom(whole, input.Observations[0], p)).ToList();
    }

    /// <summary>Fits a straight track to each stretch at each assumed range, keeping those that fit.</summary>
    private List<Piece> FitPieces(TrackingInput input)
    {
        const int FewestInPiece = 10;
        const double WorstFit = 1.6;
        IReadOnlyList<Observation> all = input.Observations;
        var pieces = new List<Piece>();
        foreach (int length in (int[])[3, 4, 5, 6])
            for (int from = 0; from + length <= 10; from++)
            {
                double start = from * all[^1].Time / 10, end = (from + length) * all[^1].Time / 10;
                TrackingInput heard = Between(input, start, end);
                if (heard.Observations.Count < FewestInPiece) continue;
                foreach (double range in (double[])[2_500, 4_000, 6_000, 9_000, 13_500, 20_000])
                {
                    var fitter = new Fitter(settings with { TypicalRange = range, RangeSpread = .1 }, heard, SearchBlockSeconds);
                    Hypothesis? best = null;
                    for (int heading = 0; heading < 360; heading += 45)
                    {
                        var h = new Hypothesis([], [0, 0, fitter.HeadingU(heading), 0]);
                        fitter.Refine(h, 12);
                        if (best is null || h.Cost < best.Cost) best = h;
                    }
                    if (best!.Cost > WorstFit * fitter.Count + 4) continue;
                    ShipMotion m = fitter.ToMotion([], best.U);
                    // Longer stretches always cost more, so compare how much worse than expected each one is.
                    pieces.Add(new Piece(from, from + length, start, end, m.StartX, m.StartY, m.Heading, m.Speed, best.Cost - fitter.Count));
                }
            }
        return pieces;
    }

    /// <summary>Every earlier stretch with every later one, and how believable it is that one ship sailed both.</summary>
    private List<Join> Pair(List<Piece> pieces, IReadOnlyList<Observation> all)
    {
        const int WidestGap = 2;
        const double JoinTolerance = .08; // a mismatch of 8% of the range costs one unit
        // The submarine's position at every twentieth of the run, which is where joins can fall.
        Observation[] places = Enumerable.Range(0, 21).Select(i => all.MinBy(o => Math.Abs(o.Time - i * all[^1].Time / 20))).ToArray();
        var pairs = new List<Join>();
        foreach (Piece a in pieces)
            foreach (Piece b in pieces)
            {
                if (b.From < a.To || b.From > a.To + WidestGap) continue;
                double time = (a.End + b.Start) / 2;
                var (ax, ay) = a.At(time);
                var (bx, by) = b.At(time);
                Observation near = places[a.To + b.From];
                double range = Units.Distance(near.SubX, near.SubY, (ax + bx) / 2, (ay + by) / 2);
                double jump = Units.Distance(ax, ay, bx, by) / (range * JoinTolerance);
                double change = Math.Log(b.Speed / a.Speed) / settings.SpeedChangeSpread;
                // Pairs that explain more of the run are worth more.
                int covered = a.To - a.From + b.To - b.From;
                pairs.Add(new Join(a, b, time, a.Cost + b.Cost + jump * jump + change * change - 3 * covered));
            }
        return pairs;
    }

    /// <summary>Starting points for the whole track: the two stretches joined by a turn, with or without a further turn before or after.</summary>
    private static List<Hypothesis> SeedsFrom(Fitter whole, Observation first, Join join)
    {
        var (a, b, time, _) = join;
        var seeds = new List<Hypothesis>();
        var (x, y) = a.At(0);
        double turn = Units.Wrap180(b.Heading - a.Heading);
        double[] start =
        [
            whole.BearingU(Units.Bearing(first.SubX, first.SubY, x, y)),
            whole.RangeU(Math.Max(500, Units.Distance(first.SubX, first.SubY, x, y))),
            whole.HeadingU(a.Heading), whole.SpeedU(a.Speed), whole.TimeU(time), whole.TurnU(turn), 0,
        ];
        seeds.Add(new Hypothesis([ManoeuvreKind.Turn], start));
        seeds.Add(new Hypothesis([ManoeuvreKind.TurnAndSpeed], [.. start, whole.RatioU(b.Speed / a.Speed)]));
        // The first or last part of the run may need a further turn.
        foreach (double extra in (double[])[-60, 60])
        {
            if (a.From > 0)
            {
                double heading = a.Heading - extra, h = Units.ToRadians(heading), run = a.Speed * a.Start;
                double sx = a.X - run * Math.Sin(h), sy = a.Y - run * Math.Cos(h);
                seeds.Add(new Hypothesis([ManoeuvreKind.Turn, ManoeuvreKind.Turn],
                [
                    whole.BearingU(Units.Bearing(first.SubX, first.SubY, sx, sy)),
                    whole.RangeU(Math.Max(500, Units.Distance(first.SubX, first.SubY, sx, sy))),
                    whole.HeadingU(heading), whole.SpeedU(a.Speed), whole.TimeU(a.Start), whole.TurnU(extra), 0, .. start[4..],
                ]));
            }
            if (b.To < 10)
                seeds.Add(new Hypothesis([ManoeuvreKind.Turn, ManoeuvreKind.Turn], [.. start, whole.TimeU(b.End), whole.TurnU(extra), 0]));
        }
        return seeds;
    }

    /// <summary>The readings from one stretch, with time counted from its start.</summary>
    private static TrackingInput Between(TrackingInput input, double start, double end) => input with
    {
        Observations = input.Observations.Where(o => o.Time >= start && o.Time <= end).Select(o => o with { Time = o.Time - start }).ToArray(),
    };

    /// <summary>
    /// Picks the finalist with the smallest expected error if any of the others were the truth, weighted by belief.
    /// This beats simply taking the best fit when several different tracks fit almost equally well.
    /// </summary>
    private static Hypothesis SafestChoice(Fitter f, List<Hypothesis> finalists)
    {
        double[] weights = Weights(finalists);
        double[][,] tracks = finalists.Select(h => f.RelativeTrack(h)).ToArray();
        Hypothesis best = finalists[0];
        double bestLoss = double.MaxValue;
        for (int i = 0; i < finalists.Count; i++)
        {
            double loss = 0;
            for (int j = 0; j < finalists.Count; j++)
            {
                if (weights[j] < 1e-4) continue;
                loss += weights[j] * Math.Min(1, TrackGap(tracks[i], tracks[j]));
            }
            if (loss < bestLoss) { bestLoss = loss; best = finalists[i]; }
        }
        return best;
    }

    /// <summary>Average distance between two tracks, as a fraction of the range of the second.</summary>
    private static double TrackGap(double[,] guess, double[,] real)
    {
        double error = 0;
        int points = real.GetLength(0);
        for (int p = 0; p < points; p++)
            error += Units.Distance(guess[p, 0], guess[p, 1], real[p, 0], real[p, 1]) / (Units.Distance(0, 0, real[p, 0], real[p, 1]) + 1);
        return error / points;
    }

    /// <summary>
    /// Supposes in turn that each of many believable tracks is the real one, and counts how often the chosen answer
    /// would then be right: about where the ship is now, and about its whole track.
    /// </summary>
    private (double Position, double Track) Confidences(Fitter f, List<Hypothesis> finalists, Hypothesis chosen)
    {
        const int Trials = 200;
        var random = new Random(1); // always the same, so that results repeat exactly
        double[] weights = Weights(finalists, settings.BeliefSoftness);
        Fix fix = f.FinalFix(chosen.Kinds, chosen.U);
        double[,] track = f.RelativeTrack(chosen);
        double total = 0, position = 0, whole = 0;
        for (int i = 0; i < finalists.Count; i++)
        {
            if (weights[i] < 1e-3) continue;
            List<Hypothesis> trials = f.Variations(finalists[i], random, Trials);
            total += weights[i];
            position += weights[i] * trials.Count(t => PositionError.Between(fix, f.FinalFix(t.Kinds, t.U)).IsGood) / trials.Count;
            whole += weights[i] * trials.Count(t => 100 * TrackGap(track, f.RelativeTrack(t)) < Success.TrackPercent) / trials.Count;
        }
        return (position / total, whole / total);
    }

    private static double[] Weights(List<Hypothesis> finalists, double softness = 1) =>
        finalists.Select(h => Math.Exp((finalists[0].Score - h.Score) / (2 * softness))).ToArray();

    /// <summary>How far the finalists agree with the chosen track's final course, and the strongest opposing course.</summary>
    private (double Certainty, double? Rival) JudgeCourse(List<Hypothesis> finalists, Hypothesis chosen)
    {
        const double Near = 45, Opposed = 90, WorthMentioning = .05;
        double[] weights = Weights(finalists, settings.BeliefSoftness);
        double total = weights.Sum(), agree = 0, opposed = 0, strongest = 0;
        double? rival = null;
        for (int i = 0; i < finalists.Count; i++)
        {
            double off = Units.Wrap180(finalists[i].FinalCourse - chosen.FinalCourse), sigma = Math.Max(.01, finalists[i].FinalCourseSigma);
            agree += weights[i] * (NormalCdf((Near - off) / sigma) - NormalCdf((-Near - off) / sigma));
            if (Math.Abs(off) <= Opposed) continue;
            opposed += weights[i];
            if (weights[i] > strongest) (strongest, rival) = (weights[i], finalists[i].FinalCourse);
        }
        return (Math.Clamp(agree / total, 0, 1), opposed / total >= WorthMentioning ? rival : null);
    }

    /// <summary>Adds one more manoeuvre, at a spread of times, to each hypothesis.</summary>
    private static IEnumerable<Hypothesis> Expand(Fitter f, List<Hypothesis> parents)
    {
        const int Slots = 12;
        foreach (Hypothesis p in parents)
            for (int i = 0; i < Slots; i++)
            {
                double time = f.TimeU(f.Duration * (i + .5) / Slots);
                foreach (double turn in TrialTurns)
                    yield return Insert(p, ManoeuvreKind.Turn, [time, f.TurnU(turn), 0]);
                yield return Insert(p, ManoeuvreKind.Speed, [time, .8]);
                yield return Insert(p, ManoeuvreKind.Speed, [time, -.8]);
            }
    }

    /// <summary>Inserts a manoeuvre in time order.</summary>
    private static Hypothesis Insert(Hypothesis p, ManoeuvreKind kind, double[] values)
    {
        int index = 0, at = 4;
        while (index < p.Kinds.Length && p.U[at] < values[0]) at += Hypothesis.Size(p.Kinds[index++]);
        return new Hypothesis(
            [.. p.Kinds[..index], kind, .. p.Kinds[index..]],
            [.. p.U[..at], .. values, .. p.U[at..]]);
    }

    private static IEnumerable<Hypothesis> AddSpeedChanges(Hypothesis p)
    {
        for (int i = 0, at = 4; i < p.Kinds.Length; at += Hypothesis.Size(p.Kinds[i++]))
        {
            if (p.Kinds[i] != ManoeuvreKind.Turn) continue;
            var kinds = (ManoeuvreKind[])p.Kinds.Clone();
            kinds[i] = ManoeuvreKind.TurnAndSpeed;
            foreach (double change in (double[])[-.8, .8])
                yield return new Hypothesis(kinds, [.. p.U[..(at + 3)], change, .. p.U[(at + 3)..]]);
        }
    }

    /// <summary>Tries treating each turn that follows another as a return to the course before it.</summary>
    private static List<Hypothesis> AddReturns(Fitter f, Hypothesis p)
    {
        var found = new List<Hypothesis>();
        double previous = double.NaN; // scaled size of the turn before, if there was a plain one
        for (int i = 0, at = 4; i < p.Kinds.Length; at += Hypothesis.Size(p.Kinds[i++]))
        {
            bool turn = p.Kinds[i] == ManoeuvreKind.Turn;
            if (turn && previous * p.U[at + 1] < 0)
            {
                var kinds = (ManoeuvreKind[])p.Kinds.Clone();
                var u = (double[])p.U.Clone();
                kinds[i] = ManoeuvreKind.Return;
                u[at + 1] = Math.Clamp((previous + p.U[at + 1]) * f.TurnScale / f.ReturnScale, -1, 1);
                found.Add(new Hypothesis(kinds, u));
            }
            if (p.Kinds[i] != ManoeuvreKind.Speed) previous = turn ? p.U[at + 1] : double.NaN;
        }
        return found;
    }

    /// <summary>Refines every seed briefly, the promising ones fully, and returns the best distinct results.</summary>
    private List<Hypothesis> Best(Fitter f, IEnumerable<Hypothesis> seeds)
    {
        List<Hypothesis> candidates = seeds.ToList();
        foreach (Hypothesis h in candidates) f.Refine(h, 3);
        candidates = candidates.OrderBy(h => h.Cost).Take(settings.RefineCount).ToList();
        foreach (Hypothesis h in candidates) { f.Refine(h, 25); f.Assess(h); }
        return Distinct(candidates);
    }

    private List<Hypothesis> Distinct(IEnumerable<Hypothesis> candidates, int? most = null)
    {
        var kept = new List<Hypothesis>();
        foreach (Hypothesis h in candidates.Where(h => h.Score < double.MaxValue).OrderBy(h => h.Score))
        {
            if (kept.Count == (most ?? settings.BeamWidth)) break;
            if (!kept.Any(k => k.Kinds.AsSpan().SequenceEqual(h.Kinds) && IsSame(k.U, h.U))) kept.Add(h);
        }
        return kept;

        static bool IsSame(double[] a, double[] b)
        {
            for (int i = 0; i < a.Length; i++) if (Math.Abs(a[i] - b[i]) > .1) return false;
            return true;
        }
    }

    /// <summary>The middle 80% of final range, blending all finalists according to how believable each is.</summary>
    private (double Low, double Median, double High) RangeInterval(List<Hypothesis> finalists)
    {
        double[] weights = Weights(finalists, settings.BeliefSoftness);
        double total = weights.Sum();
        double median = Quantile(.5);
        return (Math.Exp(median + (Quantile(.1) - median) * settings.UncertaintyScale), Math.Exp(median),
                Math.Exp(median + (Quantile(.9) - median) * settings.UncertaintyScale));

        double Quantile(double p)
        {
            double low = 0, high = 20; // ln metres
            for (int i = 0; i < 50; i++)
            {
                double mid = (low + high) / 2, below = 0;
                for (int k = 0; k < weights.Length; k++)
                    below += weights[k] * NormalCdf((mid - finalists[k].LnFinalRange) / finalists[k].LnFinalRangeSigma);
                if (below / total < p) low = mid; else high = mid;
            }
            return (low + high) / 2;
        }
    }

    /// <summary>A standard logistic approximation, accurate to about 0.0002.</summary>
    private static double NormalCdf(double z) => 1 / (1 + Math.Exp(-0.07056 * z * z * z - 1.5976 * z));
}
