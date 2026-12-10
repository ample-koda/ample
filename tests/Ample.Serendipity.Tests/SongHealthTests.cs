using System.IO;
using Ample.Docs;
using Ample.Language;

namespace Ample.Serendipity.Tests;

/// <summary>M1: the health of a song lists the files its blocks name that are not there, and counts its errors and warnings.</summary>
public sealed class SongHealthTests
{
    private static readonly SpecData Spec = LoadSpec();

    private static SpecData LoadSpec()
    {
        string? dir = AppContext.BaseDirectory;
        while (dir is not null && !Directory.Exists(Path.Combine(dir, "spec"))) dir = Path.GetDirectoryName(dir);
        return SpecRoot.At(dir ?? throw new DirectoryNotFoundException("spec")).LoadSpecData();
    }

    private static AmpleDocument Song(string blocks) =>
        Parser.Parse("composition \"t\" { ample 1 tempo 100 master-seed 1 }\n\n" + blocks, Spec, new ParseOptions { RequireProjectLine = false });

    private const string Blocks = "import-audio loop {\n  file \"audio/loop.wav\"\n}\nimport-audio gone {\n  file \"audio/gone.wav\"\n}\nmaster master {\n  from loop.audio -> audio\n}\n";

    [Fact]
    public void A_named_file_that_is_not_there_is_listed_with_its_block()
    {
        IReadOnlyList<DoctorCheck> checks = SongHealth.Checks("song.amplet", Song(Blocks), p => p == "audio/loop.wav");
        DoctorCheck files = checks.Single(c => c.Name == "Files the song names");
        Assert.Equal(DoctorState.Missing, files.State);
        Assert.Contains("1 of 2", files.Detail, StringComparison.Ordinal);
        Assert.Contains("gone.file: audio/gone.wav", files.Hint, StringComparison.Ordinal);
    }

    [Fact]
    public void A_pack_value_and_a_web_address_are_not_files()
    {
        AmpleDocument doc = Song("import-audio a {\n  file \"pack:drums/kick\"\n}\nimport-audio b {\n  file \"https://x.test/a.wav\"\n}\n");
        Assert.Empty(SongHealth.FilesOf(doc));
    }

    [Fact]
    public void A_path_that_leaves_the_project_is_not_in_it()
    {
        string root = Path.Combine(Path.GetTempPath(), "song-health-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(root);
        try
        {
            Assert.False(SongHealth.InProject(root, "../outside.wav"));
            Assert.False(SongHealth.InProject(root, "C:/Windows/win.ini.wav"));
        }
        finally
        {
            Directory.Delete(root, true);
        }
    }
}
