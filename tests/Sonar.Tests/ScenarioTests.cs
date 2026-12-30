using Sonar.Core;
using Xunit;

namespace Sonar.Tests;

public class ScenarioTests
{
    private static readonly List<Scenario> Set = ScenarioGenerator.Generate(seed: 7);

    [Theory]
    [InlineData(0, 1, 0)]
    [InlineData(1, 0, 90)]
    [InlineData(0, -1, 180)]
    [InlineData(-1, 0, 270)]
    public void Bearings_are_clockwise_from_north(double x, double y, double expected) =>
        Assert.Equal(expected, Units.Bearing(0, 0, x, y), 9);

    [Fact]
    public void Steady_vessel_travels_speed_times_time()
    {
        VesselState end = VesselSimulator.Run(new VesselPlan(0, 0, 90, 10, .1, []), 600)[^1];
        Assert.Equal(6000, end.X, 6);
        Assert.Equal(0, end.Y, 6);
    }

    [Fact]
    public void Full_starboard_circle_has_correct_radius_and_returns_to_start()
    {
        VesselState[] track = VesselSimulator.Run(new VesselPlan(0, 0, 0, 10, .1, [new Order(0, 360, 1)]), 360);
        Assert.Equal(2 * 10 / Units.ToRadians(1), track[180].X, 0); // diameter, to the east
        Assert.Equal(0, track[360].X, 3);
        Assert.Equal(0, track[360].Y, 3);
    }

    [Fact]
    public void Every_pairing_is_present_with_unique_ids_and_names()
    {
        Assert.Equal(Movements.Ship.Count * Movements.Submarine.Count * 3, Set.Count);
        Assert.Equal(Movements.Ship.Count * Movements.Submarine.Count, Set.Select(s => (s.ShipMovement, s.SubmarineMovement)).Distinct().Count());
        Assert.Equal(Set.Count, Set.Select(s => s.Id).Distinct().Count());
        Assert.Equal(Set.Count, Set.Select(s => s.Name).Distinct().Count());
    }

    [Fact]
    public void Held_out_quarter_covers_every_movement_and_noise_level()
    {
        var held = Set.Where(s => s.Purpose == Purpose.HeldOut).ToList();
        Assert.InRange(held.Count, Set.Count * .22, Set.Count * .28);
        Assert.Equal(Movements.Ship.Count, held.Select(s => s.ShipMovement).Distinct().Count());
        Assert.Equal(Movements.Submarine.Count, held.Select(s => s.SubmarineMovement).Distinct().Count());
        Assert.Equal(3, held.Select(s => s.BearingSigma).Distinct().Count());
    }

    [Fact]
    public void Tracks_stay_within_physical_limits()
    {
        foreach (Scenario s in Set)
        {
            VesselState[] ship = s.ShipTrack(), sub = s.SubmarineTrack();
            Check(ship, 5, 30, 2.7, Movements.MaxShipAcceleration);
            Check(sub, 1, 15, 1.0, Movements.SubmarineAcceleration);
            for (int t = 0; t < ship.Length; t++)
                Assert.InRange(Units.Distance(ship[t].X, ship[t].Y, sub[t].X, sub[t].Y), ScenarioGenerator.MinRange, ScenarioGenerator.MaxRange);
        }

        static void Check(VesselState[] track, double minKnots, double maxKnots, double maxTurn, double maxAcceleration)
        {
            const double e = 1e-6;
            for (int t = 0; t < track.Length; t++)
            {
                Assert.InRange(Units.MsToKnots(track[t].Speed), minKnots - e, maxKnots + e);
                if (t == 0) continue;
                Assert.True(Math.Abs(Units.Wrap180(track[t].Heading - track[t - 1].Heading)) <= maxTurn + e);
                Assert.True(Math.Abs(track[t].Speed - track[t - 1].Speed) <= maxAcceleration + e);
            }
        }
    }

    [Fact]
    public void Bearing_errors_match_the_stated_accuracy()
    {
        foreach (var level in Set.GroupBy(s => s.BearingSigma))
        {
            var errors = new List<double>();
            foreach (Scenario s in level)
            {
                VesselState[] ship = s.ShipTrack();
                errors.AddRange(s.ToTrackingInput().Observations.Select(o =>
                    Units.Wrap180(o.Bearing - Units.Bearing(o.SubX, o.SubY, ship[(int)o.Time].X, ship[(int)o.Time].Y))));
            }
            double mean = errors.Average(), sd = Math.Sqrt(errors.Average(x => (x - mean) * (x - mean)));
            Assert.InRange(mean / level.Key, -.03, .03);
            Assert.InRange(sd / level.Key, .97, 1.03);
        }
    }

