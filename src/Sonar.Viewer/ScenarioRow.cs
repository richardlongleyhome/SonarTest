using Sonar.Core;
using Sonar.Core.Tracking;

namespace Sonar.Viewer;

public sealed class ScenarioRow(Scenario scenario) : Observable
{
    private Result? _result;

    public Scenario Scenario => scenario;
    public string Name => scenario.Name;

    public Result? Result
    {
        get => _result;
        set { if (Set(ref _result, value)) Notify(nameof(Summary)); }
    }

    public string Summary => _result is null
        ? $"{scenario.Id}  ·  not analysed yet"
        : $"{scenario.Id}  ·  position {Mark(_result.Position.IsGood)}, {100 * _result.Estimate.PositionConfidence:0}% sure  ·  track {Mark(_result.IsTrackGood)}, {100 * _result.Estimate.TrackConfidence:0}% sure"
            + (_result.Estimate.IsDirectionCertain ? "" : "  ·  direction unsure");

    private static string Mark(bool good) => good ? "good" : "poor";

    public override string ToString() => $"{Name}. {Summary}";
}
