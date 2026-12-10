using Ample.Serendipity.Playback;

namespace Ample.Serendipity.Tests;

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

    [Fact]
    public void The_peaks_of_the_two_channels_are_kept_apart_and_ignore_the_listening_volume()
    {
        AudioMix mix = new(48000, 2) { Volume = 0f };
        mix.Add(new Sides(0.5f, 0.25f));
        mix.Render(new float[480 * 2], 480);
        Assert.Equal(0.5f, mix.PeakLeft);
        Assert.Equal(0.25f, mix.PeakRight);
        Assert.Equal(0f, mix.Peak);   // the output level itself is silent at volume 0
    }

    private sealed class Sides(float left, float right) : IAudioVoice
    {
        public string Name => "sides";

        public bool Render(Span<float> interleaved, int frames)
        {
            for (int i = 0; i < frames; i++)
            {
                interleaved[i * 2] += left;
                interleaved[(i * 2) + 1] += right;
            }

            return true;
        }
    }
}
