namespace Ample.Language.Tests;

/// <summary>
/// Edits that work with the lines of a block, asked without <see cref="SongEdits.Run"/> (the Studio asks them so), on a block that stands on one line: the block is still
/// there afterwards, and what is written stands inside it.
/// </summary>
public sealed class OneLineBlockEditsTests
{
    private const string Head = "composition \"x\" { ample 4  tempo 120  master-seed 1 }\n";
    private const string Clip = "midi-clip a at 1 for 1 { notes 1:0:1:60:100 }\n";
    private const string Master = "master out { from lead.audio -> audio }\n";

    private static readonly SongEditContext Context = new(Corpus.Spec, Parse, () => new ParseOptions());

    private static AmpleDocument Parse(string text) => Parser.Parse(text, Corpus.Spec, new ParseOptions { RequireProjectLine = false });

    private static string Song(string lead) => Head + Clip + lead + "\n" + Master;

    private static BlockNode Block(string text, string name)
    {
        AmpleDocument doc = Parse(text);
        Assert.Empty(doc.Diagnostics.Where(d => d.Code is "AMP1100" or "AMP1101" or "AMP1102" or "AMP2004").Select(d => $"{d.Code} {d.Message}"));
        return doc.Blocks.Single(b => b.Name == name);
    }

    [Theory]
    [InlineData("\n")]
    [InlineData("\r\n")]
    public void A_template_of_a_block_on_one_line_holds_the_block_without_the_cable_that_leads_out(string end)
    {
        string song = Song("synth lead at 1 for 1 { release 200 ms; from a.notes -> notes }").Replace("\n", end, StringComparison.Ordinal);
        SongEditResult made = TemplateEdits.Extract(song, Context, ["lead"]);
        Assert.True(made.Ok, made.Error);
        Assert.Contains("synth lead", made.Text, StringComparison.Ordinal);
        Assert.DoesNotContain("a.notes", made.Text, StringComparison.Ordinal);
        Assert.Equal("200 ms", Block(made.Text!, "lead").Parameters.Single(p => p.Name == "release").Value);
    }

    [Fact]
    public void A_template_of_a_block_on_one_line_that_reads_nothing_outside_is_that_line()
    {
        SongEditResult made = TemplateEdits.Extract(Song("synth lead at 1 for 1 { release 200 ms }"), Context, ["lead"]);
        Assert.Equal("synth lead at 1 for 1 { release 200 ms }", made.Text);
    }

    [Theory]
    [InlineData("synth lead at 1 for 1 { release 200 ms; from a.notes -> notes }")]
    [InlineData("synth lead at 1 for 1 { osc 1 { wave saw } release 200 ms; from a.notes -> notes }")]
    public void A_section_that_is_pasted_as_a_setting_lands_in_the_block(string lead)
    {
        string song = Song(lead);
        SongEditResult made = BlockSettings.Write(song, Context, "lead", [new BlockSetting("osc1", "  osc 1 {\n    wave pulse\n  }", null, true, Section: true)]);
        Assert.True(made.Ok, made.Error);
        BlockNode block = Block(made.Text!, "lead");
        Assert.Equal("200 ms", block.Parameters.Single(p => p.Name == "release").Value);
        Assert.Single(block.Froms);
        SectionNode osc = Assert.Single(block.Sections);
        Assert.InRange(osc.Line, block.Line + 1, block.CloseLine - 1);
        Assert.Contains("wave pulse", made.Text, StringComparison.Ordinal);
        Assert.DoesNotContain("wave saw", made.Text, StringComparison.Ordinal);
        Assert.Contains(Clip, made.Text, StringComparison.Ordinal);     // the blocks that were not touched stand on their line
        Assert.Contains(Master, made.Text, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("sequencer s at 1 for 4 { swing 20 }", false)]
    [InlineData("sequencer s at 1 for 4 { file beat.sequence }", true)]
    public void A_sequence_that_is_written_in_a_block_on_one_line_lands_in_the_block(string block, bool embed)
    {
        string song = Head + block + "\n";
        const string sequence = "sequencer 1\nchannel low bass vol=-6\n";
        SongEditResult made = embed ? EmbeddedSequence.Embed(song, Parse, "s", sequence) : EmbeddedSequence.Write(song, Parse, "s", sequence);
        Assert.True(made.Ok, made.Error);
        string[] lines = made.Text!.Split('\n');
        BlockNode s = Block(made.Text, "s");
        int part = Array.FindIndex(lines, l => l.Trim() == "sequence {");
        Assert.InRange(part, s.Line + 1, s.CloseLine - 1);
        Assert.DoesNotContain(s.Parameters, p => p.Name == "file");
        Assert.Contains("channel low bass vol=-6", EmbeddedSequence.Read(made.Text, s.Line), StringComparison.Ordinal);
    }

    // only what the paste wrote goes back to one line: a block of the song that stands over several lines stays as its writer left it
    [Fact]
    public void A_paste_leaves_a_block_of_the_song_that_stands_over_several_lines_as_it_is()
    {
        const string own = "synth pad at 1 for 1 {\n  release 200 ms\n}\n";
        string from = Head + "synth pad at 1 for 1 { release 200 ms }\nsynth lead at 1 for 1 { from pad.audio -> fm; release 80 ms }\n";
        BlockPastePlan plan = BlockPaste.Plan(Head + own, Context, new(Parse(from), ["pad", "lead"]), BlockPasteChoices.OtherSong);
        Assert.True(plan.Ok, plan.Error);
        Assert.StartsWith(Head + own, plan.Text, StringComparison.Ordinal);
        Assert.Equal(3, Parse(plan.Text!).Blocks.Count);
    }

    // a block on one line that is pasted in another song: the cable to a block that does not come along is left out, and the block is whole
    [Theory]
    [InlineData("synth lead at 1 for 1 { from a.notes -> notes }")]
    [InlineData("synth lead at 1 for 1 {\n  release 200 ms\n  from a.notes -> notes\n}")]
    [InlineData("synth lead at 1 for 1 { release 200 ms; from a.notes -> notes }")]
    [InlineData("synth lead at 1 for 1 { from a.notes -> notes; release 200 ms }")]
    public void A_block_on_one_line_that_is_pasted_without_what_it_reads_is_a_whole_block(string lead)
    {
        BlockPastePlan plan = BlockPaste.Plan(Head, Context, new(Parse(Song(lead)), ["lead"]), BlockPasteChoices.OtherSong with { Blocks = new Dictionary<string, bool> { ["a"] = false } });
        Assert.True(plan.Ok, plan.Error);
        BlockNode block = Block(plan.Text!, "lead");
        Assert.Empty(block.Froms);
        Assert.Empty(Parse(plan.Text!).Diagnostics.Where(d => d.Severity == Severity.Error).Select(d => $"{d.Code} {d.Message}"));
        Assert.Equal(lead.Contains("release", StringComparison.Ordinal), block.Parameters.Any(p => p.Name == "release"));
    }
}
