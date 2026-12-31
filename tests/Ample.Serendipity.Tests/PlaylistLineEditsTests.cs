using Ample.Docs;
using Ample.Language;

namespace Ample.Serendipity.Tests;

/// <summary>The line and clip edits of the Playlist (L1, PV10): a new line, a line removed, the order, a clip moved to another line, a clip made.</summary>
public sealed class PlaylistLineEditsTests
{
    private static readonly SpecData Spec = SpecRoot.At(FindRoot()).LoadSpecData();

    private const string Song = """
        composition "t" { ample 1  tempo 120  master-seed 7 }

        midi-clip padNotes at 1 for 4, 9 for 4 {
          notes 1:0:4:60:80
        }

        piano pad {
          from padNotes.notes -> notes
        }

        reverb pad-hall {
          from pad.audio -> audio
        }

        midi-clip leadNotes at 5 for 4 {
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
        return global::Ample.Testing.RepoRoot.Folder;
    }

    private static readonly SongEditContext Context = new(Spec, Parse, () => new ParseOptions());

    private static AmpleDocument Parse(string text) => Parser.Parse(text, Spec, new ParseOptions { RequireProjectLine = false });

    private static PlaylistLayout Lines(string text) => PlaylistModel.Derive(Parse(text), Spec, null, PlaylistViewLines.Read(Parse(text).Lines));

    [Fact]
    public void A_new_line_is_a_source_with_its_notes_on_a_bus_of_its_own()
    {
        Assert.Contains("synth", PlaylistChoices.SourceTypes(Spec));
        (string? added, SongSelection? chosen, string? error) = LineEdits.Add(Song, Context, "synth", "mix", 12);
        Assert.Null(error);
        Assert.Equal(SongSelection.Block("synth"), chosen);
        PlaylistLine line = Lines(added!).Lines.Single(l => l.Sources.Any(s => s.Block == "synth"));
        Assert.Equal(("mix", 3), (line.Terminal, line.Port));
        Assert.Equal(["synth-bus"], line.Chain);   // a bus of its own, so that a clip of another line can go to it
        Assert.Equal("synth-notes", line.Clips.Single().Block);
        Assert.Contains("synth-bus", line.Chain);
        Assert.DoesNotContain(Parse(added!).Blocks, b => b.Name is "synth" or "synth-bus" && b.Froms.Count != 1);
    }

    [Fact]
    public void A_new_line_goes_on_the_mixer_that_has_one_sound()
    {
        const string one = """
            composition "one" { ample 3  tempo 120  master-seed 7 }

            drums beat at 1 for 4 {
              pattern kick:x...x...x...x...
            }

            mixer console {
              inputs 4
              from beat.audio -> audio1
            }

