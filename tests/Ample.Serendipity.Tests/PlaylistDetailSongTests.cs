using System.IO;
using Ample.Docs;
using Ample.Language;

namespace Ample.Serendipity.Tests;

/// <summary>Which detail rows the blocks of a song get (L1.2).</summary>
public sealed class PlaylistDetailSongTests
{
    private const string Text = """
        composition "t" { ample 1  tempo 120  master-seed 7 }

        drums beat {
          song a*4 b
        }

        volume level {
          from beat.audio -> audio
          gain auto(1:0, 9:-12)
        }
        """;

    private static AmpleDocument Parse()
    {
        string? dir = AppContext.BaseDirectory;
        while (dir is not null && !Directory.Exists(Path.Combine(dir, "spec"))) dir = Path.GetDirectoryName(dir);
        SpecData spec = SpecRoot.At(dir ?? throw new DirectoryNotFoundException("spec")).LoadSpecData();
        return Parser.Parse(Text, spec, new ParseOptions { RequireProjectLine = false });
    }

    [Fact]
    public void A_drum_song_and_an_automated_parameter_get_a_row()
    {
        AmpleDocument doc = Parse();
        PlaylistDetail drums = Assert.Single(PlaylistDetailRows.For(doc, "beat", null));
        Assert.Equal((PlaylistDetailKind.Drums, "song", 2), (drums.Kind, drums.Parameter, drums.Sections.Count));
        PlaylistDetail curve = Assert.Single(PlaylistDetailRows.For(doc, "level", null));
        Assert.Equal((PlaylistDetailKind.Curve, "gain", 2), (curve.Kind, curve.Parameter, curve.Points.Count));
    }
}
