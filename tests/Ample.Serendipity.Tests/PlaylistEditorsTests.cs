using System.IO;
using Ample.Audio.IO;
using Ample.Docs;
using Ample.Language;

namespace Ample.Serendipity.Tests;

/// <summary>The editors and lane labels of the Playlist (L1, PV11), and the file a block names: opened only inside the project.</summary>
public sealed class PlaylistEditorsTests
{
    private static readonly SpecData Spec = SpecRoot.At(FindRoot()).LoadSpecData();

    private const string Song = """
        composition "t" { ample 1  tempo 120  master-seed 7 }

        midi-clip tune at 1 for 4 {
          melody "C4 D4 E4"
        }

        drums beat at 1 for 4 {
          pattern beat-B
        }

        sequencer seq {
          file "sequences/a.ampleseq"
        }

        reverb hall {
        }
        """;

    private static string FindRoot()
    {
        return global::Ample.Testing.RepoRoot.Folder;
    }

    private static AmpleDocument Parse(string text) => Parser.Parse(text, Spec, new ParseOptions { RequireProjectLine = false });

    private const string KeptSong = """
        composition "t" { ample 1  tempo 120  master-seed 7 }

        sequencer kit {
          sequence {
            sequencer 1
          }
        }
        """;

    [Fact]
    public void A_sequencer_that_keeps_its_sequence_in_the_song_offers_extract_and_one_with_a_file_offers_embed()
    {
        Assert.Equal(["sequence", "extract", "parameters"], PlaylistEditors.For(Parse(KeptSong), "kit").Select(e => e.Kind));
        Assert.Contains("embed", PlaylistEditors.For(Parse(Song), "seq").Select(e => e.Kind));
    }

    [Fact]
    public void A_block_opens_the_editors_the_board_has()
    {
        AmpleDocument doc = Parse(Song);
        Assert.Equal(["melody", "parameters"], PlaylistEditors.For(doc, "tune").Select(e => e.Kind));
        Assert.Equal(["file", "embed", "parameters"], PlaylistEditors.For(doc, "seq").Select(e => e.Kind));
        Assert.Equal(["parameters"], PlaylistEditors.For(doc, "hall").Select(e => e.Kind));
        Assert.Equal("pattern beat-B", PlaylistEditors.BarLabel(doc, "beat"));
        Assert.Equal("sequences/a.ampleseq", PlaylistEditors.BarLabel(doc, "seq"));
        Assert.Null(PlaylistEditors.BarLabel(doc, "hall"));
        AmpleDocument module = Parse("composition \"m\" { ample 4  tempo 125  master-seed 1 }\ntracker lamp {\n  file \"trackers/lamp.it\"\n}\n");
        Assert.Equal("trackers/lamp.it", PlaylistEditors.BarLabel(module, "lamp"));
    }

    [Fact]
    public void A_file_a_block_names_is_opened_only_inside_the_project()
    {
        string root = Path.Combine(Path.GetTempPath(), "ample-playlist-file-" + Guid.NewGuid().ToString("N"));
        string project = Path.Combine(root, "project");
        Directory.CreateDirectory(Path.Combine(project, "sequences"));
        Directory.CreateDirectory(Path.Combine(project, ".ample"));
        File.WriteAllText(Path.Combine(project, "sequences", "a.ampleseq"), "x");
        File.WriteAllText(Path.Combine(project, ".ample", "secret.txt"), "x");
        File.WriteAllText(Path.Combine(root, "outside.ampleseq"), "x");
        try
        {
            PhysicalFileSystem fs = new();
            Assert.Equal(Path.Combine(project, "sequences", "a.ampleseq"), PlaylistEditors.ResolveFile(fs, project, "sequences/a.ampleseq").Full);
            string[] hostile =
            [
                "../outside.ampleseq", "sequences/../../outside.ampleseq", "..\\outside.ampleseq", Path.Combine(root, "outside.ampleseq"),
                "/outside.ampleseq", ".ample/secret.txt", "./.ample/secret.txt", ".AMPLE/secret.txt", "sequences/missing.ampleseq",
            ];
            foreach (string path in hostile)
            {
                (string? full, string? error) = PlaylistEditors.ResolveFile(fs, project, path);
                Assert.True(full is null && error is not null, path);
            }
        }
        finally
        {
            Directory.Delete(root, recursive: true);
        }
    }
}
