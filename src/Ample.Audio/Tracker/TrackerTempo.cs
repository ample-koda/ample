using System.Globalization;
using System.Numerics;
using Ample.Tracker;

namespace Ample.Audio.Tracker;

/// <summary>
/// The tempo of a module next to that of a song: what bpm its first row has, and the factor that gives it another one. All in whole numbers (tempos in ten-thousandths, percent
/// in hundredths), so that both languages find the same fraction. The twin is <c>web/lib/tracker-host/tempo.mjs</c>.
/// </summary>
public static class TrackerTempo
{
    /// <summary>Ten-thousandths in one bpm.</summary>
    public const int Unit = 10_000;

    /// <summary>The bpm of a row as a fraction: how many quarter notes a minute has at this speed and tempo.</summary>
    /// <param name="mode">How the module counts.</param>
    /// <param name="tempo">The tempo of the row, in ten-thousandths.</param>
    /// <param name="speed">The ticks of the row.</param>
    /// <param name="rowsPerBeat">The rows of a beat.</param>
    /// <returns>Bpm in ten-thousandths, as a numerator and a denominator.</returns>
    public static (BigInteger Numerator, BigInteger Denominator) Bpm(TempoMode mode, int tempo, int speed, int rowsPerBeat)
    {
        long rows = Math.Max(1L, rowsPerBeat) * Math.Max(1, speed);
        return mode switch
        {
            TempoMode.Modern => (tempo, 1),
            TempoMode.Alternative => (60 * (BigInteger)tempo, rows),
            _ => (24 * (BigInteger)tempo, rows),
        };
    }

    /// <summary>A bpm as a number to show: at most two decimals.</summary>
    /// <param name="numerator">The part above the line, in ten-thousandths.</param>
    /// <param name="denominator">The part below the line.</param>
    /// <returns>The text.</returns>
    public static string Show(BigInteger numerator, BigInteger denominator)
    {
        BigInteger half = denominator * 100;                                   // hundredths, half up
        long hundredths = (long)(((2 * numerator) + half) / (2 * half));
        string whole = (hundredths / 100).ToString(CultureInfo.InvariantCulture);
        return hundredths % 100 == 0 ? whole : whole + "." + (hundredths % 100).ToString("00", CultureInfo.InvariantCulture).TrimEnd('0');
    }

    /// <summary>The fraction as the core takes it: in lowest terms, and when a part is over 2^31 - 1 the nearest one inside it (the last step of its continued fraction that fits).</summary>
    /// <param name="numerator">The part above the line, 1 or more.</param>
    /// <param name="denominator">The part below the line, 1 or more.</param>
    /// <returns>The fraction.</returns>
    public static Rational Fit(BigInteger numerator, BigInteger denominator)
    {
        ArgumentOutOfRangeException.ThrowIfLessThan(numerator, BigInteger.One);
        ArgumentOutOfRangeException.ThrowIfLessThan(denominator, BigInteger.One);
        BigInteger most = int.MaxValue, common = BigInteger.GreatestCommonDivisor(numerator, denominator);
        BigInteger a = numerator / common, b = denominator / common;
        if (a <= most && b <= most) return new Rational((long)a, (long)b);
        BigInteger h = 1, k = 0, before = 0, under = 1;   // this step and the one before it
        while (b != 0)
        {
            BigInteger part = a / b, nextH = (part * h) + before, nextK = (part * k) + under;
            if (nextH > most || nextK > most) break;
            (before, h, under, k) = (h, nextH, k, nextK);
            (a, b) = (b, a % b);
        }

        return h < 1 || k < 1 ? Rational.One : new Rational((long)h, (long)k);
    }

    /// <summary>Whether a factor is one that the core takes: a quarter to four times.</summary>
    /// <param name="numerator">The part above the line.</param>
    /// <param name="denominator">The part below the line.</param>
    /// <returns>True when it is.</returns>
    public static bool InRange(BigInteger numerator, BigInteger denominator) => 4 * numerator >= denominator && numerator <= 4 * denominator;
}
