using System.Text.Json;

namespace Sonar.Core.Tracking;

/// <summary>
/// Everything about the algorithm that can be learned. Stored as JSON so it can improve without a rebuild.
/// </summary>
public sealed record TrackerSettings
{
    // What is plausible for a ship, before hearing anything.
    public double TypicalRange { get; init; } = 9_000;        // metres
    public double RangeSpread { get; init; } = 0.7;           // standard deviation of ln(range)
    public double TypicalSpeedKnots { get; init; } = Movements.TypicalShipKnots;
    public double SpeedSpread { get; init; } = Movements.ShipSpeedSpread;          // of ln(speed)
    public double TurnSpread { get; init; } = 130;            // degrees
    public double TypicalTurnRadius { get; init; } = 650;     // metres; with speed, this fixes how fast the ship swings
    public double TurnRadiusSpread { get; init; } = 0.6;      // of ln(radius)
    public double ReturnSpread { get; init; } = 6;            // degrees from the old course, when a ship returns to it
    public double SpeedChangeSpread { get; init; } = 0.5;     // of ln(new speed / old speed)

    public double TypicalZigzagLeg { get; init; } = 330;      // seconds
    public double ZigzagLegSpread { get; init; } = 0.3;       // of ln(leg)

    // What a ship physically can do. Tracks beyond the limits are all but ruled out.
    public double Acceleration { get; init; } = 0.045;        // m/s per second
    public double MaxSpeedKnots { get; init; } = 32;
    public double MinTurnRadius { get; init; } = 300;         // metres

    // How much evidence is demanded before believing in a manoeuvre.
    public double TurnPenalty { get; init; } = 4;
    public double ReturnPenalty { get; init; } = 4;
    public double SpeedChangePenalty { get; init; } = 6;
    public double ZigzagPenalty { get; init; } = 8;
    public double ComplexityWeight { get; init; } = 1;

    /// <summary>Multiplies the reported uncertainty; above 1 is more cautious.</summary>
    public double UncertaintyScale { get; init; } = 1.044;

    /// <summary>
    /// How readily rival tracks are believed when stating confidence. At 1, belief follows the scores exactly; higher values allow for the
    /// tracker's assumptions being only roughly right.
    /// </summary>
    public double BeliefSoftness { get; init; } = 2.5;

    // Corrections that make the stated confidences match how often they turn out right. Learned from training scenarios.
    public Calibration PositionCalibration { get; init; } = new(-.244, .823);
    public Calibration TrackCalibration { get; init; } = new(-.105, .769);

    // Search effort.
    /// <summary>Test the leading tracks against their mirror images, with the ship going the other way along the line of sight.</summary>
    public bool ChallengeDirection { get; init; } = true;
    public int MaxManoeuvres { get; init; } = 6;
    public int BeamWidth { get; init; } = 5;
    /// <summary>Also join pairs of stretches, using the speed needed to get from one to the other to settle their ranges.</summary>
    public bool JoinPieces { get; init; } = true;
    public int RefineCount { get; init; } = 16;

    private static readonly JsonSerializerOptions Options = new() { WriteIndented = true, PropertyNamingPolicy = JsonNamingPolicy.CamelCase };

    public static TrackerSettings LoadOrDefault(string path) => File.Exists(path)
        ? JsonSerializer.Deserialize<TrackerSettings>(File.ReadAllText(path), Options) ?? new()
        : new();

    public void Save(string path)
    {
        string full = Path.GetFullPath(path);
        Directory.CreateDirectory(Path.GetDirectoryName(full)!);
        File.WriteAllText(full + ".tmp", JsonSerializer.Serialize(this, Options));
        File.Move(full + ".tmp", full, overwrite: true);
    }
}
