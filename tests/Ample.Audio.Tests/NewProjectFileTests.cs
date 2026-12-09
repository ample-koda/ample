using Ample.Audio.IO;

namespace Ample.Audio.Tests;

/// <summary>
/// "Extract to a file" (<see cref="NewProjectFile.Write"/>) writes a temporary file first. It must never be a name that a project file can already have, never open a file
/// or a link that is already there, and never replace the destination (issue #1841).
/// </summary>
public sealed class NewProjectFileTests : IDisposable
{
    private readonly string root = Directory.CreateTempSubdirectory("ample-newprojectfile-").FullName;

    public void Dispose()
    {
        try
        {
            Directory.Delete(root, recursive: true);
        }
        catch (IOException)
        {
            // a locked file on Windows must not fail the run
        }
    }

    private static bool Drum(string path) => path.EndsWith(".ampledrum", StringComparison.Ordinal);

    [Fact]
    public void A_file_at_the_old_temporary_name_is_left_as_it_was()
    {
        string kept = Path.Combine(root, "demo.ampledrum.extract.tmp");
        File.WriteAllText(kept, "the owner's own file");
        Assert.Equal("demo.ampledrum", NewProjectFile.Write(root, "demo.ampledrum", "voice kick", Drum, out string? error));
        Assert.Null(error);
        Assert.Equal("the owner's own file", File.ReadAllText(kept));
        Assert.Equal("voice kick\n", File.ReadAllText(Path.Combine(root, "demo.ampledrum")));
        Assert.Equal(["demo.ampledrum", "demo.ampledrum.extract.tmp"], Directory.GetFiles(root).Select(Path.GetFileName).Order(StringComparer.Ordinal));
    }

    [Fact]
    public void A_destination_that_appears_meanwhile_is_never_replaced_and_no_temporary_file_stays()
    {
        string target = Path.Combine(root, "demo.ampledrum");
        File.WriteAllText(target, "made meanwhile");
        Assert.Throws<IOException>(() => AtomicFile.WriteNew(target, "new"u8.ToArray(), overwrite: false));
        Assert.Equal("made meanwhile", File.ReadAllText(target));
        Assert.Equal(["demo.ampledrum"], Directory.GetFiles(root).Select(Path.GetFileName));
    }

    [Fact]
    public void Two_writes_of_one_name_use_two_temporary_files_and_the_second_gets_a_free_name()
    {
        Assert.Equal("a.ampledrum", NewProjectFile.Write(root, "a.ampledrum", "one", Drum, out _));
        Assert.Equal("a-2.ampledrum", NewProjectFile.Write(root, "a.ampledrum", "two", Drum, out _));
        Assert.Equal("one\n", File.ReadAllText(Path.Combine(root, "a.ampledrum")));
        Assert.Equal(["a-2.ampledrum", "a.ampledrum"], Directory.GetFiles(root).Select(Path.GetFileName).Order(StringComparer.Ordinal));
    }

    [UnixFact]
    public void A_link_at_the_old_temporary_name_is_never_written_through()
    {
        string outside = Path.Combine(root, "..", Path.GetFileName(root) + "-outside.txt");
        File.WriteAllText(outside, "outside");
        try
        {
            File.CreateSymbolicLink(Path.Combine(root, "demo.ampledrum.extract.tmp"), outside);
            Assert.Equal("demo.ampledrum", NewProjectFile.Write(root, "demo.ampledrum", "voice kick", Drum, out _));
            Assert.Equal("outside", File.ReadAllText(outside));
            Assert.Null(new FileInfo(Path.Combine(root, "demo.ampledrum")).LinkTarget);
        }
        finally
        {
            File.Delete(outside);
        }
    }
}
