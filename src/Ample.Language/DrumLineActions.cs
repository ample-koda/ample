using System.Globalization;

namespace Ample.Language;

/// <summary>
/// Expand the pattern of a drums block one voice to a line, collapse it back, switch the beat separator (<see cref="DrumPatternBlock"/>); ample 2 only.
/// The gutter of a one-line pattern has a fold (view) and +, the opener of an expanded pattern has -. Browser twin: web/lib/drum-line-actions.mjs.
/// </summary>
public sealed class DrumLineActions : ILineActionProvider
{
    /// <inheritdoc/>
    public IEnumerable<LineAction> Actions(LineContext context)
    {
        ArgumentNullException.ThrowIfNull(context);
        if (context.Version < DrumPatternBlock.Since) yield break;
        if (Compact(context.Lines, context.Line) is { } value && Expanded(context.Lines, context.Line, value) is { } lines)
        {
            yield return new LineAction("drums.expand", "Expand pattern", context.Line, context.Line, lines);
        }

        if (BodyAt(context.Lines, context.Line) is not ({ } open, { } close)) yield break;
        string[] body = [.. context.Lines.Skip(open + 1).Take(close - open - 1)];
        if (DrumPatternBlock.CollapseBlock([.. context.Lines.Skip(open).Take(close - open + 1)]) is { } one)
        {
            string opener = context.Lines[open];
            yield return new LineAction("drums.collapse", "Collapse pattern", open, close, [opener[..(opener.Length - opener.TrimStart().Length)] + "pattern " + one]);
        }

        bool bars = DrumPatternBlock.UsesBars(body);
        IReadOnlyList<string> swapped = DrumPatternBlock.WithSeparator(body, !bars);
        if (!swapped.SequenceEqual(body))
        {
            yield return new LineAction("drums.separator", bars ? "Beats split by spaces" : "Beats split by |", open + 1, close - 1, swapped);
        }
    }

    /// <inheritdoc/>
    public IEnumerable<GutterMark> Gutter(LineContext context)
    {
        ArgumentNullException.ThrowIfNull(context);
        if (Compact(context.Lines, context.Line) is { } value && DrumPatternBlock.Summary(value, 16) is not null)
        {
            yield return new GutterMark("fold", "▸", "Fold line", null);
            if (context.Version >= DrumPatternBlock.Since && Expanded(context.Lines, context.Line, value) is not null)
            {
                yield return new GutterMark("expand", "+", "Expand pattern", "drums.expand");
            }
        }
        else if (context.Version >= DrumPatternBlock.Since && DrumPatternBlock.IsOpener(context.Lines[context.Line])
            && BodyAt(context.Lines, context.Line) is ({ } open, { } close)
            && DrumPatternBlock.CollapseBlock([.. context.Lines.Skip(open).Take(close - open + 1)]) is not null)
        {
            yield return new GutterMark("collapse", "-", "Collapse pattern", "drums.collapse");
        }
    }

    /// <summary>The text of a folded one-line pattern (<c>pattern 4 voices · 13 hits · 1 bar</c>), or null when the line is not one.</summary>
    /// <param name="lines">The lines.</param>
    /// <param name="line">The line (0-based).</param>
    /// <returns>The text or null.</returns>
    public static string? FoldText(IReadOnlyList<string> lines, int line) =>
        Compact(lines, line) is { } value ? DrumPatternBlock.Summary(value, Meter(lines, line).Steps) : null;

    /// <summary>The hints after the voices of a one-line pattern: the column after each voice and its text (<c>beats 1, 3 · level -2</c>).</summary>
    /// <param name="lines">The lines.</param>
    /// <param name="line">The line (0-based).</param>
    /// <returns>The hints (none: empty).</returns>
    public static IReadOnlyList<(int Column, string Text)> Hints(IReadOnlyList<string> lines, int line)
    {
        ArgumentNullException.ThrowIfNull(lines);
        if (Compact(lines, line) is null) return [];
        (int steps, double beats) = Meter(lines, line);
        string raw = Comments.WithoutTrailing(lines[line]);
        int start = raw.IndexOf("pattern", StringComparison.Ordinal) + "pattern".Length;
        List<(int, string)> hints = [];
        int k = start;
        while (k < raw.Length)
        {
            if (raw[k] is ' ' or '\t' or '"' or '|' or ';')
            {
                k++;
                continue;
            }

            int s = k;
            while (k < raw.Length && raw[k] is not (' ' or '\t' or '"' or '|' or ';')) k++;
            if (DrumPatternBlock.Hint(raw[s..k], steps, beats) is { } text) hints.Add((k, text));
        }

        return hints;
    }

