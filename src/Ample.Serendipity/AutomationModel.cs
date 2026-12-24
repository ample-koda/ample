using System.Globalization;
using System.Text.RegularExpressions;
using Ample.Language;

namespace Ample.Serendipity;

/// <summary>A point of an automation curve: a bar (1 first, may have decimals), a value and the way the curve goes from it to the next point.</summary>
/// <param name="Bar">The bar.</param>
/// <param name="Value">The value.</param>
/// <param name="Shape">The shape words after the value (<c>exp 40</c>, <c>sine 4</c>), empty for a straight line.</param>
public sealed record AutoPoint(double Bar, double Value, string Shape = "");

/// <summary>The range of an automatable parameter.</summary>
/// <param name="Min">The lowest value.</param>
/// <param name="Max">The highest value.</param>
/// <param name="Unit">The unit (dB, Hz, %…).</param>
/// <param name="Log">Whether the value axis is logarithmic (a cutoff).</param>
/// <param name="Decimals">The decimals a value of its curve can have in the song (a clip bend: 2). Dragging sets whole values; the ones that are not touched stay.</param>
public sealed record AutoRange(double Min, double Max, string Unit, bool Log = false, int Decimals = 0);

/// <summary>
/// The pure part of the automation editor (plan/native-studio-gaps.md I5, the twin of <c>web/lib/automation-model.mjs</c>): the automatable parameters, reading and
/// writing <c>auto(bar:value, …)</c>, the starting points of a plain value, the value at a bar, adding a point in the widest gap and the window a preview plays.
/// </summary>
public static partial class AutomationModel
{
    /// <summary>
    /// The parameters that had a curve before the templates said which ones can (<see cref="Targets"/>): what <see cref="RangeOf"/> gives when the template is not at hand. A part of
    /// the web's <c>AUTOMATABLE</c>, with the ranges of the templates (<c>MixerFaderKnobTests.Every_range_of_the_native_map_is_the_web_maps_and_agrees_with_its_template</c>).
    /// </summary>
    public static readonly IReadOnlyDictionary<string, IReadOnlyDictionary<string, AutoRange>> Automatable = new Dictionary<string, IReadOnlyDictionary<string, AutoRange>>(StringComparer.Ordinal)
    {
        ["volume"] = Map(("gain", new AutoRange(-60, 48, "dB")), ("fader", new AutoRange(0, 100, "%"))),
        ["bus"] = Map(("gain", new AutoRange(-60, 48, "dB")), ("fader", new AutoRange(0, 100, "%"))),
        ["mixer"] = Map(("fader", new AutoRange(0, 100, "%"))),
        ["pan"] = Map(("pan", new AutoRange(-32, 32, string.Empty))),
        ["filter"] = Map(("cutoff", new AutoRange(20, 20000, "Hz", true)), ("resonance", new AutoRange(0, 100, "%"))),
        ["compressor"] = Map(("threshold", new AutoRange(-60, 0, "dB"))),
        ["delay"] = Map(("mix", new AutoRange(0, 100, "%"))),
        ["reverb"] = Map(("mix", new AutoRange(0, 100, "%"))),
        ["chorus"] = Map(("mix", new AutoRange(0, 100, "%"))),
        ["flanger"] = Map(("mix", new AutoRange(0, 100, "%"))),
        ["phaser"] = Map(("mix", new AutoRange(0, 100, "%"))),
        ["bitcrusher"] = Map(("mix", new AutoRange(0, 100, "%"))),
        ["pitch"] = Map(("semitones", new AutoRange(-24, 24, "st"))),
        ["delay-llama"] = Map(("vowel", new AutoRange(0, 100, "%")), ("voice", new AutoRange(0, 100, "%")), ("mouth", new AutoRange(0, 100, "%"))),
        ["midi-clip"] = Map(("bend", new AutoRange(-100, 100, "%", Decimals: 2))),
    };

    /// <summary>The parameters of a block type that can get a curve, as its template says (<see cref="CurveTargets"/>).</summary>
    /// <param name="template">The template, or null.</param>
    /// <returns>The parameters; those that are read at each note come last.</returns>
    public static IReadOnlyList<CurveTarget> Targets(TemplateSpec? template) => CurveTargets.Of(template);

