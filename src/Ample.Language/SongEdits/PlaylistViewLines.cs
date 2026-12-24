namespace Ample.Language;

/// <summary>
/// What the Playlist keeps in the view block of a song (plan/playlist-view PV00, as web/lib/view-lines.mjs): <c>line kick "Kick stack"</c> names the line that holds a
/// block, <c>order kick snare</c> gives the order of the lines. Only these lines are read and written; the sections, groups, sizes, pins and anything else in the block stay
/// as they are. The view block changes no sound, plan or seed.
/// </summary>
/// <param name="Names">The line name by block.</param>
/// <param name="Order">The blocks in the order of their lines.</param>
public sealed record PlaylistViewLines(IReadOnlyDictionary<string, string> Names, IReadOnlyList<string> Order)
{
    /// <summary>The longest line name.</summary>
    public const int MaxName = 60;

    /// <summary>Gets an empty view.</summary>
    public static PlaylistViewLines Empty { get; } = new(new Dictionary<string, string>(), []);

    /// <summary>Reads the line names and the order from the lines of a song.</summary>
    /// <param name="lines">The lines.</param>
    /// <returns>What the view block says.</returns>
    public static PlaylistViewLines Read(IReadOnlyList<string> lines)
    {
        ArgumentNullException.ThrowIfNull(lines);
        Dictionary<string, string> names = new(StringComparer.Ordinal);
        foreach ((_, List<string> w) in ViewBlockLines.Rows(lines, "line")) if (w.Count == 3) names[w[1]] = w[2];
        return new PlaylistViewLines(names, ViewBlockLines.Rows(lines, "order").LastOrDefault(r => r.Words.Count > 1).Words is { } order ? [.. order.Skip(1)] : []);
    }

    // the name of the line that holds a block (null or empty: the line takes its computed name again)
    internal static string? SetName(List<string> lines, string block, string? name)
    {
        name = name?.Trim();
        if (name is { Length: > MaxName }) return $"A line name has at most {MaxName} characters.";
        if (name is not null && name.Any(char.IsControl)) return "A line name is one line of text.";
        ViewBlockLines.Replace(
            lines,
            [.. ViewBlockLines.Rows(lines, "line").Where(r => r.Words.Count == 3 && r.Words[1] == block).Select(r => r.Index)],
            string.IsNullOrEmpty(name) ? null : "  line " + ViewLines.Word(block) + " " + ViewLines.JsString(name));
        return null;
    }

    // the order of the lines, by the block each line is named after; an empty list takes it out
    internal static string? SetOrder(List<string> lines, IReadOnlyList<string> blocks)
    {
        ViewBlockLines.Replace(
            lines,
            [.. ViewBlockLines.Rows(lines, "order").Select(r => r.Index)],
            blocks.Count == 0 ? null : "  order " + string.Join(' ', blocks.Select(ViewLines.Word)));
        return null;
    }
}
