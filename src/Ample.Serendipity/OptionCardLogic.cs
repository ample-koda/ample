using Ample.Language;

namespace Ample.Serendipity;

/// <summary>The control that fits an option.</summary>
public enum OptionControlKind
{
    /// <summary>A slider with a value box and the unit (a number with a usable range).</summary>
    Slider,

    /// <summary>A value box with the unit (a number without a usable range).</summary>
    Number,

    /// <summary>Buttons side by side (a choice of a few short words).</summary>
    Segmented,

    /// <summary>A compact dropdown (a long list).</summary>
    Dropdown,

    /// <summary>A text box.</summary>
    Text,

    /// <summary>One lit switch (a choice of on and off).</summary>
    Toggle,

    /// <summary>Two handles on a bar: a key range or a velocity range (<c>36-59</c>).</summary>
    Range,
}

/// <summary>The pure rules of the option cards: which control an option gets, which options a card shows and how the picker searches.</summary>
public static class OptionCardLogic
{
    private static readonly Dictionary<string, string[]> DefaultSets = new(StringComparer.Ordinal)
    {
        ["op"] = ["wave", "ratio", "coarse", "level", "output", "attack", "decay", "sustain", "release"],
        ["osc"] = ["wave", "level", "pitch", "pan"],
        ["filter"] = ["type", "cutoff", "resonance"],
        ["env"] = ["attack", "decay", "sustain", "release"],
        ["lfo"] = ["shape", "rate", "depth"],
        ["amp"] = ["attack", "decay", "sustain", "release"],
        ["link"] = ["from", "to", "index"],
        ["zone"] = ["file", "keys", "velocity", "root", "pan"],
        ["sustain-loop"] = ["mode", "start", "end"],
    };

    /// <summary>The control for an option, from its choices, unit and range only.</summary>
    /// <param name="row">The option.</param>
    /// <returns>The kind of control.</returns>
    public static OptionControlKind KindOf(SectionRow row)
    {
        ArgumentNullException.ThrowIfNull(row);
        if (row.Choices is { Count: 2 } onOff && onOff.Contains("on") && onOff.Contains("off")) return OptionControlKind.Toggle;
        if (row.Choices is { Count: > 0 } choices) return choices.Count <= 6 && choices.All(c => c.Length <= 12) ? OptionControlKind.Segmented : OptionControlKind.Dropdown;
        if (row.Name is "keys" or "velocity" && row.Choices is null && row.Unit is null && row.Min is null && row.Max is null && Path(row).StartsWith("zone", StringComparison.Ordinal))
        {
            return OptionControlKind.Range;
        }

        if (row.HasSlider || IsLog(row)) return OptionControlKind.Slider;
        return row.Min is not null || row.Max is not null || row.Unit is not null ? OptionControlKind.Number : OptionControlKind.Text;
    }

    private static string Path(SectionRow row)
    {
        string[] parts = row.Path.Split('.');
        return parts.Length >= 2 ? parts[^2] : string.Empty;
    }

    /// <summary>Reads a range written as <c>36-59</c> or one number (<c>36</c>).</summary>
    /// <param name="text">The text.</param>
    /// <param name="min">The lowest allowed value.</param>
    /// <param name="max">The highest allowed value.</param>
    /// <param name="low">The start.</param>
    /// <param name="high">The end.</param>
    /// <returns>True when the text is a range inside the limits.</returns>
    public static bool TryRange(string text, int min, int max, out int low, out int high)
    {
        low = high = 0;
        string[] p = (text ?? string.Empty).Trim().Split('-');
        if (p.Length is < 1 or > 2 || !int.TryParse(p[0].Trim(), System.Globalization.NumberStyles.None, System.Globalization.CultureInfo.InvariantCulture, out low)) return false;
        high = low;
        if (p.Length == 2 && !int.TryParse(p[1].Trim(), System.Globalization.NumberStyles.None, System.Globalization.CultureInfo.InvariantCulture, out high)) return false;
        return low >= min && high <= max && low <= high;
    }

