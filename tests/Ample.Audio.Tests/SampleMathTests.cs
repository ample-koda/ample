using System.Numerics;
using Ample.Audio.Engine;

namespace Ample.Audio.Tests;

/// <summary>#2515: the maths a block makes its samples with is chosen once, and the shared helpers keep the platform's maths until a caller chooses.</summary>
public sealed class SampleMathTests
{
    [Theory]
    [InlineData("", true)]
    [InlineData("exact", true)]
    [InlineData("ample-legacy-v0.2.2", false)]
    [InlineData("\"ample-legacy-v0.2.2\"", false)]
    [InlineData("AMPLE-LEGACY-V0.2.2", false)]
    public void A_twin_reads_the_word_its_reader_answers(string word, bool exact)
    {
        Assert.Equal(exact, SampleMath.Of(name => name == "math" ? word : string.Empty).Exact);
    }

    [Fact]
    public void Each_choice_calls_its_own_functions()
    {
        foreach (double x in new[] { 0.1, 0.7, 1.3, 2.9 })
        {
            Assert.Equal(EngineMath.Cos(x), SampleMath.Precise.Cos(x));
            Assert.Equal(EngineMath.Pow(10, x), SampleMath.Precise.Pow(10, x));
            Assert.Equal(Math.Cos(x), SampleMath.Legacy.Cos(x));
            Assert.Equal(Math.Log10(x), SampleMath.Legacy.Log10(x));
        }
    }

    [Fact]
    public void The_helpers_follow_the_maths_the_caller_chooses()
    {
        // #2707: no helper has a default; the legacy side is the platform's maths, the precise side EngineMath's
        Assert.Equal(Math.Pow(10, -7.3 / 20), Dsp.DbToLinear(-7.3, SampleMath.Legacy));
        Assert.Equal(EngineMath.Pow(10, -7.3 / 20), Dsp.DbToLinear(-7.3, SampleMath.Precise));

        Complex[] Transformed(SampleMath math)
        {
            Complex[] a = [.. Enumerable.Range(0, 64).Select(i => new Complex(Math.Sqrt(i + 1) - 4, 0))];
            Dsp.Fft(a, false, math);
            return a;
        }

        Complex[] precise = Transformed(SampleMath.Precise), legacy = Transformed(SampleMath.Legacy);
        for (int i = 0; i < precise.Length; i++) Assert.True(Complex.Abs(precise[i] - legacy[i]) < 1e-9, $"bin {i}");

        short[] tone = [.. Enumerable.Range(0, 44100).Select(i => (short)((i * 97 % 2000) - 1000))];
        Assert.True(Math.Abs(Loudness.IntegratedLufs([tone], 44100, SampleMath.Precise)!.Value - Loudness.IntegratedLufs([tone], 44100, SampleMath.Legacy)!.Value) < 1e-9);
    }
}
