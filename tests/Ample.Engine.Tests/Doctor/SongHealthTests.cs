using Ample.Engine.Doctor;
using Ample.Language;

namespace Ample.Engine.Tests.Doctor;

/// <summary>M1: the health of a song lists the files its blocks name that are not there, and counts its errors and warnings.</summary>
public sealed class SongHealthTests
{
    private static readonly SpecData Spec = LoadSpec();

    private static SpecData LoadSpec()
    {
        return global::Ample.Core.Tests.EngineRig.Spec;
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
            Assert.False(DoctorPaths.Exists(root, "../outside.wav"));
            Assert.False(DoctorPaths.Exists(root, "C:/Windows/win.ini.wav"));
        }
        finally
        {
            Directory.Delete(root, true);
        }
    }

    [Fact]
    public void Every_finding_carries_its_line_counted_from_one_and_a_comment_is_not_part_of_a_name()
    {
        AmpleDocument doc = Song("import-audio gone {\n  file \"audio/gone.wav\"   # later.wav\n  nonsense 3\n}\nmaster master {\n  from gone.audio -> audio\n}\n");
        string[] lines = [.. doc.Lines];
        IReadOnlyList<DoctorCheck> checks = SongHealth.Checks("t.amplet", doc, _ => false);
        DoctorItem file = Assert.Single(checks[1].Items);
        Assert.Equal("gone.file: audio/gone.wav", file.Text);
        Assert.Contains("gone.wav", lines[file.Line - 1], StringComparison.Ordinal);
        DoctorItem unknown = checks[0].Items.First(i => i.State == DoctorState.Missing);
        Assert.Contains("nonsense", lines[unknown.Line - 1], StringComparison.Ordinal);
        Assert.StartsWith($"First: line {unknown.Line}, {unknown.Code}", checks[0].Hint, StringComparison.Ordinal);
    }
}
