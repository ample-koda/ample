using System.Globalization;
using System.Text.RegularExpressions;

namespace Ample.Stairway;

/// <summary>A point of an automation curve: a bar (1 first, may have decimals) and a whole value.</summary>
/// <param name="Bar">The bar.</param>
/// <param name="Value">The value.</param>
public sealed record AutoPoint(double Bar, int Value);

/// <summary>The range of an automatable parameter.</summary>
/// <param name="Min">The lowest value.</param>
/// <param name="Max">The highest value.</param>
/// <param name="Unit">The unit (dB, Hz, %…).</param>
/// <param name="Log">Whether the value axis is logarithmic (a cutoff).</param>
public sealed record AutoRange(double Min, double Max, string Unit, bool Log = false);

/// <summary>
/// The pure part of the automation editor (plan/native-studio-gaps.md I5, the twin of <c>web/lib/automation-model.mjs</c>): the automatable parameters, reading and
/// writing <c>auto(bar:value, …)</c>, the starting points of a plain value, the value at a bar, adding a point in the widest gap and the window a preview plays.
/// </summary>
public static partial class AutomationModel
{
    /// <summary>The automatable parameters by block type.</summary>
    public static readonly IReadOnlyDictionary<string, IReadOnlyDictionary<string, AutoRange>> Automatable = new Dictionary<string, IReadOnlyDictionary<string, AutoRange>>(StringComparer.Ordinal)
    {
        ["volume"] = Map(("gain", new AutoRange(-60, 48, "dB"))),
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
        ["midi-clip"] = Map(("bend", new AutoRange(-100, 100, "%"))),
    };

    /// <summary>The range of a parameter for a block with these values: a pitch curve with a range set is in percent of that range.</summary>
    /// <param name="type">The block type.</param>
    /// <param name="name">The parameter.</param>
    /// <param name="values">The block's parameters as written.</param>
    public static AutoRange? RangeOf(string type, string name, IReadOnlyDictionary<string, string>? values = null)
    {
        if (!Automatable.TryGetValue(type ?? string.Empty, out IReadOnlyDictionary<string, AutoRange>? names) || !names.TryGetValue(name ?? string.Empty, out AutoRange? range)) return null;
        if (type == "pitch" && name == "semitones" && values?.TryGetValue("range", out string? r) == true
            && double.TryParse(r.Trim().Trim('"'), NumberStyles.Float, CultureInfo.InvariantCulture, out double span) && span > 0)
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
    public static IReadOnlyList<AutoPoint>? Parse(string? text)
    {
        Match m = AutoText().Match(text ?? string.Empty);
        if (!m.Success) return null;
        List<AutoPoint> points = [];
        foreach (string part in m.Groups[1].Value.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
        {
            Match pm = PointText().Match(part);
            if (!pm.Success) return null;
            if (!double.TryParse(pm.Groups[1].Value, NumberStyles.Float, CultureInfo.InvariantCulture, out double bar) || bar < 1) return null;
            if (!int.TryParse(pm.Groups[2].Value, NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture, out int value)) return null;
            points.Add(new AutoPoint(bar, value));
        }

        return points.Count == 0 ? null : [.. points.OrderBy(p => p.Bar)];
    }

    /// <summary>True for an auto(…) curve the editor cannot show: it must be edited as text, never replaced by a flat line.</summary>
    /// <param name="text">The value.</param>
    public static bool Unreadable(string? text) => AutoStart().IsMatch(text ?? string.Empty) && Parse(text) is null;

    /// <summary>Writes points back: one per bar position (a later point on the same place wins), a bar to at most 4 decimals.</summary>
    /// <param name="points">The points.</param>
    public static string Format(IEnumerable<AutoPoint> points)
    {
        SortedDictionary<double, int> byBar = [];
        foreach (AutoPoint p in points ?? []) byBar[Math.Max(1, Math.Round(p.Bar * 10000) / 10000)] = p.Value;
        return "auto(" + string.Join(", ", byBar.Select(kv => kv.Key.ToString("0.####", CultureInfo.InvariantCulture) + ":" + kv.Value.ToString(CultureInfo.InvariantCulture))) + ")";
    }

    /// <summary>The starting points of a parameter that is a plain value: that value from bar 1 to the last shown bar.</summary>
    /// <param name="valueText">The value as written.</param>
    /// <param name="fallback">The value when it is no number.</param>
    /// <param name="bars">The bars shown.</param>
    public static IReadOnlyList<AutoPoint> StartingPoints(string? valueText, double fallback, int bars)
    {
        string digits = new([.. (valueText ?? string.Empty).Where(c => char.IsAsciiDigit(c) || c is '.' or '-' or '+' or 'e' or 'E')]);
        double v = double.TryParse(digits, NumberStyles.Float, CultureInfo.InvariantCulture, out double n) && double.IsFinite(n) ? n : fallback;
        int value = (int)Math.Round(v);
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
        List<AutoPoint> rest = [.. points.Where((p, i) => i != index && p.Bar != moved.Bar)];
        rest.Add(moved);
        return [.. rest.OrderBy(p => p.Bar)];
    }

    /// <summary>The value on a range for a place from 0 (bottom) to 1 (top), as a whole number inside the range.</summary>
    /// <param name="range">The range.</param>
    /// <param name="part">The place.</param>
    public static int ValueOfPart(AutoRange range, double part)
    {
        ArgumentNullException.ThrowIfNull(range);
        double n = Math.Clamp(part, 0, 1);
        double v = range.Log && range.Min > 0 ? range.Min * Math.Pow(range.Max / range.Min, n) : range.Min + (n * (range.Max - range.Min));
        return (int)Math.Round(Math.Clamp(v, range.Min, range.Max));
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
        int first = (int)Math.Round(center - (bars / 2.0), MidpointRounding.AwayFromZero);
        if (total > 0) first = Math.Min(first, total - bars + 1);
        return (Math.Max(1, first), bars);
    }

    private static Dictionary<string, AutoRange> Map(params (string Name, AutoRange Range)[] entries) => entries.ToDictionary(e => e.Name, e => e.Range, StringComparer.Ordinal);

    [GeneratedRegex(@"^\s*(auto|lfo|env|fadein|fadeout)\(", RegexOptions.None, matchTimeoutMilliseconds: 1000)]
    private static partial Regex AnyShape();

    [GeneratedRegex(@"^\s*auto\(", RegexOptions.None, matchTimeoutMilliseconds: 1000)]
    private static partial Regex AutoStart();

    [GeneratedRegex(@"^\s*auto\((.*)\)\s*\z", RegexOptions.Singleline, matchTimeoutMilliseconds: 1000)]
    private static partial Regex AutoText();

    [GeneratedRegex(@"^(\d+(?:\.\d+)?)\s*:\s*([+-]?\d+)\s*(?:dB|Hz|%)?\z", RegexOptions.IgnoreCase, matchTimeoutMilliseconds: 1000)]
    private static partial Regex PointText();
}
