using Ample.Audio.Engine;

namespace Ample.Audio.Tests;

/// <summary>After a sound the memory of a filter ends at 0, and not in numbers so small that a processor works them out many times slower (#3448).</summary>
public sealed class VanishingTests
{
    private const int Rate = 44100;

    // a tenth of a second of noise, then silence
    private static double[] SoundThenSilence(int seconds)
    {
        System.Random noise = new(3);
        double[] x = new double[Rate * seconds];
        for (int i = 0; i < Rate / 10; i++) x[i] = (noise.NextDouble() - 0.5) * 16000;
        return x;
    }

    private static void NothingTiny(IEnumerable<double> made)
    {
        double[] y = [.. made];
        Assert.Contains(y, v => Math.Abs(v) > 1);
        Assert.DoesNotContain(y, double.IsSubnormal);
        Assert.Equal(0, y[^1]);
    }

    [Theory]
    [InlineData(1e-74, 1e-74)]
    [InlineData(-1.5, -1.5)]
    [InlineData(9e-76, 0)]
    [InlineData(-5e-320, 0)]
    public void A_number_that_is_as_good_as_nothing_becomes_nothing(double value, double kept) => Assert.Equal(kept, Vanishing.Settled(value));

    [Fact]
    public void The_limit_is_far_under_the_smallest_sample_of_a_float_take_and_its_square_is_an_ordinary_number()
    {
        Assert.Equal(0f, (float)Vanishing.Limit);
        Assert.True(double.IsNormal(Vanishing.Limit * Vanishing.Limit));
    }

    [Theory]
    [InlineData(ResonantFilter.LowPass)]
    [InlineData(ResonantFilter.HighPass)]
    [InlineData(ResonantFilter.BandPass)]
    [InlineData(ResonantFilter.Notch)]
    public void A_resonant_filter_falls_silent(int shape)
    {
        double[] x = SoundThenSilence(4);
        int[] cutoffs = [.. Enumerable.Repeat(400, x.Length)];
        NothingTiny(ResonantFilter.ProcessD(x, cutoffs, Rate, shape, 30, null, 2));
    }

    [Fact]
    public void A_parametric_eq_falls_silent() =>
        NothingTiny(PeqRenderer.RunD(SoundThenSilence(4), [PeqRenderer.Coefficients("peak", 274, -6, 0.66, Rate), PeqRenderer.Coefficients("lowshelf", 58, -17, 0.7, Rate)]));

    [Fact]
    public void A_vocoder_falls_silent_when_the_voice_stops()
    {
        double[] voice = SoundThenSilence(16), carrier = new double[voice.Length];
        System.Random noise = new(5);
        for (int i = 0; i < carrier.Length; i++) carrier[i] = (noise.NextDouble() - 0.5) * 16000;
        NothingTiny(Vocoder.Process(voice, [carrier], Rate, new Vocoder.Settings(8, 90, 14000, 2, 40, Sibilance: 0), 1)[0]);
    }
}
