using Ample.Audio.Engine;
using Ample.Audio.IO;
using Ample.Storage.Takes;

namespace Ample.Core.Tests;

/// <summary>A test that needs symbolic links to files: those need administrator rights on Windows, so there it is reported as skipped (never passed without running).</summary>
public sealed class FileLinkFactAttribute : FactAttribute
{
    /// <summary>Initializes the attribute; on Windows the test is skipped with the reason.</summary>
    public FileLinkFactAttribute()
    {
        if (OperatingSystem.IsWindows()) Skip = "symbolic links to files need administrator rights on Windows; this test runs on Linux and macOS";
    }
}

/// <summary>
/// Issue #2546 (finding C8): the writers of project files made their temporary file under a fixed name (<c>&lt;file&gt;.tmp</c>, <c>&lt;file&gt;.part</c>), so a
/// link a project planted there was written through and a file outside the project got the JSON. They now use <see cref="AtomicFile"/>: a random name, created
/// exclusively, removed on failure.
/// </summary>
public sealed class TempFileLinkTests : IDisposable
{
    private readonly string root = Path.Combine(Path.GetTempPath(), "ample-temp-link-" + Guid.NewGuid().ToString("N"));
    private readonly string victim;

    public TempFileLinkTests()
    {
        Directory.CreateDirectory(Path.Combine(root, "project", ".ample"));
        victim = Path.Combine(root, "victim.txt");
        File.WriteAllText(victim, "user data");
    }

    private string Project => Path.Combine(root, "project");

    public void Dispose()
    {
        if (Directory.Exists(root)) Directory.Delete(root, recursive: true);
    }

    // links at both old fixed names of a file, to the victim outside the project
    private void Plant(string file)
    {
        File.CreateSymbolicLink(file + ".tmp", victim);
        File.CreateSymbolicLink(file + ".part", victim);
    }

    // the victim is untouched, the file is a plain file (not the moved link), the planted links stay links, and no temporary file is left
    private void AssertSafe(string file)
    {
        Assert.Equal("user data", File.ReadAllText(victim));
        Assert.Null(new FileInfo(file).LinkTarget);
        Assert.Equal(victim, new FileInfo(file + ".tmp").LinkTarget);
        Assert.Equal(victim, new FileInfo(file + ".part").LinkTarget);
        Assert.Empty(Directory.GetFiles(Path.GetDirectoryName(file)!, "*" + AtomicFile.TempSuffix));
    }

    [FileLinkFact]
    public void The_storage_settings_are_saved_without_writing_through_a_link_at_the_old_temporary_name()
    {
        string file = Path.Combine(Project, ".ample", "storage.json");
        Plant(file);
        (StorageSettings.Load(Project) with { KeepMinutes = 42 }).Save(Project);
        AssertSafe(file);
        Assert.Equal(42, StorageSettings.Load(Project).KeepMinutes);
    }

    [FileLinkFact]
    public void The_finals_are_saved_without_writing_through_a_link_at_the_old_temporary_name()
    {
        string file = Path.Combine(Project, ".ample", "finals.json");
        Plant(file);
        FinalsStore finals = new(Project);
        finals.Upsert("song.amplet", new FinalSpec("radio", 1, 8, 0, 1, "mp3"));
        AssertSafe(file);
        Assert.Contains(new FinalsStore(Project).List("song.amplet"), f => f.Spec.Name == "radio");
    }

    [FileLinkFact]
    public void Replace_text_replaces_the_file_and_never_opens_the_old_temporary_names()
    {
        string file = Path.Combine(Project, "data.json");
        File.WriteAllText(file, "old");
        Plant(file);
        AtomicFile.ReplaceText(file, "{\"new\":true}\n");
        AssertSafe(file);
        Assert.Equal("{\"new\":true}\n", File.ReadAllText(file));
    }

    [Fact]
    public void The_temporary_names_are_random_and_new()
    {
        string file = Path.Combine(Project, "x.bin");
        string a = AtomicFile.WriteTemp(file, [1, 2, 3]), b = AtomicFile.ReserveTemp(file);
        Assert.NotEqual(a, b);
        Assert.StartsWith(file + ".", a, StringComparison.Ordinal);
        Assert.EndsWith(AtomicFile.TempSuffix, a, StringComparison.Ordinal);
        Assert.Equal(new byte[] { 1, 2, 3 }, File.ReadAllBytes(a));
        Assert.Empty(File.ReadAllBytes(b));
        Assert.False(File.Exists(file));
    }
}
