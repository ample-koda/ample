using System.Globalization;
using System.Text;

namespace Ample.Serendipity;

/// <summary>A named stretch of bars of the song: <c>section "Drop" at 33 for 32</c> in the view block.</summary>
/// <param name="Name">The name.</param>
/// <param name="At">The first bar (1-based).</param>
/// <param name="Length">The number of bars.</param>
public sealed record SongSection(string Name, int At, int Length)
{
    /// <summary>Gets the last bar of the section.</summary>
    public int Last => At + Length - 1;
}

/// <summary>
/// The sections of a song as bands above the ruler of the arrangement (plan/native-studio-gaps.md C4, as web/app/view-sections.js and web/lib/view-sections.mjs).
/// They live in the view block of the song, so they change no sound. Only the <c>section</c> lines of the block are read and written: the groups, sizes, pins, line names and
/// anything else in the block stay exactly as they are. The rules are those of the language (AMP1121 to AMP1123): bars 1 to 256, at least one bar, a name, no two overlap.
/// </summary>
public static class SongSections
{
    /// <summary>The last bar a section may end on (the same limit as a part).</summary>
    public const int LastBar = 256;

    /// <summary>The longest name.</summary>
    public const int MaxName = 60;

    /// <summary>Reads the sections of a song text, in the order they are written.</summary>
    /// <param name="lines">The lines of the song.</param>
    /// <returns>The sections.</returns>
    public static List<SongSection> Read(IReadOnlyList<string> lines)
    {
        ArgumentNullException.ThrowIfNull(lines);
        List<SongSection> found = [];
        if (FindView(lines) is not { } view) return found;
        foreach ((int index, int depth) in view.Inner)
        {
            if (depth != 1) continue;
            if (Parse(lines[index].Trim()) is { } section) found.Add(section);
        }

        return found;
    }

    /// <summary>Gives the reason a list of sections is not allowed, or null.</summary>
    /// <param name="list">The sections.</param>
    /// <returns>The reason, or null.</returns>
    public static string? Problem(IReadOnlyList<SongSection> list)
    {
        ArgumentNullException.ThrowIfNull(list);
        foreach (SongSection s in list)
        {
            if (string.IsNullOrWhiteSpace(s.Name)) return "A section needs a name.";
            bool oneLine = !s.Name.Contains('\n', StringComparison.Ordinal) && !s.Name.Contains('\r', StringComparison.Ordinal);
            if (s.Name.Length > MaxName || !oneLine) return $"The name of a section is one line of at most {MaxName} characters.";
            if (s.At < 1 || s.Length < 1 || (long)s.At + s.Length - 1 > LastBar) return $"The section \"{s.Name}\" must lie inside the bars 1 to {LastBar}.";
        }

        List<SongSection> sorted = [.. list.OrderBy(s => s.At)];
        for (int i = 1; i < sorted.Count; i++)
        {
            if (sorted[i].At < sorted[i - 1].At + sorted[i - 1].Length) return $"The sections \"{sorted[i - 1].Name}\" and \"{sorted[i].Name}\" overlap.";
        }

        return null;
    }

    /// <summary>Gives a name no section has yet: Section 1, Section 2, ...</summary>
    /// <param name="list">The sections.</param>
    /// <returns>The name.</returns>
    public static string FreshName(IReadOnlyList<SongSection> list)
    {
        ArgumentNullException.ThrowIfNull(list);
        HashSet<string> names = [.. list.Select(s => s.Name)];
        for (int n = list.Count + 1; ; n++)
        {
            string name = "Section " + n.ToString(CultureInfo.InvariantCulture);
            if (!names.Contains(name)) return name;
        }
    }

    /// <summary>Gives the index of the section that holds a bar, or -1.</summary>
    /// <param name="list">The sections.</param>
    /// <param name="bar">The bar (1-based).</param>
    /// <returns>The index, or -1.</returns>
    public static int At(IReadOnlyList<SongSection> list, int bar)
    {
        ArgumentNullException.ThrowIfNull(list);
        for (int i = 0; i < list.Count; i++)
        {
            if (bar >= list[i].At && bar <= list[i].Last) return i;
        }

        return -1;
    }