    /// <summary>Gets whether the slider of an option is logarithmic: times and frequencies, and a ratio over a wide range.</summary>
    /// <param name="row">The option.</param>
    /// <returns>True for a log slider.</returns>
    public static bool IsLog(SectionRow row)
    {
        ArgumentNullException.ThrowIfNull(row);
        if (row.Choices is not null || row.Max is not double hi || hi <= 0 || (row.Min ?? 0) < 0) return false;
        return row.Unit is "ms" or "s" or "Hz" || (row.Name == "ratio" && hi >= 10);
    }

    /// <summary>The names of the envelope options that the editable graph replaces on a card.</summary>
    public static readonly IReadOnlySet<string> EnvelopeOptions = new HashSet<string>(["attack", "decay", "sustain", "release"], StringComparer.Ordinal);

    /// <summary>Whether the template of a section knows every envelope option; a section spec without an options list knows none.</summary>
    /// <param name="spec">The section spec of the template, or null.</param>
    /// <returns>True when attack, decay, sustain and release are all options of the spec.</returns>
    public static bool HasEnvelopeOptions(SectionSpec? spec) =>
        spec?.Options is { } known && EnvelopeOptions.All(n => known.Any(o => o.Name == n));

    /// <summary>The choices of one option in the template of a section.</summary>
    /// <param name="spec">The section spec of the template, or null.</param>
    /// <param name="name">The option name.</param>
    /// <returns>The choices, or null when the spec, its options list or the option is missing, or the option has no choices.</returns>
    public static IReadOnlyList<string>? ChoicesOf(SectionSpec? spec, string name) =>
        spec?.Options?.FirstOrDefault(o => o.Name == name)?.Choices;

    /// <summary>The options a card shows: the written ones, the ones the user added, and the default set of the kind of section (all of them when advanced).</summary>
    /// <param name="sectionKind">The kind of section (<c>op</c>).</param>
    /// <param name="rows">All options of the section, in template order.</param>
    /// <param name="added">The names added with the picker.</param>
    /// <param name="advanced">True to show every option.</param>
    /// <returns>The rows to show, in template order.</returns>
    public static IReadOnlyList<SectionRow> Shown(string sectionKind, IReadOnlyList<SectionRow> rows, IReadOnlySet<string> added, bool advanced)
    {
        ArgumentNullException.ThrowIfNull(rows);
        ArgumentNullException.ThrowIfNull(added);
        if (advanced) return rows;
        DefaultSets.TryGetValue(sectionKind ?? string.Empty, out string[]? set);
        bool any = rows.Any(r => r.Written || added.Contains(r.Name));
        return [.. rows.Where(r => r.Written || added.Contains(r.Name) || (set?.Contains(r.Name) ?? (!any && ((List<SectionRow>)[.. rows]).IndexOf(r) < 4)))];
    }

    /// <summary>The options the picker offers that match a query: names that start with it first, then names that contain it, then docs that do.</summary>
    /// <param name="candidates">The options not shown yet.</param>
    /// <param name="query">What the user typed (empty: all).</param>
    /// <returns>The matches, best first.</returns>
    public static IReadOnlyList<SectionRow> Search(IEnumerable<SectionRow> candidates, string query)
    {
        ArgumentNullException.ThrowIfNull(candidates);
        string q = (query ?? string.Empty).Trim();
        if (q.Length == 0) return [.. candidates];
        int Score(SectionRow r) =>
            r.Name.StartsWith(q, StringComparison.OrdinalIgnoreCase) ? 0
            : r.Name.Contains(q, StringComparison.OrdinalIgnoreCase) ? 1
            : r.Doc.Contains(q, StringComparison.OrdinalIgnoreCase) ? 2 : 3;
        return [.. candidates.Select((r, i) => (r, i, s: Score(r))).Where(x => x.s < 3).OrderBy(x => x.s).ThenBy(x => x.i).Select(x => x.r)];
    }

