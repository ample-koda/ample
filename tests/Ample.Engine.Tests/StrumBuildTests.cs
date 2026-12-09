using Ample.Engine.Engine;

namespace Ample.Core.Tests;

/// <summary>The strum block through a whole build: a note delayed past the bar line sounds in the next bar, and one delayed past the end of the block's time does not.</summary>
public sealed class StrumBuildTests
{
    private static async Task<byte[]> PianoAsync(string meter, string notes)
    {
        using EngineRig rig = await EngineRig.CreateAsync();
        string text = "composition \"s\" { ample 1  tempo 120  meter " + meter + "  master-seed 3 }\n"
            + "midi-clip phrase at 1 for 2 {\n  notes " + notes + "\n}\n"
            + "strum st {\n  spread 400\n  direction down\n  from phrase.notes -> notes\n}\n"
            + "piano t {\n  from st.notes -> notes\n}\n";
        BuildReport report = await rig.Engine.BuildAsync(EngineRig.Parse(text));
        string take = report.Blocks.First(b => b.Block == "t").TakeId ?? throw new InvalidOperationException(string.Join("; ", report.Blocks.Select(b => $"{b.Block} {b.Status} {b.Message}")));
        using Stream stream = rig.Bank.OpenData(rig.Bank.GetTake(take).Data[0].DataId);
        using MemoryStream bytes = new();
        stream.CopyTo(bytes);
        return bytes.ToArray();
    }

    [Theory]
    [InlineData("4/4", "1:3.9:0.1")]
    [InlineData("3/4", "1:2.9:0.1")]
    [InlineData("7/8", "1:3.4:0.1")]
    public async Task A_note_delayed_past_the_bar_line_sounds_in_the_next_bar(string meter, string at)
    {
        // the second note of the chord starts 0.2 beats later, past the bar line: the take must differ from the take of the first note alone
        byte[] chord = await PianoAsync(meter, $"{at}:60:100 {at}:67:100");
        byte[] first = await PianoAsync(meter, $"{at}:60:100");
        Assert.NotEqual(first, chord);
    }

    [Fact]
    public async Task A_note_delayed_past_the_end_of_the_block_is_not_played()
    {
        // the clip is 2 bars: the delayed note would start in bar 3, after the block's time (main's clamp to beat 3.999999 rounded to the same sample)
        byte[] chord = await PianoAsync("4/4", "2:3.9:0.1:60:100 2:3.9:0.1:67:100");
        byte[] first = await PianoAsync("4/4", "2:3.9:0.1:60:100");
        Assert.Equal(first, chord);
    }
}
