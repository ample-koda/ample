using Ample.Serendipity.Playback;

namespace Ample.Serendipity.Tests;

/// <summary>The listening volume and the left and right meters (plan/native-studio-gaps.md E8): they change what is heard, never the song.</summary>
public sealed class ListeningVolumeTests
{
    [Theory]
    [InlineData(0.5, 0.5f)]
    [InlineData(2.0, 1f)]
    [InlineData(-3.0, 0f)]
    [InlineData(double.NaN, 1f)]
    public void The_player_holds_its_volume_between_silence_and_full(double wanted, float expected)
    {
        using AudioPlayer player = new() { Volume = (float)wanted };
        Assert.Equal(expected, player.Volume);
    }

    [Fact]
    public void The_volume_in_the_settings_is_held_to_a_number_between_0_and_2_and_a_file_value_cannot_break_it()
    {
        PlaybackSettings settings = new() { ListenVolume = 7 };
        settings.Normalize();
        Assert.Equal(2, settings.ListenVolume);
        settings.ListenVolume = double.PositiveInfinity;
        settings.Normalize();
        Assert.Equal(1, settings.ListenVolume);
        settings.ListenVolume = -1;
        settings.Normalize();
        Assert.Equal(0, settings.ListenVolume);
        Assert.Equal(1, new PlaybackSettings().ListenVolume);   // full volume until the person turns it down
    }

    [Theory]
    [InlineData(0.1f, 0.5f, 0.05f)]
    [InlineData(0.1f, 1f, 0.1f)]
    [InlineData(0.1f, 2f, 0.2f)]
    [InlineData(0.1f, 9f, 0.2f)]   // no more than twice
    public void The_output_plays_at_the_volume_up_to_twice_the_level(float sample, float volume, float expected) => Assert.Equal(expected, Heard(sample, volume), 5);

    [Fact]
    public void A_loud_song_that_is_boosted_stays_under_full_scale() => Assert.InRange(Heard(0.95f, 2f), 0.9f, 0.9999f);

    [Fact]
    public void A_knob_with_a_mark_is_held_there_and_one_without_is_not()
    {
        Assert.Equal(0.5, KnobControl.AtMark(0.51, 0.5));
        Assert.Equal(0.53, KnobControl.AtMark(0.53, 0.5));
        Assert.Equal(0.51, KnobControl.AtMark(0.51, null));
    }

    private static float Heard(float sample, float volume)
    {
        AudioMix mix = new(48000, 2) { Volume = volume };
        mix.Add(new Still(sample));
        float[] buffer = new float[256];
        mix.Render(buffer, 128);
        return buffer[^1];
    }

    private sealed class Still(float value) : IAudioVoice
    {
        public string Name => "still";

        public bool Render(Span<float> interleaved, int frames)
        {
            foreach (ref float sample in interleaved) sample += value;
            return true;
        }
    }

    [Theory]
    [InlineData(0f, 0.0)]
    [InlineData(1f, 1.0)]
    [InlineData(0.5f, 0.9)]   // -6 dB of a scale of 60
    [InlineData(0.001f, 0.0)]   // -60 dB is empty
    [InlineData(0.0316f, 0.5)]   // -30 dB is half
    public void A_meter_bar_is_drawn_on_a_scale_of_minus_60_to_0_dB(float peak, double expected) =>
        Assert.Equal(expected, StereoMeter.Fraction(peak), 2);
}
