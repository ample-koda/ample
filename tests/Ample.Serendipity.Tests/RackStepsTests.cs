using Ample.Language;

namespace Ample.Serendipity.Tests;

/// <summary>All steps of a row of the rack: copied, pasted and turned round, for a voice of a kit and for a channel of a sequence.</summary>
public sealed class RackStepsTests
{
    private const string Sequence = "sequencer 1\nchannel kick drum color=#ff0000\nchannel hat drum\npattern A bars=2\n  kick x...x...x...x...\n  hat X.o.X.o.X.o.X.o.\n";

    private static RackRow Row(string name)
    {
        SequenceFile seq = SequenceFile.Parse(Sequence);
        IReadOnlyList<string> bars = SequenceSteps.BarsOfRow(seq.RowsOf(seq.Patterns[0])[name], 2, 16);
        return new RackRow(RackRowKind.Channel, "rack", name, "sequencer")
        {
            Pattern = "A",
            Bars = 2,
            Steps = [.. bars.SelectMany((bar, at) => bar.Select((v, s) => new RackCell(at, s, v)))],
        };
    }

    private static string Written(string text, string name)
    {
        SequenceFile seq = SequenceFile.Parse(text);
        return string.Concat(SequenceSteps.BarsOfRow(seq.RowsOf(seq.Patterns[0])[name], 2, 16));
    }

    [Fact]
    public void Steps_that_fall_off_one_end_come_in_at_the_other()
    {
        CopiedSteps steps = new("x..o", ["x7", ".", ".", "o"]);
        Assert.Equal("ox..", RackSteps.Turned(steps, 1).Steps);
        Assert.Equal(["o", "x7", ".", "."], RackSteps.Turned(steps, 1).Tokens!);
        Assert.Equal("..ox", RackSteps.Turned(steps, -1).Steps);
        Assert.Equal("x..o", RackSteps.Turned(RackSteps.Turned(steps, 3), -3).Steps);
    }

    [Fact]
    public void A_voice_keeps_what_its_steps_say_when_they_are_copied()
    {
        DrumVoice voice = new("hat", "x.", 2) { Tokens = ["x7", "."] };
        CopiedSteps copied = RackSteps.Of(voice, 4);
        Assert.Equal("x.x.", copied.Steps);
        DrumVoice other = RackSteps.With(new DrumVoice("clap", "....", 4, Level: -3), copied, 8);
        Assert.Equal(("clap", "x.x.x.x.", 8, -3), (other.Name, other.Steps, other.Length, other.Level));
        Assert.Equal(["x7", ".", "x7", ".", "x7", ".", "x7", "."], other.Tokens!);
    }

    [Fact]
    public void A_voice_has_the_colour_of_the_view_block_and_the_others_that_of_their_block()
    {
        ViewData view = ViewLines.Parse("view {\n  color beat kick lightcoral\n  color other hat plum\n}\n");
        RackRow Voice(string name) => new(RackRowKind.Voice, "beat", name, "drums");
        IReadOnlyList<RackRow> rows = ChannelRackSong.Coloured([Voice("kick"), Voice("hat"), new RackRow(RackRowKind.Block, "beat", "beat", "drums")], view);
        Assert.Equal(["lightcoral", null, null], rows.Select(r => r.Colour));
    }

    [Fact]
    public void The_steps_of_a_channel_are_written_whole_with_their_strength_and_nothing_of_before_stays()
    {
        SongEditResult made = RackSteps.Write(Sequence, Row("kick"), "X.o.");
        Assert.True(made.Ok, made.Error);
        Assert.Equal(string.Concat(Enumerable.Repeat("X.o.", 8)), Written(made.Text!, "kick"));
        Assert.Equal(Written(Sequence, "hat"), Written(made.Text!, "hat"));
        SongEditResult empty = RackSteps.Write(Sequence, Row("hat"), ".");
        Assert.True(empty.Ok, empty.Error);
        Assert.Equal(new string('.', 32), Written(empty.Text!, "hat"));
    }
}
