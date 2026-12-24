namespace Ample.Tracker;

/// <summary>A positive fraction in lowest terms, with both parts from 1 to 2^31 - 1.</summary>
public readonly record struct Rational
{
    private readonly int numerator;
    private readonly int denominator;

    /// <summary>Makes a fraction and reduces it.</summary>
    /// <param name="numerator">The part above the line, 1 or more.</param>
    /// <param name="denominator">The part below the line, 1 or more.</param>
    /// <exception cref="ArgumentOutOfRangeException">A part is below 1, or still above 2^31 - 1 after reducing.</exception>
    public Rational(long numerator, long denominator)
    {
        ArgumentOutOfRangeException.ThrowIfLessThan(numerator, 1);
        ArgumentOutOfRangeException.ThrowIfLessThan(denominator, 1);
        long a = numerator, b = denominator;
        while (b != 0) (a, b) = (b, a % b);
        numerator /= a;
        denominator /= a;
        ArgumentOutOfRangeException.ThrowIfGreaterThan(numerator, int.MaxValue);
        ArgumentOutOfRangeException.ThrowIfGreaterThan(denominator, int.MaxValue);
        this.numerator = (int)numerator;
        this.denominator = (int)denominator;
    }

    /// <summary>One.</summary>
    public static Rational One { get; } = new(1, 1);

    /// <summary>The part above the line; 1 for a value that was never set.</summary>
    public int Numerator => numerator == 0 ? 1 : numerator;

    /// <summary>The part below the line; 1 for a value that was never set.</summary>
    public int Denominator => denominator == 0 ? 1 : denominator;

    /// <summary>The nearest double.</summary>
    public double Value => (double)Numerator / Denominator;

    /// <summary>The fraction as <c>3/2</c>.</summary>
    /// <returns>Both parts with a slash between them.</returns>
    public override string ToString() => FormattableString.Invariant($"{Numerator}/{Denominator}");
}
