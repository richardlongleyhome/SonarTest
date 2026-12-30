namespace Sonar.Core.Tracking;

/// <summary>What counts as right. Used both to mark answers and to work out how likely the tracker thinks it is to be right.</summary>
public static class Success
{
    public const double RangePercent = 15, CourseDegrees = 20, SpeedPercent = 20;
    /// <summary>Limit on the average distance between real and estimated ship, as a percentage of the real range.</summary>
    public const double TrackPercent = 15;
}

/// <summary>Where a ship is relative to the submarine, and how it is moving, at one moment. Range is in metres and speed in m/s.</summary>
public readonly record struct Fix(double Range, double Course, double Speed);

/// <summary>How far out an estimate of range, course and speed is at one moment.</summary>
public readonly record struct PositionError(double RangePercent, double CourseDegrees, double SpeedPercent)
{
    public bool IsRangeGood => RangePercent < Success.RangePercent;
    public bool IsCourseGood => CourseDegrees < Success.CourseDegrees;
    public bool IsSpeedGood => SpeedPercent < Success.SpeedPercent;
    public bool IsGood => IsRangeGood && IsCourseGood && IsSpeedGood;

    public static PositionError Between(Fix guess, Fix real) => new(
        100 * Math.Abs(guess.Range - real.Range) / real.Range,
        Math.Abs(Units.Wrap180(guess.Course - real.Course)),
        100 * Math.Abs(guess.Speed - real.Speed) / real.Speed);
}
