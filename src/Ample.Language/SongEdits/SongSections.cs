using System.Globalization;

namespace Ample.Language;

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
    public static List<SongSection> Read(IReadOnlyList<string> lines) => [.. Rows(lines).Select(r => r.Section)];

    /// <summary>Gives the reason a list of sections is not allowed, or null.</summary>
    /// <param name="list">The sections.</param>
    /// <returns>The reason, or null.</returns>
    public static string? Problem(IReadOnlyList<SongSection> list)
    {
        ArgumentNullException.ThrowIfNull(list);
        foreach (SongSection s in list)
        {
            if (string.IsNullOrWhiteSpace(s.Name)) return "A section needs a name.";
            if (s.Name.Length > MaxName || s.Name.Any(char.IsControl)) return $"The name of a section is one line of at most {MaxName} characters.";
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

    // a new section comes after the last one that is written and starts before it, else above the first (and above the comment lines that stand on that one)
    internal static string? Add(List<string> lines, SongSection section)
    {
        List<(int Index, SongSection Section)> rows = Rows(lines);
        if (Problem([.. rows.Select(r => r.Section), section]) is { } problem) return problem;
        if (rows.Count == 0)
        {
            ViewBlockLines.Add(lines, [Line(section)]);
            return null;
        }

        int before = rows.FindLastIndex(r => r.Section.At <= section.At), at = before >= 0 ? rows[before].Index + 1 : rows[0].Index;
        while (before < 0 && lines[at - 1].Trim().StartsWith('#')) at--;
        lines.Insert(at, Line(section));
        return null;
    }

    // the line of a section gets its new text at the place it has (null: the line goes)
    internal static string? Change(List<string> lines, int index, Func<SongSection, SongSection?> change)
    {
        List<(int Index, SongSection Section)> rows = Rows(lines);
        if (index < 0 || index >= rows.Count) return "That section no longer exists.";
        if (change(rows[index].Section) is not { } next)
        {
            lines.RemoveAt(rows[index].Index);
            return null;
        }

        if (Problem([.. rows.Select((r, i) => i == index ? next : r.Section)]) is { } problem) return problem;
        lines[rows[index].Index] = Line(next);
        return null;
    }

    private static string Line(SongSection s) => string.Create(CultureInfo.InvariantCulture, $"  section {ViewLines.JsString(s.Name)} at {s.At} for {s.Length}");

    private static List<(int Index, SongSection Section)> Rows(IReadOnlyList<string> lines)
    {
        List<(int, SongSection)> rows = [];
        foreach ((int index, List<string> w) in ViewBlockLines.Rows(lines, "section"))
        {
            if (w is [_, var name, "at", var from, "for", var bars]
                && int.TryParse(from, NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture, out int at)
                && int.TryParse(bars, NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture, out int length))
            {
                rows.Add((index, new SongSection(name, at, length)));
            }
        }

        return rows;
    }
}
