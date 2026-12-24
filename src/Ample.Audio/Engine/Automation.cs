using System.Globalization;

namespace Ample.Audio.Engine;

/// <summary>
/// A value that changes over the song, written as <c>auto(bar:value, bar:value, ...)</c> (bars are whole numbers, values whole numbers). Between two points the value
/// moves in a straight line, before the first point it is the first value and after the last point the last value. All arithmetic is integer. Used by the blocks that
/// say so (the volume block's gain, in dB, is the first one; plan X06).
/// </summary>
public static class Automation
{
    /// <summary>Gets a value indicating whether the text is an automation expression.</summary>
    public static bool Is(string text) =>
        Ample.Language.NoteCatalog.CurveFunctions.Any(f => text.TrimStart().StartsWith(f + "(", StringComparison.Ordinal))
        || Fades.Is(text) || ControlBinding.Is(text);

    /// <summary>
    /// Reads the points of an expression as sample positions: <c>auto(31.5s:-6, 5.5:0, 9:-60)</c> may write a point in seconds (<c>12s</c>) or in bars with decimals
    /// (<c>5.5</c> is half way through bar 5); a whole bar is as before. <c>lfo</c> and <c>env</c> are the bar-based ones.
    /// </summary>
    public static IReadOnlyList<(long Sample, int Value)> ParseSamples(string text, int samplesPerBar, int sampleRate, int scale = 1)
    {
        string t = text.Trim();
        if (ControlBinding.Is(t)) return [.. ControlBinding.Points(t).Select(p => (p.Sample, p.Value * scale))];   // a control: the points were worked out from the song by the engine
        if (t.StartsWith("auto(", StringComparison.Ordinal) && t.EndsWith(')') && !Fades.Is(t))
        {
            List<(long Sample, int Value, SegmentShape Shape)> timed = [];
            if (!Ample.Language.AutoPoints.TrySplit(t, true, out List<(string Position, string Value)> parts)) throw Bad(text);
            foreach ((string rawPosition, string rawValue) in parts)
            {
                AutomationShapes.Split(rawValue, out string valueText, out string shapeWords);
                if (!AutomationShapes.TryParse(shapeWords, out SegmentShape shape, out string shapeError))
                {
                    throw new Ample.Core.Abstractions.AmpleException("AMP5371", $"The automation '{text}': {shapeError}");
                }
                string position = rawPosition.Trim();
                bool seconds = position.EndsWith('s') || position.EndsWith('S');
                if (seconds) position = position[..^1].Trim();
                if (!double.TryParse(position, NumberStyles.Float, CultureInfo.InvariantCulture, out double at) || at < 0 || (!seconds && at < 1)
                    || !Point(valueText, scale, out int value))
                {
                    throw Bad(text);
                }

                timed.Add((seconds ? (long)Math.Round(at * sampleRate) : (long)Math.Round((at - 1) * samplesPerBar), value, shape));
            }

            if (timed.Count == 0) throw Bad(text);
            List<(long Sample, int Value, SegmentShape Shape)> sorted = [.. timed.OrderBy(p => p.Sample)];
            List<(long Sample, int Value)> result = [];
            for (int i = 0; i < sorted.Count; i++)
            {
                result.Add((sorted[i].Sample, sorted[i].Value));
                // the shape of a point is the way to the next one: extra points between them, none for a straight line (the text as before)
                if (i + 1 < sorted.Count && !sorted[i].Shape.IsLinear)
                {
                    result.AddRange(AutomationShapes.Expand(sorted[i].Sample, sorted[i].Value, sorted[i + 1].Sample, sorted[i + 1].Value, sorted[i].Shape));
                }
            }

            return result;
        }

        return [.. Parse(text, scale).Select(p => ((long)(p.Bar - 1) * samplesPerBar, p.Value))];
    }

