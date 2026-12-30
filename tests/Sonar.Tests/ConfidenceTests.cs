using Sonar.Core;
using Sonar.Core.Tracking;
using Xunit;

namespace Sonar.Tests;

public class ConfidenceTests
{
    [Fact]
    public void Position_needs_range_course_and_speed_all_within_limits()
    {
        var real = new Fix(10_000, 5, 8);
        Assert.True(PositionError.Between(new Fix(11_400, 350, 9.5), real).IsGood); // course wraps through north
        Assert.False(PositionError.Between(new Fix(11_600, 5, 8), real).IsGood);
        Assert.False(PositionError.Between(new Fix(10_000, 340, 8), real).IsGood);
        Assert.False(PositionError.Between(new Fix(10_000, 5, 6), real).IsGood);
    }

    [Fact]
    public void Calibration_corrects_overconfidence_and_keeps_the_order()
    {
        var random = new Random(3);
        // Claims of 50-95% that really come true much less often.
        var answers = Enumerable.Range(0, 5_000).Select(_ => .5 + .45 * random.NextDouble()).Select(p => (p, random.NextDouble() < p * p * p)).ToList();
        Calibration c = Calibration.Fit(answers);
        Assert.Equal(answers.Average(a => a.Item2 ? 1.0 : 0), answers.Average(a => c.Apply(a.p)), 2);
        Assert.InRange(c.Apply(.8), .45, .58); // really .512
        Assert.True(c.Apply(.9) > c.Apply(.6));
        Assert.Equal(.7, Calibration.None.Apply(.7), 6);
    }

    [Fact]
    public void Confidence_is_higher_when_the_geometry_reveals_range()
    {
        var ship = new VesselPlan(2000, 8000, 110, 8, .1, []);
        var tracker = new Tracker(new TrackerSettings());
        TrackEstimate clear = tracker.Estimate(Input(ship, new VesselPlan(0, 0, 60, 5, .05, [new Order(500, 120, 1), new Order(1100, -120, 1)]), .3));
        TrackEstimate vague = tracker.Estimate(Input(ship, new VesselPlan(0, 0, 60, 5, .05, []), 2));
        Assert.True(clear.PositionConfidence > vague.PositionConfidence + .2);
        Assert.True(clear.TrackConfidence > vague.TrackConfidence + .2);
        Assert.InRange(vague.PositionConfidence, 0, 1);
    }

    private static TrackingInput Input(VesselPlan ship, VesselPlan submarine, double sigma)
    {
        VesselState[] a = VesselSimulator.Run(submarine, 1800), b = VesselSimulator.Run(ship, 1800);
        var r = new Random(5);
        double Noise() => Math.Sqrt(-2 * Math.Log(1 - r.NextDouble())) * Math.Cos(2 * Math.PI * r.NextDouble());
        return new TrackingInput(sigma, Enumerable.Range(0, 181).Select(i => i * 10).Select(t => new Observation(t, a[t].X, a[t].Y,
            Units.Wrap360(Units.Bearing(a[t].X, a[t].Y, b[t].X, b[t].Y) + sigma * Noise()))).ToArray());
    }
}