            master out {
              from console.audio -> audio
            }
            """;
        PlaylistLayout before = Lines(one);
        Assert.Empty(before.Terminals);   // one sound on the mixer: the Playlist shows the mixer as a step of that line, so it names no bus
        SongEditResult made = LineEdits.Add(one, Context, "synth", null, before.SongBars);
        Assert.Null(made.Error);
        Assert.Null(made.Summary);   // no word that it is not connected
        PlaylistLine line = Lines(made.Text!).Lines.Single(l => l.Sources.Any(s => s.Block == "synth"));
        Assert.Equal(("console", 2), (line.Terminal, line.Port));
    }

    [Fact]
    public void Removing_a_line_takes_its_blocks_and_its_link_and_leaves_the_rest()
    {
        IReadOnlyList<PlaylistLine> lines = Lines(Song).Lines;
        PlaylistLine pad = lines.Single(l => l.Name == "pad-hall");
        (string? removed, _, string? error) = LineEdits.Remove(Song, Context, PlaylistChoices.OwnBlocks(pad), PlaylistChoices.Cable(pad));
        Assert.Null(error);
        AmpleDocument doc = Parse(removed!);
        Assert.Equal(["leadNotes", "lead", "mix"], doc.Blocks.Select(b => b.Name));
        Assert.Single(doc.Blocks.Single(b => b.Name == "mix").Froms);
    }

    [Fact]
    public void The_order_of_the_lines_is_kept_in_the_view_block()
    {
        PlaylistLayout layout = Lines(Song);
        Assert.Equal(["pad-hall", "lead"], layout.Lines.Select(l => l.Name));
        (string? moved, string? error) = PlaylistLineEdits.MoveLine(Song, layout.Lines, layout.Lines[1].Id, up: true);
        Assert.Null(error);
        Assert.Contains("  order lead pad-hall", moved);
        Assert.Equal(["lead", "pad-hall"], Lines(moved!).Lines.Select(l => l.Name));
        Assert.NotNull(PlaylistLineEdits.MoveLine(Song, layout.Lines, layout.Lines[0].Id, up: true).Error);
    }

    [Fact]
    public void A_line_shows_the_group_its_blocks_are_in()
    {
        string grouped = ViewEdits.Regroup(Song, ["pad", "pad-hall"], null, "Pads").Text!;
        IReadOnlyList<BoardGroup> made = BlockGroups.FromView(ViewLines.Parse(grouped));
        Assert.Equal("Pads", PlaylistModel.Derive(Parse(Song), Spec, made).Lines.Single(l => l.Name == "pad-hall").Group);
    }

    [Fact]
    public void A_clip_moves_to_another_line_and_a_new_clip_does_not_overlap()
    {
        IReadOnlyList<PlaylistLine> lines = Lines(Song).Lines;
        PlaylistLine pad = lines.Single(l => l.Name == "pad-hall"), lead = lines.Single(l => l.Name == "lead");
        ClipMove move = PlaylistChoices.Move(Parse(Song), pad, pad.Clips[1], lead)!;
        Assert.Equal(new ClipMove("padNotes", 1, "pad", null, "leadNotes", true), move);   // the line of lead has no bus of its own
        (string? moved, _, string? error) = ClipEdits.ToLine(Song, Context, move, 12);
        Assert.Null(error);
        Assert.Contains("midi-clip padNotes at 1 for 4 {", moved);
        Assert.Contains("midi-clip leadNotes at 5 for 4, 9 for 4 {", moved);
        Assert.Null(PlaylistChoices.Move(Parse(Song), lead, lead.Clips[0], pad));   // its last part stays

        string bussed = Song.Replace("bus mix {", "bus leadbus {\n  from lead.audio -> audio1\n}\n\nbus mix {", StringComparison.Ordinal)
            .Replace("from lead.audio -> audio2", "from leadbus.audio -> audio2", StringComparison.Ordinal);
        lines = Lines(bussed).Lines;
        pad = lines.Single(l => l.Name == "pad-hall");
        lead = lines.Single(l => l.Chain.Contains("leadbus"));
        move = PlaylistChoices.Move(Parse(bussed), pad, pad.Clips[1], lead)!;
        Assert.Equal(new ClipMove("padNotes", 1, "pad", "leadbus", null, true), move);
        (moved, _, error) = ClipEdits.ToLine(bussed, Context, move, 12);
        Assert.Null(error);
        PlaylistLine now = Lines(moved!).Lines.Single(l => l.Chain.Contains("leadbus"));
        Assert.Equal(["lead", "pad-moved"], now.Sources.Select(x => x.Block));   // the clip kept its own instrument
        Assert.Equal(["leadNotes", "padNotes-moved"], now.Clips.Select(c => c.Block));

        (string? added, _, string? why) = ClipEdits.Add(Song, Context, "leadNotes", 1, 2);
        Assert.Null(why);
        Assert.Contains("midi-clip leadNotes at 1 for 2, 5 for 4 {", added);
        Assert.NotNull(ClipEdits.Add(Song, Context, "leadNotes", 6, 2).Error);
    }
}
