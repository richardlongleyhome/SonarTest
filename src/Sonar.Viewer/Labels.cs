using Sonar.Core;
using Sonar.Core.Tracking;

namespace Sonar.Viewer;

/// <summary>One entry in a filter list. A null value means "any".</summary>
public sealed record Choice(string Label, object? Value)
{
    public override string ToString() => Label; // also what screen readers announce
}

/// <summary>Plain-English names for the values shown on screen.</summary>
public static class Labels
{
    public static string Of(Outcome o) => o switch
    {
        Outcome.Good => "Good track",
        Outcome.Unsolvable => "Poor: geometry can't be solved",
        Outcome.SearchMissed => "Poor: overlooked a better track",
        Outcome.MissedManoeuvre => "Poor: missed a manoeuvre",
        Outcome.FalseManoeuvre => "Poor: invented a manoeuvre",
        _ => "Poor: wrong track fits as well",
    };

    public static string Of(PositionResult p) => p switch
    {
        PositionResult.Good => "Good position",
        PositionResult.Poor => "Poor position",
        PositionResult.RangeOut => "Poor: range out",
        PositionResult.CourseOut => "Poor: course out",
        _ => "Poor: speed out",
    };

    public static string Of(ConfidenceLevel c) => c switch
    {
        ConfidenceLevel.High => "High (75% or more)",
        ConfidenceLevel.Medium => "Medium (50-75%)",
        ConfidenceLevel.Low => "Low (25-50%)",
        _ => "Very low (under 25%)",
    };

    public static string Of(Solvability s) => s switch
    {
        Solvability.Solvable => "Solvable",
        Solvability.Marginal => "Marginal",
        _ => "Effectively unsolvable",
    };

    public static string Of(Purpose p) => p switch
    {
        Purpose.Training => "Training",
        Purpose.HeldOut => "Held back for testing",
        Purpose.Custom => "Made by you",
        _ => "Comparing submarine moves",
    };

    public static IReadOnlyList<Choice> ShipMovements { get; } = FromMovements(Movements.Ship, "Frigate ");
    public static IReadOnlyList<Choice> SubmarineMovements { get; } = FromMovements(Movements.Submarine, "submarine ");
    public static IReadOnlyList<Choice> Confidences { get; } = FromEnum<ConfidenceLevel>(Of);
    public static IReadOnlyList<Choice> Positions { get; } = FromEnum<PositionResult>(Of);
    public static IReadOnlyList<Choice> Directions { get; } = [new("Any", null), new("Sure of direction", true), new("Not sure of direction", false)];
    public static IReadOnlyList<Choice> Outcomes { get; } = FromEnum<Outcome>(Of);
    public static IReadOnlyList<Choice> Solvabilities { get; } = FromEnum<Solvability>(Of);
    public static IReadOnlyList<Choice> Purposes { get; } = FromEnum<Purpose>(Of);
    public static IReadOnlyList<Choice> BearingErrors { get; } = [new("Any", null), new("0.5°", 0.5), new("1.0°", 1.0), new("2.0°", 2.0)];

    private static List<Choice> FromMovements(IEnumerable<Movement> movements, string prefix) =>
        [new("Any", null), .. movements.Select(m =>
        {
            string text = m.Phrase[prefix.Length..];
            return new Choice(char.ToUpper(text[0]) + text[1..], m.Key);
        }), new("Another combination", Description.Other)];

    private static List<Choice> FromEnum<T>(Func<T, string> label) where T : struct, Enum =>
        [new("Any", null), .. Enum.GetValues<T>().Select(v => new Choice(label(v), v))];
}
