namespace Ample.Serendipity.Tests;

/// <summary>
/// Whether a sound is the same as another one, for a plugin that may never make the same sound twice (voices out of tune, noise). By program (one start of the plugin), round and sample
/// (interleaved stereo). Two kinds of bounds: one from the spread of the sound itself, and fixed ones that no spread moves.
/// </summary>
internal static class SoundComparison
{
    /// <summary>The rounds at the begin of a program that are left out: smoothing begins at another place in a plugin that just started.</summary>
    public const int Settled = 2;

    /// <summary>The most decibel a band, and the whole sound, may differ in the mean, however wide the sound spreads.</summary>
    public const double BandBound = 1.5, WholeBound = 0.75;

    /// <summary>The most decibel the bound from the spread may be for the whole sound: above it the sound differs too much from itself to be judged. In one band it can be wide
    /// without harm (a note with voices that beat): the fixed bound decides there.</summary>
    public const double SpreadBound = 5;

    /// <summary>The most decibel a moment may lie outside of what the wanted rounds have at that moment: a gap, or a sound at another time.</summary>
    public const double MomentBound = 12;

    private const int Rate = 44100, Window = 256;   // 6 ms
    private const double Quiet = 40;   // what is so many decibel below the loudest is not judged by the fixed bounds
    private static readonly double[] Bands = [63, 125, 250, 500, 1000, 2000, 4000, 8000, 16000];
    private static readonly string[] Sides = ["the left", "the right", "the difference of left and right"];

    /// <summary>How far two sounds are apart, as a share of the second.</summary>
    /// <param name="sound">The sound.</param>
    /// <param name="wanted">What it has to be.</param>
    /// <returns>0 when they are the same; infinity for another length or a sample that is no number.</returns>
    public static double Off(float[] sound, float[] wanted)
    {
        if (sound.Length != wanted.Length || !Array.TrueForAll(sound, float.IsFinite) || !Array.TrueForAll(wanted, float.IsFinite)) return double.PositiveInfinity;
        double apart = 0, whole = 1e-9;
        for (int i = 0; i < sound.Length; i++)
        {
            apart += Math.Pow(sound[i] - wanted[i], 2);
            whole += Math.Pow(wanted[i], 2);
        }

        return Math.Sqrt(apart / whole);
    }

    /// <summary>Compares sample by sample, for a plugin that repeats itself.</summary>
    /// <param name="wanted">The rounds of one program.</param>
    /// <param name="sound">The rounds that are judged.</param>
    /// <returns>What is wrong (null: nothing) and a line with the numbers; no line when the wanted rounds are not the same.</returns>
    public static (string? Wrong, string? Line) Exactly(float[][] wanted, float[][] sound)
    {
        if (Broken([wanted], [sound]) is { } broken) return (broken, broken);
        double itself = wanted[Settled..].Max(s => Off(s, wanted[Settled]));
        if (itself >= 0.001) return (null, null);
        double off = new[] { wanted[Settled], wanted[0] }.Min(own => sound[Settled..].Max(s => Off(s, own)));
        string line = FormattableString.Invariant($"sample by sample, {off:0.#####} apart, {itself:0.#####} from itself");
        return (off > 0.005 ? line : null, line);
    }

    /// <summary>Compares the mean levels and the course over time, for a plugin that does not repeat itself.</summary>
    /// <param name="wanted">The rounds of each program.</param>
    /// <param name="sound">The rounds that are judged.</param>
    /// <returns>What is wrong (null: nothing) and a line with the numbers.</returns>
    public static (string? Wrong, string Line) ByLevels(IReadOnlyList<float[][]> wanted, IReadOnlyList<float[][]> sound)
    {
        if (Broken(wanted, sound) is { } broken) return (broken, broken);
        double[][][] settled = [.. wanted.Select(p => p[Settled..].Select(Levels).ToArray())], after = [.. sound.Select(p => p[Settled..].Select(Levels).ToArray())];
        // one that is made again at a jump begins as a plugin that just started, so its first round counts as well
        double[][][] first = [.. wanted.Select(p => new[] { Levels(p[0]) })];
        double[] rounds = [.. settled[0][0].Select((_, band) => settled.Average(p => Mean([.. p.Select(l => l[band])]).Error))];
        (string? wrong, double most, string line) = new[] { Means(settled, after, rounds), Means(first, after, rounds) }.MinBy(m => (m.Wrong is null ? 0 : 1, m.Most));
        (double moment, string when) = Moments(wanted, sound);
        line += FormattableString.Invariant($"; worst moment {moment:0.#} dB {when}");
        if (moment > MomentBound) wrong = (wrong is null ? string.Empty : wrong + "; ") + FormattableString.Invariant($"{moment:0.#} dB {when}");
        return (wrong, line);
    }

    private static string? Broken(IReadOnlyList<float[][]> wanted, IReadOnlyList<float[][]> sound)
    {
        float[][] all = [.. wanted.Concat(sound).SelectMany(p => p)];
        if (all.Any(s => !Array.TrueForAll(s, float.IsFinite))) return "a sample is no number";
        if (all.Any(s => s.Length != all[0].Length)) return "a round has another length";
        return all.Any(s => s.Max(Math.Abs) <= 0.001) ? "a round has no sound" : null;
    }

