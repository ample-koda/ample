namespace Ample.Serendipity.Tests;

/// <summary>K5: the length of a hummed clip (written while builds were stopped, not run yet).</summary>
public sealed class HumWindowTests
{
    [Theory]
    [InlineData(0, 120, 1)]
    [InlineData(8, 120, 4)]      // 16 beats at 120 BPM
    [InlineData(8.1, 120, 5)]    // a little over: the next bar
    [InlineData(2, 60, 1)]
    [InlineData(-3, 120, 1)]
    public void A_hummed_clip_lasts_the_whole_bars_of_the_recording(double seconds, double tempo, int bars)
    {
        Assert.Equal(bars, HumWindow.BarsOf(seconds, tempo));
    }
}
