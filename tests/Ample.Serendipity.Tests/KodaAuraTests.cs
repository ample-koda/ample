namespace Ample.Serendipity.Tests;

/// <summary>R3: the bars of the neon behind Koda.</summary>
public sealed class KodaAuraTests
{
    [Fact]
    public void The_output_bars_take_the_loudest_band_of_their_group()
    {
        double[] spectrum = [.. Enumerable.Repeat(-90.0, 24)];
        spectrum[0] = -6;
        spectrum[23] = -36;
        double[] bars = KodaAura.OutputBands(spectrum);
        Assert.Equal(1, bars[0]);
        Assert.Equal(0.5, bars[8], 6);
        Assert.Equal(0, bars[4]);
        Assert.All(KodaAura.OutputBands([]), bar => Assert.Equal(0, bar));
    }

    [Fact]
    public void A_quiet_linked_block_gives_no_bars_and_a_loud_one_stays_within_its_level()
    {
        Assert.All(KodaAura.LinkedBands(0, 100), bar => Assert.Equal(0, bar));
        Assert.All(KodaAura.LinkedBands(0.8, 100), bar => Assert.InRange(bar, 0.35, 0.8));
    }
}