    /// <summary>The range of a parameter for a block with these values: a pitch curve with a range set is in percent of that range.</summary>
    /// <param name="type">The block type.</param>
    /// <param name="name">The parameter.</param>
    /// <param name="values">The block's parameters as written.</param>
    /// <param name="template">The template of the block: it says which parameters follow a curve. Without it only the first ones are known.</param>
    public static AutoRange? RangeOf(string type, string name, IReadOnlyDictionary<string, string>? values = null, TemplateSpec? template = null)
    {
        AutoRange? range = template is not null
            ? CurveTargets.Find(template, name) is { } target ? new AutoRange(target.Min, target.Max, target.Unit, target.Log, CurveTargets.Decimals) : null
            : Automatable.GetValueOrDefault(type ?? string.Empty)?.GetValueOrDefault(name ?? string.Empty);
        if (range is null) return null;
        if (type == "pitch" && name == "semitones" && values?.TryGetValue("range", out string? r) == true
            && Ample.Language.Decibels.Hundredths(r, 0) > 0)
        {
            return new AutoRange(-100, 100, "%");
        }

        return range;
    }

    /// <summary>True for a value that is a curve or a shape over time (auto, lfo, env, fadein, fadeout).</summary>
    /// <param name="text">The value.</param>
    public static bool IsAutomation(string? text) => AnyShape().IsMatch(text ?? string.Empty);

    /// <summary>The points of an auto(…) text sorted by bar, or null when it is something else or a point cannot be placed on the bars (seconds).</summary>
    /// <param name="text">The value.</param>
    /// <param name="decimals">The decimals a value can have (<see cref="AutoRange.Decimals"/>).</param>
    public static IReadOnlyList<AutoPoint>? Parse(string? text, int decimals = 0)
    {
        Match m = AutoText().Match(text ?? string.Empty);
        if (!m.Success) return null;
        List<AutoPoint> points = [];
        foreach (string part in m.Groups[1].Value.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
        {
            Match pm = PointText().Match(part);
            if (!pm.Success) return null;
            if (!double.TryParse(pm.Groups[1].Value, NumberStyles.Float, CultureInfo.InvariantCulture, out double bar) || bar < 1) return null;
            if (Value(pm.Groups[2].Value, decimals) is not { } value) return null;
            string shape = string.Join(' ', pm.Groups[3].Value.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries));
            if (shape.Length > 0 && !Ample.Audio.Engine.AutomationShapes.TryParse(shape, out _, out _)) return null;
            points.Add(new AutoPoint(bar, value, shape == "linear" ? string.Empty : shape));
        }

        return points.Count == 0 ? null : [.. points.OrderBy(p => p.Bar)];
    }

    // a whole number the engine can keep; with decimals a number in the steps the engine reads
    private static double? Value(string text, int decimals)
    {
        if (int.TryParse(text, NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture, out int whole)) return whole;
        const NumberStyles styles = NumberStyles.AllowLeadingSign | NumberStyles.AllowDecimalPoint;
        if (decimals <= 0 || !decimal.TryParse(text, styles, CultureInfo.InvariantCulture, out decimal fine) || Math.Abs(fine) >= 1_000_000) return null;
        return (double)Math.Round(fine, decimals, MidpointRounding.AwayFromZero) + 0.0;   // never -0
    }

    /// <summary>True for an auto(…) curve the editor cannot show: it must be edited as text, never replaced by a flat line.</summary>
    /// <param name="text">The value.</param>
    /// <param name="decimals">The decimals a value can have.</param>
    public static bool Unreadable(string? text, int decimals = 0) => AutoStart().IsMatch(text ?? string.Empty) && Parse(text, decimals) is null;

    /// <summary>Writes points back: one per bar position (a later point on the same place wins), a bar to at most 4 decimals.</summary>
    /// <param name="points">The points.</param>
    public static string Format(IEnumerable<AutoPoint> points)
    {
        SortedDictionary<double, AutoPoint> byBar = [];
        foreach (AutoPoint p in points ?? []) byBar[Math.Max(1, WebRounding.HalfUp(p.Bar, 4))] = p;
        return "auto(" + string.Join(", ", byBar.Select(kv => kv.Key.ToString("0.####", CultureInfo.InvariantCulture) + ":" + kv.Value.Value.ToString("0.##", CultureInfo.InvariantCulture)
            + (kv.Value.Shape.Length > 0 ? " " + kv.Value.Shape : string.Empty))) + ")";
    }

