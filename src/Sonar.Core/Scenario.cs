namespace Sonar.Core;

/// <summary>Comparison scenarios are matched groups and custom ones are made by hand; both are kept out of both tuning and its final check.</summary>
public enum Purpose { Training, HeldOut, Comparison, Custom }

/// <summary>How well range could be determined by an ideal algorithm. See <see cref="SolvabilityAnalyser"/>.</summary>
public enum Solvability { Solvable, Marginal, Unsolvable }

/// <summary>One sonar reading: all the submarine really knows at that moment.</summary>
public readonly record struct Observation(double Time, double SubX, double SubY, double Bearing);

/// <summary>What a tracking algorithm is allowed to see. It deliberately holds nothing about the real ship.</summary>
public sealed record TrackingInput(double BearingSigma, IReadOnlyList<Observation> Observations);

public sealed record Scenario
{
    public required string Id { get; init; }
    public required string Name { get; init; }
    public required int BatchSeed { get; init; }
    public required string ShipMovement { get; init; }
    public required string SubmarineMovement { get; init; }
    public required Purpose Purpose { get; init; }
    public required int DurationSeconds { get; init; }
    public required int ReadingIntervalSeconds { get; init; }
    /// <summary>Standard deviation of the bearing error, in degrees.</summary>
    public required double BearingSigma { get; init; }
    public required VesselPlan Ship { get; init; }
    public required VesselPlan Submarine { get; init; }
    /// <summary>Seconds after a submarine turn before the sonar can be trusted again. Zero means it never goes deaf.</summary>
    public int SettlingSeconds { get; init; }
    /// <summary>Noisy bearings, one per reading, starting at time 0. Those for which <see cref="CanHear"/> is false are never used.</summary>
    public required double[] MeasuredBearings { get; init; }
    public required Solvability Solvability { get; init; }
    /// <summary>Smallest achievable error (one standard deviation) in final range, as a percentage of that range.</summary>
    public required double BestCaseRangeErrorPercent { get; init; }

    /// <summary>Shared by scenarios with the same ship track and different submarine movements; otherwise null.</summary>
    [System.Text.Json.Serialization.JsonIgnore]
    public string? MatchGroup => Purpose == Purpose.Comparison ? Id.Split('-')[0] : null;

    /// <summary>The true ship track, second by second. For scoring and display only.</summary>
    public VesselState[] ShipTrack() => VesselSimulator.Run(Ship, DurationSeconds);
    public VesselState[] SubmarineTrack() => VesselSimulator.Run(Submarine, DurationSeconds);

    /// <summary>False while the submarine turns and until its sonar settles.</summary>
    public bool CanHear(int time) => CanHear(Submarine, SettlingSeconds, time);

    internal static bool CanHear(VesselPlan submarine, int settling, int time)
    {
        if (settling == 0) return true;
        foreach (Order o in submarine.Orders)
            if (o.TurnDegrees != 0 && time > o.Time && time < o.Time + Math.Abs(o.TurnDegrees) / o.TurnRate + settling) return false;
        return true;
    }

    public TrackingInput ToTrackingInput()
    {
        VesselState[] sub = SubmarineTrack();
        var observations = MeasuredBearings.Select((bearing, i) =>
        {
            int t = i * ReadingIntervalSeconds;
            return new Observation(t, sub[t].X, sub[t].Y, bearing);
        }).Where(o => CanHear((int)o.Time)).ToArray();
        return new TrackingInput(BearingSigma, observations);
    }
}
