using Ample.Audio.Engine;

namespace Ample.Serendipity.Tests;

/// <summary>What the mixer shows of the master (plan/native-studio-gaps.md E5): the loudness and the highest sample of a built song, and how a level is written.</summary>
public sealed class MasterMeasureTests
{
    private static short[] Sine(double amplitude, double seconds = 3, int rate = 44100)
    {
        short[] samples = new short[(int)(seconds * rate)];
        for (int i = 0; i < samples.Length; i++) samples[i] = (short)Math.Round(amplitude * 32767 * Math.Sin(2 * Math.PI * 440 * i / rate));
        return samples;
    }

    [Fact]
    public void A_stereo_sine_has_the_peak_and_the_loudness_the_maths_gives()
    {
        short[] sine = Sine(0.5);
        MasterMeasure measured = MasterMeasure.Measure(StereoWav.Encode(new StereoBuffer(sine, (short[])sine.Clone()), 44100));
        Assert.InRange(measured.PeakDb, -6.1, -5.9);   // half of full scale
        Assert.NotNull(measured.Lufs);
        Assert.InRange(measured.Lufs.Value, -7.6, -5.8);   // two channels of a sine with a mean square of 0.125 each: about -6.7 LUFS
        Assert.EndsWith(" LUFS", measured.LufsText, StringComparison.Ordinal);
    }

    [Fact]
    public void A_mono_wav_is_measured_too_and_a_louder_one_reads_louder()
    {
        MasterMeasure quiet = MasterMeasure.Measure(Wav.Encode(Sine(0.1), 44100));
        MasterMeasure loud = MasterMeasure.Measure(Wav.Encode(Sine(0.8), 44100));
        Assert.True(loud.Lufs > quiet.Lufs);
        Assert.True(loud.PeakDb > quiet.PeakDb);
        Assert.InRange(loud.PeakDb, -2.0, -1.8);
    }

    [Fact]
    public void Silence_and_a_very_short_sound_have_no_loudness_and_a_level_is_written_with_one_decimal()
    {
        MasterMeasure silence = MasterMeasure.Measure(Wav.Encode(new short[44100 * 2], 44100));
        Assert.Null(silence.Lufs);
        Assert.Equal("- LUFS", silence.LufsText);
        Assert.True(double.IsNegativeInfinity(silence.PeakDb));
        Assert.Null(MasterMeasure.Measure(Wav.Encode(Sine(0.5, 0.1), 44100)).Lufs);   // shorter than one block of 400 ms
        Assert.Equal("-6.0 dB", MasterMeasure.DbText(0.5012));
        Assert.Equal("-inf", MasterMeasure.DbText(0));
        Assert.Equal("-inf", MasterMeasure.DbText(1e-6));
        Assert.Equal("0.0 dB", MasterMeasure.DbText(1));
    }

    [Fact]
    public void The_measure_has_the_short_term_loudness_and_the_true_peak_and_writes_them_for_the_mixer()
    {
        short[] sine = Sine(0.5, 4);
        MasterMeasure m = MasterMeasure.Measure(Wav.Encode(sine, 44100));
        Assert.NotNull(m.ShortTermLufs);
        Assert.StartsWith("ST -", m.ShortTermText, StringComparison.Ordinal);
        Assert.InRange(m.TruePeakDb, m.PeakDb - 0.01, m.PeakDb + 0.6);   // never below the highest sample
        Assert.StartsWith("TP -", m.TruePeakText, StringComparison.Ordinal);
        Assert.Equal("ST -", MasterMeasure.Measure(Wav.Encode(Sine(0.5, 1), 44100)).ShortTermText);   // under 3 s there is none
    }
}
