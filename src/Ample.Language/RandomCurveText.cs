using System.Globalization;
using System.Numerics;

namespace Ample.Language;

/// <summary>
/// The written form of a random curve, one reader for the build and the checks: <c>random(rate, low, high, seed=7)</c> and <c>walk(rate, low, high, step, seed=7)</c>.
/// JavaScript twin: <c>randomCurvePoints</c> in web/lib/random-curves.mjs.
/// </summary>
/// <param name="Walk">True for walk(...), false for random(...).</param>
/// <param name="Rate">The time between two values, in bars or seconds.</param>
/// <param name="Seconds">Whether <paramref name="Rate"/> is in seconds.</param>
/// <param name="Low">The lowest value.</param>
/// <param name="High">The highest value.</param>
/// <param name="Step">The biggest step of a walk; 0 for random.</param>
/// <param name="Seed">The seed.</param>
public sealed record RandomCurveText(bool Walk, double Rate, bool Seconds, int Low, int High, int Step, BigInteger Seed)
{
    /// <summary>The most values a random curve may have, counted to bar 257: the build refuses a curve with more (AMP5371).</summary>
    public const int MaxValues = 8192;

    /// <summary>
    /// How many values the build counts for the curve on the clock of a song: up to bar 257, with every step as long as the first one. A rate in bars is then short or
    /// long as the bar the curve starts in. A sample rate rounds the first step to a frame, so a number within a few of <see cref="MaxValues"/> may go either way.
    /// </summary>
    /// <param name="clock">The clock, from the bar the curve starts in.</param>
    /// <returns>The number of values.</returns>
    public double ValuesOn(SongClock clock)
    {
        ArgumentNullException.ThrowIfNull(clock);
        return clock.BarStart(257) / (Seconds ? Rate * clock.Rate : clock.FrameAt(1 + Rate));
    }

    /// <summary>Whether the text is called as a random curve (random(...) or walk(...)); it can still be malformed.</summary>
    /// <param name="text">The text.</param>
    public static bool Is(string text)
    {
        ArgumentNullException.ThrowIfNull(text);
        string t = text.Trim();
        return (t.StartsWith("random(", StringComparison.Ordinal) || t.StartsWith("walk(", StringComparison.Ordinal)) && t.EndsWith(')');
    }

    /// <summary>Reads the text.</summary>
    /// <param name="text">The text.</param>
    /// <returns>The curve, or null when it is not one or is malformed.</returns>
    public static RandomCurveText? Read(string text)
    {
        if (!Is(text)) return null;
        string t = text.Trim();
        bool walk = t.StartsWith("walk(", StringComparison.Ordinal);
        string[] parts = t[(walk ? 5 : 7)..^1].Split(',', StringSplitOptions.TrimEntries);
        int numbers = walk ? 4 : 3;
        if (parts.Length != numbers + 1 || !parts[numbers].StartsWith("seed=", StringComparison.Ordinal)) return null;
        string rateText = parts[0];
        bool seconds = rateText.EndsWith('s') || rateText.EndsWith('S');
        if (seconds) rateText = rateText[..^1].Trim();
        if (!double.TryParse(rateText, NumberStyles.Float, CultureInfo.InvariantCulture, out double rate) || !(rate > 0)) return null;
        int[] n = new int[numbers - 1];
        for (int i = 0; i < n.Length; i++)
        {
            if (!int.TryParse(parts[i + 1], NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture, out n[i])) return null;
        }

        int step = walk ? n[2] : 0;
        bool seeded = BigInteger.TryParse(parts[numbers][5..], NumberStyles.None, CultureInfo.InvariantCulture, out BigInteger seed);
        return n[0] > n[1] || step < 0 || !seeded || seed > 9007199254740991L ? null : new RandomCurveText(walk, rate, seconds, n[0], n[1], step, seed);
    }
}
