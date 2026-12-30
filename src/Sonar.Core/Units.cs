namespace Sonar.Core;

/// <summary>
/// Conventions used everywhere: metres, seconds, metres/second; x is east, y is north;
/// headings and bearings are degrees clockwise from north.
/// </summary>
public static class Units
{
    public const double MetresPerSecondPerKnot = 0.514444;

    public static double KnotsToMs(double knots) => knots * MetresPerSecondPerKnot;
    public static double MsToKnots(double ms) => ms / MetresPerSecondPerKnot;
    /// <summary>Minutes and seconds, for example 12:05.</summary>
    public static string Clock(int seconds) => $"{seconds / 60}:{Math.Abs(seconds % 60):00}";
    public static double ToRadians(double degrees) => degrees * Math.PI / 180;
    public static double ToDegrees(double radians) => radians * 180 / Math.PI;

    /// <summary>Wraps an angle into 0 (inclusive) to 360 (exclusive).</summary>
    public static double Wrap360(double degrees)
    {
        double wrapped = degrees % 360;
        if (wrapped < 0) wrapped += 360;
        return wrapped >= 360 ? 0 : wrapped;
    }

    /// <summary>Wraps an angle difference into -180 (inclusive) to 180 (exclusive).</summary>
    public static double Wrap180(double degrees) => Wrap360(degrees + 180) - 180;

    public static double Bearing(double fromX, double fromY, double toX, double toY) =>
        Wrap360(ToDegrees(Math.Atan2(toX - fromX, toY - fromY)));

    public static double Distance(double x1, double y1, double x2, double y2) =>
        Math.Sqrt((x2 - x1) * (x2 - x1) + (y2 - y1) * (y2 - y1));
}
