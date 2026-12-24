using System.Globalization;

namespace Ample.Serendipity;

/// <summary>A step of a chop pattern: the slice it plays (0 first, -1 a rest) and how often inside the step.</summary>
/// <param name="Slice">The slice, or -1 for a rest.</param>
/// <param name="Times">How often it plays inside the step (1 to 16).</param>
public sealed record ChopStep(int Slice, int Times);

/// <summary>
/// The pattern and the cuts of a chop block (plan/native-studio-gaps.md F9, the twin of <c>parsePattern</c> in <c>web/lib/clientside-chop.mjs</c> and of the web panel's
/// cut list): "1 2 3 4 3 4*2 -" (a slice number, - or . a rest, 3*2 slice 3 twice in its step; empty plays every slice in order) and the starts of the slices in seconds.
/// </summary>
public static class ChopSteps
{
    /// <summary>The nearest a new cut may be to another, in seconds (the web's 30 ms).</summary>
    public const double MinGap = 0.03;

    /// <summary>Reads a pattern against a number of slices; the steps, or the reason a step cannot be read.</summary>
    /// <param name="text">The pattern as written.</param>
    /// <param name="slices">The slices there are (at least 1).</param>
    public static (IReadOnlyList<ChopStep> Steps, string? Error) Parse(string? text, int slices)
    {
        int count = Math.Max(1, slices);
        string body = (text ?? string.Empty).Trim().Trim('"').Trim();
        if (body.Length == 0) return ([.. Enumerable.Range(0, count).Select(i => new ChopStep(i, 1))], null);
        List<ChopStep> steps = [];
        foreach (string word in body.Split([' ', '\t', '\r', '\n', ','], StringSplitOptions.RemoveEmptyEntries))
        {
            if (word is "-" or ".")
            {
                steps.Add(new ChopStep(-1, 1));
                continue;
            }

            int star = word.IndexOf('*', StringComparison.Ordinal);
            string slicePart = star < 0 ? word : word[..star];
            string timesPart = star < 0 ? "1" : word[(star + 1)..];
            bool ok = int.TryParse(slicePart, NumberStyles.None, CultureInfo.InvariantCulture, out int slice)
                && int.TryParse(timesPart, NumberStyles.None, CultureInfo.InvariantCulture, out int times)
                && slice >= 1 && slice <= count && times is >= 1 and <= 16;
            if (!ok) return ([], $"The pattern step '{word}' is not a slice number from 1 to {count}, a rest (-) or a repeat like 3*2.");
            steps.Add(new ChopStep(slice - 1, int.Parse(timesPart, NumberStyles.None, CultureInfo.InvariantCulture)));
        }

        return (steps, null);
    }

    /// <summary>Writes steps back as a pattern.</summary>
    /// <param name="steps">The steps.</param>
    public static string Format(IEnumerable<ChopStep> steps) => string.Join(' ', (steps ?? []).Select(s =>
        s.Slice < 0 ? "-" : (s.Slice + 1).ToString(CultureInfo.InvariantCulture) + (s.Times > 1 ? "*" + s.Times.ToString(CultureInfo.InvariantCulture) : string.Empty)));

    /// <summary>A pattern with one step cycled to the next slice (after the last a rest, after a rest the first), as a click on a step does.</summary>
    /// <param name="steps">The steps.</param>
    /// <param name="index">The step.</param>
    /// <param name="slices">The slices there are.</param>
    public static IReadOnlyList<ChopStep> Cycle(IReadOnlyList<ChopStep> steps, int index, int slices)
    {
        ArgumentNullException.ThrowIfNull(steps);
        int count = Math.Max(1, slices);
        return [.. steps.Select((s, i) => i != index ? s : s.Slice < 0 ? new ChopStep(0, 1) : s.Slice + 1 >= count ? new ChopStep(-1, 1) : s with { Slice = s.Slice + 1 })];
    }

    /// <summary>A pattern with the repeat of one step cycled 1, 2, 3, 4, 1 (a rest stays a rest).</summary>
    /// <param name="steps">The steps.</param>
    /// <param name="index">The step.</param>
    public static IReadOnlyList<ChopStep> CycleTimes(IReadOnlyList<ChopStep> steps, int index)
    {
        ArgumentNullException.ThrowIfNull(steps);
        return [.. steps.Select((s, i) => i != index || s.Slice < 0 ? s : s with { Times = s.Times >= 4 ? 1 : s.Times + 1 })];
    }

    /// <summary>The cuts written in the slices parameter (seconds, rising), or null for auto (the block finds the words).</summary>
    /// <param name="text">The slices parameter.</param>
    public static IReadOnlyList<double>? Cuts(string? text)
    {
        string body = (text ?? "auto").Trim().Trim('"').Trim();
        if (body.Length == 0 || body.Equals("auto", StringComparison.OrdinalIgnoreCase)) return null;
        List<double> cuts = [];
        foreach (string word in body.Split([' ', '\t', '\r', '\n', ',', ';'], StringSplitOptions.RemoveEmptyEntries))
        {
            string number = word.EndsWith('s') ? word[..^1] : word;
            if (double.TryParse(number, NumberStyles.Float, CultureInfo.InvariantCulture, out double at) && double.IsFinite(at) && at >= 0) cuts.Add(at);
        }

        return [.. cuts.Order()];
    }

    /// <summary>The slices parameter of cuts: seconds to the millisecond, rising.</summary>
    /// <param name="cuts">The cuts.</param>
    public static string FormatCuts(IEnumerable<double> cuts) =>
        string.Join(' ', (cuts ?? []).Order().Select(c => Math.Round(c, 3).ToString("0.###", CultureInfo.InvariantCulture)));

    /// <summary>The cuts with one more at a time (none when it is nearer than <see cref="MinGap"/> to another); auto starts a list with 0 and the time.</summary>
    /// <param name="cuts">The cuts, or null for auto.</param>
    /// <param name="at">The time in seconds.</param>
    public static IReadOnlyList<double> AddCut(IReadOnlyList<double>? cuts, double at)
    {
        double t = Math.Max(0, at);
        List<double> list = cuts is null ? [0] : [.. cuts];
        if (list.Any(c => Math.Abs(c - t) < MinGap)) return [.. list.Order()];
        list.Add(t);
        return [.. list.Order()];
    }

    /// <summary>The cuts without the one nearest a time; the last cut stays.</summary>
    /// <param name="cuts">The cuts.</param>
    /// <param name="at">The time in seconds.</param>
    public static IReadOnlyList<double> RemoveNearest(IReadOnlyList<double> cuts, double at)
    {
        ArgumentNullException.ThrowIfNull(cuts);
        if (cuts.Count < 2) return cuts;
        int best = 0;
        for (int i = 1; i < cuts.Count; i++)
        {
            if (Math.Abs(cuts[i] - at) < Math.Abs(cuts[best] - at)) best = i;
        }

        return [.. cuts.Where((_, i) => i != best)];
    }
}