    /// <summary>The range of an option for the picker: <c>0 to 100 %</c>, the choices, or empty.</summary>
    /// <param name="row">The option.</param>
    /// <returns>The text.</returns>
    public static string RangeText(SectionRow row)
    {
        ArgumentNullException.ThrowIfNull(row);
        if (row.Choices is { Count: > 0 } c) return string.Join(", ", c.Take(6)) + (c.Count > 6 ? ", ..." : string.Empty);
        if (row.Min is double lo && row.Max is double hi) return SectionRows.Written(lo, null) + " to " + SectionRows.Written(hi, row.Unit);
        return row.Unit ?? string.Empty;
    }

    /// <summary>The actions of the context menu of an option (long press or right click): id and text.</summary>
    /// <param name="row">The option.</param>
    /// <param name="advanced">True when the card shows raw text input.</param>
    /// <returns>The actions in order; the help line comes last when the template has a doc.</returns>
    public static IReadOnlyList<(string Id, string Text)> MenuActions(SectionRow row, bool advanced)
    {
        ArgumentNullException.ThrowIfNull(row);
        List<(string, string)> items = [];
        if (row.Written) items.Add(("remove", "Remove option"));
        if (row.Written && !string.IsNullOrEmpty(row.Default)) items.Add(("reset", "Reset to " + row.Default));
        items.Add(("raw", advanced ? "Show controls" : "Raw value"));
        if (row.Doc.Length > 0) items.Add(("help", row.Doc));
        return items;
    }
}

/// <summary>The long press: a hold of 500 ms that stays within a few pixels. Pure, the caller gives the clock.</summary>
public sealed class LongPressTracker
{
    /// <summary>The hold time in milliseconds.</summary>
    public const double HoldMs = 500;

    /// <summary>The most the pointer may move in pixels.</summary>
    public const double SlopPixels = 8;

    private double startX, startY, startMs;

    /// <summary>Gets a value indicating whether a press is being timed.</summary>
    public bool Active { get; private set; }

    /// <summary>Starts timing a press.</summary>
    /// <param name="x">The x of the pointer.</param>
    /// <param name="y">The y of the pointer.</param>
    /// <param name="nowMs">The clock in milliseconds.</param>
    public void Start(double x, double y, double nowMs)
    {
        startX = x;
        startY = y;
        startMs = nowMs;
        Active = true;
    }

    /// <summary>Tells the tracker the pointer moved; a move beyond the slop cancels the press.</summary>
    /// <param name="x">The x.</param>
    /// <param name="y">The y.</param>
    /// <returns>True while the press is still timed.</returns>
    public bool Move(double x, double y)
    {
        if (Active && Math.Sqrt(((x - startX) * (x - startX)) + ((y - startY) * (y - startY))) > SlopPixels) Active = false;
        return Active;
    }

    /// <summary>Ends the press (release).</summary>
    public void Cancel() => Active = false;

    /// <summary>How far the hold is, 0 to 1 (the fill of the indicator).</summary>
    /// <param name="nowMs">The clock.</param>
    /// <returns>The progress; 0 when no press is timed.</returns>
    public double Progress(double nowMs) => Active ? Math.Clamp((nowMs - startMs) / HoldMs, 0, 1) : 0;

    /// <summary>Gets whether the hold is complete; it fires once.</summary>
    /// <param name="nowMs">The clock.</param>
    /// <returns>True the first time the hold is complete.</returns>
    public bool Due(double nowMs)
    {
        if (!Active || nowMs - startMs < HoldMs) return false;
        Active = false;
        return true;
    }
}

/// <summary>The logarithmic scale of the sliders: five decades below the top, the bottom of the slider is the lowest value.</summary>
public static class LogScale
{
    private const double Decades = 5;

