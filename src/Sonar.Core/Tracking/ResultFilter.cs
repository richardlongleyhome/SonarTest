namespace Sonar.Core.Tracking;

public enum ConfidenceLevel { High, Medium, Low, VeryLow }

/// <summary>How the final position turned out. A poor one can be out in more than one way.</summary>
public enum PositionResult { Good, Poor, RangeOut, CourseOut, SpeedOut }

/// <summary>Chooses scenarios. A null or empty entry means "any".</summary>
public sealed record ResultFilter
{
    public string? ShipMovement { get; init; }
    public string? SubmarineMovement { get; init; }
    public ConfidenceLevel? PositionConfidence { get; init; }
    public ConfidenceLevel? TrackConfidence { get; init; }
    public PositionResult? Position { get; init; }
    public bool? DirectionCertain { get; init; }
    public Outcome? Outcome { get; init; }
    public Solvability? Solvability { get; init; }
    public double? BearingSigma { get; init; }
    public Purpose? Purpose { get; init; }
    /// <summary>Only scenarios with this ship track.</summary>
    public string? MatchGroup { get; init; }
    public string Text { get; init; } = "";

    /// <summary>Levels follow the tracker's own stated confidence, not how right it turned out to be.</summary>
    public static ConfidenceLevel LevelOf(double confidence) => confidence switch
    {
        >= .75 => ConfidenceLevel.High,
        >= .5 => ConfidenceLevel.Medium,
        >= .25 => ConfidenceLevel.Low,
        _ => ConfidenceLevel.VeryLow,
    };

    private static bool Is(PositionError error, PositionResult wanted) => wanted switch
    {
        PositionResult.Good => error.IsGood,
        PositionResult.Poor => !error.IsGood,
        PositionResult.RangeOut => !error.IsRangeGood,
        PositionResult.CourseOut => !error.IsCourseGood,
        _ => !error.IsSpeedGood,
    };

    /// <param name="result">Null if the scenario has not been analysed; it then fails any confidence or outcome filter.</param>
    public bool Matches(Scenario s, Result? result) =>
        (ShipMovement is null || s.ShipMovement == ShipMovement)
        && (SubmarineMovement is null || s.SubmarineMovement == SubmarineMovement)
        && (Solvability is null || s.Solvability == Solvability)
        && (BearingSigma is null || s.BearingSigma == BearingSigma)
        && (Purpose is null || s.Purpose == Purpose)
        && (MatchGroup is null || s.MatchGroup == MatchGroup)
        && (Outcome is null || result?.Outcome == Outcome)
        && (DirectionCertain is null || result?.Estimate.IsDirectionCertain == DirectionCertain)
        && (Position is null || (result is not null && Is(result.Position, Position.Value)))
        && (PositionConfidence is null || (result is not null && LevelOf(result.Estimate.PositionConfidence) == PositionConfidence))
        && (TrackConfidence is null || (result is not null && LevelOf(result.Estimate.TrackConfidence) == TrackConfidence))
        && Text.Split(' ', StringSplitOptions.RemoveEmptyEntries).All(word =>
            s.Name.Contains(word, StringComparison.OrdinalIgnoreCase) || s.Id.Contains(word, StringComparison.OrdinalIgnoreCase));
}
