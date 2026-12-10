using System.Text;

namespace Ample.Serendipity;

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
        if (SongSections.FindView(lines) is not { } view) return Empty;
        Dictionary<string, string> names = new(StringComparer.Ordinal);
        List<string> order = [];
        foreach ((int index, int depth) in view.Inner)
        {
            if (depth != 1) continue;
            List<string>? w = Words(lines[index].Trim());
            if (w is null || w.Count == 0) continue;
            if (w[0] == "line" && w.Count == 3) names[w[1]] = w[2];
            else if (w[0] == "order" && w.Count >= 2) order = [.. w.Skip(1)];
        }

        return new PlaylistViewLines(names, order);
    }

    /// <summary>
    /// The song text with a name for the line that holds a block (null or empty: the line takes its computed name again). Every other <c>line</c> line for the same block
    /// goes; a song without a view block gets one at its end.
    /// </summary>
    /// <param name="text">The song text.</param>
    /// <param name="block">The block the name is kept on.</param>
    /// <param name="name">The name, or null.</param>
    /// <returns>The new text, or why it was refused.</returns>
    public static (string? Text, string? Error) WithName(string text, string block, string? name)
    {
        ArgumentNullException.ThrowIfNull(text);
        ArgumentException.ThrowIfNullOrEmpty(block);
        name = name?.Trim();
        if (name is { Length: > MaxName }) return (null, $"A line name has at most {MaxName} characters.");
        if (name is not null && name.Any(char.IsControl)) return (null, "A line name is one line of text.");
        string newline = text.Contains("\r\n", StringComparison.Ordinal) ? "\r\n" : "\n";
        List<string> lines = [.. text.Replace("\r\n", "\n", StringComparison.Ordinal).Split('\n')];
        string? written = string.IsNullOrEmpty(name) ? null : "  line " + Word(block) + " " + SongSections.Quote(name);
        if (SongSections.FindView(lines) is not { } view)
        {
            if (written is null) return (text, null);
            while (lines.Count > 0 && lines[^1].Trim().Length == 0) lines.RemoveAt(lines.Count - 1);
            lines.AddRange([string.Empty, "view {", written, "}", string.Empty]);
            return (string.Join(newline, lines), null);
        }

        List<int> old = [.. view.Inner.Where(v => v.Depth == 1 && Words(lines[v.Index].Trim()) is ["line", var b, _] && b == block).Select(v => v.Index)];
        int at = old.Count > 0 ? old[0] : view.Close;
        for (int i = old.Count - 1; i >= 0; i--) lines.RemoveAt(old[i]);
        if (written is not null) lines.Insert(at, written);
        return (string.Join(newline, lines), null);
    }

    /// <summary>The song text with the order of the lines (<c>order a b c</c> in the view block, by the block each line is named after); an empty list takes it out.</summary>
    /// <param name="text">The song text.</param>
    /// <param name="blocks">The blocks in the order of their lines.</param>
    /// <returns>The new text.</returns>
    public static (string? Text, string? Error) WithOrder(string text, IReadOnlyList<string> blocks)
    {
        ArgumentNullException.ThrowIfNull(text);
        ArgumentNullException.ThrowIfNull(blocks);
        string newline = text.Contains("\r\n", StringComparison.Ordinal) ? "\r\n" : "\n";
        List<string> lines = [.. text.Replace("\r\n", "\n", StringComparison.Ordinal).Split('\n')];
        string? written = blocks.Count == 0 ? null : "  order " + string.Join(' ', blocks.Select(Word));
        if (SongSections.FindView(lines) is not { } view)
        {
            if (written is null) return (text, null);
            while (lines.Count > 0 && lines[^1].Trim().Length == 0) lines.RemoveAt(lines.Count - 1);
            lines.AddRange([string.Empty, "view {", written, "}", string.Empty]);
            return (string.Join(newline, lines), null);
        }

        List<int> old = [.. view.Inner.Where(v => v.Depth == 1 && Words(lines[v.Index].Trim()) is ["order", ..]).Select(v => v.Index)];
        int at = old.Count > 0 ? old[0] : view.Close;
        for (int i = old.Count - 1; i >= 0; i--) lines.RemoveAt(old[i]);
        if (written is not null) lines.Insert(at, written);
        return (string.Join(newline, lines), null);
    }

    // a bare word when it can be one, else quoted
    private static string Word(string s) => s.Length > 0 && s.All(c => char.IsAsciiLetterOrDigit(c) || c is '_' or '-' or '.') ? s : SongSections.Quote(s);

    // the words of a line: "quoted" (with \" and \\) or bare; null when a quote is not closed
    internal static List<string>? Words(string row)
    {
        List<string> words = [];
        int i = 0;
        while (i < row.Length)
        {
            if (row[i] == ' ' || row[i] == '\t') { i++; continue; }
            if (row[i] == '"')
            {
                StringBuilder sb = new();
                i++;
                bool closed = false;
                while (i < row.Length)
                {
                    char c = row[i++];
                    if (c == '\\' && i < row.Length) { sb.Append(row[i++]); continue; }
                    if (c == '"') { closed = true; break; }
                    sb.Append(c);
                }

                if (!closed) return null;
                words.Add(sb.ToString());
                continue;
            }

            int start = i;
            while (i < row.Length && row[i] != ' ' && row[i] != '\t') i++;
            words.Add(row[start..i]);
        }

        return words;
    }
}
