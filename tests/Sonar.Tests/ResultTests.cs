using Sonar.Core;
using Sonar.Core.Tracking;
using Xunit;

namespace Sonar.Tests;

public class ResultTests
{
    private static readonly List<Scenario> Few = ScenarioGenerator.Generate(seed: 7).Where((_, i) => i % 60 == 0).ToList();
    private static readonly TrackerSettings Settings = new();
    private static readonly Result[] Results = Evaluator.Run(Few, Settings);

    [Fact]
    public void Filters_combine_and_unanalysed_scenarios_fail_result_filters()
    {
        Scenario s = Few[0];
        Result r = Results[0];
        var exact = new ResultFilter
        {
            ShipMovement = s.ShipMovement,
            SubmarineMovement = s.SubmarineMovement,
            PositionConfidence = ResultFilter.LevelOf(r.Estimate.PositionConfidence),
            TrackConfidence = ResultFilter.LevelOf(r.Estimate.TrackConfidence),
            Position = r.Position.IsGood ? PositionResult.Good : PositionResult.Poor,
            Outcome = r.Outcome,
            Solvability = s.Solvability,
            BearingSigma = s.BearingSigma,
            Purpose = s.Purpose,
            Text = "FRIGATE close",
        };
        Assert.True(new ResultFilter().Matches(s, null));
        Assert.True(exact.Matches(s, r));
        Assert.False(exact.Matches(s, null));
        Assert.False((exact with { ShipMovement = "dogleg" }).Matches(s, r));
        Assert.False((exact with { DirectionCertain = !r.Estimate.IsDirectionCertain }).Matches(s, r));
        Assert.False((exact with { Text = "frigate nonsense" }).Matches(s, r));
    }

    [Fact]
    public void Match_group_filter_finds_every_submarine_movement_for_one_ship()
    {
        List<Scenario> all = [.. Few, .. ScenarioGenerator.GenerateMatched(9, 1, ["steady", "dogleg", "zigzag"])];
        var filter = new ResultFilter { MatchGroup = "M0002" };
        Assert.Equal(["M0002-steady", "M0002-dogleg", "M0002-zigzag"], all.Where(s => filter.Matches(s, null)).Select(s => s.Id));
        Assert.All(Few, s => Assert.Null(s.MatchGroup));
    }

    [Fact]
    public void Cache_returns_results_only_for_the_same_settings_and_bearings()
    {
        string path = Path.Combine(Path.GetTempPath(), Guid.NewGuid() + ".json");
        try
        {
            ResultCache.Save(path, Settings, Results);
            List<Result> loaded = ResultCache.Load(path, Settings, Few);
            Assert.Equal(Results.Select(r => r.TrackErrorPercent), loaded.Select(r => r.TrackErrorPercent));
            Assert.Equal(Results[1].Estimate.Motion.Manoeuvres, loaded[1].Estimate.Motion.Manoeuvres);
            Assert.Equal(Results.Select(r => (r.Position, r.Estimate.PositionConfidence, r.Estimate.TrackConfidence)), loaded.Select(r => (r.Position, r.Estimate.PositionConfidence, r.Estimate.TrackConfidence)));
            Assert.Empty(ResultCache.Load(path, Settings with { TurnPenalty = 9 }, Few));
            var altered = Few.Select(s => s with { MeasuredBearings = s.MeasuredBearings.Select(b => b + 1).ToArray() }).ToList();
            Assert.Empty(ResultCache.Load(path, Settings, altered));
            File.WriteAllText(path, "damaged");
            Assert.Empty(ResultCache.Load(path, Settings, Few));
        }
        finally { File.Delete(path); }
    }

    [Fact]
    public void Last_live_estimate_is_the_final_estimate()
    {
        TimedEstimate[] live = LiveEstimates.Run(Few[2], Settings);
        Assert.Equal(LiveEstimates.FirstEstimateSeconds, live[0].Time);
        Assert.Equal(Results[2].Estimate.FinalRange, live[^1].Estimate.FinalRange);
    }

    [Fact]
    public void Extending_continues_numbering_and_refuses_a_repeated_seed()
    {
        List<Scenario> first = ScenarioGenerator.Generate(3, 1), both = ScenarioGenerator.Extend(first, 4, 1);
        Assert.Equal(2 * Movements.Ship.Count * Movements.Submarine.Count, both.Select(s => s.Id).Distinct().Count());
        Assert.Throws<ArgumentException>(() => ScenarioGenerator.Extend(first, 3, 1));
    }
}
