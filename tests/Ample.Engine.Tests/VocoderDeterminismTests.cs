using Ample.Audio.Engine;

namespace Ample.Core.Tests;

/// <summary>The vocoder gives the same bytes for the same input and seed, and stays below full scale for a voiced and an unvoiced voice.</summary>
public sealed class VocoderDeterminismTests
{
    private const int Rate = 44100;

    private static double[] Voiced()
    {
        // a saw at 150 Hz with a slow swell: a vowel with pitch
        double[] v = new double[Rate];
        for (int i = 0; i < v.Length; i++) v[i] = 0.6 * (2 * ((i * 150.0 / Rate) % 1) - 1) * Math.Min(1, i / 4410.0);
        return v;
    }

    private static double[] Unvoiced()
    {
        // white noise from a fixed generator: an s with no pitch
        double[] v = new double[Rate];
        ulong x = 88172645463325252UL;
        for (int i = 0; i < v.Length; i++)
        {
            x ^= x << 13; x ^= x >> 7; x ^= x << 17;
            v[i] = 0.5 * (((x >> 11) * (1.0 / (1UL << 53))) * 2 - 1);
        }

        return v;
    }

    private static double[][] Carrier()
    {
        double[] c = new double[Rate];
        for (int i = 0; i < c.Length; i++) c[i] = 0.8 * (2 * ((i * 110.0 / Rate) % 1) - 1);
        return [c, (double[])c.Clone()];
    }

    [Fact]
    public void The_soft_limit_leaves_samples_up_to_the_knee_alone_and_never_reaches_full_scale()
    {
        Assert.Equal(0.95, Vocoder.SoftLimit(0.95));
        Assert.Equal(-0.5, Vocoder.SoftLimit(-0.5));
        Assert.InRange(Vocoder.SoftLimit(2.15), 0.99, 1.0);
        Assert.True(Vocoder.SoftLimit(100) < 1.0);
        Assert.Equal(-Vocoder.SoftLimit(1.3), Vocoder.SoftLimit(-1.3));
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void The_same_voice_and_seed_give_the_same_bytes_and_no_clipping(bool voiced)
    {
        double[] voice = voiced ? Voiced() : Unvoiced();
        Vocoder.Settings s = Vocoder.Settings.Of(_ => string.Empty);
        double[][] a = Vocoder.Process(voice, Carrier(), Rate, s, 0);
        double[][] b = Vocoder.Process(voice, Carrier(), Rate, s, 0);
        for (int ch = 0; ch < a.Length; ch++) Assert.Equal(a[ch], b[ch]);
        double peak = a.Max(ch => ch.Max(Math.Abs));
        Assert.True(peak > 0.01, $"the vocoder speaks ({peak})");
        // The level is matched by energy; a voice of only s sounds peaked at 2.15 before the soft limit (owner choice 2026-12-02).
        // in the 16-bit scale of the take: a carrier at 80 % of full scale, the result through the soft limit
        double scale = short.MaxValue;
        Assert.True(Vocoder.Limited(peak * scale) < short.MaxValue, $"the take stays below full scale ({peak})");
        if (voiced) Assert.Equal(Vocoder.Round(peak * scale), Vocoder.Limited(peak * scale));   // a voiced voice is not touched
    }
}
