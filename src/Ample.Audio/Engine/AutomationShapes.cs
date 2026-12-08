using System.Globalization;

namespace Ample.Audio.Engine;

/// <summary>
/// The way a segment of <c>auto(...)</c> goes from its point to the next (plan ID13): written after the value of the point it starts at,
/// <c>auto(1:0 exp 40, 3:100 hold, 4:20 s, 5:80 sine 4, 7:0 pulse 4 25)</c>. No word is a straight line (<c>linear</c> says so). The shape of the last point has no segment and is ignored.
/// </summary>
/// <param name="Kind">linear, hold, exp, s, sine, square, saw, pulse or stairs.</param>
/// <param name="Count">The repeats of a repeating shape (1 to 256), the steps of stairs (2 to 256).</param>
/// <param name="Amount">The tension of exp and s in percent (-100 to 100), the width of pulse in percent (1 to 99).</param>
public sealed record SegmentShape(string Kind, int Count, int Amount)
{
    /// <summary>The straight line.</summary>
    public static readonly SegmentShape Linear = new("linear", 1, 0);

    /// <summary>Gets a value indicating whether this is the straight line (what a point without a word gets).</summary>
    public bool IsLinear => Kind == "linear";
}

/// <summary>
/// Reads and expands the segment shapes. A shape is turned into extra points between the two points of its segment, so every reader that joins points by straight lines
/// (the engine, the live twin, the browser twin) follows it without knowing about it. All arithmetic is integer (16 bit fixed point), so a shape gives the same samples on every
/// machine and in the browser (the twin is web/lib/automation-shapes.mjs; the vectors in web/lib/test/automation-shapes.test.mjs pin both).
/// </summary>
public static class AutomationShapes
{
    private const int One = 65536;
    private const int MaxExtraPoints = 200000;
    private static readonly string[] Words = ["linear", "hold", "exp", "s", "sine", "square", "saw", "pulse", "stairs"];

