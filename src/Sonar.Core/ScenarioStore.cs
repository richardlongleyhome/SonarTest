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

    public static void Save(string path, IReadOnlyList<Scenario> scenarios) => SafeFile.Replace(path, temporary =>
    {
        using FileStream file = File.Create(temporary);
        JsonSerializer.Serialize(file, scenarios, Options);
    });
}
