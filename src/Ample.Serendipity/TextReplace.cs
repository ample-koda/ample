namespace Ample.Serendipity;

/// <summary>Find and replace in a text, without any window: where the next match is, and the matches a replace-all would change.</summary>
public static class TextReplace
{
    /// <summary>The most matches one replace-all changes (a guard against a text of millions of one-letter matches freezing the window).</summary>
    public const int MaxMatches = 100_000;

    /// <summary>Finds the next match at or after a position, going round to the start when there is none after it.</summary>
    /// <param name="text">The text.</param>
    /// <param name="find">What to find; empty finds nothing.</param>
    /// <param name="from">Where to start looking (clamped into the text).</param>
    /// <param name="matchCase">True to match letter case.</param>
    /// <returns>The start of the match, or -1 when there is none.</returns>
    public static int FindNext(string text, string find, int from, bool matchCase)
    {
        ArgumentNullException.ThrowIfNull(text);
        ArgumentNullException.ThrowIfNull(find);
        if (find.Length == 0 || text.Length == 0) return -1;
        StringComparison comparison = matchCase ? StringComparison.Ordinal : StringComparison.OrdinalIgnoreCase;
        int start = Math.Clamp(from, 0, text.Length);
        int at = text.IndexOf(find, start, comparison);
        return at >= 0 ? at : text.IndexOf(find, 0, Math.Min(text.Length, start + find.Length - 1), comparison);   // round to the start
    }

    /// <summary>Lists the start of every match, from the front, not overlapping (the next one is looked for after the end of the last).</summary>
    /// <param name="text">The text.</param>
    /// <param name="find">What to find; empty finds nothing.</param>
    /// <param name="matchCase">True to match letter case.</param>
    /// <returns>The starts, at most <see cref="MaxMatches"/>.</returns>
    public static IReadOnlyList<int> Matches(string text, string find, bool matchCase)
    {
        ArgumentNullException.ThrowIfNull(text);
        ArgumentNullException.ThrowIfNull(find);
        List<int> starts = [];
        if (find.Length == 0) return starts;
        StringComparison comparison = matchCase ? StringComparison.Ordinal : StringComparison.OrdinalIgnoreCase;
        for (int at = text.IndexOf(find, 0, comparison); at >= 0 && starts.Count < MaxMatches; at = text.IndexOf(find, at + find.Length, comparison)) starts.Add(at);
        return starts;
    }

    /// <summary>Gives the text with every match replaced (the replacement is taken literally).</summary>
    /// <param name="text">The text.</param>
    /// <param name="find">What to find; empty changes nothing.</param>
    /// <param name="replacement">What to put there.</param>
    /// <param name="matchCase">True to match letter case.</param>
    /// <returns>The new text and the number of replacements.</returns>
    public static (string Text, int Count) ReplaceAll(string text, string find, string replacement, bool matchCase)
    {
        ArgumentNullException.ThrowIfNull(replacement);
        IReadOnlyList<int> starts = Matches(text, find, matchCase);
        if (starts.Count == 0) return (text, 0);
        System.Text.StringBuilder result = new(text.Length + (starts.Count * Math.Max(0, replacement.Length - find.Length)));
        int last = 0;
        foreach (int start in starts)
        {
            result.Append(text, last, start - last).Append(replacement);
            last = start + find.Length;
        }

        return (result.Append(text, last, text.Length - last).ToString(), starts.Count);
    }
}