    // the value of a one-line pattern of a drums block that holds only that statement, or null
    private static string? Compact(IReadOnlyList<string> lines, int line)
    {
        ArgumentNullException.ThrowIfNull(lines);
        if (line < 0 || line >= lines.Count) return null;
        string t = Comments.WithoutTrailing(lines[line]).Trim();
        if (!t.StartsWith("pattern ", StringComparison.Ordinal) || DrumPatternBlock.IsOpener(t) || !InDrums(lines, line)) return null;
        if (Statements.Split(t, AmpleVersions.Current).Count > 1) return null;
        return t["pattern ".Length..].Trim();
    }

    private static IReadOnlyList<string>? Expanded(IReadOnlyList<string> lines, int line, string value)
    {
        (int steps, double beats) = Meter(lines, line);
        string raw = lines[line];
        return DrumPatternBlock.Expand(value, steps, beats, raw[..(raw.Length - raw.TrimStart().Length)]);
    }

    /// <summary>The opener and the closer of the expanded pattern a line lies in (both included), or nulls.</summary>
    /// <param name="lines">The lines.</param>
    /// <param name="line">The line (0-based).</param>
    /// <returns>The lines of pattern { and of its }.</returns>
    public static (int? Open, int? Close) BodyAt(IReadOnlyList<string> lines, int line)
    {
        ArgumentNullException.ThrowIfNull(lines);
        int open = -1;
        for (int k = line; k >= 0; k--)
        {
            string t = Comments.WithoutTrailing(lines[k]).Trim();
            if (DrumPatternBlock.IsOpener(t)) { open = k; break; }
            if (k < line && (t == "}" || t.EndsWith('{'))) return (null, null);
            if (k == line && t == "}" && k > 0) continue;
        }

        if (open < 0 || !InDrums(lines, open)) return (null, null);
        int indent = Indent(lines[open]);
        for (int k = open + 1; k < lines.Count; k++)
        {
            if (Comments.WithoutTrailing(lines[k]).Trim() != "}") continue;
            if (Indent(lines[k]) < indent || k < line) return (null, null);
            return (open, k);
        }

        return (null, null);
    }

    // whether a line lies in the body of a drums block (the nearest line above with less indent is its head)
    private static bool InDrums(IReadOnlyList<string> lines, int line)
    {
        int indent = Indent(lines[line]);
        for (int k = line - 1; k >= 0; k--)
        {
            string t = lines[k].Trim();
            if (t.Length == 0 || t[0] == '#' || Indent(lines[k]) >= indent) continue;
            return t.StartsWith("drums", StringComparison.Ordinal) && t.Length > 5 && t[5] is ' ' or '\t' && t.EndsWith('{');
        }

        return false;
    }

    // the steps of a bar (the block's steps, else four a beat) and the beats of a bar (the meter of the composition line, else 4)
    private static (int Steps, double Beats) Meter(IReadOnlyList<string> lines, int line)
    {
        double beats = 4.0;
        foreach (string raw in lines)
        {
            if (CompositionLine.Read(raw.Trim()) is not { } c) continue;
            if (int.TryParse(c.MeterTop, NumberStyles.None, CultureInfo.InvariantCulture, out int top)
                && int.TryParse(c.MeterBottom, NumberStyles.None, CultureInfo.InvariantCulture, out int bottom) && bottom > 0)
            {
                beats = 4.0 * top / bottom;
            }

            break;
        }

        int head = line;
        while (head > 0 && !(lines[head].TrimStart().StartsWith("drums", StringComparison.Ordinal) && lines[head].TrimEnd().EndsWith('{'))) head--;
        for (int k = head + 1; k < lines.Count && lines[k].Trim() != "}"; k++)
        {
            string[] words = Comments.WithoutTrailing(lines[k]).Trim().Split(' ', StringSplitOptions.RemoveEmptyEntries);
            if (words.Length == 2 && words[0] == "steps" && int.TryParse(words[1], NumberStyles.None, CultureInfo.InvariantCulture, out int own) && own >= 1)
            {
                return (own, beats);
            }
        }

        return (Math.Max(1, (int)Math.Round(4 * beats)), beats);
    }

    private static int Indent(string line) => line.Length - line.TrimStart().Length;
}