    /// <summary>Splits the text after a colon into the value and the shape words (the value of <c>2:-6.5 dB exp 40</c> is <c>-6.5 dB</c>).</summary>
    /// <param name="text">The text after the colon.</param>
    /// <param name="value">The value text.</param>
    /// <param name="shape">The shape words, or an empty string.</param>
    public static void Split(string text, out string value, out string shape)
    {
        string[] tokens = text.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries);
        int at = Array.FindIndex(tokens, t => Words.Contains(t, StringComparer.Ordinal));
        value = string.Join(' ', at < 0 ? tokens : tokens[..at]);
        shape = at < 0 ? string.Empty : string.Join(' ', tokens[at..]);
    }

    private static (int N, string? Problem) Read(string[] t, int index, int fallback, int min, int max, string what, string words)
    {
        if (index >= t.Length) return (fallback, null);
        string text = t[index].TrimEnd('%');
        return int.TryParse(text, NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture, out int n) && n >= min && n <= max
            ? (n, null)
            : (0, $"The {what} of '{words}' must be a whole number from {min} to {max}.");
    }

    /// <summary>Reads the shape words of a point.</summary>
    /// <param name="words">The words (<c>exp 40</c>, <c>pulse 4 25</c>), empty for a straight line.</param>
    /// <param name="shape">The shape.</param>
    /// <param name="error">What is wrong, when it is not a shape.</param>
    /// <returns>True when read.</returns>
    public static bool TryParse(string words, out SegmentShape shape, out string error)
    {
        shape = SegmentShape.Linear;
        error = string.Empty;
        string[] t = words.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries);
        if (t.Length == 0) return true;
        string failure = string.Empty;
        int Number(int index, int fallback, int min, int max, string what, out bool ok)
        {
            (int n, string? problem) = Read(t, index, fallback, min, max, what, words);
            ok = problem is null;
            if (problem is not null) failure = problem;
            return n;
        }

        bool good;
        switch (t[0])
        {
            case "linear" or "hold":
                if (t.Length > 1) { error = $"'{t[0]}' takes nothing after it ('{words}')."; return false; }
                shape = t[0] == "hold" ? new SegmentShape("hold", 1, 0) : SegmentShape.Linear;
                return true;
            case "exp" or "s":
                if (t.Length > 2) { error = $"'{t[0]}' takes one tension at most ('{words}')."; return false; }
                int tension = Number(1, t[0] == "exp" ? 50 : 0, -100, 100, "tension", out good);
                shape = new SegmentShape(t[0], 1, tension);
                error = failure;
                return good;
            case "sine" or "saw" or "square":
                if (t.Length > 2) { error = $"'{t[0]}' takes a count only ('{words}')."; return false; }
                int count = Number(1, 1, 1, 256, "count", out good);
                shape = new SegmentShape(t[0], count, 0);
                error = failure;
                return good;
            case "pulse":
                if (t.Length > 3) { error = $"'pulse' takes a count and a width ('{words}')."; return false; }
                int pulses = Number(1, 1, 1, 256, "count", out good);
                if (!good) { error = failure; return false; }
                int width = Number(2, 25, 1, 99, "width", out good);
                shape = new SegmentShape("pulse", pulses, width);
                error = failure;
                return good;
            case "stairs":
                if (t.Length > 2) { error = $"'stairs' takes a number of steps only ('{words}')."; return false; }
                int steps = Number(1, 4, 2, 256, "steps", out good);
                shape = new SegmentShape("stairs", steps, 0);
                error = failure;
                return good;
            default:
                error = $"'{t[0]}' is not a segment shape (linear, hold, exp, s, sine, square, saw, pulse, stairs).";
                return false;
        }
    }

    /// <summary>The points that go between the two points of a segment so that straight lines between all of them follow the shape.</summary>
    /// <param name="from">The sample of the first point.</param>
    /// <param name="fromValue">Its value.</param>
    /// <param name="to">The sample of the next point.</param>
    /// <param name="toValue">Its value.</param>
    /// <param name="shape">The shape of the segment.</param>
    /// <returns>The extra points in order, strictly between the two samples.</returns>
    public static List<(long Sample, int Value)> Expand(long from, int fromValue, long to, int toValue, SegmentShape shape)
    {
        List<(long Sample, int Value)> list = [];
        long span = to - from;
        if (shape.IsLinear || span < 2 || fromValue == toValue) return list;
        int At(int share) => fromValue + (int)(((long)(toValue - fromValue) * share) / One);
        long Time(long numerator, long denominator) => from + (span * numerator / denominator);
        void Add(long sample, int value)
        {
            if (sample <= from || sample >= to) return;
            if (list.Count > 0 && sample <= list[^1].Sample) return;
            list.Add((sample, value));
        }

        // a step: the value holds up to the sample before and changes at the sample
        void Step(long sample, int value)
        {
            if (sample - 1 > from) Add(sample - 1, list.Count > 0 ? list[^1].Value : fromValue);
            Add(sample, value);
        }

        switch (shape.Kind)
        {
            case "hold":
                Add(to - 1, fromValue);
                break;
            case "exp":
            case "s":
                const int steps = 64;
                for (int k = 1; k < steps; k++) Add(Time(k, steps), At(shape.Kind == "exp" ? Exp(k * One / steps, shape.Amount) : SCurve(k * One / steps, shape.Amount)));
                break;
            case "sine":
                int perCycle = 32;
                long total = (long)shape.Count * perCycle;
                for (long k = 1; k < total; k++)
                {
                    int phase = (int)(k % perCycle * One / perCycle);
                    Add(Time(k, total), At(SineShape(phase)));
                }

                if (total > 0) Add(to - 1, fromValue);
                break;
            case "saw":
                for (int c = 0; c < shape.Count; c++)
                {
                    if (c > 0) Step(Time(c, shape.Count), fromValue);
                    Add(Time(c + 1, shape.Count) - 1, toValue);
                }

                break;
            case "square" or "pulse":
                int lowShare = shape.Kind == "square" ? 50 : 100 - shape.Amount;
                for (int c = 0; c < shape.Count; c++)
                {
                    if (c > 0) Step(Time(c, shape.Count), fromValue);
                    Step(Time((c * 100L) + lowShare, shape.Count * 100L), toValue);
                }

                Add(to - 1, toValue);
                break;
            case "stairs":
                for (int k = 1; k < shape.Count; k++) Step(Time(k, shape.Count), At((int)((long)k * One / (shape.Count - 1))));
                Add(to - 1, toValue);
                break;
        }

        if (list.Count > MaxExtraPoints) throw new Ample.Core.Abstractions.AmpleException("AMP5371", "A segment shape makes too many points.");
        return list;
    }

    /// <summary>The share (0 to 65536) of the way an exponential segment has gone at a position (0 to 65536): a positive tension starts slowly, a negative one quickly, 0 is straight.</summary>
    /// <param name="x">The position.</param>
    /// <param name="tension">The tension in percent, -100 to 100.</param>
    /// <returns>The share.</returns>
    public static int Exp(int x, int tension) => Bias(x, Math.Clamp((int)((100L - tension) * One / 200), 655, 64881));

    /// <summary>The share of an S-curve: slow at both ends, fast in the middle; a positive tension steepens the middle, a negative one flattens it towards a straight line.</summary>
    /// <param name="x">The position, 0 to 65536.</param>
    /// <param name="tension">The tension in percent, -100 to 100.</param>
    /// <returns>The share.</returns>
    public static int SCurve(int x, int tension)
    {
        int permille = tension <= 0 ? 350 + (-tension * 150 / 100) : 350 - (tension * 330 / 100);
        int b = permille * One / 1000;
        return x < One / 2 ? Bias(2 * x, b) / 2 : One - (Bias(2 * (One - x), b) / 2);
    }

    // Schlick's bias: x / ((1 / b - 2) * (1 - x) + 1); b = 0.5 is the straight line
    private static int Bias(int x, int b)
    {
        long k = ((long)One * One / b) - (2L * One);
        long denominator = ((k * (One - x)) / One) + One;
        return (int)Math.Clamp((long)x * One / denominator, 0, One);
    }

    // the share of a sine-like cycle at a phase: up to the top at the middle of the cycle and back (a smooth step each way)
    private static int SineShape(int phase)
    {
        int u = phase < One / 2 ? 2 * phase : 2 * (One - phase);
        long smooth = ((long)u * u / One) * ((3L * One) - (2L * u)) / One;
        return (int)Math.Clamp(smooth, 0, One);
    }
}
