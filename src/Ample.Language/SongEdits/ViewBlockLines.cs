namespace Ample.Language;

/// <summary>
/// The lines of the <c>view { }</c> block of a song, for an edit that changes only its own lines and leaves every other line, its place and its comment as they are. Reading is
/// the work of <see cref="ViewLines"/>.
/// </summary>
internal static class ViewBlockLines
{
    private const string Opens = "view {";

    /// <summary>Makes an edit on the lines of a song. The song keeps its line ends, an empty view block goes, and an edit after which the view says the same gives the very same text.</summary>
    /// <param name="text">The song.</param>
    /// <param name="edit">Changes the lines; gives why it is refused, or null.</param>
    /// <param name="selection">What is chosen after the edit, or null.</param>
    /// <returns>The result.</returns>
    internal static SongEditResult Edit(string text, Func<List<string>, string?> edit, SongSelection? selection = null) => SongLineEnds.Keep(text, plain =>
    {
        List<string> lines = [.. plain.Split('\n')];
        if (IsOpen(lines)) return SongEditResult.Refuse("The view block of the song has no end: a closing brace is missing.");
        if (edit(lines) is { } error) return SongEditResult.Refuse(error);
        if (string.Join('\n', lines) == plain) return SongEditResult.Of(plain, selection);
        RemoveWhenEmpty(lines);
        string next = string.Join('\n', lines);
        return SongEditResult.Of(SameView(plain, next) ? plain : next, selection);
    });

    /// <summary>Whether two texts are the same song with the same view (they may write it in another way).</summary>
    /// <param name="one">A text.</param>
    /// <param name="other">Another.</param>
    /// <returns>True when they are.</returns>
    internal static bool SameView(string one, string other) => ViewLines.WithoutViewText(SongLineEnds.Plain(one)) == ViewLines.WithoutViewText(SongLineEnds.Plain(other))
        && ViewLines.Parse(one).ToJson().ToJsonString() == ViewLines.Parse(other).ToJson().ToJsonString();

    /// <summary>
    /// The first <c>view { }</c> block: the line that opens it, the line that closes it, and the lines inside with their depth (1: a line of the block itself, 2: inside a group
    /// of it). A brace at the end of a comment opens nothing.
    /// </summary>
    /// <param name="lines">The lines.</param>
    /// <returns>The block, or null when the song has none or it is not closed.</returns>
    internal static (int Open, int Close, List<(int Index, int Depth)> Inner)? Find(IReadOnlyList<string> lines)
    {
        int open = -1, depth = 0;
        List<(int, int)> inner = [];
        for (int i = 0; i < lines.Count; i++)
        {
            string row = lines[i].Trim();
            if (open < 0)
            {
                if (row != Opens) continue;
                open = i;
                depth = 1;
                continue;
            }

            if (row == "}" && depth == 1) return (open, i, inner);
            inner.Add((i, depth));
            if (row == "}") depth--;
            else if (row.EndsWith('{') && !row.StartsWith('#')) depth++;
        }

        return null;
    }

    /// <summary>The lines of the block itself, with their words.</summary>
    /// <param name="lines">The lines.</param>
    /// <param name="kind">The first word: <c>pin</c>, <c>size</c>, <c>line</c>, <c>order</c> or <c>section</c>.</param>
    /// <returns>The lines, in the order they are written.</returns>
    internal static List<(int Index, List<string> Words)> Rows(IReadOnlyList<string> lines, string kind) => Find(lines) is not { } view
        ? []
        : [.. view.Inner.Where(v => v.Depth == 1)
            .Select(v => (v.Index, Words: ViewLines.LineWords(lines[v.Index].Trim()) ?? []))
            .Where(v => v.Words.Count > 0 && v.Words[0] == kind)];

    /// <summary>Adds rows at the end of the view block; a song without one gets it at its end.</summary>
    /// <param name="lines">The lines.</param>
    /// <param name="rows">The rows, with their indent.</param>
    internal static void Add(List<string> lines, IEnumerable<string> rows)
    {
        if (Find(lines) is { } view)
        {
            lines.InsertRange(view.Close, rows);
            return;
        }

        while (lines.Count > 0 && lines[^1].Trim().Length == 0) lines.RemoveAt(lines.Count - 1);
        lines.AddRange([string.Empty, Opens, .. rows, "}", string.Empty]);
    }

    /// <summary>Gives a kind of line its new text: the first one that is there takes it, the others go; without one it is added.</summary>
    /// <param name="lines">The lines.</param>
    /// <param name="old">The lines it is about, in the order they are written.</param>
    /// <param name="written">The new line, or null to take it away.</param>
    internal static void Replace(List<string> lines, IReadOnlyList<int> old, string? written)
    {
        if (old.Count == 0)
        {
            if (written is not null) Add(lines, [written]);
            return;
        }

        if (written is not null) lines[old[0]] = written;
        for (int i = old.Count - 1; i >= (written is null ? 0 : 1); i--) lines.RemoveAt(old[i]);
    }

    private static bool IsOpen(List<string> lines) => lines.Any(l => l.Trim() == Opens) && Find(lines) is null;

    private static void RemoveWhenEmpty(List<string> lines)
    {
        if (Find(lines) is not { } view || view.Inner.Any(v => lines[v.Index].Trim().Length > 0)) return;
        lines.RemoveRange(view.Open, view.Close - view.Open + 1);
        // one empty line stays where the block stood between two
        while (view.Open > 0 && view.Open < lines.Count && lines[view.Open].Trim().Length == 0 && lines[view.Open - 1].Trim().Length == 0) lines.RemoveAt(view.Open);
    }
}
