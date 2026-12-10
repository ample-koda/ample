namespace Ample.Serendipity.Tests;

/// <summary>The plots and the pitch boxes of the native drum voice editor (NT9): a log spectrum from 20 Hz to 16 kHz with its ticks, and the pitch as two numbers.</summary>
public sealed class DrumVoiceSpectrumTests
{
    private static double Mean(IReadOnlyList<System.Windows.Point> points, double fromHz, double toHz) =>
        points.Where(p => DrumVoiceWindow.SpectrumHz(p.X / 599.0) is double hz && hz >= fromHz && hz <= toHz).Average(p => p.Y);

    [Fact]
    public void A_kick_is_loud_low_and_a_hat_is_loud_high()
    {
        IReadOnlyList<System.Windows.Point> kick = DrumVoiceWindow.SpectrumPoints(Ample.Audio.Voice.DrumVoice.Render(Ample.Audio.Voice.DrumVoice.Presets["808-kick"], 127, 44100, 1));
        IReadOnlyList<System.Windows.Point> hat = DrumVoiceWindow.SpectrumPoints(Ample.Audio.Voice.DrumVoice.Render(Ample.Audio.Voice.DrumVoice.Presets["808-hat"], 127, 44100, 1));
        Assert.Equal(600, kick.Count);
        Assert.All(kick, p => Assert.InRange(p.Y, 0, 90));
        // a smaller y is a higher level
        Assert.True(Mean(kick, 40, 200) < Mean(kick, 8000, 16000) - 20, $"kick: low {Mean(kick, 40, 200):F1}, high {Mean(kick, 8000, 16000):F1}");
        Assert.True(Mean(hat, 8000, 16000) < Mean(hat, 40, 200), $"hat: low {Mean(hat, 40, 200):F1}, high {Mean(hat, 8000, 16000):F1}");
    }

    [Fact]
    public void The_axis_runs_from_20_hz_to_16_khz_on_a_log_scale_with_ticks_inside()
    {
        Assert.Equal(20, DrumVoiceWindow.SpectrumHz(0), 6);
        Assert.Equal(16000, DrumVoiceWindow.SpectrumHz(1), 6);
        Assert.Equal(1000, DrumVoiceWindow.SpectrumHz(DrumVoiceWindow.SpectrumAcross(1000)), 6);
        Assert.InRange(DrumVoiceWindow.SpectrumAcross(100), 0.2, 0.3);    // the ticks are spread out, not squeezed at the left
        Assert.InRange(DrumVoiceWindow.SpectrumAcross(10000), 0.9, 0.95);
    }

    [Theory]
    [InlineData("120", "48", "120Hz..48Hz")]
    [InlineData(" 220.5 ", "190", "220.5Hz..190Hz")]
    [InlineData("0", "48", null)]          // out of range
    [InlineData("abc", "48", null)]
    [InlineData("120", "30000", null)]
    public void The_two_pitch_boxes_write_one_pitch_option(string start, string end, string? expected) =>
        Assert.Equal(expected, DrumVoiceWindow.PitchText(start, end));
}
