using Sonar.Core;
using Sonar.Core.Tracking;
using Xunit;

namespace Sonar.Tests;

public class CustomScenarioTests
{
    private static VesselDraft Draft(double heading, double knots, params Change[] changes) => new(heading, knots, changes);

    [Fact]
    public void Changes_take_the_time_given_and_end_on_the_new_heading_and_speed()
    {
        // Entered out of order, and turning the long way round.
        VesselPlan plan = CustomScenario.Plan(Draft(10, 6, new Change(900, 100, null, 12), new Change(300, 120, 350, null, TurnSide.Starboard)));
        VesselState[] track = VesselSimulator.Run(plan, 1200);
        Assert.Equal(10, track[300].Heading, 6);
        Assert.Equal(180, track[360].Heading, 3); // halfway through 340 degrees to starboard
        Assert.Equal(350, track[420].Heading, 3);
        Assert.Equal(6, Units.MsToKnots(track[900].Speed), 6);
        Assert.Equal(9, Units.MsToKnots(track[950].Speed), 3);
        Assert.Equal(12, Units.MsToKnots(track[1000].Speed), 6);
        Assert.Equal(-20, CustomScenario.TurnDegrees(10, 350, TurnSide.Shortest));
    }

    [Fact]
    public void Problems_are_reported()
    {
        VesselDraft good = Draft(0, 6, new Change(600, 120, 60, null));
        Assert.Null(CustomScenario.Problem(good, 2400, false));
        Assert.NotNull(CustomScenario.Problem(good, 700, false)); // finishes too late
        Assert.NotNull(CustomScenario.Problem(good, 60, false));
        Assert.NotNull(CustomScenario.Problem(Draft(0, 6, new Change(600, 120, 60, null), new Change(700, 60, null, 9)), 2400, false)); // overlap
        Assert.NotNull(CustomScenario.Problem(Draft(60, 6, new Change(600, 120, 60, null)), 2400, false)); // already on it
        Assert.NotNull(CustomScenario.Problem(Draft(0, 0), 2400, true));
        Assert.NotNull(CustomScenario.Problem(Draft(0, double.NaN), 2400, true));
        Assert.NotNull(CustomScenario.Problem(Draft(0, 6), Draft(180, 6), 5_000, 0, 2400)); // head-on
        Assert.Single(CustomScenario.ShipWarnings(Draft(0, 20, new Change(600, 10, 90, null))));
        Assert.Empty(CustomScenario.ShipWarnings(Draft(0, 12, new Change(600, 180, 90, null))));
    }

    [Fact]
    public void Generated_scenarios_are_described_as_what_they_were_made_as()
    {
        List<Scenario> all = ScenarioGenerator.Generate(11, 2);
        int right = all.Count(s => Description.OfShip(s.Ship).Key == s.ShipMovement);
        // Some kinds overlap: a steady ship may be slow or fast, and a gentle turn is much like a gradual one.
        Assert.All(all.Where(s => s.ShipMovement is "reverse" or "zigzag" or "dogleg" or "speed" or "turn-speed"),
            s => Assert.Equal(s.ShipMovement, Description.OfShip(s.Ship).Key));
        Assert.True(right > all.Count * .85, $"{right} of {all.Count}");
        // A short run may only fit the first turn of a zigzag, which is then just a turn.
        Assert.All(all.Where(s => s.Submarine.Orders.Count != 1 || s.SubmarineMovement != "zigzag").Where(s => s.SubmarineMovement is "creep" or "zigzag" or "dogleg" or "reverse" or "speed" or "lead-lag"), s =>
            Assert.Equal(s.SubmarineMovement, Description.OfSubmarine(s.Submarine, s.MeasuredBearings[0]).Key));
    }

    [Fact]
    public void Unusual_combinations_are_described_step_by_step()
    {
        VesselPlan plan = CustomScenario.Plan(Draft(0, 10, new Change(300, 100, 280, null), new Change(600, 60, null, 15), new Change(900, 200, 100, 8)));
        Assert.Equal((Description.Other, "Frigate turns port, speeds up, then reverses course and slows down"), Description.OfShip(plan));
    }

    [Fact]
    public void A_custom_scenario_tracks_saves_and_survives_replacing_the_set()
    {
        // The submarine turns at once, so the first minutes hold too few bearings for an estimate.
        Scenario s = CustomScenario.Create("C0001", Draft(45, 6, new Change(0, 60, 135, null), new Change(1000, 60, 20, null)),
            Draft(90, 12, new Change(1200, 180, 150, 16)), 9_000, 350, 2400, .5, 5);
        Assert.Equal("Frigate turns and changes speed, submarine doglegs (medium range, 0.5° error)", s.Name);
        Assert.Equal(Purpose.Custom, s.Purpose);
        Result r = Evaluator.Evaluate(s, new Tracker(new TrackerSettings()));
        Assert.InRange(r.Estimate.PositionConfidence, 0, 1);
        TimedEstimate[] live = LiveEstimates.Run(s, new TrackerSettings());
        Assert.True(live.Length > 10 && live[0].Time > 240);
        Assert.Equal("C0002", CustomScenario.NextId([s]));

        string path = System.IO.Path.Combine(System.IO.Path.GetTempPath(), Guid.NewGuid() + ".json");
        try
        {
            List<Scenario> all = ScenarioGenerator.Extend([s], 0, 1);
            ScenarioStore.Save(path, all);
            Scenario back = ScenarioStore.Load(path)[0];
            Assert.Equal(s.Ship.Orders, back.Ship.Orders);
            Assert.Equal(all.Count, all.Select(x => x.Id).Distinct().Count());
        }
        finally { File.Delete(path); }
    }
}
