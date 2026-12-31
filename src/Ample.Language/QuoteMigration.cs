namespace Ample.Language;

/// <summary>
/// The step to ample 4 for the one rule of a backslash in a text (<see cref="Quotes"/>): a song text is written so that the rule of ample 4 reads
/// what the reading before it read. One case can be written: a block comment that the old reading took away and that the rule calls a part
/// of a text (the old reader closed the text at an escaped quote) becomes the spaces the old reading made of it. Every other text whose
/// reading moves is left alone: the check of the migration (the same reading before and after) refuses the song and names the place.
/// </summary>
internal static class QuoteMigration
{
    /// <summary>The text with every block comment that only the reading before ample 4 took away written as spaces. Lines and columns stay.</summary>
    /// <param name="text">The song text, with LF line ends, of a song before ample 4.</param>
    /// <returns>The text; the same one when nothing moves.</returns>
    public static string Rewrite(string text)
    {
        ArgumentNullException.ThrowIfNull(text);
        if (!text.Contains('\\', StringComparison.Ordinal) || !text.Contains("/*", StringComparison.Ordinal)) return text;
        List<(int Line, int Start, int Length)> before = [], after = [];
        using (Quotes.For(AmpleVersions.QuoteRuleFrom - 1)) Comments.BlankBlocks(text, out _, before);
        using (Quotes.For(AmpleVersions.QuoteRuleFrom)) Comments.BlankBlocks(text, out _, after);
        HashSet<(int, int, int)> kept = [.. after];
        string[] lines = text.Split('\n');
        bool changed = false;
        foreach ((int line, int start, int length) in before)
        {
            if (kept.Contains((line, start, length)) || line >= lines.Length || start + length > lines[line].Length) continue;
            lines[line] = string.Concat(lines[line].AsSpan(0, start), new string(' ', length), lines[line].AsSpan(start + length));
            changed = true;
        }

        return changed ? string.Join('\n', lines) : text;
    }
}