    /// <summary>The starting points of a parameter that is a plain value: its leading number, with the decimals a point can hold, from bar 1 to the last shown bar.</summary>
    /// <param name="valueText">The value as written.</param>
    /// <param name="fallback">The value when it is no number.</param>
    /// <param name="bars">The bars shown.</param>
    /// <param name="decimals">The decimals a value can have (<see cref="AutoRange.Decimals"/>).</param>
    public static IReadOnlyList<AutoPoint> StartingPoints(string? valueText, double fallback, int bars, int decimals = 0)
    {
        double v = double.TryParse(LeadingNumber().Match(valueText ?? string.Empty).Groups[1].Value, NumberStyles.Float, CultureInfo.InvariantCulture, out double n)
            && double.IsFinite(n) ? n : fallback;
        double value = decimals > 0 ? WebRounding.HalfUp(v, decimals) : WebRounding.HalfUp(v);
        return [new AutoPoint(1, value), new AutoPoint(Math.Max(2, bars), value)];
    }

    /// <summary>The value of a curve at a bar: straight lines between the points (in the log domain on a log axis), the first value before and the last after.</summary>
    /// <param name="points">The points.</param>
    /// <param name="bar">The bar.</param>
    /// <param name="log">Whether the axis is logarithmic.</param>
    public static double? ValueAt(IReadOnlyList<AutoPoint> points, double bar, bool log = false)
    {
        if (points is null || points.Count == 0) return null;
        List<AutoPoint> list = [.. points.OrderBy(p => p.Bar)];
        if (bar <= list[0].Bar) return list[0].Value;
        if (bar >= list[^1].Bar) return list[^1].Value;
        int i = 0;
        while (list[i + 1].Bar <= bar) i++;
        AutoPoint a = list[i], b = list[i + 1];
        if (a.Shape.Length > 0)
        {
            // a shaped segment: straight lines between the points the shape is written out as (the engine joins them in the value, not in the log)
            IReadOnlyList<(double Bar, double Value)> path = SegmentPath(list, i);
            int k = 0;
            while (k + 2 < path.Count && path[k + 1].Bar <= bar) k++;
            double g = (bar - path[k].Bar) / Math.Max(1e-9, path[k + 1].Bar - path[k].Bar);
            return path[k].Value + ((path[k + 1].Value - path[k].Value) * Math.Clamp(g, 0, 1));
        }

        double f = (bar - a.Bar) / Math.Max(1e-9, b.Bar - a.Bar);
        if (log && a.Value > 0 && b.Value > 0) return Math.Exp(Math.Log(a.Value) + ((Math.Log(b.Value) - Math.Log(a.Value)) * f));
        return a.Value + ((b.Value - a.Value) * f);
    }

    /// <summary>A point added in the middle of the widest gap (whole bars), on the line; null when every bar has a point.</summary>
    /// <param name="points">The points.</param>
    /// <param name="bars">The bars shown.</param>
    public static AutoPoint? InWidestGap(IReadOnlyList<AutoPoint> points, int bars)
    {
        ArgumentNullException.ThrowIfNull(points);
        List<AutoPoint> sorted = [.. points.OrderBy(p => p.Bar)];
        AutoPoint? best = null;
        double bestGap = 0;
        for (int i = 0; i < sorted.Count; i++)
        {
            double next = i + 1 < sorted.Count ? sorted[i + 1].Bar : bars + 1;
            double gap = next - sorted[i].Bar;
            if (gap >= 2 && gap > bestGap)
            {
                bestGap = gap;
                best = new AutoPoint(sorted[i].Bar + Math.Floor(gap / 2), sorted[i].Value);
            }
        }

        return best;
    }

    /// <summary>The points with one moved; a point that lands on another's bar replaces it (a drag), so every bar keeps one point.</summary>
    /// <param name="points">The points.</param>
    /// <param name="index">The point moved.</param>
    /// <param name="moved">Its new place and value.</param>
    public static IReadOnlyList<AutoPoint> Move(IReadOnlyList<AutoPoint> points, int index, AutoPoint moved)
    {
        ArgumentNullException.ThrowIfNull(points);
        ArgumentNullException.ThrowIfNull(moved);
        if (moved.Shape.Length == 0 && index >= 0 && index < points.Count) moved = moved with { Shape = points[index].Shape };   // a move keeps the way to the next point
        List<AutoPoint> rest = [.. points.Where((p, i) => i != index && p.Bar != moved.Bar)];
        rest.Add(moved);
        return [.. rest.OrderBy(p => p.Bar)];
    }

