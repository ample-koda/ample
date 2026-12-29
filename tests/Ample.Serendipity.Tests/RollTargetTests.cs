using Ample.Docs;
using Ample.Language;

namespace Ample.Serendipity.Tests;

/// <summary>The piano roll follows the selection until a block is pinned, and says why when there is nothing to edit.</summary>
public sealed class RollTargetTests
{
    private const string Song =
        "composition \"t\" { ample 1 tempo 100 master-seed 1 }\n\n"
        + "midi-clip a at 1 for 2 {\n  notes 1:0:1:60:96\n}\n\n"
        + "midi-clip b at 3 for 2 {\n  notes 1:0:1:64:96\n}\n\n"
        + "sequencer sq at 1 for 4 {\n}\n";

    private static AmpleDocument Parse()
    {
        SpecData spec = SpecRoot.At(global::Ample.Testing.RepoRoot.Folder).LoadSpecData();
        return Parser.Parse(Song, spec, new ParseOptions { RequireProjectLine = false });
    }

    [Fact]
    public void Without_a_pin_the_roll_follows_the_selection()
    {
        AmpleDocument doc = Parse();
        Assert.Equal("a", RollTarget.Resolve(doc, "a", null).Node?.Name);
        Assert.Equal("b", RollTarget.Resolve(doc, "b", null).Node?.Name);
    }

    [Fact]
    public void A_pinned_block_stays_when_another_block_is_selected()
    {
        AmpleDocument doc = Parse();
        RollTarget target = RollTarget.Resolve(doc, "b", "a");
        Assert.Equal("a", target.Node?.Name);
        Assert.NotNull(target.Notes);
        Assert.False(target.PinGone);
    }

    [Fact]
    public void A_pin_on_a_block_that_is_gone_falls_back_to_the_selection_and_says_so()
    {
        AmpleDocument doc = Parse();
        RollTarget target = RollTarget.Resolve(doc, "b", "removed");
        Assert.True(target.PinGone);
        Assert.Equal("b", target.Node?.Name);
    }

    [Fact]
    public void A_block_without_notes_and_no_selection_give_a_reason()
    {
        AmpleDocument doc = Parse();
        RollTarget none = RollTarget.Resolve(doc, null, null);
        Assert.Null(none.Node);
        Assert.Contains("Select a block", none.Message);
        RollTarget sequencer = RollTarget.Resolve(doc, "sq", null);
        Assert.Null(sequencer.Notes);
        Assert.Contains("no notes of its own", sequencer.Message);
        Assert.Null(RollTarget.Resolve(null, "a", null).Node);
    }

    [Fact]
    public void An_instrument_shows_the_clip_it_plays_also_behind_a_block_that_changes_notes()
    {
        AmpleDocument doc = ParseText(
            "midi-clip line at 1 for 2 {\n  notes 1:0:1:60:96\n}\n\ntranspose up {\n  from line.notes -> notes\n}\n\n"
            + "synth near at 1 for 2 {\n  from line.notes -> notes\n}\n\nsynth far at 1 for 2 {\n  from up.notes -> notes\n}\n\n"
            + "synth none at 1 for 2 {\n}\n\nmixer mix {\n  from near.audio -> audio1\n}\n");
        foreach (string instrument in new[] { "near", "far", "up" })
        {
            RollTarget target = RollTarget.ForSelection(doc, instrument, null);
            Assert.Equal("line", target.Node?.Name);
            Assert.NotNull(target.Notes);
        }

        Assert.Equal("none", RollTarget.ForSelection(doc, "none", null).Node?.Name);
        Assert.Contains("no notes of its own", RollTarget.ForSelection(doc, "mix", null).Message);   // sound that goes in is no notes
        Assert.Equal("line", RollTarget.ForSelection(doc, "none", "line").Node?.Name);
        Assert.True(RollTarget.ForSelection(doc, "near", "removed").PinGone);
    }

    private static AmpleDocument ParseText(string blocks, string head = "composition \"t\" { ample 2 tempo 100 master-seed 1 }\n\n")
    {
        SpecData spec = SpecRoot.At(global::Ample.Testing.RepoRoot.Folder).LoadSpecData();
        return Parser.Parse(head + blocks, spec, new ParseOptions { RequireProjectLine = false });
    }

    [Fact]
    public void A_clip_written_as_a_melody_shows_what_it_plays_read_only()
    {
        AmpleDocument doc = ParseText("midi-clip hook at 1 for 2 {\n  melody \"a4:2 c5:1 e5:1 r:2 d5:2\"\n}\n");
        RollTarget target = RollTarget.Resolve(doc, "hook", null);
        Assert.Null(target.Notes);   // nothing to write back
        Assert.Equal("melody", target.Written);
        Assert.Equal("1:0:2:69:96 1:2:1:72:96 1:3:1:76:96 2:2:2:74:96", target.WrittenNotes);
        Assert.DoesNotContain("no notes of its own", target.Message);
        Assert.Contains("melody", target.Message);
        Assert.Contains("read-only", target.Message);
    }

    [Fact]
    public void A_clip_written_as_chords_shows_its_chords_and_a_melody_wins_over_chords()
    {
        RollTarget chords = RollTarget.Resolve(ParseText("midi-clip c at 1 for 2 {\n  chords Am F\n}\n"), "c", null);
        Assert.Equal("chords", chords.Written);
        Assert.NotNull(chords.WrittenNotes);
        Assert.StartsWith("1:0:4:", chords.WrittenNotes, StringComparison.Ordinal);
        Assert.Contains("2:0:4:", chords.WrittenNotes, StringComparison.Ordinal);
        RollTarget both = RollTarget.Resolve(ParseText("midi-clip m at 1 for 2 {\n  chords Am F\n  melody \"c4:1\"\n}\n"), "m", null);
        Assert.Equal("melody", both.Written);
    }

    [Fact]
    public void A_clip_with_notes_is_edited_as_before_and_an_empty_clip_has_no_written_notes()
    {
        RollTarget plain = RollTarget.Resolve(ParseText("midi-clip a at 1 for 1 {\n  notes 1:0:1:60:96\n  melody \"c4:1\"\n}\n"), "a", null);
        Assert.NotNull(plain.Notes);   // notes win: the roll edits them
        Assert.Null(plain.WrittenNotes);
        RollTarget empty = RollTarget.Resolve(ParseText("midi-clip e at 1 for 1 {\n}\n"), "e", null);
        Assert.Null(empty.WrittenNotes);
        Assert.Contains("no notes of its own", empty.Message);
    }

    [Fact]
    public void A_pinned_clip_written_as_a_melody_stays_pinned()
    {
        AmpleDocument doc = ParseText("midi-clip hook at 1 for 2 {\n  melody \"a4:2\"\n}\n\nmidi-clip b at 3 for 1 {\n  notes 1:0:1:64:96\n}\n");
        RollTarget target = RollTarget.Resolve(doc, "b", "hook");
        Assert.Equal("hook", target.Node?.Name);
        Assert.NotNull(target.WrittenNotes);
    }
}
