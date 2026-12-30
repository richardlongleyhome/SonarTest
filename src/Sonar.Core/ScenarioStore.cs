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
        List<Scenario>? scenarios = JsonSerializer.Deserialize<List<Scenario>>(file, Options);
        // Incomplete entries would only fail later, once the set had been accepted as good.
        if (scenarios is null || scenarios.Any(s => s is not { Ship.Orders: not null, Submarine.Orders: not null, MeasuredBearings: not null }))
            throw new InvalidDataException($"{Path.GetFileName(path)} is incomplete.");
        return scenarios;
    }

    public static void Save(string path, IReadOnlyList<Scenario> scenarios) => SafeFile.Replace(path, temporary =>
    {
        using FileStream file = File.Create(temporary);
        JsonSerializer.Serialize(file, scenarios, Options);
    });
}
