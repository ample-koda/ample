using System.Globalization;
using System.Numerics;
using Ample.Language;

namespace Ample.Audio.Engine;

/// <summary>
/// The random curves of the <c>curve</c> block: <c>random(rate, low, high, seed=7)</c> (sample and hold: a new random value every <c>rate</c>, held until
/// the next) and <c>walk(rate, low, high, step, seed=7)</c> (a wandering value: every <c>rate</c> it moves by at most <c>step</c> either way, kept between
/// low and high). <c>rate</c> is a number of bars (decimals allowed, 0.25 is a beat) or seconds (<c>0.5s</c>), like the positions of <c>auto</c>; low, high and step are
/// whole numbers in the unit of the curve. The seed is required: every value is one addressed draw of <see cref="NoteRandom"/>, so the same text always gives
/// the same curve, here and in the browser (web/lib/random-curves.mjs). The values run from the start of the song to bar 257, at most <see cref="MaxPoints"/>
/// of them; random writes two points per value (the draw and the last sample it holds), so a curve has at most twice that many points.
/// </summary>
public static class RandomCurves
{
    /// <summary>The most values (draws) a random curve may have; random(...) writes two points per value.</summary>
    public const int MaxPoints = 8192;

    /// <summary>Gets a value indicating whether the text is a random curve expression.</summary>
    /// <param name="text">The text of the curve.</param>
    /// <returns>True for random(...) and walk(...).</returns>
    public static bool Is(string text)
    {
        string t = text.Trim();
        return (t.StartsWith("random(", StringComparison.Ordinal) || t.StartsWith("walk(", StringComparison.Ordinal)) && t.EndsWith(')');
    }

    /// <summary>The points (sample, value) of a random curve, in order of sample.</summary>
    /// <param name="text">The text, for example random(0.5, 200, 800, seed=7).</param>
    /// <param name="samplesPerBar">The samples of one bar.</param>
    /// <param name="sampleRate">The sample rate.</param>
    /// <returns>The points.</returns>
    /// <exception cref="Ample.Core.Abstractions.AmpleException">AMP5371 when the text is malformed.</exception>
    public static IReadOnlyList<(long Sample, int Value)> Points(string text, int samplesPerBar, int sampleRate)
    {
        string t = text.Trim();
        bool walk = t.StartsWith("walk(", StringComparison.Ordinal);
        string[] parts = t[(walk ? 5 : 7)..^1].Split(',', StringSplitOptions.TrimEntries);
        int numbers = walk ? 4 : 3;
        if (parts.Length != numbers + 1 || !parts[numbers].StartsWith("seed=", StringComparison.Ordinal)) throw Bad(text, walk);
        string rateText = parts[0];
        bool seconds = rateText.EndsWith('s') || rateText.EndsWith('S');
        if (seconds) rateText = rateText[..^1].Trim();
        if (!double.TryParse(rateText, NumberStyles.Float, CultureInfo.InvariantCulture, out double rate) || !(rate > 0)) throw Bad(text, walk);
        int[] n = new int[numbers - 1];
        for (int i = 0; i < n.Length; i++) if (!int.TryParse(parts[i + 1], NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture, out n[i])) throw Bad(text, walk);
        int low = n[0], high = n[1], step = walk ? n[2] : 0;
        bool seeded = BigInteger.TryParse(parts[numbers][5..], NumberStyles.None, CultureInfo.InvariantCulture, out BigInteger seed);
        if (low > high || step < 0 || !seeded || seed > 9007199254740991L) throw Bad(text, walk);
        double interval = seconds ? rate * sampleRate : rate * samplesPerBar;
        long every = (long)Math.Round(interval);
        long end = 256L * samplesPerBar;
        if (every < 1 || (end / every) + 1 > MaxPoints) throw new Ample.Core.Abstractions.AmpleException("AMP5371", $"The curve '{text}' would have more than {MaxPoints} values: use a longer rate.");
        ulong key = NoteRandom.Explicit(seed);
        List<(long Sample, int Value)> points = [];
        int value = (int)(low + (((long)high - low) / 2));   // in long: high - low can pass int.MaxValue (the JS twin works in doubles)
        for (long k = 0; k * every <= end; k++)
        {
            if (walk)
            {
                if (k > 0) value = (int)Math.Clamp(value + NoteRandom.Step(key, "curve.walk", k, (2L * step) + 1) - step, low, high);
                points.Add((k * every, value));
            }
            else
            {
                value = (int)(low + NoteRandom.Step(key, "curve.random", k, (long)high - low + 1));
                points.Add((k * every, value));
                if (every > 1) points.Add(((k + 1) * every - 1, value));   // held until the sample before the next draw
            }
        }

        return points;
    }

    private static Ample.Core.Abstractions.AmpleException Bad(string text, bool walk) => new("AMP5371", walk
        ? $"The curve '{text}' must look like walk(0.5, 200, 800, 40, seed=7): a rate in bars (or seconds like 0.5s), a low, a high, the biggest step and a seed."
        : $"The curve '{text}' must look like random(0.5, 200, 800, seed=7): a rate in bars (or seconds like 0.5s), a low, a high and a seed.");
}
