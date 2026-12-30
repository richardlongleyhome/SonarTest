namespace Sonar.Core;

/// <summary>
/// The saved scenario set. It refuses to write over a file it could not read, because the list in memory
/// would then be missing everything that file holds.
/// </summary>
public sealed class ScenarioLibrary(string path)
{
    /// <summary>True once the file has been read, or found not to exist yet.</summary>
    public bool CanSave { get; private set; }

    /// <summary>Returns the saved scenarios, or an empty list if there is no file yet.</summary>
    public List<Scenario> Load()
    {
        CanSave = false;
        List<Scenario> scenarios = File.Exists(path) ? ScenarioStore.Load(path) : [];
        CanSave = true;
        return scenarios;
    }

    /// <param name="backupPath">Where to put a copy of the file as it was, replacing any earlier copy there.</param>
    public void Save(IReadOnlyList<Scenario> scenarios, string backupPath)
    {
        if (!CanSave) throw new InvalidOperationException("The saved scenarios could not be read, so they will not be overwritten.");
        if (File.Exists(path)) File.Copy(path, backupPath, overwrite: true);
        ScenarioStore.Save(path, scenarios);
    }
}
