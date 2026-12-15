using Ample.Audio.Engine;
using Ample.Plugins.Analysis;
using Ample.Storage.Quality;

namespace Ample.Plugins.Tests;

/// <summary>
/// 605-A (2026-11-28): the quality check and the loudness analysis measure every channel, as the master readout of the command line does; a mono mixdown made a
/// sound on one side 6 dB too quiet and a sound in opposite phase silent.
/// </summary>
public sealed class StereoQualityTests
{
    private const int Rate = 48000;

    private static short[] Tone(double amplitude, double seconds, double sign = 1) =>
        [.. Enumerable.Range(0, (int)(seconds * Rate)).Select(i => (short)Math.Round(sign * amplitude * 32767 * Math.Sin(2 * Math.PI * 1000 * i / Rate)))];

    private static byte[] TwoChannels(short[] left, short[] right) => StereoWav.Encode(new StereoBuffer(left, right), Rate);

    [Fact]
    public void A_tone_on_one_side_measures_as_the_command_line_master_readout_does()
    {
        short[] tone = Tone(0.5, 3), silent = new short[tone.Length];
        (float[][] channels, int rate) = AudioAnalysis.ReadChannels(TwoChannels(tone, silent));
        AudioMetrics m = AudioAnalysis.Measure(channels, rate);
        double? master = Loudness.IntegratedLufs([tone, silent], Rate, SampleMath.Legacy);
        Assert.NotNull(m.Lufs);
        Assert.NotNull(master);
        Assert.InRange(m.Lufs!.Value - master!.Value, -0.05, 0.05);
        Assert.InRange(m.PeakDb, -6.1, -5.9);   // the peak of the left channel, not of a mixdown 6 dB lower

        // the old way: the mixdown is 6 dB quieter
        double? mono = AudioAnalysis.Measure(AudioAnalysis.ReadWav(TwoChannels(tone, silent)).Samples, rate).Lufs;
        Assert.InRange(m.Lufs.Value - mono!.Value, 5.5, 6.5);
    }

    [Fact]
    public void A_sound_in_opposite_phase_is_not_silence()
    {
        byte[] wav = TwoChannels(Tone(0.5, 3), Tone(0.5, 3, -1));
        (float[][] channels, int rate) = AudioAnalysis.ReadChannels(wav);
        AudioMetrics m = AudioAnalysis.Measure(channels, rate);
        Assert.NotNull(m.Lufs);
        Assert.True(m.PeakDb > -7, $"peak {m.PeakDb}");
        Assert.Null(AudioAnalysis.Measure(AudioAnalysis.ReadWav(wav).Samples, rate).Lufs);   // the mixdown cancels out
    }

    [Fact]
    public void Mono_measures_as_before_and_the_loudness_analysis_reads_every_channel()
    {
        short[] tone = Tone(0.25, 3);
        float[] samples = [.. tone.Select(s => s / 32768f)];
        Assert.Equal(AudioAnalysis.Measure(samples, Rate), AudioAnalysis.Measure([samples], Rate));
        (float[][] channels, int rate) = AudioAnalysis.ReadChannels(TwoChannels(tone, new short[tone.Length]));
        string both = new LoudnessAnalyzer().Analyze(new AnalysisInput(AudioAnalysis.Mix(channels), rate) { Channels = channels });
        string mixdown = new LoudnessAnalyzer().Analyze(new AnalysisInput(AudioAnalysis.Mix(channels), rate));
        Assert.NotEqual(mixdown, both);
    }
}
