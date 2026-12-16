namespace Ample.Speech;

/// <summary>
/// The maths the speech voices make their samples, pitches and filter coefficients with (#2519): the block's own, handed down by the caller with no default
/// (the #2707 rule). The speech block passes its <c>SampleMath</c> (Ample.Audio), which implements this: <c>math exact</c> is the same on every machine,
/// the legacy reading calls the platform's library as the voices always did. <see cref="SpeechMath.Legacy"/> is that legacy reading for callers without a block.
/// </summary>
public interface ISpeechMath
{
    /// <summary>Gets a value indicating whether this is the exact maths (the same bits on every machine).</summary>
    bool Exact { get; }

    /// <summary>The sine of an angle in radians.</summary>
    /// <param name="x">The angle.</param>
    /// <returns>The result.</returns>
    double Sin(double x);

    /// <summary>The cosine of an angle in radians.</summary>
    /// <param name="x">The angle.</param>
    /// <returns>The result.</returns>
    double Cos(double x);

    /// <summary>e to the power of x.</summary>
    /// <param name="x">The power.</param>
    /// <returns>The result.</returns>
    double Exp(double x);

    /// <summary>a to the power of b.</summary>
    /// <param name="a">The base.</param>
    /// <param name="b">The power.</param>
    /// <returns>The result.</returns>
    double Pow(double a, double b);
}

/// <summary>The legacy reading of <see cref="ISpeechMath"/>: the platform's library, bit for bit what the voices called before #2519.</summary>
public sealed class SpeechMath : ISpeechMath
{
    private SpeechMath()
    {
    }

    /// <summary>Gets the legacy reading (the platform's library; per platform by design, docs/determinism.md).</summary>
    public static ISpeechMath Legacy { get; } = new SpeechMath();

    /// <inheritdoc/>
    public bool Exact => false;

    /// <inheritdoc/>
    public double Sin(double x) => Math.Sin(x);   // sample-math-ok: legacy reading

    /// <inheritdoc/>
    public double Cos(double x) => Math.Cos(x);   // sample-math-ok: legacy reading

    /// <inheritdoc/>
    public double Exp(double x) => Math.Exp(x);   // sample-math-ok: legacy reading

    /// <inheritdoc/>
    public double Pow(double a, double b) => Math.Pow(a, b);   // sample-math-ok: legacy reading
}
