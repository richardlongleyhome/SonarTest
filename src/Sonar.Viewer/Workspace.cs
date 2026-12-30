using System.IO;

namespace Sonar.Viewer;

/// <summary>Where the data files live: the solution's data folder, or the user's app data if run elsewhere.</summary>
public sealed class Workspace
{
    private readonly string _folder;

    public Workspace()
    {
        DirectoryInfo? d = new(AppContext.BaseDirectory);
        while (d is not null && !d.EnumerateFiles("SonarTest.sln*").Any()) d = d.Parent;
        _folder = d is not null
            ? Path.Combine(d.FullName, "data")
            : Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "SonarSimulation");
        Directory.CreateDirectory(_folder);
    }

    public string Scenarios => Path.Combine(_folder, "scenarios.json");
    public string PreviousScenarios => Path.Combine(_folder, "scenarios.previous.json");
    /// <summary>The set before the last hand-made scenario was kept. Separate, so it never replaces the copy above.</summary>
    public string ScenariosBeforeKeep => Path.Combine(_folder, "scenarios.before-keep.json");
    public string Settings => Path.Combine(_folder, "settings.json");
    public string PreviousSettings => Path.Combine(_folder, "settings.previous.json");
    public string TuningLog => Settings + ".log";
    public string ErrorLog => Path.Combine(_folder, "errors.log");
    public string Results => Path.Combine(_folder, "results.cache.json");
}
