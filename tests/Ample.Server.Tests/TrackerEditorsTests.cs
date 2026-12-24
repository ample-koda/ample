using Ample.Language;
using Ample.Lsp;
using Ample.Testing;

namespace Ample.Server.Tests;

/// <summary>What the language server is told about the tracker files of a project (TEST-MATRIX-product.md H-05 and H-09).</summary>
public sealed class TrackerEditorsTests : IDisposable
{
    private readonly string folder = Directory.CreateTempSubdirectory("ample-tracker-editors-").FullName;
    private readonly TrackerHost host;
    private readonly SpecData spec = TrackerSpec();

    public TrackerEditorsTests()
    {
        TrackerSongs.CopyTo(folder, "tiny", "plug");
        host = TrackerEditors.For(folder, spec);
    }

    public void Dispose() => Directory.Delete(folder, true);

    private static SpecData TrackerSpec()
    {
        string root = Path.Combine(RepoRoot.Folder, "spec");
        return SpecData.FromFiles(Directory.GetFiles(root, "*.json", SearchOption.AllDirectories)
            .ToDictionary(f => Path.GetRelativePath(root, f).Replace('\\', '/'), File.ReadAllText));
    }

    private AmpleDocument Parse(string song) => Parser.Parse(song, spec, new ParseOptions { TrackerMusic = host.Music });

    [Fact]
    [Trait("Tracker", "H-05")]
    public void The_help_reads_the_music_of_the_project()
    {
        string song = TrackerSongs.Song("plug", "  instrument 1\n");
        IReadOnlyList<CompletionItem> found = Queries.CompletionAt(Parse(song), spec, 4, 14);
        Assert.Equal(["\"Pluck\"", "\"Synth\""], found.Select(c => c.Detail));
        string start = TrackerSongs.Song("tiny", "  start 0:4\n");
        string help = Queries.HoverAt(Parse(start), spec, 4, 10)!;
        Assert.Contains("Order 0, row 4: pattern 0 \"A\", 16 rows.", help, StringComparison.Ordinal);
        Assert.Contains("0:00.480, bar 1.25", help, StringComparison.Ordinal);      // 4 rows of 5,292 frames; a bar is 1.92 s
        Assert.Contains("125 bpm", Queries.HoverAt(Parse(TrackerSongs.Song("tiny", "  tempo song\n")), spec, 4, 10), StringComparison.Ordinal);
    }

    [Fact]
    [Trait("Tracker", "H-09")]
    public void The_source_moves_to_a_new_file_and_a_file_moves_into_the_song()
    {
        string inside = "composition \"t\" { ample 4  tempo 125  master-seed 1 }\ntracker t {\n" + TrackerSongs.Inline("tiny") + "}\n";
        TrackerMove move = host.Extract(inside, "t")!;
        Assert.Equal("trackers/t.ampletracker", move.File);
        Assert.False(File.Exists(Path.Combine(folder, "trackers", "t.ampletracker")), "the editor makes the file, not the server");
        Assert.DoesNotContain("source {", move.Song, StringComparison.Ordinal);
        File.WriteAllText(Path.Combine(folder, "trackers", "t.ampletracker"), move.Text);
        Assert.DoesNotContain(Parse(move.Song).Diagnostics, d => d.Severity == Severity.Error);

        string plays = TrackerSongs.Song("tiny");
        TrackerMove kept = host.Embed(plays, "t")!;
        Assert.Null(kept.File);
        Assert.Contains("  source {\n    tracker 1\n", kept.Song, StringComparison.Ordinal);
        Assert.DoesNotContain(Parse(kept.Song).Diagnostics, d => d.Severity == Severity.Error);
        Assert.Null(host.Extract(plays, "t"));
        Assert.Null(host.Embed(inside, "nobody"));
    }

    [Fact]
    [Trait("Tracker", "H-06")]
    public void A_path_outside_the_project_has_no_address()
    {
        Assert.Equal(Path.Combine(folder, "trackers", "tiny.ampletracker"), host.FullPath("trackers/tiny.ampletracker"));
        Assert.Null(host.FullPath("../outside.ampletracker"));
        Assert.Null(host.FullPath("./.ample/x.ampletracker"));
        Assert.NotNull(host.Samples("trackers/tiny.ampletracker")("samples/pluck.wav"));
    }
}
