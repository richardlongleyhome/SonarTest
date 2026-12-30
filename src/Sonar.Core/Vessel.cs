namespace Sonar.Core;

/// <summary>An order given to a vessel at a point in time.</summary>
/// <param name="Time">Seconds from the start of the scenario.</param>
/// <param name="TurnDegrees">Signed change of heading: positive is starboard. 360 is a full circle.</param>
/// <param name="TurnRate">Degrees per second used for the turn.</param>
/// <param name="NewSpeed">New speed in m/s, or null to hold speed.</param>
/// <param name="Acceleration">Rate of the speed change in m/s per second, or null to use the vessel's own.</param>
public sealed record Order(double Time, double TurnDegrees, double TurnRate, double? NewSpeed = null,
    [property: System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)] double? Acceleration = null);

/// <summary>Everything needed to reproduce a vessel's track exactly.</summary>
public sealed record VesselPlan(
    double StartX, double StartY, double StartHeading, double StartSpeed,
    double Acceleration, IReadOnlyList<Order> Orders);

/// <summary>Position and motion at one instant. Heading is 0-360 degrees, speed is m/s.</summary>
public readonly record struct VesselState(double X, double Y, double Heading, double Speed);

public static class VesselSimulator
{
    /// <summary>Returns the state at every whole second from 0 to <paramref name="durationSeconds"/>.</summary>
    public static VesselState[] Run(VesselPlan plan, int durationSeconds)
    {
        var states = new VesselState[durationSeconds + 1];
        double x = plan.StartX, y = plan.StartY, speed = plan.StartSpeed;
        // Heading is left unwrapped while simulating so that turns beyond 180 degrees work.
        double heading = plan.StartHeading, targetHeading = heading, targetSpeed = speed, turnRate = 0, acceleration = plan.Acceleration;
        int next = 0;

        for (int t = 0; ; t++)
        {
            states[t] = new VesselState(x, y, Units.Wrap360(heading), speed);
            if (t == durationSeconds) return states;

            while (next < plan.Orders.Count && plan.Orders[next].Time <= t)
            {
                Order order = plan.Orders[next++];
                targetHeading += order.TurnDegrees;
                turnRate = order.TurnRate;
                targetSpeed = order.NewSpeed ?? targetSpeed;
                acceleration = order.Acceleration ?? plan.Acceleration;
            }

            double newHeading = heading + Math.Clamp(targetHeading - heading, -turnRate, turnRate);
            double newSpeed = speed + Math.Clamp(targetSpeed - speed, -acceleration, acceleration);
            double midHeading = Units.ToRadians((heading + newHeading) / 2);
            double midSpeed = (speed + newSpeed) / 2;
            x += midSpeed * Math.Sin(midHeading);
            y += midSpeed * Math.Cos(midHeading);
            heading = newHeading;
            speed = newSpeed;
        }
    }
}
