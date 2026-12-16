using Ample.Audio.Engine;

namespace Ample.Audio.Tests;   // the namespace of before the move; there is no namespace Ample.Math (it would hide System.Math)

/// <summary>
/// <see cref="EngineMath"/> (src/Ample.Math, moved from Ample.Audio in #2717) stays within a few units of the library and keeps its edges; the bits of
/// Log2, Log10, Atan2 and Cbrt are the browser twin's (web/lib/engine-math.mjs). The scan that the effects call no platform function is
/// tests/Ample.Audio.Tests/EffectsPlatformMathTests.cs.
/// </summary>
public sealed class EngineMathTests
{
    [Theory]
    [InlineData(0.001)]
    [InlineData(0.5)]
    [InlineData(1.2)]
    public void The_tangent_is_the_tangent(double x) => Assert.Equal(Math.Tan(x), EngineMath.Tan(x), 1e-14);

    [Theory]
    [InlineData(1e-6)]
    [InlineData(0.3)]
    [InlineData(1)]
    [InlineData(2)]
    [InlineData(44100)]
    [InlineData(1e300)]
    public void The_logarithm_is_the_logarithm(double x) => Assert.Equal(Math.Log(x), EngineMath.Log(x), Math.Abs(Math.Log(x)) * 1e-14 + 1e-15);

    [Fact]
    public void Log2_log10_atan2_and_cbrt_are_near_the_library_and_keep_its_edges()
    {
        static double Ulp(double v) => Math.BitIncrement(Math.Abs(v)) - Math.Abs(v);
        for (int i = 1; i <= 2000; i++)
        {
            double x = i * 0.0373;
            Assert.True(Math.Abs(Math.Log2(x) - EngineMath.Log2(x)) <= (4 * Ulp(Math.Log2(x))) + 1e-15, $"log2 {x:R}");
            Assert.True(Math.Abs(Math.Log10(x) - EngineMath.Log10(x)) <= (4 * Ulp(Math.Log10(x))) + 1e-15, $"log10 {x:R}");
            double c = Math.Cbrt(x - 37);
            // glibc's cbrt is itself up to 4 ulp off (its libm-test-ulps); EngineMath is within 1 of a correctly rounded cbrt (V8, 2 million values): 5 apart at most
            Assert.True(Math.Abs(c - EngineMath.Cbrt(x - 37)) <= 5 * Ulp(c), $"cbrt {x - 37:R}");
        }

        for (int e = -1074; e <= 1023; e++) Assert.Equal(e, EngineMath.Log2(Math.ScaleB(1.0, e)));
        for (int i = -20; i <= 20; i++)
        {
            for (int j = -20; j <= 20; j++)
            {
                double y = i * 0.37, x = j * 0.53, expected = Math.Atan2(y, x);
                Assert.True(Math.Abs(expected - EngineMath.Atan2(y, x)) <= 4 * Ulp(expected), $"atan2({y:R}, {x:R})");
            }
        }

        double[] edges = [0.0, -0.0, 1, -1, double.PositiveInfinity, double.NegativeInfinity, double.NaN];
        foreach (double y in edges)
        {
            Assert.Equal(Math.Log2(y), EngineMath.Log2(y));
            Assert.Equal(Math.Log10(y), EngineMath.Log10(y));
            Assert.Equal(Math.Cbrt(y), EngineMath.Cbrt(y));
            foreach (double x in edges)
            {
                double expected = Math.Atan2(y, x), actual = EngineMath.Atan2(y, x);
                bool ordinary = double.IsFinite(x) && double.IsFinite(y) && x != 0 && y != 0;   // (±1, ±1): within a few units, as above
                Assert.True(ordinary ? Math.Abs(expected - actual) <= 4 * Ulp(expected) : BitConverter.DoubleToInt64Bits(expected) == BitConverter.DoubleToInt64Bits(actual), $"atan2({y:R}, {x:R})");
            }
        }

        Assert.Equal(3.0, EngineMath.Cbrt(27));
        Assert.Equal(-2.0, EngineMath.Cbrt(-8));
    }

