using Ample.Docs;
using Ample.Language;

namespace Ample.Serendipity.Tests;

/// <summary>Making computed notes editable, as on the web (owner, 2026-12-17): where the notes of a clip come from, and a melody or chords written out as notes.</summary>
public sealed class RollBakeTests
{
    private static readonly SpecData Spec = SpecRoot.At(global::Ample.Testing.RepoRoot.Folder).LoadSpecData();

    private const string Song =
        "composition \"t\" { ample 3  tempo 100  master-seed 1 }\n\n"
        + "midi-clip plain at 1 for 1 {\n  notes \"1:0:1:60:96\"\n}\n\n"
        + "midi-clip tune at 1 for 2 {\n  melody c4 e4 g4 c5\n}\n\n"
        + "midi-clip harmony at 1 for 2 {\n  chords C Am\n  bars 2\n}\n\n"
        + "midi-clip higher at 1 for 1 {\n  notes plain.notes |> transpose(+12)\n}\n\n"
        + "synth pad {\n  from tune.notes -> notes\n}\n";

    private static AmpleDocument Parse(string text) => Parser.Parse(text, Spec);

    private static BlockNode Block(AmpleDocument doc, string name) => doc.Blocks.First(b => b.Name == name);

    [Fact]
    public void The_source_of_the_notes_is_told_per_clip()
    {
        AmpleDocument doc = Parse(Song);
        Assert.DoesNotContain(doc.Diagnostics, d => d.Severity == Severity.Error);
        Assert.Equal(ClipNotesSource.None, RollBake.SourceOf(Block(doc, "plain")));
        Assert.Equal(ClipNotesSource.Written, RollBake.SourceOf(Block(doc, "tune")));
        Assert.Equal(ClipNotesSource.Written, RollBake.SourceOf(Block(doc, "harmony")));
        Assert.Equal(ClipNotesSource.Pipeline, RollBake.SourceOf(Block(doc, "higher")));
        Assert.Equal(ClipNotesSource.None, RollBake.SourceOf(Block(doc, "pad")));
        Assert.Equal("melody", RollBake.WrittenLine(Block(doc, "tune")));
        Assert.Equal("chords", RollBake.WrittenLine(Block(doc, "harmony")));
    }

    [Theory]
    [InlineData("melody \"c4:4 e4:4 g4:4\"", 3)]
    [InlineData("chords C Am F", 9)]
    public void A_clip_that_hides_bars_shows_what_is_heard_and_writes_out_all_of_its_notes(string line, int all)
    {
        string song = "composition \"t\" { ample 4  tempo 100  master-seed 1 }\n\nmidi-clip tune at 1 for 2 {\n  offset -1bars\n  " + line + "\n}\n";
        string[] shown = RollTarget.Resolve(Parse(song), "tune", null).WrittenNotes!.Split(' ', StringSplitOptions.RemoveEmptyEntries);
        Assert.Equal(all / 3 * 2, shown.Length);
        (string? text, string? error) = RollBake.WriteOut(song, Spec, "tune", out int count);
        Assert.Null(error);
        Assert.Equal(all, count);
        AmpleDocument after = Parse(text!);
        Assert.DoesNotContain(after.Diagnostics, d => d.Severity == Severity.Error);
        Assert.Equal(1, ClipWindow.Hidden(Block(after, "tune")));   // the word stays, so the hidden bar can come back
        Assert.Equal(shown, ClipWindow.Seen(after.Project, Block(after, "tune"))!.Trim('"').Split(' ', StringSplitOptions.RemoveEmptyEntries));
    }

    [Theory]
    [InlineData("tune", "melody")]
    [InlineData("harmony", "chords")]
    public void A_written_clip_is_written_out_as_the_notes_the_roll_shows_and_its_line_goes(string clip, string line)
    {
        AmpleDocument before = Parse(Song);
        string shown = RollTarget.Resolve(before, clip, null).WrittenNotes!;   // what the roll showed read-only
        (string? text, string? error) = RollBake.WriteOut(Song, Spec, clip, out int count);
        Assert.Null(error);
        AmpleDocument after = Parse(text!);
        Assert.DoesNotContain(after.Diagnostics, d => d.Severity == Severity.Error);
        BlockNode node = Block(after, clip);
        Assert.DoesNotContain(node.Parameters, p => p.Name == line);
        Assert.Equal(shown, node.Parameters.Single(p => p.Name == "notes").Value.Trim().Trim('"'));
        Assert.Contains("notes \"" + shown + "\"", text, StringComparison.Ordinal);
        Assert.Equal(shown.Split(' ', StringSplitOptions.RemoveEmptyEntries).Length, count);
        Assert.True(count >= 4, $"{count} notes");
        Assert.Equal(ClipNotesSource.None, RollBake.SourceOf(node));   // plain notes now: the roll edits them
        // the rest of the song is untouched
        Assert.Equal(Song.Replace(Song.Split("midi-clip " + clip)[1].Split("}\n")[0], string.Empty, StringComparison.Ordinal),
            text!.Replace(text.Split("midi-clip " + clip)[1].Split("}\n")[0], string.Empty, StringComparison.Ordinal));
    }

    [Fact]
    public void Plain_notes_and_a_pipeline_are_not_written_out()
    {
        Assert.NotNull(RollBake.WriteOut(Song, Spec, "plain", out _).Error);
        Assert.NotNull(RollBake.WriteOut(Song, Spec, "higher", out _).Error);
        Assert.NotNull(RollBake.WriteOut(Song, Spec, "nothing", out _).Error);
    }
}
