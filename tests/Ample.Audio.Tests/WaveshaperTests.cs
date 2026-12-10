using Ample.Audio.Voice;

namespace Ample.Audio.Tests;

/// <summary>The waveshaper of the voices (plan instrument-depth M8).</summary>
public sealed class WaveshaperTests
{
    private static ShaperSpec Spec(string type, string quality = "normal", double drive = 20, double bias = 0, double mix = 100)
        => new(type, drive, bias, mix, false, 4, 4, 8, quality);

    private static double[] Sine(int n, double cycles)
    {
        double[] x = new double[n];
        for (int i = 0; i < n; i++) x[i] = 0.8 * Math.Sin(2 * Math.PI * cycles * i / n);
        return x;
    }

    [Theory]
    [InlineData("soft")]
    [InlineData("hard")]
    [InlineData("fold")]
    [InlineData("tube")]
    [InlineData("asym")]
    [InlineData("bits")]
    [InlineData("rate")]
    [InlineData("quantise")]
    public void Every_type_stays_inside_the_range_and_silence_stays_silent(string type)
    {
        Waveshaper w = new(Spec(type, bias: 30));
        Assert.Equal(0, w.Process(0), 12);
        foreach (double v in Sine(2000, 37)) Assert.InRange(w.Process(v), -2.5, 2.5);
        Assert.Equal(0, new Waveshaper(Spec(type, bias: 30)).Process(0), 12);
    }

    [Fact]
    public void A_mix_of_zero_leaves_the_sound_alone()
    {
        Waveshaper w = new(Spec("fold", mix: 0));
        foreach (double v in Sine(300, 5)) Assert.Equal(v, w.Process(v));
    }

    [Fact]
    public void The_antiderivative_anti_aliasing_removes_part_of_the_aliasing_of_a_clip()
    {
        // a hard clip of a sine at 7 kHz with a rate of 44.1 kHz: the energy far above the third harmonic that folds back is lower with normal quality
        double[] x = Sine(4410, 700);
        double Alias(string quality)
        {
            Waveshaper w = new(Spec("hard", quality, drive: 24));
            double[] y = [.. x.Select(w.Process)];
            double e = 0;
            for (int i = 2; i < y.Length; i++) e += Math.Pow(y[i] - (2 * y[i - 1]) + y[i - 2], 2);   // the second difference: the highest frequencies
            return e;
        }

        Assert.True(Alias("normal") < Alias("draft") * 0.8, $"normal {Alias("normal")} draft {Alias("draft")}");
    }

    [Fact]
    public void The_bit_reduction_gives_only_the_levels_of_its_bits()
    {
        Waveshaper w = new(new ShaperSpec("bits", 0, 0, 100, false, 3, 1, 2, "normal"));
        foreach (double v in Sine(500, 9))
        {
            double q = w.Process(v) * 4;
            Assert.Equal(Math.Round(q), q, 9);
        }
    }

    [Fact]
    public void The_sample_rate_reduction_holds_the_input()
    {
        Waveshaper w = new(new ShaperSpec("rate", 0, 0, 100, false, 8, 4, 2, "normal"));
        double[] y = [.. Sine(40, 3).Select(w.Process)];
        for (int i = 0; i < 40; i += 4) for (int k = 1; k < 4; k++) Assert.Equal(y[i], y[i + k]);
    }
}
