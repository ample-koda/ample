using Ample.Language;

namespace Ample.Core.Tests;

/// <summary>What the check says of a song of ample 3 where ample 4 reads a block another way (AMP2293, AMP2295, AMP2296), and that a song of ample 4 hears nothing of it.</summary>
public sealed class Ample4CheckTests
{
    private static int Count(string code, string blocks, int ample) =>
        EngineRig.Parse($"composition \"x\" {{ ample {ample}  tempo 120  master-seed 1 }}\n{blocks}\n").Diagnostics.Count(d => d.Code == code && d.Severity == Severity.Warning);

    [Theory]
    [InlineData("midi-clip x {\n  notes 1:0:1:60:100 9:0:1:60:100\n}", 1)]
    [InlineData("midi-clip x {\n  notes 1:0:1:60:100 8:0:1:60:100\n}", 0)]
    [InlineData("midi-clip x {\n  bars 8\n  notes 1:0:1:60:100 9:0:1:60:100\n}", 0)]
    [InlineData("drums x {\n  patterns \"a=kick:x...\"\n  song a*12\n}", 1)]
    [InlineData("midi-clip x {\n  open-length ample-legacy-v0.3.2\n  notes 1:0:1:60:100 9:0:1:60:100\n}", 0)]
    public void Notes_past_bar_8_that_are_not_heard(string block, int warned)
    {
        Assert.Equal(warned, Count("AMP2293", block, 3));
        Assert.Equal(0, Count("AMP2293", block, 4));
    }

    [Theory]
    [InlineData("melody C4:3/4 E4:1/2", 1)]
    [InlineData("melody C4:1/2 E4:1/2 G4:1", 0)]
    [InlineData("melody C4:3/4 E4:1/2\n  long-notes full", 0)]
    public void A_melody_note_that_stops_at_its_bar_line(string melody, int warned)
    {
        string block = $"midi-clip x at 1 for 2 {{\n  {melody}\n}}";
        Assert.Equal(warned, Count("AMP2296", block, 3));
        Assert.Equal(0, Count("AMP2296", block, 4));
    }

    [Theory]
    [InlineData("width w {\n  width 90 + 70 * k.level\n}", 1, 0)]
    [InlineData("width w {\n  width 90 + 70 * k.level\n  width-control ample-legacy-v0.3.2\n}", 1, 1)]
    [InlineData("gate g {\n  attack 10 + 40 * k.level\n}", 1, 1)]
    [InlineData("volume v {\n  gain -30 dB + 30 dB * k.level\n}", 0, 0)]
    public void A_parameter_that_does_not_follow_a_control(string block, int three, int four)
    {
        string blocks = "curve k {\n  value auto(1:0, 5:1000)\n}\n" + block;
        Assert.Equal(three, Count("AMP2295", blocks, 3));
        Assert.Equal(four, Count("AMP2295", blocks, 4));
    }
}