    /// <summary>A gain per sample from points at sample positions (see <see cref="ParseSamples"/>): the values are joined by straight lines.</summary>
    public static int[] CurveAt(IReadOnlyList<(long Sample, int Value)> points, int firstBar, int samplesPerBar, int length, Func<int, int> gainOf) =>
        CurveFrom(points, (long)(firstBar - 1) * samplesPerBar, length, gainOf);

    /// <summary>The same curve read from the sample <paramref name="start"/> on (counted from bar 1): the values of those samples of the whole curve.</summary>
    public static int[] CurveFrom(IReadOnlyList<(long Sample, int Value)> points, long start, int length, Func<int, int> gainOf)
    {
        int[] gains = [.. points.Select(p => gainOf(p.Value))];
        int[] curve = new int[length];
        int segment = 0;
        for (int i = 0; i < length; i++)
        {
            long absolute = start + i;
            while (segment + 1 < points.Count && absolute >= points[segment + 1].Sample)
            {
                segment++;
            }

            if (absolute < points[0].Sample || segment + 1 >= points.Count)
            {
                curve[i] = absolute < points[0].Sample ? gains[0] : gains[^1];
                continue;
            }

            long from = points[segment].Sample, to = points[segment + 1].Sample;
            curve[i] = (int)(gains[segment] + ((gains[segment + 1] - (long)gains[segment]) * (absolute - from) / Math.Max(1, to - from)));
        }

        return curve;
    }

