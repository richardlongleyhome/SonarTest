using System.Text.Json;
using System.Text.Json.Serialization;

namespace Sonar.Core.Tracking;

/// <summary>
/// Remembers results between runs of the viewer. Anything made with other settings, another build of the
/// algorithm or other bearings is ignored, so a stale result is never shown.
/// </summary>
public static class ResultCache
{
    private sealed record Entry(string Id, double Fingerprint, TrackEstimate Estimate, double TrackError,
        PositionError Position, bool Inside, double Stretch, Outcome Outcome);
    private sealed record CacheFile(Guid Build, TrackerSettings Settings, List<Entry> Entries);

    private static readonly JsonSerializerOptions Options = new() { NumberHandling = JsonNumberHandling.AllowNamedFloatingPointLiterals };
    private static Guid Build => typeof(ResultCache).Module.ModuleVersionId;

    public static void Save(string path, TrackerSettings settings, IEnumerable<Result> results)
    {
        var entries = results.Select(r => new Entry(r.Scenario.Id, Fingerprint(r.Scenario), r.Estimate, r.TrackErrorPercent,
            r.Position, r.RangeInsideInterval, r.IntervalStretch, r.Outcome)).ToList();
        File.WriteAllText(path + ".tmp", JsonSerializer.Serialize(new CacheFile(Build, settings, entries), Options));
        File.Move(path + ".tmp", path, overwrite: true);
    }

    public static List<Result> Load(string path, TrackerSettings settings, IReadOnlyList<Scenario> scenarios)
    {
        CacheFile? file = null;
        try
        {
            if (File.Exists(path)) file = JsonSerializer.Deserialize<CacheFile>(File.ReadAllText(path), Options);
        }
        catch (Exception e) when (e is JsonException or IOException or NotSupportedException) { } // it can simply be rebuilt
        if (file is null || file.Build != Build || file.Settings != settings) return [];

        Dictionary<string, Scenario> byId = scenarios.ToDictionary(s => s.Id);
        return file.Entries
            .Where(e => byId.TryGetValue(e.Id, out Scenario? s) && Fingerprint(s) == e.Fingerprint)
            .Select(e => new Result(byId[e.Id], e.Estimate, e.TrackError, e.Position, e.Inside, e.Stretch, e.Outcome)).ToList();
    }

    private static double Fingerprint(Scenario s) => s.MeasuredBearings.Sum() + s.SettlingSeconds;
}
