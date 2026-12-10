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
    public void The_volume_in_the_settings_is_held_to_a_number_between_0_and_1_and_a_file_value_cannot_break_it()
    {
        PlaybackSettings settings = new() { ListenVolume = 7 };
        settings.Normalize();
        Assert.Equal(1, settings.ListenVolume);
        settings.ListenVolume = double.PositiveInfinity;
        settings.Normalize();
        Assert.Equal(1, settings.ListenVolume);
        settings.ListenVolume = -1;
        settings.Normalize();
        Assert.Equal(0, settings.ListenVolume);
        Assert.Equal(1, new PlaybackSettings().ListenVolume);   // full volume until the person turns it down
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