    [Fact]
    public void Straight_ship_is_unsolvable_unless_the_submarine_manoeuvres()
    {
        var ship = new VesselPlan(0, 8000, 100, 8, .1, []);
        var steady = new VesselPlan(0, 0, 60, 4, .05, []);
        var turning = steady with { Orders = [new Order(600, 120, 1)] };
        Assert.Equal(Solvability.Unsolvable, Verdict(steady));
        Assert.Equal(Solvability.Solvable, Verdict(turning));

        Solvability Verdict(VesselPlan sub) => SolvabilityAnalyser.Classify(SolvabilityAnalyser.BestCaseRangeErrorPercent(
            ship, VesselSimulator.Run(sub, 1800), 1800, 5, .5));
    }

    [Fact]
    public void Matched_scenarios_differ_only_in_submarine_movement()
    {
        string[] moves = ["steady", "dogleg", "zigzag", "lead-lag"];
        List<Scenario> all = ScenarioGenerator.GenerateMatched(9, 2, moves, settling: 0);
        Assert.Equal(Movements.Ship.Count * 2 * moves.Length, all.Count);
        foreach (var group in all.GroupBy(s => s.Id.Split('-')[0]))
        {
            Scenario[] g = group.ToArray();
            Assert.Equal(moves, g.Select(s => s.SubmarineMovement));
            foreach (Scenario s in g)
            {
                Assert.Same(g[0].Ship, s.Ship);
                Assert.Equal(g[0].Submarine with { Orders = s.Submarine.Orders }, s.Submarine);
                Assert.Equal(Errors(g[0]), Errors(s), (a, b) => Math.Abs(a - b) < 1e-9);
            }
        }

        static double[] Errors(Scenario s)
        {
            VesselState[] ship = s.ShipTrack();
            return s.ToTrackingInput().Observations.Select(o =>
                Units.Wrap180(o.Bearing - Units.Bearing(o.SubX, o.SubY, ship[(int)o.Time].X, ship[(int)o.Time].Y))).ToArray();
        }
    }

    [Fact]
    public void No_bearings_are_used_while_turning_or_settling()
    {
        foreach (Scenario s in Set)
        {
            VesselState[] sub = s.SubmarineTrack();
            int[] heard = s.ToTrackingInput().Observations.Select(o => (int)o.Time).ToArray();
            foreach (int t in heard)
                for (int back = 0; back < ScenarioGenerator.SettlingSeconds - 1 && t - back > 0; back++)
                    Assert.True(Math.Abs(Units.Wrap180(sub[t - back].Heading - sub[t - back - 1].Heading)) < 1e-6 || back == 0 && s.Submarine.Orders.Any(o => Math.Ceiling(o.Time) >= t - 1));
            if (s.Submarine.Orders.All(o => o.TurnDegrees == 0)) Assert.Equal(s.MeasuredBearings.Length, heard.Length);
            else Assert.True(heard.Length < s.MeasuredBearings.Length - ScenarioGenerator.SettlingSeconds / s.ReadingIntervalSeconds);
        }
    }

    [Fact]
    public void Same_seed_repeats_exactly_and_survives_saving()
    {
        string path = Path.Combine(Path.GetTempPath(), Guid.NewGuid() + ".json");
        try
        {
            ScenarioStore.Save(path, Set);
            List<Scenario> loaded = ScenarioStore.Load(path), again = ScenarioGenerator.Generate(seed: 7);
            for (int i = 0; i < Set.Count; i++)
            {
                Assert.Equal(Set[i].MeasuredBearings, again[i].MeasuredBearings);
                Assert.Equal(Set[i].MeasuredBearings, loaded[i].MeasuredBearings);
                Assert.Equal(Set[i].ShipTrack(), loaded[i].ShipTrack());
                Assert.Equal(Set[i].Name, loaded[i].Name);
            }
        }
        finally { File.Delete(path); }
    }
}
