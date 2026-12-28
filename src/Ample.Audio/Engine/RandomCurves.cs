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
    public const int MaxPoints = RandomCurveText.MaxValues;

    /// <summary>Gets a value indicating whether the text is a random curve expression.</summary>
    /// <param name="text">The text of the curve.</param>
    /// <returns>True for random(...) and walk(...).</returns>
    public static bool Is(string text)
    {
        return RandomCurveText.Is(text);
    }

    /// <summary>The points (sample, value) of a random curve, in order of sample.</summary>
    /// <param name="text">The text, for example random(0.5, 200, 800, seed=7).</param>
    /// <param name="samplesPerBar">The samples of one bar.</param>
    /// <param name="sampleRate">The sample rate.</param>
    /// <returns>The points.</returns>
    /// <exception cref="Ample.Core.Abstractions.AmpleException">AMP5371 when the text is malformed.</exception>
    public static IReadOnlyList<(long Sample, int Value)> Points(string text, int samplesPerBar, int sampleRate) => Points(text, (rate, seconds) =>
    {
        long every = (long)Math.Round(seconds ? rate * sampleRate : rate * samplesPerBar);
        return (k => k * every, 256L * samplesPerBar);
    });

    /// <summary>The points of a <c>random(...)</c> or <c>walk(...)</c> in a song with later tempos or meters: the same draws, each at its own place in the bars.</summary>
    /// <param name="text">The text.</param>
    /// <param name="clock">The clock of the song, from the bar the curve starts in.</param>
    /// <returns>The points in song samples, rising.</returns>
    public static IReadOnlyList<(long Sample, int Value)> Points(string text, Ample.Language.SongClock clock)
    {
        ArgumentNullException.ThrowIfNull(clock);
        return Points(text, (rate, seconds) => (k => (long)Math.Round(seconds ? k * rate * clock.Rate : clock.FrameAt(1 + (k * rate))), clock.BarStart(257)));
    }

    // the draws; the grid says where draw k lies and where the last one may lie, from the rate as written
    private static List<(long Sample, int Value)> Points(string text, Func<double, bool, (Func<long, long> Place, long End)> grid)
    {
        ArgumentNullException.ThrowIfNull(text);
        if (RandomCurveText.Read(text) is not { } read) throw Bad(text, text.TrimStart().StartsWith("walk(", StringComparison.Ordinal));
        (bool walk, double rate, bool seconds, int low, int high, int step, BigInteger seed) = read;
        (Func<long, long> place, long end) = grid(rate, seconds);
        long every = place(1);
        if (every < 1 || (end / every) + 1 > MaxPoints) throw new Ample.Core.Abstractions.AmpleException("AMP5371", $"The curve '{text}' would have more than {MaxPoints} values: use a longer rate.");
        ulong key = NoteRandom.Explicit(seed);
        List<(long Sample, int Value)> points = [];
        int value = (int)(low + (((long)high - low) / 2));   // in long: high - low can pass int.MaxValue (the JS twin works in doubles)
        for (long k = 0; k < MaxPoints && place(k) <= end; k++)
        {
            if (walk)
            {
                if (k > 0) value = (int)Math.Clamp(value + NoteRandom.Step(key, "curve.walk", k, (2L * step) + 1) - step, low, high);
                points.Add((place(k), value));
            }
            else
            {
                value = (int)(low + NoteRandom.Step(key, "curve.random", k, (long)high - low + 1));
                points.Add((place(k), value));
                if (place(k + 1) > place(k) + 1) points.Add((place(k + 1) - 1, value));   // held until the sample before the next draw
            }
        }

        return points;
    }

    private static Ample.Core.Abstractions.AmpleException Bad(string text, bool walk) => new("AMP5371", walk
        ? $"The curve '{text}' must look like walk(0.5, 200, 800, 40, seed=7): a rate in bars (or seconds like 0.5s), a low, a high, the biggest step and a seed."
        : $"The curve '{text}' must look like random(0.5, 200, 800, seed=7): a rate in bars (or seconds like 0.5s), a low, a high and a seed.");
}