    /// <summary>The points of one segment as the engine joins them: the two ends and, for a shaped segment, the points the shape is written out as (in thousandths of a bar).</summary>
    /// <param name="points">The points in order of bar.</param>
    /// <param name="index">The point the segment starts at.</param>
    /// <returns>The bar and value of every point of the segment.</returns>
    public static IReadOnlyList<(double Bar, double Value)> SegmentPath(IReadOnlyList<AutoPoint> points, int index)
    {
        ArgumentNullException.ThrowIfNull(points);
        AutoPoint a = points[index], b = points[index + 1];
        List<(double Bar, double Value)> path = [(a.Bar, a.Value)];
        if (a.Shape.Length > 0 && Ample.Audio.Engine.AutomationShapes.TryParse(a.Shape, out Ample.Audio.Engine.SegmentShape shape, out _))
        {
            // the engine works a shape out in whole numbers: in hundredths when a value has decimals
            int scale = a.Value == Math.Floor(a.Value) && b.Value == Math.Floor(b.Value) ? 1 : 100;
            (long from, long to) = ((long)WebRounding.HalfUp(a.Bar * 1000), (long)WebRounding.HalfUp(b.Bar * 1000));
            (int start, int end) = ((int)WebRounding.HalfUp(a.Value * scale), (int)WebRounding.HalfUp(b.Value * scale));
            foreach ((long sample, int value) in Ample.Audio.Engine.AutomationShapes.Expand(from, start, to, end, shape))
            {
                path.Add((sample / 1000.0, value / (double)scale));
            }
        }

        path.Add((b.Bar, b.Value));
        return path;
    }

    /// <summary>The whole curve as it is drawn: every point and, in a shaped segment, the points the shape is written out as (for the lanes that draw a curve).</summary>
    /// <param name="points">The points in order of bar.</param>
    /// <returns>The bar and value of every point to join with straight lines.</returns>
    public static IReadOnlyList<(double Bar, double Value)> DrawnPath(IReadOnlyList<AutoPoint> points)
    {
        ArgumentNullException.ThrowIfNull(points);
        if (points.Count == 0) return [];
        List<(double Bar, double Value)> path = [(points[0].Bar, points[0].Value)];
        for (int i = 0; i + 1 < points.Count; i++) path.AddRange(SegmentPath(points, i).Skip(1));
        return path;
    }

