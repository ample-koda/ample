using Ample.Core.Abstractions;
using Ample.Storage.Takes;

namespace Ample.Core.Tests;

/// <summary>The storage options while another program holds their file (a virus scanner, a backup): the defaults are never remembered as what the file says.</summary>
public sealed class StorageSettingsBusyFileTests : IDisposable
{
    private readonly string root = Directory.CreateTempSubdirectory("ample-busy-options-").FullName;

    private string OptionsFile => Path.Combine(root, ".ample", "storage.json");

    /// <inheritdoc />
    public void Dispose() => Directory.Delete(root, true);

    [Fact]
    public void Options_that_could_not_be_read_are_read_when_the_file_is_free_again()
    {
        Directory.CreateDirectory(Path.GetDirectoryName(OptionsFile)!);
        File.WriteAllText(OptionsFile, "{\"keepMinutes\": 240}");
        using (new FileStream(OptionsFile, FileMode.Open, FileAccess.Read, FileShare.None))
        {
            Assert.Equal(StorageSettings.Default.KeepMinutes, StorageSettings.LoadProject(root).KeepMinutes);   // nothing is known yet
        }

        Assert.Equal(240, StorageSettings.LoadProject(root).KeepMinutes);   // the time and the size of the file are the same as before
    }

    [Fact]
    public void Options_that_were_just_saved_count_while_the_file_is_held()
    {
        Directory.CreateDirectory(Path.GetDirectoryName(OptionsFile)!);
        (StorageSettings.Default with { KeepMinutes = 240 }).Save(root);
        using (new FileStream(OptionsFile, FileMode.Open, FileAccess.Read, FileShare.None))
        {
            Assert.Equal(240, StorageSettings.LoadProject(root).KeepMinutes);
        }

        Assert.Equal(240, StorageSettings.LoadProject(root).KeepMinutes);
    }

    [Fact]
    public void A_change_while_the_file_is_held_fails_and_leaves_the_file_as_it_was()
    {
        const string text = "{\"keepMinutes\": 240, \"dataPath\": \"takes\"}";
        Directory.CreateDirectory(Path.GetDirectoryName(OptionsFile)!);
        File.WriteAllText(OptionsFile, text);
        using (new FileStream(OptionsFile, FileMode.Open, FileAccess.Read, FileShare.None))
        {
            AmpleException held = Assert.Throws<AmpleException>(() => StorageSettings.LoadForChange(root));
            Assert.Equal("AMP5606", held.DiagnosticCode);
            Assert.Contains("in use by another program", held.Message, StringComparison.Ordinal);
        }

        Assert.Equal(text, File.ReadAllText(OptionsFile));
        Assert.Equal("takes", StorageSettings.LoadForChange(root).DataPath);
    }

    [Fact]
    public void A_save_while_the_file_is_held_accepts_no_folder_that_nobody_decided_about()
    {
        string outside = root + "-takes";
        Directory.CreateDirectory(Path.GetDirectoryName(OptionsFile)!);
        File.WriteAllText(OptionsFile, System.Text.Json.JsonSerializer.Serialize(new { dataPath = outside }));
        Assert.True(StorageFolders.HasPending(root));
        StorageSettings changed = StorageSettings.LoadForChange(root) with { KeepMinutes = 3 };
        StorageSettings.Forget(root);
        using (new FileStream(OptionsFile, FileMode.Open, FileAccess.Read, FileShare.None))
        {
            Assert.Equal("AMP5606", Assert.Throws<AmpleException>(() => changed.Save(root)).DiagnosticCode);
        }

        Assert.True(StorageFolders.HasPending(root));
    }

    [Theory]
    [InlineData("{\"keepMinutes\": 240,")]
    [InlineData("[]")]
    public void A_change_of_a_damaged_file_fails(string text)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(OptionsFile)!);
        File.WriteAllText(OptionsFile, text);
        Assert.Contains("damaged", Assert.Throws<AmpleException>(() => StorageSettings.LoadForChange(root)).Message, StringComparison.Ordinal);
    }

    [Fact]
    public void A_change_without_a_file_starts_from_the_defaults() => Assert.Equal(StorageSettings.Default, StorageSettings.LoadForChange(root));

    // a change that starts from LoadProject writes the defaults over the options when the file is held just then
    [Fact]
    public void No_code_saves_what_it_read_with_LoadProject()
    {
        string src = Path.Combine(Ample.Testing.RepoRoot.Folder!, "src");
        Assert.DoesNotContain(
            Directory.EnumerateFiles(src, "*.cs", SearchOption.AllDirectories).Where(f => !f.Contains(Path.DirectorySeparatorChar + "obj" + Path.DirectorySeparatorChar, StringComparison.Ordinal)),
            f => File.ReadAllText(f).Contains("LoadProject(projectRoot) with", StringComparison.Ordinal));
    }

    [Fact]
    public void A_file_with_other_text_after_a_save_is_read_again()
    {
        Directory.CreateDirectory(Path.GetDirectoryName(OptionsFile)!);
        (StorageSettings.Default with { KeepMinutes = 240 }).Save(root);
        File.WriteAllText(OptionsFile, "{\"keepMinutes\": 30}");
        Assert.Equal(30, StorageSettings.LoadProject(root).KeepMinutes);
    }
}
