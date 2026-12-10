using System.Globalization;

namespace Ample.Core.Tests;

/// <summary>
/// The noise of the s and t sounds of the vocoder (plan/findings.md 2026-12-02, "wavy"): it must sound on the unvoiced parts of the voice only, and it must not
/// flutter at the pitch of the voice. The carrier here has nothing above 5 kHz (two low sines), so what the output has above 5 kHz is the hiss.
/// </summary>
public sealed class VocoderSibilanceTests
{
    private const int Rate = 16000;
    private const int Pitch = 125;

    // a voiced vowel for a second (the harmonics of 125 Hz up to 7.9 kHz, falling 6 dB an octave, as a glottal source), then an s for a second
    internal static short[] VoicedThenS()
    {
        uint rng = 999;
        double last = 0;
        return [.. Enumerable.Range(0, 2 * Rate).Select(i =>
        {
            if (i < Rate)
            {
                double sum = 0;
                for (int k = 1; k * Pitch < 7900; k++) sum += Math.Sin(2 * Math.PI * k * Pitch * i / Rate) / k;
                return (short)Math.Round(3500 * sum);
            }

            rng = (rng * 1103515245u) + 12345u;
            double noise = (((rng >> 16) & 0x7FFF) / 16384.0) - 1, high = noise - last;
            last = noise;
            return (short)Math.Round(3000 * high);
        })];
    }

    private static short[] LowCarrier() => [.. Enumerable.Range(0, 2 * Rate).Select(i =>
        (short)Math.Round((5000 * Math.Sin(2 * Math.PI * 220 * i / Rate)) + (4000 * Math.Sin(2 * Math.PI * 330 * i / Rate))))];

    // the part above 5 kHz (two high-passes at 5 kHz)
    private static double[] High(short[] y)
    {
        double w = 2 * Math.PI * 5000 / Rate, alpha = Math.Sin(w) / (2 * 0.7071), cos = Math.Cos(w), a0 = 1 + alpha;
        double b0 = (1 + cos) / 2 / a0, b1 = -(1 + cos) / a0, a1 = -2 * cos / a0, a2 = (1 - alpha) / a0;
        double[] x = [.. y.Select(v => (double)v)];
        for (int pass = 0; pass < 2; pass++)
        {
            double x1 = 0, x2 = 0, y1 = 0, y2 = 0;
            for (int i = 0; i < x.Length; i++)
            {
                double o = (b0 * x[i]) + (b1 * x1) + (b0 * x2) - (a1 * y1) - (a2 * y2);
                x2 = x1; x1 = x[i]; y2 = y1; y1 = o; x[i] = o;
            }
        }

        return x;
    }

    private static double Db(double[] x, int from, int length) => 10 * Math.Log10(Math.Max(1e-9, x.Skip(from).Take(length).Average(v => v * v)));

    /// <summary>
    /// How much the envelope of a signal flutters at the pitch: the power of its envelope (the rectified signal) at the pitch and its second harmonic, against
    /// the median power of the envelope spectrum from 50 to 300 Hz (a noise with a steady level gives about 1; a noise switched at the pitch, much more).
    /// </summary>
    internal static double Flutter(double[] x, int from, int length)
    {
        double[] env = [.. x.Skip(from).Take(length).Select(Math.Abs)];
        double mean = env.Average();
        double Power(double hz)
        {
            double w = 2 * Math.PI * hz / Rate, coefficient = 2 * Math.Cos(w), s1 = 0, s2 = 0;
            foreach (double v in env)
            {
                double s0 = v - mean + (coefficient * s1) - s2;
                s2 = s1; s1 = s0;
            }

            return (s1 * s1) + (s2 * s2) - (coefficient * s1 * s2);
        }

        double[] around = [.. Enumerable.Range(50, 251).Where(f => Math.Abs(f - Pitch) > 4 && Math.Abs(f - (2 * Pitch)) > 4).Select(f => Power(f)).Order()];
        double median = around[around.Length / 2];
        return Math.Max(Power(Pitch), Power(2 * Pitch)) / Math.Max(1e-9, median);
    }

    [Fact]
    public async Task The_hiss_sounds_on_the_s_and_not_on_a_voiced_vowel()
    {
        short[] voice = VoicedThenS(), carrier = LowCarrier();
        double[] none = High(await VocoderCurveTests.Render("sibilance=0", voice, carrier)), full = High(await VocoderCurveTests.Render("sibilance=100", voice, carrier));
        double vowelRise = Db(full, 1600, Rate - 3200) - Db(none, 1600, Rate - 3200), sRise = Db(full, Rate + 1600, Rate - 3200) - Db(none, Rate + 1600, Rate - 3200);
        string numbers = string.Create(CultureInfo.InvariantCulture, $"above 5 kHz, sibilance 100 against 0: vowel {vowelRise:F1} dB, s {sRise:F1} dB");
        Assert.True(sRise > 10, numbers);
        // a voiced vowel has energy above 5 kHz too (the harmonics of its pitch), but it is not an s: the noise must stay away, or it buzzes with the pitch
        Assert.True(vowelRise < 3, numbers);
    }

    // a voiced fricative (a z) for two seconds: the noise of an s pulsed by the glottis at the pitch, under a quieter voiced vowel
    internal static short[] VoicedFricative()
    {
        uint rng = 4242;
        double last = 0;
        return [.. Enumerable.Range(0, 2 * Rate).Select(i =>
        {
            double vowel = 0;
            for (int k = 1; k * Pitch < 3000; k++) vowel += Math.Sin(2 * Math.PI * k * Pitch * i / Rate) / k;
            rng = (rng * 1103515245u) + 12345u;
            double noise = (((rng >> 16) & 0x7FFF) / 16384.0) - 1, high = noise - last;
            last = noise;
            double pulse = 0.5 + (0.5 * Math.Cos(2 * Math.PI * Pitch * i / Rate));
            return (short)Math.Round((800 * vowel) + (5000 * high * pulse));
        })];
    }

    [Fact]
    public async Task The_hiss_does_not_flutter_at_the_pitch_of_the_voice()
    {
        // on a z the noise opens (most of the power is high), but it must follow the level of the z, not every pulse of the glottis: that flutter at the pitch
        // is what sounded wavy, like interference (owner, 2026-12-02)
        short[] voice = VoicedFricative(), carrier = LowCarrier();
        double[] none = High(await VocoderCurveTests.Render("sibilance=0", voice, carrier)), full = High(await VocoderCurveTests.Render("sibilance=100", voice, carrier));
        double rise = Db(full, 3200, 25600) - Db(none, 3200, 25600), flutter = Flutter(full, 3200, 25600);
        uint rng = 5;
        double[] steady = [.. Enumerable.Range(0, 25600).Select(_ => { rng = (rng * 1103515245u) + 12345u; return (((rng >> 16) & 0x7FFF) / 16384.0) - 1; })];
        double reference = Flutter(High([.. steady.Select(v => (short)Math.Round(v * 8000))]), 0, 25600);
        string numbers = string.Create(CultureInfo.InvariantCulture, $"on a z: the hiss adds {rise:F1} dB above 5 kHz; flutter at the pitch {flutter:F1}, steady noise {reference:F1}");
        Assert.True(rise > 6, numbers);
        Assert.True(flutter < 3 * Math.Max(1, reference), numbers);
    }
}
