namespace Ample.Language;

/// <summary>
/// Swing (plan note-tools NT3): the one rule for the swing of a <c>drums</c> block (its <c>swing</c> and a voice's <c>@s</c> option) and for the
/// <c>swing(amount, grid)</c> step of a note pipeline. Steps are counted from 0 on a grid; every odd step comes later by the amount, a part of a step
/// (30 % moves it 0.3 of a step); even steps stay. The JS twin is <c>web/lib/swing.mjs</c>; a shared table test runs both.
/// </summary>
public static class Swing
{
    /// <summary>The largest amount, in hundredths of a percent (60 %).</summary>
    public const int MaxHundredths = 6000;

    /// <summary>How much later a step comes, in the unit of <paramref name="stepLength"/> (frames for drums, micro-beats for notes), rounded down.</summary>
    /// <param name="stepLength">The length of one step (zero or more).</param>
    /// <param name="stepIndex">The step, counted from 0.</param>
    /// <param name="hundredths">The amount in hundredths of a percent (3000 is 30 %); clamped to 0..<see cref="MaxHundredths"/>.</param>
    /// <returns>The delay: 0 for an even step.</returns>
    public static long Offset(long stepLength, long stepIndex, int hundredths) => OffsetOf(stepLength, 1, stepIndex, hundredths);

    /// <summary>The same rule for a step that is a fraction <paramref name="stepNum"/>/<paramref name="stepDen"/> (a 1/12 note is not a whole number of
    /// micro-beats): exact, rounded down once.</summary>
    /// <param name="stepNum">The step length times <paramref name="stepDen"/>.</param>
    /// <param name="stepDen">The denominator (1 for a whole step).</param>
    /// <param name="stepIndex">The step, counted from 0.</param>
    /// <param name="hundredths">The amount in hundredths of a percent.</param>
    /// <returns>The delay: 0 for an even step.</returns>
    public static long OffsetOf(long stepNum, long stepDen, long stepIndex, int hundredths) =>
        (stepIndex & 1) == 1 ? (long)((System.Numerics.BigInteger)stepNum * Math.Clamp(hundredths, 0, MaxHundredths) / ((System.Numerics.BigInteger)stepDen * 10000)) : 0;

    /// <summary>
    /// A note value as a small fraction: <c>1/12</c> may reach the step as a binary fraction of a double (the expression evaluator divides in floating point),
    /// so the nearest fraction with a denominator up to 1024 is taken when it is within 1e-9; null when there is none.
    /// </summary>
    /// <param name="n">The numerator.</param>
    /// <param name="d">The denominator (positive).</param>
    /// <returns>The fraction or null.</returns>
    public static (long Num, long Den)? NoteValue(System.Numerics.BigInteger n, System.Numerics.BigInteger d)
    {
        if (n.Sign <= 0 || d.Sign <= 0) return null;
        if (d <= 1024 && n <= 1_000_000) return ((long)n, (long)d);
        // continued fraction: the convergents p/q of n/d, until q passes 1024
        System.Numerics.BigInteger p0 = 0, q0 = 1, p1 = 1, q1 = 0, a = n, b = d;
        (long, long)? best = null;
        while (b != 0)
        {
            System.Numerics.BigInteger t = System.Numerics.BigInteger.Divide(a, b);
            (p0, p1) = (p1, (t * p1) + p0);
            (q0, q1) = (q1, (t * q1) + q0);
            (a, b) = (b, a - (t * b));
            if (q1 > 1024) break;
            if (System.Numerics.BigInteger.Abs((p1 * d) - (n * q1)) * 1_000_000_000 <= q1 * d) best = ((long)p1, (long)q1);
        }

        return best;
    }

    /// <summary>
    /// The swing of a note at <paramref name="at"/> (micro-beats) on a grid of <paramref name="stepNum"/>/<paramref name="stepDen"/>: the note belongs to the grid
    /// point it is nearest to, when it is within a quarter of a step of it (a humanized or played note), and moves by the swing of that step; a note further away
    /// stays where it is. Exact (whole-number arithmetic), so a grid of 1/12 works as well as one of 1/16. JavaScript twin: <c>noteSwing</c> in web/lib/swing.mjs.
    /// </summary>
    /// <param name="at">The start of the note.</param>
    /// <param name="stepNum">The step length times <paramref name="stepDen"/>.</param>
    /// <param name="stepDen">The denominator.</param>
    /// <param name="hundredths">The amount.</param>
    /// <returns>How much later the note starts.</returns>
    public static long NoteOffset(long at, long stepNum, long stepDen, int hundredths)
    {
        System.Numerics.BigInteger scaled = (System.Numerics.BigInteger)at * stepDen, num = stepNum;
        System.Numerics.BigInteger k = System.Numerics.BigInteger.Divide((2 * scaled) + num, 2 * num);
        if ((2 * scaled) + num < 0 && ((2 * scaled) + num) % (2 * num) != 0) k -= 1;   // floor for a note before the start
        System.Numerics.BigInteger deviation = System.Numerics.BigInteger.Abs(scaled - (k * num));
        return 4 * deviation > num ? 0 : OffsetOf(stepNum, stepDen, (long)k, hundredths);
    }
}
