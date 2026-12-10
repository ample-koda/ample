using System.Globalization;

namespace Ample.Serendipity;

/// <summary>
/// The rules of the review of a long take (web jam-take-review.js, virtual-keys.mjs and take-range.mjs): how many bars a take covers, the notes of a chosen range of bars
/// moved to the start, the bar under the pointer and the range as typed in two fields. In beats (0 is the first beat of bar 1). Pure, so it is tested without a window.
/// </summary>
public static class TakeReview
{
    /// <summary>The bars a take covers (at least 1).</summary>
    /// <param name="notes">The notes.</param>
    /// <param name="beatsPerBar">The beats of a bar.</param>
    /// <returns>The bars.</returns>
    public static int Bars(IReadOnlyList<ToolNote> notes, double beatsPerBar)
    {
        ArgumentNullException.ThrowIfNull(notes);
        double end = notes.Select(n => n.Start + n.Length).DefaultIfEmpty(0).Max();
        return Math.Max(1, (int)Math.Ceiling((end / Bar(beatsPerBar)) - 1e-9));
    }

    /// <summary>
    /// The notes from bar <paramref name="fromBar"/> (0 based) up to but not including <paramref name="toBar"/>, moved to the start: a note that starts before the range is left out,
    /// one that runs past its end is shortened.
    /// </summary>
    /// <param name="notes">The take.</param>
    /// <param name="fromBar">The first bar (0 based).</param>
    /// <param name="toBar">The bar after the last one.</param>
    /// <param name="beatsPerBar">The beats of a bar.</param>
    /// <returns>The notes and the bars they cover.</returns>
    public static (IReadOnlyList<ToolNote> Notes, int Bars) Select(IReadOnlyList<ToolNote> notes, int fromBar, int toBar, double beatsPerBar)
    {
        ArgumentNullException.ThrowIfNull(notes);
        double bar = Bar(beatsPerBar), from = Math.Max(0, fromBar) * bar, to = Math.Max(fromBar + 1, toBar) * bar;
        List<ToolNote> chosen = [];
        foreach (ToolNote n in notes)
        {
            if (n.Start < from - 1e-9 || n.Start >= to - 1e-9) continue;
            chosen.Add(n with { Start = n.Start - from, Length = Math.Min(n.Length, to - n.Start) });
        }

        return (chosen, Math.Max(1, (int)Math.Round((to - from) / bar)));
    }

    /// <summary>The bar (0 based) under a pointer at <paramref name="x"/> of a strip <paramref name="width"/> wide that shows <paramref name="bars"/> bars.</summary>
    /// <param name="x">The place.</param>
    /// <param name="width">The width of the strip.</param>
    /// <param name="bars">The bars it shows.</param>
    /// <returns>The bar.</returns>
    public static int BarAt(double x, double width, int bars) => Math.Clamp((int)Math.Floor(x / Math.Max(1, width) * bars), 0, Math.Max(0, bars - 1));

    /// <summary>
    /// The range (1 based, both ends inside) after one of the two fields was typed in: a value that is not a number leaves the range as it was, a number is held to 1..bars,
    /// and the field that was typed in wins (the other one is pulled along).
    /// </summary>
    /// <param name="first">True for the field of the first bar, false for the last.</param>
    /// <param name="text">What was typed.</param>
    /// <param name="current">The range before.</param>
    /// <param name="bars">The bars of the take.</param>
    /// <returns>The range.</returns>
    public static (int From, int To) EditRange(bool first, string? text, (int From, int To) current, int bars)
    {
        int max = Math.Max(1, bars);
        int from = Math.Clamp(current.From, 1, max), to = Math.Clamp(current.To, from, max);
        if (!double.TryParse((text ?? string.Empty).Trim(), NumberStyles.Float, CultureInfo.InvariantCulture, out double n) || !double.IsFinite(n)) return (from, to);
        int v = Math.Clamp((int)Math.Round(n, MidpointRounding.AwayFromZero), 1, max);
        return first ? (v, Math.Max(to, v)) : (Math.Min(from, v), v);
    }

    private static double Bar(double beatsPerBar) => beatsPerBar > 0 ? beatsPerBar : 4;
}
