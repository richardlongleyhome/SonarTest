namespace Sonar.Core;

internal static class Workers
{
    /// <summary>For work spread over many cores. Two are left free so the computer stays usable.</summary>
    public static ParallelOptions Options(CancellationToken cancel) =>
        new() { MaxDegreeOfParallelism = Math.Max(1, Environment.ProcessorCount - 2), CancellationToken = cancel };
}
