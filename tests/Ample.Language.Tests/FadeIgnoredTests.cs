namespace Ample.Language.Tests;

/// <summary>AMP2265 and AMP2295: a fade or a control that is read and then does nothing is said, also inside a section; one that is heard is quiet.</summary>
public sealed class FadeIgnoredTests
{
    private static readonly string[] Codes = ["AMP2265", "AMP2295"];

    private static List<string> Said(string blocks, int ample = 4) =>
        [.. Parser.Parse($"composition \"x\" {{ ample {ample}  tempo 100  master-seed 1 }}\n\n{blocks}", Corpus.Spec).Diagnostics
            .Where(d => Codes.Contains(d.Code)).Select(d => d.Code + " " + d.Line + " " + d.Message)];

    [Theory]
    [InlineData("chorus c {\n  depth fadein(1 bar, 3 bars)\n}\n", "depth of chorus c does not follow a fade")]
    [InlineData("chorus c {\n  depth fadeout (1 bar, 3 bars)\n}\n", "depth of chorus c does not follow a fade")]
    [InlineData("ringmod r {\n  mix fadein(1 bar, 3 bars)\n}\n", "mix of ringmod r does not follow a fade")]
    [InlineData("synth s {\n  gain fadein(1 bar, 3 bars)\n}\n", "gain of synth s does not follow a fade")]
    [InlineData("volume v {\n  left_gain fadein(1 bar, 3 bars)\n}\n", "left_gain of volume v does not follow a fade")]
    [InlineData("eq e {\n  low {\n    gain fadein(1 bar, 3 bars)\n  }\n}\n", "low gain of eq e does not follow a fade", 5)]
    [InlineData("compressor c {\n  threshold -20 dB\n  output {\n    mix fadein(1 bar, 3 bars)\n  }\n}\n", "output mix of compressor c does not follow a fade", 6)]
    public void A_fade_that_is_not_played_is_said(string block, string message, int line = 4)
    {
        string said = Assert.Single(Said(block));
        Assert.StartsWith($"AMP2265 {line} {message}", said, StringComparison.Ordinal);
    }

    [Fact]
    public void A_control_on_an_option_inside_a_section_is_said()
    {
        const string song = "curve sweep {\n  points \"1:0 4:1000\"\n}\n\neq e {\n  low {\n    gain 6 * sweep.level\n  }\n}\n";
        Assert.StartsWith("AMP2295 9 low gain of eq e does not follow sweep.level", Assert.Single(Said(song)), StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("volume v {\n  gain fadein(1 bar, 3 bars)\n}\n")]
    [InlineData("bus b {\n  gain fadeout(1 bar, 3 bars)\n}\n")]
    [InlineData("reverb r {\n  mix fadein(1 bar, 3 bars)\n}\n")]
    [InlineData("trim t {\n  fadein 20 ms\n  fadeout 20 ms\n}\n")]
    [InlineData("eq e {\n  low {\n    gain auto(1:0, 3:6)\n  }\n}\n")]
    [InlineData("synth s {\n  label \"fadein(1 bar, 3 bars)\"\n}\n")]
    public void A_fade_that_is_played_and_other_text_are_quiet(string block) => Assert.Empty(Said(block));

    [Fact]
    public void Ample_3_reads_a_space_before_the_bracket_as_no_fade() => Assert.Empty(Said("chorus c {\n  depth fadeout (1 bar, 3 bars)\n}\n", 3));
}