    /// <summary>The points with the shape of one segment set (the words after the value, empty for a straight line).</summary>
    /// <param name="points">The points.</param>
    /// <param name="index">The point the segment starts at.</param>
    /// <param name="shape">The shape words.</param>
    /// <returns>The new points; the same list when the words are not a shape.</returns>
    public static IReadOnlyList<AutoPoint> WithShape(IReadOnlyList<AutoPoint> points, int index, string shape)
    {
        ArgumentNullException.ThrowIfNull(points);
        string words = string.Join(' ', (shape ?? string.Empty).Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries));
        if (index < 0 || index >= points.Count || !Ample.Audio.Engine.AutomationShapes.TryParse(words, out Ample.Audio.Engine.SegmentShape parsed, out _)) return points;
        return [.. points.Select((p, i) => i == index ? p with { Shape = parsed.IsLinear ? string.Empty : words } : p)];
    }

    /// <summary>The tension (-100 to 100) at which an exponential or S segment is at a share of the way at a fraction of its length: what a drag of the curve sets.</summary>
    /// <param name="kind">exp or s.</param>
    /// <param name="fraction">Where along the segment the curve is held, 0 to 1.</param>
    /// <param name="share">How far between the two values the curve is there, 0 to 1.</param>
    /// <returns>The tension.</returns>
    public static int TensionFor(string kind, double fraction, double share)
    {
        int x = (int)WebRounding.HalfUp(Math.Clamp(fraction, 0.02, 0.98) * 65536), target = (int)WebRounding.HalfUp(Math.Clamp(share, 0, 1) * 65536);
        int Share(int t) => kind == "s" ? Ample.Audio.Engine.AutomationShapes.SCurve(x, t) : Ample.Audio.Engine.AutomationShapes.Exp(x, t);
        int best = 0;
        long bestError = long.MaxValue;
        for (int t = -100; t <= 100; t++)
        {
            long error = Math.Abs((long)Share(t) - target);
            if (error < bestError) { bestError = error; best = t; }
        }

        return best;
    }

    /// <summary>
    /// A value as a gesture writes it: whole numbers on a wide range, and on a small one (a Q, a ratio, 0 to 1) the decimals the engine reads, so that a curve is no staircase.
    /// </summary>
    /// <param name="value">The value.</param>
    /// <param name="range">The range.</param>
    /// <returns>The value inside the range.</returns>
    public static double Rounded(double value, AutoRange range)
    {
        ArgumentNullException.ThrowIfNull(range);
        double span = range.Max - range.Min;
        double steps = range.Decimals == 0 || span >= 200 ? 1 : range.Decimals == 1 || span >= 20 ? 10 : 100;
        return Math.Clamp(WebRounding.HalfUp(value * steps) / steps, Math.Ceiling(range.Min * steps) / steps, Math.Floor(range.Max * steps) / steps);
    }

    /// <summary>The value on a range for a place from 0 (bottom) to 1 (top), inside the range and rounded as a gesture is (<see cref="Rounded"/>).</summary>
    /// <param name="range">The range.</param>
    /// <param name="part">The place.</param>
    public static double ValueOfPart(AutoRange range, double part)
    {
        ArgumentNullException.ThrowIfNull(range);
        double n = Math.Clamp(part, 0, 1);
        double v = range.Log && range.Min > 0 ? range.Min * Math.Pow(range.Max / range.Min, n) : range.Min + (n * (range.Max - range.Min));
        return Rounded(Math.Clamp(v, range.Min, range.Max), range);
    }

    /// <summary>The place (0 bottom, 1 top) of a value on a range.</summary>
    /// <param name="range">The range.</param>
    /// <param name="value">The value.</param>
    public static double PartOfValue(AutoRange range, double value)
    {
        ArgumentNullException.ThrowIfNull(range);
        double v = Math.Clamp(value, range.Min, range.Max);
        return range.Log && range.Min > 0 ? Math.Log(v / range.Min) / Math.Log(range.Max / range.Min) : (v - range.Min) / Math.Max(1e-9, range.Max - range.Min);
    }

    /// <summary>The window of bars a preview plays around a bar: <paramref name="size"/> bars centred on it, inside 1 to the song's bars when they are known.</summary>
    /// <param name="center">The bar.</param>
    /// <param name="total">The bars of the song, 0 when unknown.</param>
    /// <param name="size">The bars of the window.</param>
    public static (int First, int Bars) PreviewWindow(double center, int total, int size = 8)
    {
        int bars = total > 0 ? Math.Max(1, Math.Min(size, total)) : Math.Max(1, size);
        int first = (int)WebRounding.HalfUp(center - (bars / 2.0));
        if (total > 0) first = Math.Min(first, total - bars + 1);
        return (Math.Max(1, first), bars);
    }

    private static Dictionary<string, AutoRange> Map(params (string Name, AutoRange Range)[] entries) => entries.ToDictionary(e => e.Name, e => e.Range, StringComparer.Ordinal);

    [GeneratedRegex(@"^\s*(auto|lfo|env|fadein|fadeout)\(", RegexOptions.None, matchTimeoutMilliseconds: 1000)]
    private static partial Regex AnyShape();

    [GeneratedRegex(@"^\s*auto\(", RegexOptions.None, matchTimeoutMilliseconds: 1000)]
    private static partial Regex AutoStart();

    [GeneratedRegex(@"^\s*""?\s*([+-]?(?:\d+(?:\.\d*)?|\.\d+)(?:[eE][+-]?\d+)?)", RegexOptions.None, matchTimeoutMilliseconds: 1000)]
    private static partial Regex LeadingNumber();

    [GeneratedRegex(@"^\s*auto\((.*)\)\s*\z", RegexOptions.Singleline, matchTimeoutMilliseconds: 1000)]
    private static partial Regex AutoText();

    [GeneratedRegex(
        @"^(\d+(?:\.\d+)?)\s*:\s*([+-]?(?:\d+(?:\.\d+)?|\.\d+))\s*(?:dB|Hz|%)?(?:\s+((?:linear|hold|exp|s|sine|square|saw|pulse|stairs)\b[^,]*))?\z",
        RegexOptions.IgnoreCase, matchTimeoutMilliseconds: 1000)]
    private static partial Regex PointText();
}
