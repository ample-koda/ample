using Ample.Audio.Engine;

namespace Ample.Audio.Tests;

/// <summary>The gain of a level with a decimal part: whole decibels keep the table's value, so existing takes with whole levels do not change.</summary>
public sealed class FractionalGainTests
{
    [Fact]
    public void A_whole_level_gives_the_value_of_the_table()
    {
        for (int db = -60; db <= FixedAudio.WideMaxDb; db++) Assert.Equal(FixedAudio.GainFromDbWide(db), FixedAudio.GainFromCentiDb(db * 100));
    }

    // 32768 * 10^(dB/20), rounded
    [Theory]
    [InlineData(-350, 21899)]
    [InlineData(-50, 30935)]
    [InlineData(50, 34709)]
    [InlineData(-602, 16384)]
    public void A_level_with_a_decimal_part_is_that_level(int centiDb, int gain) => Assert.InRange(FixedAudio.GainFromCentiDb(centiDb), gain - 2, gain + 2);

    [Fact]
    public void The_gain_rises_with_every_tenth()
    {
        for (int centi = -2000; centi < 2000; centi += 10)
            Assert.True(FixedAudio.GainFromCentiDb(centi + 10) > FixedAudio.GainFromCentiDb(centi), centi.ToString(System.Globalization.CultureInfo.InvariantCulture));
    }

    [Theory]
    [InlineData("auto(1:-3.5, 3:0 dB)")]
    [InlineData("env(1, 1, 0, 1, -3.5, 0)")]
    [InlineData("lfo(2, -3.5, 0)")]
    public void A_decibel_curve_keeps_its_decimals(string text) => Assert.Equal(-350, Automation.ParseSamples(text, 1000, 1000, 100)[0].Value);

    [Fact]
    public void Another_curve_stays_whole() => Assert.ThrowsAny<Exception>(() => Automation.ParseSamples("auto(1:-3.5)", 1000, 1000));
}