    /// <summary>
    /// The song text with these sections: the section lines of the view block are replaced (sorted by their first bar, at the top of the block), the rest of the block and of the
    /// song stays as it is. A song without a view block gets one at its end; a block that held only sections and has none left is removed.
    /// </summary>
    /// <param name="text">The song text.</param>
    /// <param name="sections">The sections.</param>
    /// <returns>The new text, or why it was refused.</returns>
    public static (string? Text, string? Error) With(string text, IReadOnlyList<SongSection> sections)
    {
        ArgumentNullException.ThrowIfNull(text);
        ArgumentNullException.ThrowIfNull(sections);
        if (Problem(sections) is { } problem) return (null, problem);
        string newline = text.Contains("\r\n", StringComparison.Ordinal) ? "\r\n" : "\n";
        List<string> lines = [.. text.Replace("\r\n", "\n", StringComparison.Ordinal).Split('\n')];
        List<string> written = [.. sections.OrderBy(s => s.At).ThenBy(s => s.Length).Select(Line)];
        if (FindView(lines) is not { } view)
        {
            if (written.Count == 0) return (text, null);
            while (lines.Count > 0 && lines[^1].Trim().Length == 0) lines.RemoveAt(lines.Count - 1);
            lines.Add(string.Empty);
            lines.Add("view {");
            lines.AddRange(written);
            lines.Add("}");
            lines.Add(string.Empty);
            return (string.Join(newline, lines), null);
        }

        (int open, int close, List<(int Index, int Depth)> inner) = view;
        HashSet<int> old = [.. inner.Where(v => v.Depth == 1 && Parse(lines[v.Index].Trim()) is not null).Select(v => v.Index)];
        bool othersLeft = inner.Any(v => !old.Contains(v.Index) && lines[v.Index].Trim().Length > 0);
        if (written.Count == 0 && !othersLeft)
        {
            // the block held only sections: it goes, with the blank line before it
            int from = open;
            while (from > 0 && lines[from - 1].Trim().Length == 0) from--;
            lines.RemoveRange(from, Math.Min(lines.Count, close + 1) - from);
            if (lines.Count == 0 || lines[^1].Length > 0) lines.Add(string.Empty);
            return (string.Join(newline, lines), null);
        }

        for (int i = lines.Count - 1; i >= 0; i--)
        {
            if (old.Contains(i)) lines.RemoveAt(i);
        }

        lines.InsertRange(open + 1, written);
        return (string.Join(newline, lines), null);
    }

    private static string Line(SongSection s) =>
        "  section " + Quote(s.Name) + " at " + s.At.ToString(CultureInfo.InvariantCulture) + " for " + s.Length.ToString(CultureInfo.InvariantCulture);

    internal static string Quote(string name)
    {
        StringBuilder sb = new("\"");
        foreach (char c in name)
        {
            if (c is '"' or '\\') sb.Append('\\');
            sb.Append(c);
        }

        return sb.Append('"').ToString();
    }

    // a section line: section "Name" at <bar> for <bars> (the name quoted, with \" and \\ escapes, or one bare word)
    private static SongSection? Parse(string trimmed)
    {
        if (!trimmed.StartsWith("section ", StringComparison.Ordinal)) return null;
        string rest = trimmed["section ".Length..].TrimStart();
        string name;
        if (rest.StartsWith('"'))
        {
            StringBuilder sb = new();
            int i = 1;
            bool closed = false;
            while (i < rest.Length)
            {
                char c = rest[i++];
                if (c == '\\' && i < rest.Length) { sb.Append(rest[i++]); continue; }
                if (c == '"') { closed = true; break; }
                sb.Append(c);
            }

            if (!closed) return null;
            name = sb.ToString();
            rest = rest[i..];
        }
        else
        {
            int space = rest.IndexOf(' ', StringComparison.Ordinal);
            if (space <= 0) return null;
            name = rest[..space];
            rest = rest[space..];
        }

        string[] words = rest.Split(' ', StringSplitOptions.RemoveEmptyEntries);
        if (words.Length != 4 || words[0] != "at" || words[2] != "for") return null;
        return int.TryParse(words[1], NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture, out int at)
            && int.TryParse(words[3], NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture, out int length)
            ? new SongSection(name, at, length)
            : null;
    }

    // the first top-level "view {" block: the line that opens it, the line that closes it, and the lines inside with their depth (1: a line of the block itself, 2 or more: inside
    // a group of it); null when the song has none or it is not closed
    internal static (int Open, int Close, List<(int Index, int Depth)> Inner)? FindView(IReadOnlyList<string> lines)
    {
        int open = -1, depth = 0;
        List<(int, int)> inner = [];
        for (int i = 0; i < lines.Count; i++)
        {
            string row = lines[i].Trim();
            if (open < 0)
            {
                if (row == "view {")
                {
                    open = i;
                    depth = 1;
                }

                continue;
            }

            if (row == "}" && depth == 1) return (open, i, inner);
            if (row.EndsWith('{')) { inner.Add((i, depth)); depth++; continue; }
            if (row == "}") { inner.Add((i, depth)); depth--; continue; }
            inner.Add((i, depth));
        }

        return null;
    }
}
