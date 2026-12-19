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
