using Ample.Audio.Engine;

namespace Ample.Core.Tests;

[Trait("Category", "Effects")]
public sealed class LoudnessTests
{
    [Fact]
    public void A_one_kilohertz_sine_at_minus_twenty_dBFS_peak_reads_about_minus_twenty_three_LUFS()
    {
        const int rate = 48000;
        short[] sine = [.. Enumerable.Range(0, rate * 3).Select(i => (short)Math.Round(32768 * 0.1 * Math.Sin(2 * Math.PI * 1000 * i / rate)))];
        double? lufs = Loudness.IntegratedLufs(sine, rate, SampleMath.Legacy);
        Assert.NotNull(lufs);
        Assert.InRange(lufs!.Value, -23.5, -22.5);   // a sine of 0.1 peak has an rms of -23 dBFS, and the K-weighting is about flat at 1 kHz
    }

    [Fact]
    public void The_browser_loudness_meter_uses_the_same_reference_value()
    {
        // web/lib/test/clientside-normalize.test.mjs checks the same sound (997 Hz, 0.05 peak, mono, 48 kHz, 3 s) against -29.0 LUFS within 0.1: the two implementations agree on it
        const int rate = 48000;
        short[] sine = [.. Enumerable.Range(0, rate * 3).Select(i => (short)Math.Round(32768 * 0.05 * Math.Sin(2 * Math.PI * 997 * i / rate)))];
        Assert.InRange(Loudness.IntegratedLufs(sine, rate, SampleMath.Legacy)!.Value, -29.1, -28.9);
    }

    [Fact]
    public void Silence_and_very_short_sounds_have_no_loudness()
    {
        Assert.Null(Loudness.IntegratedLufs(new short[48000 * 2], 48000, SampleMath.Legacy));
        Assert.Null(Loudness.IntegratedLufs(new short[1000], 48000, SampleMath.Legacy));
    }

    [Fact]
    public void The_short_term_loudness_of_a_steady_sine_equals_its_integrated_loudness_and_needs_three_seconds()
    {
        const int rate = 48000;
        short[] sine = [.. Enumerable.Range(0, rate * 4).Select(i => (short)Math.Round(32768 * 0.1 * Math.Sin(2 * Math.PI * 997 * i / rate)))];
        double st = Loudness.ShortTermMaxLufs([sine], rate)!.Value;
        Assert.InRange(st, -23.2, -22.8);   // rms of -23.0 dBFS, K-weighting flat at 1 kHz: what ffmpeg ebur128 reports as S (-23.0)
        Assert.Equal(Loudness.IntegratedLufs(sine, rate, SampleMath.Legacy)!.Value, st, 0.1);
        Assert.Null(Loudness.ShortTermMaxLufs([sine[..(rate * 2)]], rate));
        Assert.Null(Loudness.ShortTermMaxLufs([new short[rate * 4]], rate));
    }

    [Fact]
    public void The_true_peak_of_a_quarter_rate_sine_is_found_between_the_samples()
    {
        // fs/4 at 45 degrees: every sample is +-0.707 of the amplitude, so the sample peak reads 3 dB too low; the true peak is the amplitude
        short[] sine = [.. Enumerable.Range(0, 4800).Select(i => (short)Math.Round(32768 * 0.5 * Math.Sin((Math.PI / 2 * i) + (Math.PI / 4))))];
        double samplePeak = 20 * Math.Log10(Math.Abs((int)sine.Max(v => Math.Abs((int)v))) / 32768d);
        Assert.InRange(samplePeak, -9.1, -8.9);

        // the expected values are those of the BS.1770-5 Annex 2 filter (plan/agent-findings/native-remarks.md, Z13); ffmpeg ebur128 reads -5.4
        // on this abrupt start (its resampler rings on the step) and -6.0 on the faded one
        Assert.InRange(Loudness.TruePeakDb([sine]), -5.96, -5.92);   // annex: -5.938
        short[] faded = [.. Enumerable.Range(0, 4800).Select(i => (short)Math.Round(32768 * 0.5 * Math.Sin((Math.PI / 2 * i) + (Math.PI / 4)) * Fade(i, 4800, 480)))];
        Assert.InRange(Loudness.TruePeakDb([faded]), -6.00, -5.96);  // annex: -5.976; 0.5 is -6.02 dB
        Assert.Equal(double.NegativeInfinity, Loudness.TruePeakDb([new short[100]]));
    }

    [Fact]
    public void An_inter_sample_peak_near_full_scale_reads_about_three_dB_above_the_samples()
    {
        // an fs/4 sine of 0.99 at 45 degrees: the samples are at -3.1 dBFS, the wave between them reaches -0.09 dB
        short[] sine = [.. Enumerable.Range(0, 4800).Select(i => (short)Math.Round(32768 * 0.99 * Math.Sin((Math.PI / 2 * i) + (Math.PI / 4)) * Fade(i, 4800, 480)))];
        Assert.InRange(Loudness.TruePeakDb([sine]), -0.06, -0.02);   // annex: -0.043
    }

    [Fact]
    public void A_full_scale_square_overshoots_to_about_plus_two_dBTP()
    {
        // 441 Hz at 44.1 kHz between the extremes: the band-limited wave rings above full scale (Gibbs); ffmpeg ebur128 reads +2.1
        short[] square = [.. Enumerable.Range(0, 4800).Select(i => (short)(i / 50 % 2 == 1 ? -32768 : 32767))];
        Assert.InRange(Loudness.TruePeakDb([square]), 1.98, 2.02);    // annex: 1.998
    }

    [Fact]
    public void The_true_peak_is_never_below_the_highest_sample()
    {
        // the annex filter alone reads a lone sample 0.25 dB low (its main taps are 0.972 and 0.780); like libebur128 the sample peak is the floor
        short[] impulse = new short[100];
        impulse[50] = 16384;
        Assert.Equal(20 * Math.Log10(0.5), Loudness.TruePeakDb([impulse]), 6);
        Assert.Equal(20 * Math.Log10(0.5), Loudness.TruePeakDb([new short[10], impulse]), 6);   // the loudest channel counts
    }

    private static double Fade(int i, int length, int ramp) => Math.Min(1, Math.Min(i / (double)ramp, (length - 1 - i) / (double)ramp));
}
