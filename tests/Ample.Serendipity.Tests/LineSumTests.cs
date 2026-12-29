using Ample.Serendipity.Playback;

namespace Ample.Serendipity.Tests;

/// <summary>The fast loops of a live sum give the same samples as the plain loop, for every length (the rest after the last whole step too).</summary>
public class LineSumTests
{
    private static float[] Noise(int count, int seed)
    {
        Random random = new(seed);
        return [.. Enumerable.Range(0, count).Select(_ => (float)((random.NextDouble() * 2.4) - 1.2))];
    }

    [Theory]
    [InlineData(0)]
    [InlineData(1)]
    [InlineData(7)]
    [InlineData(64)]
    [InlineData(441)]
    public void Adding_gives_the_samples_of_the_plain_loop(int count)
    {
        float[] from = Noise(count, 3), sum = Noise(count, 4), plain = [.. sum];
        for (int i = 0; i < count; i++) plain[i] += from[i];
        LineSum.Add(sum, from);
        Assert.Equal(plain.Select(BitConverter.SingleToInt32Bits), sum.Select(BitConverter.SingleToInt32Bits));
    }

    [Theory]
    [InlineData(1)]
    [InlineData(3)]
    [InlineData(32)]
    [InlineData(441)]
    public void A_stereo_input_times_its_two_factors_gives_the_samples_of_the_plain_loop(int frames)
    {
        const double left = 0.7312345678901234, right = 0.1098765432109876;
        float[] from = Noise(frames * 2, 5);
        double[] sum = [.. Noise(frames * 2, 6).Select(x => x / 3.0)], plain = [.. sum];
        for (int f = 0; f < frames; f++)
        {
            plain[f * 2] += from[f * 2] * left;
            plain[(f * 2) + 1] += from[(f * 2) + 1] * right;
        }

        LineSum.AddStereo(sum, from, left, right);
        Assert.Equal(plain.Select(BitConverter.DoubleToInt64Bits), sum.Select(BitConverter.DoubleToInt64Bits));
    }
}
