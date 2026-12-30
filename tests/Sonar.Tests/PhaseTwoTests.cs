using Sonar.Core;
using Sonar.Core.Tracking;
using Xunit;

namespace Sonar.Tests;

public class PhaseTwoTests
{
    private const int Duration = 1800, Interval = 10;
    private static readonly VesselPlan TurningSubmarine = new(0, 0, 60, 5, .05, [new Order(500, 120, 1), new Order(1100, -120, 1)]);

    [Fact]
    public void Tracker_motion_matches_the_simulator_through_turns()
    {
        // A turn, a turn that finishes before its speed change, a speed change alone, and one that finishes before its turn.
        var plan = new VesselPlan(100, 200, 30, 8, .05,
            [new Order(200, 90, 1), new Order(500, -60, 1, 12), new Order(900, 0, 0, 6), new Order(1200, 150, .5, 8)]);
        VesselState[] truth = VesselSimulator.Run(plan, Duration);
        var motion = new ShipMotion(100, 200, 30, 8, .05,
            [new(ManoeuvreKind.Turn, 245, 90, 1, 1), new(ManoeuvreKind.TurnAndSpeed, 530, -60, 1, 1.5),
             new(ManoeuvreKind.Speed, 960, 0, 1, .5), new(ManoeuvreKind.TurnAndSpeed, 1350, 150, .5, 8 / 6.0)]);
        double[] times = Enumerable.Range(0, Duration + 1).Select(t => (double)t).ToArray(), x = new double[times.Length], y = new double[times.Length];
        motion.Positions(times, x, y);
        for (int t = 0; t <= Duration; t++)
            Assert.True(Units.Distance(x[t], y[t], truth[t].X, truth[t].Y) < 1, $"Differs at {t} s");
    }

    [Fact]
    public void Finds_a_straight_track() => AssertFinds(new VesselPlan(2000, 8000, 110, 8, .1, []), 0);

    [Fact]
    public void Finds_a_track_with_a_turn() => AssertFinds(new VesselPlan(2000, 8000, 110, 8, .1, [new Order(800, 90, 1)]), 1);

    [Fact]
    public void Joining_pieces_finds_a_dogleg_that_the_plain_search_misses()
    {
        var ship = new VesselPlan(2000, 8000, 110, 8, .05, [new Order(500, 70, 1), new Order(1200, -70, 1)]);
        TrackingInput input = Input(ship, TurningSubmarine, .3);
        TrackEstimate estimate = new Tracker(new TrackerSettings()).Estimate(input);
        VesselState end = VesselSimulator.Run(ship, Duration)[^1];
        double[] x = new double[1], y = new double[1];
        estimate.Motion.Positions([Duration], x, y);
        Assert.InRange(Units.Distance(x[0], y[0], end.X, end.Y), 0, 1000);
    }

    [Fact]
    public void Never_believes_in_an_impossible_speed()
    {
        // A 60-knot contact: the best fit is impossible for a ship, so the answer must stay near the limit.
        TrackingInput input = Input(new VesselPlan(-9000, 9000, 90, 31, .1, []), TurningSubmarine, 2);
        Assert.InRange(Units.MsToKnots(new Tracker(new TrackerSettings()).Estimate(input).Motion.Speed), 0, 40);
    }

    [Fact]
    public void Works_on_a_partial_run_and_repeats_exactly()
    {
        TrackingInput all = Input(new VesselPlan(2000, 8000, 110, 8, .1, []), TurningSubmarine, .5);
        var early = all with { Observations = all.Observations.Take(20).ToArray() };
        var tracker = new Tracker(new TrackerSettings());
        TrackEstimate first = tracker.Estimate(early), second = tracker.Estimate(early), complete = tracker.Estimate(all);
        Assert.Equal(first.FinalRange, second.FinalRange);
        Assert.True(complete.UncertaintyPercent < first.UncertaintyPercent);
    }

    [Fact]
    public void Admits_uncertainty_when_the_submarine_never_manoeuvres()
    {
        TrackingInput input = Input(new VesselPlan(2000, 8000, 110, 8, .1, []), new VesselPlan(0, 0, 60, 5, .05, []), 1);
        Assert.True(new Tracker(new TrackerSettings()).Estimate(input).UncertaintyPercent > 20);
    }

    [Fact]
    public void Direction_is_certain_for_a_crossing_ship_and_doubted_when_it_moves_along_the_line_of_sight()
    {
        var tracker = new Tracker(new TrackerSettings());
        TrackEstimate crossing = tracker.Estimate(Input(new VesselPlan(-6000, 9000, 90, 8, .05, []), TurningSubmarine, .5));
        Assert.True(crossing.IsDirectionCertain);
        // Dead ahead throughout, with a submarine that never turns: the bearing is constant whether it closes or opens.
        TrackEstimate along = tracker.Estimate(Input(new VesselPlan(0, 15000, 180, 4, .05, []), new VesselPlan(0, 0, 0, 2, .05, []), 2));
        Assert.False(along.IsDirectionCertain);
        Assert.NotNull(along.RivalCourse);
    }

    [Fact]
    public void Settings_survive_saving()
    {
        string path = Path.Combine(Path.GetTempPath(), Guid.NewGuid() + ".json");
        try
        {
            var settings = new TrackerSettings { TurnPenalty = 7.25 };
            settings.Save(path);
            Assert.Equal(settings, TrackerSettings.LoadOrDefault(path));
        }
        finally { File.Delete(path); }
    }

    private static void AssertFinds(VesselPlan ship, int manoeuvres)
    {
        TrackEstimate estimate = new Tracker(new TrackerSettings()).Estimate(Input(ship, TurningSubmarine, .3));
        Assert.Equal(manoeuvres, estimate.Motion.Manoeuvres.Count);
        VesselState[] truth = VesselSimulator.Run(ship, Duration);
        double[] x = new double[1], y = new double[1];
        estimate.Motion.Positions([Duration], x, y);
        Assert.InRange(Units.Distance(x[0], y[0], truth[^1].X, truth[^1].Y), 0, 1000);
    }

    private static TrackingInput Input(VesselPlan ship, VesselPlan submarine, double sigma)
    {
        VesselState[] a = VesselSimulator.Run(submarine, Duration), b = VesselSimulator.Run(ship, Duration);
        var r = new Random(5);
        return new TrackingInput(sigma, Enumerable.Range(0, Duration / Interval + 1).Select(i =>
        {
            int t = i * Interval;
            double noise = Math.Sqrt(-2 * Math.Log(1 - r.NextDouble())) * Math.Cos(2 * Math.PI * r.NextDouble());
            return new Observation(t, a[t].X, a[t].Y, Units.Wrap360(Units.Bearing(a[t].X, a[t].Y, b[t].X, b[t].Y) + sigma * noise));
        }).ToArray());
    }
}
