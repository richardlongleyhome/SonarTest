using System.Text.Json;
using System.Text.Json.Serialization;

namespace Sonar.Core;

public static class ScenarioStore
{
    private static readonly JsonSerializerOptions Options = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        Converters = { new JsonStringEnumConverter() },
    };

    public static List<Scenario> Load(string path)
    {
        using FileStream file = File.OpenRead(path);
        return JsonSerializer.Deserialize<List<Scenario>>(file, Options)
            ?? throw new InvalidDataException($"{path} contains no scenarios.");
    }

    /// <summary>Writes to a temporary file first, so a failure cannot damage an existing set.</summary>
    public static void Save(string path, IReadOnlyList<Scenario> scenarios)
    {
        string full = Path.GetFullPath(path);
        Directory.CreateDirectory(Path.GetDirectoryName(full)!);
        string temporary = full + ".tmp";
        using (FileStream file = File.Create(temporary))
            JsonSerializer.Serialize(file, scenarios, Options);
        File.Move(temporary, full, overwrite: true);
    }
}
