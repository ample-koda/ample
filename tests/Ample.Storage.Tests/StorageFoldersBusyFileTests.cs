using Ample.Core.Abstractions;
using Ample.Storage.Takes;

namespace Ample.Core.Tests;

/// <summary>The decisions about folders while another program holds their file: none is lost, and none is taken for an open question that was answered.</summary>
public sealed class StorageFoldersBusyFileTests : IDisposable
{
    private readonly string home = Directory.CreateTempSubdirectory("ample-busy-decisions-").FullName;

    private string Store => Path.Combine(home, "decisions.json");

    private string Project(string name) => Path.Combine(home, name);

    private static Dictionary<string, StorageFolders.Decision> Accept(string folder) => new() { [folder] = new(StorageFolderUse.Accept, folder) };

    /// <inheritdoc />
    public void Dispose() => Directory.Delete(home, true);

    [Fact]
    public void A_new_decision_while_the_file_is_held_fails_and_keeps_those_of_other_projects()
    {
        StorageFolders.Write(Store, Project("one"), Accept("first"));
        string before = File.ReadAllText(Store);
        using (new FileStream(Store, FileMode.Open, FileAccess.Read, FileShare.None))
        {
            Assert.Equal("AMP5613", Assert.Throws<AmpleException>(() => StorageFolders.Write(Store, Project("two"), Accept("second"))).DiagnosticCode);
        }

        Assert.Equal(before, File.ReadAllText(Store));
        StorageFolders.Write(Store, Project("two"), Accept("second"));
        Assert.Contains("first", StorageFolders.Read(Store, Project("one"), out _).Keys);
        Assert.Contains("second", StorageFolders.Read(Store, Project("two"), out _).Keys);
    }

    [Fact]
    public void A_new_decision_in_a_damaged_file_fails_and_leaves_the_file()
    {
        const string text = "{ \"one\": broken";
        File.WriteAllText(Store, text);
        Assert.Contains("damaged", Assert.Throws<AmpleException>(() => StorageFolders.Write(Store, Project("two"), Accept("second"))).Message, StringComparison.Ordinal);
        Assert.Equal(text, File.ReadAllText(Store));
        Assert.Empty(StorageFolders.Read(Store, Project("two"), out _));
    }

    [Fact]
    public void A_decision_that_is_known_counts_while_the_file_is_held()
    {
        StorageFolders.Write(Store, Project("one"), Accept("first"));
        using (new FileStream(Store, FileMode.Open, FileAccess.Read, FileShare.None))
        {
            Assert.Contains("first", StorageFolders.Read(Store, Project("one"), out bool read).Keys);
            Assert.False(read);
        }
    }

    [Fact]
    public void A_file_that_was_never_read_accepts_nothing_while_it_is_held()
    {
        StorageFolders.Write(Path.Combine(home, "written.json"), Project("one"), Accept("first"));
        File.Copy(Path.Combine(home, "written.json"), Store);
        using (new FileStream(Store, FileMode.Open, FileAccess.Read, FileShare.None))
        {
            Assert.Empty(StorageFolders.Read(Store, Project("one"), out bool read));
            Assert.False(read);
        }

        Assert.Contains("first", StorageFolders.Read(Store, Project("one"), out bool again).Keys);
        Assert.True(again);
    }
}
