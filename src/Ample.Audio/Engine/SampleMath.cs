using Ample.Language;
using Ample.Speech;

namespace Ample.Audio.Engine;

/// <summary>
/// The maths a block makes its samples with (#2515, <see cref="MathReading"/>): <see cref="Precise"/> is the engine's own <see cref="EngineMath"/> (the same bits
/// on every machine, ample 3), <see cref="Legacy"/> the platform's C library as ample 1 and 2 played it (<c>math ample-legacy-v0.2.2</c>). A place that makes
/// samples takes one of these and calls it, so the platform's functions are called in this file only (on purpose, for the legacy reading).
/// </summary>
public readonly record struct SampleMath(bool Exact) : ISpeechMath
{
    /// <summary>Gets the engine's own functions (<c>math exact</c>).</summary>
    public static SampleMath Precise { get; } = new(true);

    /// <summary>Gets the platform's functions (<c>math ample-legacy-v0.2.2</c>).</summary>
    public static SampleMath Legacy { get; } = new(false);

    /// <summary>The maths of a block in a renderer: its own <c>math</c> line, else its version.</summary>
    /// <param name="r">The request.</param>
    /// <returns>The maths.</returns>
    public static SampleMath Of(RenderRequest r)
    {
        ArgumentNullException.ThrowIfNull(r);
        return Of(r.Block, r.AmpleVersion);
    }

    /// <summary>The maths of a block: its own <c>math</c> line, else its version.</summary>
    /// <param name="block">The block.</param>
    /// <param name="songVersion">The version of the song.</param>
    /// <returns>The maths.</returns>
    public static SampleMath Of(BlockNode block, int songVersion) => new(MathReading.IsExact(block, songVersion));

    /// <summary>
    /// The maths of a live twin from its reader: the planner, Fuse and the Pulse facts answer <c>math</c> with the resolved word (<see cref="MathReading.WordOf"/>);
    /// a reader that answers nothing is read as the current version (exact).
    /// </summary>
    /// <param name="text">The block's parameters as the twin reads them.</param>
    /// <returns>The maths.</returns>
    public static SampleMath Of(Func<string, string> text)
    {
        ArgumentNullException.ThrowIfNull(text);
        return new(MathReading.IsExactWord(text("math")));
    }

    // each function below calls the platform for the legacy reading on purpose (math ample-legacy-v0.2.2), chosen per block by MathReading
    /// <summary>The sine of an angle in radians, in the chosen maths.</summary>
    /// <param name="x">The value.</param>
    /// <returns>The result.</returns>
    public double Sin(double x) => Exact ? EngineMath.Sin(x) : Math.Sin(x);   // sample-math-ok: legacy reading

    /// <summary>The cosine of an angle in radians, in the chosen maths.</summary>
    /// <param name="x">The value.</param>
    /// <returns>The result.</returns>
    public double Cos(double x) => Exact ? EngineMath.Cos(x) : Math.Cos(x);   // sample-math-ok: legacy reading

    /// <summary>The tangent of an angle in radians, in the chosen maths.</summary>
    /// <param name="x">The value.</param>
    /// <returns>The result.</returns>
    public double Tan(double x) => Exact ? EngineMath.Tan(x) : Math.Tan(x);   // sample-math-ok: legacy reading

    /// <summary>The arcsine, in the chosen maths.</summary>
    /// <param name="x">The value.</param>
    /// <returns>The result.</returns>
    public double Asin(double x) => Exact ? EngineMath.Asin(x) : Math.Asin(x);   // sample-math-ok: legacy reading

    /// <summary>The angle of the point (x, y), -pi to pi, in the chosen maths.</summary>
    /// <param name="y">The value.</param>
    /// <param name="x">The value.</param>
    /// <returns>The result.</returns>
    public double Atan2(double y, double x) => Exact ? EngineMath.Atan2(y, x) : Math.Atan2(y, x);   // sample-math-ok: legacy reading

    /// <summary>e to the power of x, in the chosen maths.</summary>
    /// <param name="x">The value.</param>
    /// <returns>The result.</returns>
    public double Exp(double x) => Exact ? EngineMath.Exp(x) : Math.Exp(x);   // sample-math-ok: legacy reading

    /// <summary>The hyperbolic tangent, in the chosen maths.</summary>
    /// <param name="x">The value.</param>
    /// <returns>The result.</returns>
    public double Tanh(double x) => Exact ? EngineMath.Tanh(x) : Math.Tanh(x);   // sample-math-ok: legacy reading

    /// <summary>The natural logarithm, in the chosen maths.</summary>
    /// <param name="x">The value.</param>
    /// <returns>The result.</returns>
    public double Log(double x) => Exact ? EngineMath.Log(x) : Math.Log(x);   // sample-math-ok: legacy reading

    /// <summary>The logarithm to base 2, in the chosen maths.</summary>
    /// <param name="x">The value.</param>
    /// <returns>The result.</returns>
    public double Log2(double x) => Exact ? EngineMath.Log2(x) : Math.Log2(x);   // sample-math-ok: legacy reading

    /// <summary>The logarithm to base 10, in the chosen maths.</summary>
    /// <param name="x">The value.</param>
    /// <returns>The result.</returns>
    public double Log10(double x) => Exact ? EngineMath.Log10(x) : Math.Log10(x);   // sample-math-ok: legacy reading

    /// <summary>a to the power of b, in the chosen maths.</summary>
    /// <param name="a">The base.</param>
    /// <param name="b">The power.</param>
    /// <returns>The result.</returns>
    public double Pow(double a, double b) => Exact ? EngineMath.Pow(a, b) : Math.Pow(a, b);   // sample-math-ok: legacy reading

    /// <summary>The cube root, in the chosen maths.</summary>
    /// <param name="x">The value.</param>
    /// <returns>The result.</returns>
    public double Cbrt(double x) => Exact ? EngineMath.Cbrt(x) : Math.Cbrt(x);   // sample-math-ok: legacy reading
}
