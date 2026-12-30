using Sonar.Core;
using Xunit;

namespace Sonar.Tests;

public sealed class ScenarioLibraryTests : IDisposable
{
    private readonly string _folder = Directory.CreateTempSubdirectory("sonar-tests-").FullName;
    private readonly List<Scenario> _set = ScenarioGenerator.Generate(5, 1).Take(3).ToList();

    private string SetFile => Path.Combine(_folder, "scenarios.json");
    private string Backup => Path.Combine(_folder, "backup.json");

    public void Dispose() => Directory.Delete(_folder, recursive: true);

    [Theory]
    [InlineData("""[{"id":"S0001","name":"cut sho""")]
    [InlineData("null")]
    [InlineData("[null]")]
    [InlineData("")]
    public void A_file_that_cannot_be_read_is_never_overwritten(string damaged)
    {
        File.WriteAllText(SetFile, damaged);
        var library = new ScenarioLibrary(SetFile);
        Assert.ThrowsAny<Exception>(library.Load);
        Assert.False(library.CanSave);
        Assert.Throws<InvalidOperationException>(() => library.Save(_set, Backup));
        Assert.Equal(damaged, File.ReadAllText(SetFile));
        Assert.False(File.Exists(Backup));
    }

    [Fact]
    public void Nothing_can_be_saved_before_loading()
    {
        ScenarioStore.Save(SetFile, _set);
        Assert.Throws<InvalidOperationException>(() => new ScenarioLibrary(SetFile).Save([], Backup));
        Assert.Equal(3, ScenarioStore.Load(SetFile).Count);
    }

    [Fact]
    public void Saving_keeps_a_copy_of_the_set_as_it_was()
    {
        var library = new ScenarioLibrary(SetFile);
        Assert.Empty(library.Load()); // no file yet
        library.Save(_set.Take(2).ToList(), Backup);
        Assert.False(File.Exists(Backup));
        library.Save(_set, Backup);
        Assert.Equal(3, library.Load().Count);
        Assert.Equal(2, ScenarioStore.Load(Backup).Count);
    }
}
