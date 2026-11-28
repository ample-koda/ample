namespace Ample.Language.Tests;

/// <summary>Levels in decibels take decimals, with or without the unit (owner, 2026-11-28); before, they were cut off or rounded.</summary>
public sealed class DecibelsTests
{
    [Theory]
    [InlineData("-3.5 dB", -350)]
    [InlineData("-3.5", -350)]
    [InlineData("\"-0.7 dB\"", -70)]
    [InlineData("+3 dB", 300)]
    [InlineData(".5", 50)]
    [InlineData("-18.125", -1813)]
    [InlineData("loud", 7)]
    [InlineData("", 7)]
    public void A_level_is_read_in_hundredths(string text, int expected) => Assert.Equal(expected, Decibels.Hundredths(text, 7));

    [Theory]
    [InlineData("eq", "low -2.8 dB")]
    [InlineData("compressor", "threshold -18.5")]
    [InlineData("mixer", "gains -4.5 0 -0.5dB")]
    public void A_decimal_level_is_not_warned_about(string block, string line)
    {
        string song = "composition \"t\" { ample 1  tempo 120  master-seed 1 }\n" +
            "click a at 1 for 1 {\n  per_beat 1\n}\n" +
            block + " fx {\n  " + line + "\n  from a.audio -> " + (block == "mixer" ? "audio1" : "in") + "\n}\n";
        Assert.DoesNotContain(Parser.Parse(song, Corpus.Spec).Diagnostics, d => d.Code == "AMP2098");
    }
}