    /// <summary>The same inputs give the same bits in the browser twin (web/lib/test/engine-math.test.mjs holds the same table).</summary>
    [Theory]
    [InlineData("Log2", 0.001, 0, "C023EE7B471B3A95")]
    [InlineData("Log10", 0.001, 0, "C008000000000000")]
    [InlineData("Cbrt", 0.001, 0, "3FB9999999999999")]
    [InlineData("Log2", 0.37, 0, "BFF6F350602FF033")]
    [InlineData("Log10", 0.37, 0, "BFDBA2953C667E00")]
    [InlineData("Cbrt", 0.37, 0, "3FE6F914D1BAB00C")]
    [InlineData("Log2", 1.5, 0, "3FE2B803473F7AD0")]
    [InlineData("Log10", 1.5, 0, "3FC68A288B60B7FB")]
    [InlineData("Cbrt", 1.5, 0, "3FF250BFE1B082F5")]
    [InlineData("Log2", 3, 0, "3FF95C01A39FBD68")]
    [InlineData("Log10", 3, 0, "3FDE8927964FD5FD")]
    [InlineData("Cbrt", 3, 0, "3FF7137449123EF6")]
    [InlineData("Log2", 7.25, 0, "4006DD2523D54CB6")]
    [InlineData("Log10", 7.25, 0, "3FEB87E392374DD6")]
    [InlineData("Cbrt", 7.25, 0, "3FFEF78E2C12C61B")]
    [InlineData("Log2", 440, 0, "4021900E6160002D")]
    [InlineData("Log10", 440, 0, "400525CA84504137")]
    [InlineData("Cbrt", 440, 0, "401E6C7256F9B405")]
    [InlineData("Log2", 12345.678, 0, "402B2EF5B86E63D0")]
    [InlineData("Log10", 12345.678, 0, "40105DB618083A9E")]
    [InlineData("Cbrt", 12345.678, 0, "40371CAEC6430A06")]
    [InlineData("Atan2", 0.3, 0.7, "3FD9E9BF3D20DC71")]
    [InlineData("Atan2", -2.5, 1.1, "BFF280295E5F3C21")]
    [InlineData("Atan2", 1, -4, "40072C43F4B1650A")]
    [InlineData("Atan2", -0.2, -0.9, "C0076225D32ABDBC")]
    public void Log2_log10_atan2_and_cbrt_give_the_bits_of_the_browser_twin(string function, double a, double b, string bits)
    {
        double value = function switch
        {
            "Log2" => EngineMath.Log2(a),
            "Log10" => EngineMath.Log10(a),
            "Cbrt" => EngineMath.Cbrt(a),
            _ => EngineMath.Atan2(a, b),
        };
        Assert.Equal(bits, BitConverter.DoubleToInt64Bits(value).ToString("X16", System.Globalization.CultureInfo.InvariantCulture));
    }

    [Fact]
    public void Powers_tanh_and_exp_keep_their_edges()
    {
        Assert.Equal(Math.Pow(0.01 / 0.30, 0.37), EngineMath.Pow(0.01 / 0.30, 0.37), 1e-14);
        Assert.Equal(1, EngineMath.Pow(5, 0));
        Assert.Equal(0, EngineMath.Pow(0, 2));
        Assert.Equal(Math.Tanh(0.7), EngineMath.Tanh(0.7), 1e-14);
        Assert.Equal(-1, EngineMath.Tanh(-50));
        Assert.Equal(0, EngineMath.Exp(-5000));   // a decay far past its end is silence, not an exception
    }

    [Fact]
    public void Sine_cosine_and_exp_are_within_a_few_units_of_the_library_everywhere_they_are_used()
    {
        for (double x = -200; x <= 200; x += 0.0137)
        {
            Assert.Equal(Math.Sin(x), EngineMath.Sin(x), 1e-14);
            Assert.Equal(Math.Cos(x), EngineMath.Cos(x), 1e-14);
        }

        for (double x = -700; x <= 700; x += 0.731)
        {
            double expected = Math.Exp(x);
            Assert.True(Math.Abs(EngineMath.Exp(x) - expected) <= expected * 4e-16, $"exp({x})");
        }

        Assert.Equal(Math.Pow(10, -6 / 20.0), EngineMath.Exp10(-6 / 20.0), 1e-15);
        Assert.Equal(Math.Pow(2, 1.5), EngineMath.Exp2(1.5), 1e-14);
    }
}

