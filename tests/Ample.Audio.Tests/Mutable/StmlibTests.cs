using Ample.Audio.Mutable.Stmlib;

namespace Ample.Audio.Tests.Mutable;

/// <summary>The C# port of the shared stmlib pieces against values worked out by hand from the C++ formulas.</summary>
public sealed class StmlibTests
{
    [Theory]
    [InlineData(0f, 1.0)]
    [InlineData(12f, 2.0)]
    [InlineData(-24f, 0.25)]
    [InlineData(7f, 1.4983070768766815)]
    [InlineData(0.5f, 1.0293022366434921)]
    public void Semitones_become_the_ratio_of_the_tables(float semitones, double ratio)
    {
        Assert.Equal(ratio, Units.SemitonesToRatio(semitones), 5);
    }

    [Fact]
    public void The_safe_ratio_takes_off_steps_of_120_semitones()
    {
        Assert.Equal(2048.0f, Units.SemitonesToRatioSafe(132f), 1);
        Assert.Equal(4.0f, Units.Exp2Safe(2f), 4);
    }

    [Fact]
    public void The_generator_follows_the_linear_congruence_from_0x21()
    {
        StmRandom random = new();
        Assert.Equal(1068833548u, random.GetWord());   // 0x21 * 1664525 + 1013904223 mod 2^32
        Assert.Equal(1167334139u, random.GetWord());
        Assert.Equal((short)(1782010910u >> 16), random.GetSample());
    }

    [Fact]
    public void A_low_pass_svf_passes_dc_and_a_high_pass_blocks_it()
    {
        Svf low = new(), high = new();
        low.Init();
        high.Init();
        low.SetFQ(FrequencyApproximation.Fast, 0.01f, 0.7f);
        high.SetFQ(FrequencyApproximation.Fast, 0.01f, 0.7f);
        float l = 0, h = 0;
        for (int i = 0; i < 5000; i++)
        {
            l = low.Process(FilterMode.LowPass, 1.0f);
            h = high.Process(FilterMode.HighPass, 1.0f);
        }

        Assert.Equal(1.0f, l, 4);
        Assert.Equal(0.0f, h, 4);
    }

    [Theory]
    [InlineData(0, 0.05f)]
    [InlineData(1, 0.05f)]
    [InlineData(2, 0.05f)]
    [InlineData(3, 0.02f)]
    public void Each_tangent_approximation_is_close_to_the_tangent(int approximation, float f)
    {
        Assert.Equal(Math.Tan(Math.PI * f), OnePole.Tan((FrequencyApproximation)approximation, f), 3);
    }

    [Fact]
    public void The_exact_cosine_oscillator_follows_the_cosine()
    {
        CosineOscillator oscillator = new();
        oscillator.Init(true, 0.01f);
        for (int n = 0; n < 50; n++)
        {
            Assert.Equal(0.5 + (0.5 * Math.Cos(2 * Math.PI * 0.01 * n)), oscillator.Next(), 4);
        }
    }

    [Fact]
    public void The_interpolator_writes_the_reached_value_back()
    {
        float state = 0.0f;
        {
            ParameterInterpolator p = new(ref state, 1.0f, 4);
            Assert.Equal(0.25f, p.Next());
            Assert.Equal(0.5f, p.Next());
        }

        Assert.Equal(0.5f, state);
    }

    [Fact]
    public void The_delay_line_reads_what_was_written_that_many_samples_ago()
    {
        DelayLine line = new(16);
        for (int i = 1; i <= 10; i++) line.Write(i);
        Assert.Equal(10f, line.Read(1));   // the last write is one step behind the write pointer
        Assert.Equal(7f, line.Read(4));
        Assert.Equal(8.5f, line.Read(2.5f));
    }

    [Fact]
    public void The_quantizer_keeps_its_step_inside_the_hysteresis()
    {
        HysteresisQuantizer2 q = new();
        q.Init(24, 0.05f, true);
        Assert.Equal(10, q.Process(10f / 23));
        Assert.Equal(10, q.Process(10.52f / 23));   // 0.52 above step 10 is inside the hysteresis of 0.05 past the half
        Assert.Equal(11, q.Process(10.6f / 23));
    }
}