    /// <summary>The value at a slider position.</summary>
    /// <param name="position">0 to 1.</param>
    /// <param name="min">The lowest value.</param>
    /// <param name="max">The highest value.</param>
    /// <returns>The value.</returns>
    public static double ToValue(double position, double min, double max)
    {
        double p = Math.Clamp(position, 0, 1);
        return p <= 0 ? min : Math.Clamp(max * Math.Pow(10, Decades * (p - 1)), min, max);
    }

    /// <summary>The slider position of a value.</summary>
    /// <param name="value">The value.</param>
    /// <param name="min">The lowest value.</param>
    /// <param name="max">The highest value.</param>
    /// <returns>0 to 1.</returns>
    public static double ToPosition(double value, double min, double max)
    {
        double v = Math.Clamp(value, min, max);
        if (v <= 0 || max <= 0) return 0;
        return Math.Clamp(1 + (Math.Log10(v / max) / Decades), 0, 1);
    }
}

/// <summary>The geometry of the editable envelope graph: three handles (end of the attack, end of the decay, end of the release).</summary>
public static class EnvShape
{
    /// <summary>The highest time on the graph, in ms.</summary>
    public const double MaxMs = 10000;

    /// <summary>The handles on a canvas.</summary>
    /// <param name="w">The width.</param>
    /// <param name="h">The height.</param>
    /// <param name="attack">The attack in ms.</param>
    /// <param name="decay">The decay in ms.</param>
    /// <param name="sustain">The sustain, 0 to 100.</param>
    /// <param name="release">The release in ms.</param>
    /// <returns>The points: end of attack, end of decay, start of release, end of release.</returns>
    public static (double X, double Y)[] Points(double w, double h, double attack, double decay, double sustain, double release)
    {
        double q = w / 4, x1 = q * Pos(attack), x2 = x1 + (q * Pos(decay)), y = h * (1 - (Math.Clamp(sustain, 0, 100) / 100)), x3 = x2 + (q * 0.5);
        return [(x1, 0), (x2, y), (x3, y), (x3 + (q * Pos(release)), h)];
    }

    /// <summary>What a drag of a handle gives.</summary>
    /// <param name="handle">0 attack, 1 decay and sustain, 3 release.</param>
    /// <param name="x">The pointer x.</param>
    /// <param name="y">The pointer y.</param>
    /// <param name="w">The width.</param>
    /// <param name="h">The height.</param>
    /// <param name="current">The attack, decay, sustain and release as they stand.</param>
    /// <returns>The new attack, decay, sustain and release.</returns>
    public static (double Attack, double Decay, double Sustain, double Release) Drag(int handle, double x, double y, double w, double h, (double A, double D, double S, double R) current)
    {
        double q = Math.Max(1, w / 4);
        (double a, double d, double s, double r) = current;
        (double X, double Y)[] p = Points(w, h, a, d, s, r);
        switch (handle)
        {
            case 0: a = Ms((x) / q); break;
            case 1: d = Ms((x - p[0].X) / q); s = Math.Clamp(100 * (1 - (y / Math.Max(1, h))), 0, 100); break;
            default: r = Ms((x - p[2].X) / q); break;
        }

        return (a, d, s, r);
    }

    /// <summary>The handle near a point, or -1.</summary>
    /// <param name="points">The handles.</param>
    /// <param name="x">The x.</param>
    /// <param name="y">The y.</param>
    /// <param name="radius">The reach.</param>
    /// <returns>0, 1 or 3 (the release end), or -1.</returns>
    public static int Hit((double X, double Y)[] points, double x, double y, double radius)
    {
        ArgumentNullException.ThrowIfNull(points);
        int best = -1;
        double bestD = radius;
        foreach (int i in new[] { 0, 1, 3 })
        {
            double d = Math.Sqrt(Math.Pow(points[i].X - x, 2) + Math.Pow(points[i].Y - y, 2));
            if (d <= bestD) { best = i; bestD = d; }
        }

        return best;
    }

    private static double Pos(double ms) => LogScale.ToPosition(ms, 0, MaxMs);

    private static double Ms(double position) => Math.Round(LogScale.ToValue(position, 0, MaxMs));
}
