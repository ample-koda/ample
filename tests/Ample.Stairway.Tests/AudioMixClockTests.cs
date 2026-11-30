using Ample.Stairway.Playback;

namespace Ample.Stairway.Tests;

/// <summary>The audio clock goes on over a close and an open of the output (deck A of the DJ check stayed silent when it restarted at 0).</summary>
public sealed class AudioMixClockTests
{
    [Fact]
    public void A_mix_that_carries_the_clock_counts_on_from_it()
    {
        AudioMix mix = new(48000, 2, 5_000_000);
        float[] buffer = new float[480 * 2];
        mix.Render(buffer, 480);
        Assert.Equal(5_000_480, mix.FramesMixed);
    }

    [Fact]
    public void A_new_mix_without_a_carried_clock_starts_at_0_and_a_negative_start_is_0()
    {
        Assert.Equal(0, new AudioMix(48000, 2).FramesMixed);
        Assert.Equal(0, new AudioMix(48000, 2, -7).FramesMixed);
    }
}