    /// <summary>
    /// Gets a value indicating whether the text is an <c>auto(...)</c> with a segment shape (<see cref="AutomationShapes"/>): the readers that join whole bars
    /// must use <see cref="ParseSamples"/> for it.
    /// </summary>
    /// <param name="text">The text.</param>
    /// <returns>True when a point has a shape other than a straight line.</returns>
    public static bool HasShapes(string text)
    {
        string t = text.Trim();
        if (!t.StartsWith("auto(", StringComparison.Ordinal) || !t.EndsWith(')')) return false;
        foreach (string part in t[5..^1].Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
        {
            int colon = part.IndexOf(':', StringComparison.Ordinal);
            if (colon <= 0) continue;
            AutomationShapes.Split(part[(colon + 1)..], out _, out string words);
            if (words.Length > 0 && !(AutomationShapes.TryParse(words, out SegmentShape shape, out _) && shape.IsLinear)) return true;
        }

        return false;
    }

    /// <summary>Reads the points (bar, value) of an expression, in order of bar.</summary>
    /// <exception cref="Ample.Core.Abstractions.AmpleException">AMP5371 when the expression is malformed.</exception>
    public static IReadOnlyList<(int Bar, int Value)> Parse(string text, int scale = 1)
    {
        string t = text.Trim();
        // a fade is not a list of points: the parameters that take one (a volume gain, an effect mix) read it with Fades; here it is refused with the sentence that says where it works
        if (Fades.Is(t)) { Fades.Parse(t); throw new Ample.Core.Abstractions.AmpleException("AMP5371", $"The automation '{text}' is a fade, and fadein and fadeout work on a volume gain and on an effect mix only."); }
        if (t.StartsWith("lfo(", StringComparison.Ordinal) && t.EndsWith(')'))
        {
            return Lfo(text, t, scale);
        }

        if (t.StartsWith("env(", StringComparison.Ordinal) && t.EndsWith(')'))
        {
            return Envelope(text, t, scale);
        }

        if (!t.StartsWith("auto(", StringComparison.Ordinal) || !t.EndsWith(')'))
        {
            throw Bad(text);
        }

        List<(int Bar, int Value)> points = [];
        if (!Ample.Language.AutoPoints.TrySplit(t, true, out List<(string Position, string Value)> parts)) throw Bad(text);
        foreach ((string barText, string valueText) in parts)
        {
            AutomationShapes.Split(valueText, out string pointValue, out _);   // a shape is read by ParseSamples; the whole-bar reader takes the points
            if (!int.TryParse(barText, NumberStyles.None, CultureInfo.InvariantCulture, out int bar) || bar < 1 || !Point(pointValue, scale, out int value))
            {
                throw Bad(text);
            }

            points.Add((bar, value));
        }

        return points.Count == 0 ? throw Bad(text) : [.. points.OrderBy(p => p.Bar)];
    }

    /// <summary>
    /// A Q15 gain per sample from points in dB: the gains of the points are joined by straight lines (so a fade never clicks). The block starts at bar <paramref name="firstBar"/>.
    /// </summary>
    public static int[] GainCurve(IReadOnlyList<(int Bar, int Value)> points, int firstBar, int samplesPerBar, int length, int minDb, int maxDb) =>
        Curve(points, firstBar, samplesPerBar, length, value => FixedAudio.GainFromDbWide(Math.Clamp(value, minDb, maxDb)));

    /// <summary>A Q15 gain per sample from points whose values <paramref name="gainOf"/> turns into a gain: the gains of the points are joined by straight lines.</summary>
    public static int[] Curve(IReadOnlyList<(int Bar, int Value)> points, int firstBar, int samplesPerBar, int length, Func<int, int> gainOf)
    {
        int[] gains = [.. points.Select(p => gainOf(p.Value))];
        int[] curve = new int[length];
        int segment = 0;
        for (int i = 0; i < length; i++)
        {
            long absolute = ((long)(firstBar - 1) * samplesPerBar) + i;
            while (segment + 1 < points.Count && absolute >= (long)(points[segment + 1].Bar - 1) * samplesPerBar)
            {
                segment++;
            }

            if (absolute < (long)(points[0].Bar - 1) * samplesPerBar || segment + 1 >= points.Count)
            {
                curve[i] = absolute < (long)(points[0].Bar - 1) * samplesPerBar ? gains[0] : gains[^1];
                continue;
            }

            long from = (long)(points[segment].Bar - 1) * samplesPerBar, to = (long)(points[segment + 1].Bar - 1) * samplesPerBar;
            curve[i] = (int)(gains[segment] + ((gains[segment + 1] - (long)gains[segment]) * (absolute - from) / Math.Max(1, to - from)));
        }

        return curve;
    }

    // env(start, rise, hold, fall, low, high): an envelope that starts at bar `start` at `low`, rises over `rise` bars to `high`, holds for `hold` bars and falls over `fall` bars back to `low`
    private static List<(int Bar, int Value)> Envelope(string text, string t, int scale)
    {
        string[] parts = t[4..^1].Split(',', StringSplitOptions.TrimEntries);
        int[] n = new int[6];
        if (parts.Length != 6 || parts.Select((x, i) => i < 4
                ? int.TryParse(x, NumberStyles.None, CultureInfo.InvariantCulture, out n[i])
                : Point(x, scale, out n[i])).Any(ok => !ok)
            || n[0] < 1 || n[1] < 1 || n[2] < 0 || n[3] < 1)
        {
            throw new Ample.Core.Abstractions.AmpleException("AMP5371", $"The automation '{text}' must look like env(1, 2, 4, 2, -40, 0): the start bar, the bars to rise, the bars to hold, the bars to fall (at least 1 each, hold may be 0), the low and the high value.");
        }

        int rise = n[0] + n[1], hold = rise + n[2], fall = hold + n[3];
        List<(int Bar, int Value)> points = [(n[0], n[4]), (rise, n[5])];
        if (hold > rise)
        {
            points.Add((hold, n[5]));
        }

        points.Add((fall, n[4]));
        return points;
    }

    // lfo(period, low, high): a triangle between low and high with a period of an even number of bars, written out as points up to bar 257
    private static List<(int Bar, int Value)> Lfo(string text, string t, int scale)
    {
        string[] parts = t[4..^1].Split(',', StringSplitOptions.TrimEntries);
        if (parts.Length != 3 || !int.TryParse(parts[0], NumberStyles.None, CultureInfo.InvariantCulture, out int period) || period < 2 || period % 2 != 0
            || !Point(parts[1], scale, out int low)
            || !Point(parts[2], scale, out int high))
        {
            throw new Ample.Core.Abstractions.AmpleException("AMP5371", $"The automation '{text}' must look like lfo(4, -12, 0): a period of an even number of bars, a low and a high value.");
        }

        List<(int Bar, int Value)> points = [];
        for (int bar = 1, n = 0; bar <= 257; bar += period / 2, n++)
        {
            points.Add((bar, n % 2 == 0 ? low : high));
        }

        return points;
    }

    /// <summary>
    /// Whether a value of a curve is written with a decimal point (<c>auto(1:-33.33, 2:0)</c>, <c>lfo(4, -0.5, 0.5)</c>); a bar with decimals is no such value.
    /// A reader that joined whole numbers before asks this, so a curve of whole numbers keeps its arithmetic and its samples. JavaScript twin: a text that
    /// <c>panPoints</c> does not read as whole numbers.
    /// </summary>
    /// <param name="text">The curve.</param>
    /// <returns>True when a value has a decimal point.</returns>
    public static bool HasDecimalValues(string text)
    {
        string t = text.Trim();
        if (ControlBinding.Is(t) || !t.EndsWith(')')) return false;
        if (Ample.Language.AutoPoints.TrySplit(t, true, out List<(string Position, string Value)> points))
        {
            foreach ((_, string written) in points)
            {
                AutomationShapes.Split(written, out string value, out _);
                if (value.Contains('.', StringComparison.Ordinal)) return true;
            }

            return false;
        }

        // the first number of an lfo and the first four of an env count bars
        int bars = t.StartsWith("lfo(", StringComparison.Ordinal) ? 1 : t.StartsWith("env(", StringComparison.Ordinal) ? 4 : -1;
        return bars > 0 && t[4..^1].Split(',').Skip(bars).Any(v => v.Contains('.', StringComparison.Ordinal));
    }

    /// <summary>
    /// A curve in hundredths. Points that are all whole numbers are joined in whole numbers first (the arithmetic from before decimals were read), so such a
    /// curve gives the same samples as it always did.
    /// </summary>
    public static int[] CurveCenti(string text, int samplesPerBar, int sampleRate, int firstBar, int length, int min, int max)
    {
        IReadOnlyList<(long Sample, int Value)> points = ParseSamples(text, samplesPerBar, sampleRate, 100);
        if (points.Any(p => p.Value % 100 != 0)) return CurveAt(points, firstBar, samplesPerBar, length, v => Math.Clamp(v, min * 100, max * 100));
        IReadOnlyList<(long Sample, int Value)> whole = [.. points.Select(p => (p.Sample, p.Value / 100))];
        return [.. CurveAt(whole, firstBar, samplesPerBar, length, v => Math.Clamp(v, min, max)).Select(v => v * 100)];
    }

    // one value of a point: a whole number, or with a scale of 100 a level in decibels with decimals
    private static bool Point(string text, int scale, out int value)
    {
        string number = text.Replace("dB", string.Empty, StringComparison.Ordinal).Trim();
        if (scale == 1) return int.TryParse(number, NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture, out value);
        bool ok = decimal.TryParse(number, NumberStyles.AllowLeadingSign | NumberStyles.AllowDecimalPoint, CultureInfo.InvariantCulture, out decimal level) && Math.Abs(level) < 1000000m;
        value = ok ? (int)Math.Round(level * scale, MidpointRounding.AwayFromZero) : 0;
        return ok;
    }

    private static Ample.Core.Abstractions.AmpleException Bad(string text) => new("AMP5371", $"The automation '{text}' must look like auto(1:-60, 5:0, 33:0) (a bar, a colon and a whole number per point).");
}
