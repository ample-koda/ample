using System.IO;
using Ample.Docs;
using Ample.Language;

namespace Ample.Serendipity.Tests;

/// <summary>The chain edits of the Playlist (L1, PV05): an effect in, out, up and down, and a placement for a block that has none; each keeps the rest of the text.</summary>
public sealed class PlaylistChainEditsTests
{
    private static readonly SpecData Spec = SpecRoot.At(FindRoot()).LoadSpecData();

    private const string Song = """
        composition "t" { ample 1  tempo 120  master-seed 7 }

        midi-clip padNotes at 1 for 4 {
          notes 1:0:4:60:80
        }

        piano pad {
          from padNotes.notes -> notes
        }

        compressor pad-duck {
          threshold -20
          from pad.audio -> audio
        }

        reverb pad-hall {
          from pad-duck.audio -> audio
        }

        midi-clip leadNotes {
          notes 1:0:1:72:90
        }

        synth lead {
          from leadNotes.notes -> notes
        }

        bus mix {
          from pad-hall.audio -> audio1
          from lead.audio -> audio2
        }
        """;

    private static string FindRoot()
    {
        string? dir = AppContext.BaseDirectory;
        while (dir is not null && !Directory.Exists(Path.Combine(dir, "spec"))) dir = Path.GetDirectoryName(dir);
        return dir ?? throw new DirectoryNotFoundException("spec");
    }

    private static AmpleDocument Parse(string text) => Parser.Parse(text, Spec, new ParseOptions { RequireProjectLine = false });

    private static PlaylistLine PadLine(string text) => PlaylistModel.Derive(Parse(text), Spec).Lines.Single(l => l.Sources.Any(s => s.Block == "pad"));

    [Fact]
    public void Moving_a_step_up_swaps_it_with_the_step_before_and_keeps_its_parameters()
    {
        (string? moved, string? error) = PlaylistChainEdits.Move(Parse(Song), Song, PadLine(Song), "pad-hall", up: true);
        Assert.Null(error);
        Assert.Equal(["pad-hall", "pad-duck"], PadLine(moved!).Chain);
        Assert.Contains("  threshold -20", moved);
        Assert.Contains("from pad.audio -> audio", moved!.Split("reverb pad-hall {")[1].Split('}')[0]);
        Assert.Contains("from pad-duck.audio -> audio1", moved);

        (string? back, _) = PlaylistChainEdits.Move(Parse(moved), moved, PadLine(moved), "pad-hall", up: false);
        Assert.Equal(Song, back);   // down again is the song as it was, byte for byte
    }

    [Fact]
    public void A_step_that_also_feeds_another_branch_is_not_swapped()
    {
        // Z49: pad-duck is also the sidechain key of another line; moving pad-hall up past it would change what that key hears
        string duck = "compressor lead-duck {\n  from lead.audio -> audio\n  from pad-duck.audio -> key\n}\n\nbus mix {";
        string song = Song.Replace("bus mix {", duck, StringComparison.Ordinal)
            .Replace("from lead.audio -> audio2", "from lead-duck.audio -> audio2", StringComparison.Ordinal);
        Assert.Contains("lead-duck", song, StringComparison.Ordinal);
        (string? moved, string? error) = PlaylistChainEdits.Move(Parse(song), song, PadLine(song), "pad-hall", up: true);
        Assert.Null(moved);
        Assert.Contains("lead-duck", error, StringComparison.Ordinal);
    }

    [Fact]
    public void The_ends_of_a_chain_do_not_move_further()
    {
        Assert.NotNull(PlaylistChainEdits.Move(Parse(Song), Song, PadLine(Song), "pad-duck", up: true).Error);
        Assert.NotNull(PlaylistChainEdits.Move(Parse(Song), Song, PadLine(Song), "pad-hall", up: false).Error);
    }

    [Fact]
    public void An_effect_goes_in_and_out_of_a_chain()
    {
        Assert.Contains("delay", PlaylistChainEdits.EffectTypes(Spec));
        Assert.DoesNotContain("bus", PlaylistChainEdits.EffectTypes(Spec));
        (string? added, string? error) = PlaylistChainEdits.Insert(Song, Spec, "pad-hall", "delay");
        Assert.Null(error);
        Assert.Equal(["pad-duck", "pad-hall", "pad-hall-delay"], PadLine(added!).Chain);

        (string? removed, string? why) = PlaylistChainEdits.Remove(added!, Spec, "pad-duck");
        Assert.Null(why);
        Assert.Equal(["pad-hall", "pad-hall-delay"], PadLine(removed!).Chain);
        Assert.DoesNotContain("compressor", removed);
    }

    [Fact]
    public void A_block_without_a_placement_gets_one_and_then_has_a_clip_that_can_be_dragged()
    {
        PlaylistLine lead = PlaylistModel.Derive(Parse(Song), Spec).Lines.Single(l => l.Name == "lead");
        Assert.True(lead.Clips.Single().Implicit);
        (string? placed, string? error) = PlaylistChainEdits.Place(Parse(Song), Song, "leadNotes", 3, 2);
        Assert.Null(error);
        Assert.Contains("midi-clip leadNotes at 3 for 2 {", placed);
        PlaylistClip clip = PlaylistModel.Derive(Parse(placed!), Spec).Lines.Single(l => l.Name == "lead").Clips.Single();
        Assert.Equal((3, 2, false), (clip.At, clip.Length, clip.Implicit));
        Assert.NotNull(PlaylistChainEdits.Place(Parse(placed!), placed!, "leadNotes", 1, 1).Error);   // it has one now
    }
}