    // The bound from the spread: seven times the error of such a mean, and a tenth of a decibel. The error is that between the starts and that between the rounds of one start: a
    // plugin can be the same in one of the two (Delay Lama starts the same every time, OB-Xf starts with its voices a little out of tune)
    private static (string? Wrong, double Most, string Line) Means(double[][][] own, double[][][] after, double[] rounds)
    {
        double most = 0, widest = 0, furthest = 0, loudest = own.Max(p => p.Max(l => l.Take(rounds.Length - 1).Max()));
        string where = "no band", far = "no band";
        for (int band = 0; band < rounds.Length; band++)
        {
            (double mean, double error) = Mean([.. own.Select(p => p.Average(l => l[band]))]);
            (double other, double its) = Mean([.. after.Select(p => p.Average(l => l[band]))]);
            double off = Math.Abs(mean - other), limit = (7 * Math.Sqrt((error * error) + (its * its) + (2 * rounds[band] * rounds[band]))) + 0.1;
            bool whole = band == rounds.Length - 1;
            string name = whole ? "the whole sound" : FormattableString.Invariant($"{Bands[band % Bands.Length]} Hz of {Sides[band / Bands.Length]}");
            if (off / limit > most) (most, where) = (off / limit, FormattableString.Invariant($"{name} with {off:0.##} dB (limit {limit:0.##})"));
            if (!whole && Math.Max(mean, other) < loudest - Quiet) continue;
            double part = off / (whole ? WholeBound : BandBound);
            if (part > furthest) (furthest, far) = (part, FormattableString.Invariant($"{name} with {off:0.##} dB"));
            if (whole) widest = limit;
        }

        string? wrong = most > 1 ? where
            : furthest > 1 ? far + " is over the fixed bound"
            : widest > SpreadBound ? FormattableString.Invariant($"the whole sound differs too much from itself to be judged (limit {widest:0.##} dB)")
            : null;
        return (wrong, Math.Max(most, furthest), $"by its mean levels, {where} is nearest to the limit of its spread, {far} to the fixed bound");
    }

    // the level of each moment against the lowest and the highest that the wanted rounds have at that moment
    private static (double Most, string When) Moments(IReadOnlyList<float[][]> wanted, IReadOnlyList<float[][]> sound)
    {
        double[][] own = [.. wanted.SelectMany(p => p).Select(Course)], after = [.. sound.SelectMany(p => p[Settled..]).Select(Course)];
        double loudest = own.Max(c => c.Max()), most = 0;
        string when = "outside";
        for (int at = 0; at < own[0].Length; at++)
        {
            double low = own.Min(c => c[at]), high = own.Max(c => c[at]), lowest = after.Min(c => c[at]), highest = after.Max(c => c[at]);
            if (low > loudest - Quiet && low - lowest > most) (most, when) = (low - lowest, FormattableString.Invariant($"too soft at {1000.0 * at * Window / Rate:0} ms"));
            if (highest > loudest - Quiet && highest - high > most) (most, when) = (highest - high, FormattableString.Invariant($"too loud at {1000.0 * at * Window / Rate:0} ms"));
        }

        return (most, when);
    }

    private static double[] Course(float[] sound) =>
        [.. Enumerable.Range(0, sound.Length / (2 * Window)).Select(w => Level(sound.AsSpan(2 * Window * w, 2 * Window)))];

    private static double Level(ReadOnlySpan<float> samples)
    {
        double sum = 0;
        foreach (float sample in samples) sum += sample * sample;
        return Math.Max(-90, 10 * Math.Log10((sum / samples.Length) + 1e-12));
    }

    private static (double Mean, double Error) Mean(double[] values)
    {
        double mean = values.Average();
        return (mean, Math.Sqrt(values.Sum(v => (v - mean) * (v - mean)) / (values.Length - 1) / values.Length));
    }

    // the level in decibel of the left, the right and what differs between them, in every band of an octave; the last one is the whole sound
    private static double[] Levels(float[] sound)
    {
        List<double> levels = [];
        foreach ((double left, double right) in new[] { (1.0, 0.0), (0.0, 1.0), (0.5, -0.5) })
        {
            foreach (double band in Bands)
            {
                double w = 2 * Math.PI * band / Rate, alpha = Math.Sin(w) / 2.8, a0 = 1 + alpha;
                double a1 = -2 * Math.Cos(w) / a0, a2 = (1 - alpha) / a0, b0 = alpha / a0;
                double x1 = 0, x2 = 0, y1 = 0, y2 = 0, sum = 0;
                for (int i = 0; i + 1 < sound.Length; i += 2)
                {
                    double x = (left * sound[i]) + (right * sound[i + 1]), y = (b0 * (x - x2)) - (a1 * y1) - (a2 * y2);
                    (x2, x1, y2, y1) = (x1, x, y1, y);
                    sum += y * y;
                }

                levels.Add(Math.Max(-70, 10 * Math.Log10((sum / (sound.Length / 2)) + 1e-12)));
            }
        }

        levels.Add(Level(sound));
        return [.. levels];
    }
}
