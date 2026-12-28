using System.Globalization;
using System.Text;

namespace Ample.Serendipity;

/// <summary>A named pattern of a drums or guitar block: its name and its grids (or strum bars) as written.</summary>
/// <param name="Name">The name (letters, digits, - and _).</param>
/// <param name="Grid">The voice grids of a drums block, the strum bars of a guitar.</param>
public sealed record NamedPattern(string Name, string Grid);

/// <summary>A section of the song of a block: the pattern it plays and for how many bars.</summary>
/// <param name="Name">A named pattern, a built-in one or <see cref="DrumPatternSet.Main"/>.</param>
/// <param name="Bars">How many bars in a row (1 to 999).</param>
public sealed record PatternSection(string Name, int Bars);

/// <summary>
/// The named patterns and the section song of a drums or guitar block (plan/native-studio-gaps.md F7), read, written and edited as text: the twin of the web's
/// <c>web/lib/pattern-model.mjs</c> and of <c>DrumSong</c> in <c>src/Ample.Audio/Engine/DrumSong.cs</c> (the same grammar:
/// <c>patterns verse=kick:x... snare:..x. / fill=kick:xxxx</c> and <c>song verse*4 fill chorus*8</c>). Every edit returns new lists and leaves its arguments alone.
/// </summary>
public static class DrumPatternSet
{
    /// <summary>The word that stands for the plain <c>pattern</c> (or <c>strum</c>) parameter of the block.</summary>
    public const string Main = "pattern";

    /// <summary>The word for bars without a hit; a pattern of the block that is called rest goes before it.</summary>
    public const string Rest = "rest";

    /// <summary>The names the engine knows without a definition.</summary>
    public static readonly IReadOnlyList<string> BuiltIn = ["beat-A", "beat-B"];

    /// <summary>True for a name the engine accepts: letters, digits, - and _ (ASCII), not empty.</summary>
    /// <param name="name">The name.</param>
    public static bool IsName(string? name) => !string.IsNullOrEmpty(name) && name.All(c => char.IsAsciiLetterOrDigit(c) || c is '-' or '_');

    /// <summary>Reads the patterns text; the parts it cannot read are left out and named in the problems.</summary>
    /// <param name="text">The text of the patterns parameter.</param>
    public static (IReadOnlyList<NamedPattern> Patterns, IReadOnlyList<string> Problems) ParsePatterns(string? text)
    {
        List<NamedPattern> patterns = [];
        List<string> problems = [];
        string body = Unquote(text);
        if (body.Length == 0) return (patterns, problems);
        foreach (string part in body.Split('/', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
        {
            int eq = part.IndexOf('=', StringComparison.Ordinal);
            string name = eq > 0 ? part[..eq].Trim() : string.Empty;
            string grid = eq > 0 ? part[(eq + 1)..].Trim() : string.Empty;
            if (!IsName(name) || grid.Length == 0)
            {
                problems.Add($"'{part}' is not name=grids");
                continue;
            }

            if (name == Main || BuiltIn.Contains(name, StringComparer.Ordinal))
            {
                problems.Add($"'{name}' is taken by the engine");
                continue;
            }

            if (patterns.Any(p => p.Name == name))
            {
                problems.Add($"'{name}' is defined twice");
                continue;
            }

            patterns.Add(new NamedPattern(name, grid));
        }

        return (patterns, problems);
    }

    /// <summary>Writes the patterns back as one line.</summary>
    /// <param name="patterns">The patterns.</param>
    public static string FormatPatterns(IEnumerable<NamedPattern> patterns) => string.Join(" / ", (patterns ?? []).Select(p => $"{p.Name}={p.Grid}"));

    /// <summary>Reads the song text (<c>verse*4 fill chorus*8</c>); tokens it cannot read are left out and named in the problems.</summary>
    /// <param name="text">The text of the song parameter.</param>
    public static (IReadOnlyList<PatternSection> Sections, IReadOnlyList<string> Problems) ParseSong(string? text)
    {
        List<PatternSection> sections = [];
        List<string> problems = [];
        foreach (string token in Unquote(text).Split([' ', '\t', '\r', '\n', ','], StringSplitOptions.RemoveEmptyEntries))
        {
            int star = token.IndexOf('*', StringComparison.Ordinal);
            string name = star < 0 ? token : token[..star];
            int bars = 1;
            bool barsOk = star < 0 || (int.TryParse(token[(star + 1)..], NumberStyles.None, CultureInfo.InvariantCulture, out bars) && bars is >= 1 and <= 999);
            if (!IsName(name) || !barsOk)
            {
                problems.Add($"'{token}' is not name or name*bars");
                continue;
            }

            sections.Add(new PatternSection(name, bars));
        }

        return (sections, problems);
    }

    /// <summary>Writes the sections back (a section of one bar without its *1).</summary>
    /// <param name="sections">The sections.</param>
    public static string FormatSong(IEnumerable<PatternSection> sections) =>
        string.Join(' ', (sections ?? []).Select(s => s.Bars > 1 ? s.Name + "*" + s.Bars.ToString(CultureInfo.InvariantCulture) : s.Name));

    /// <summary>The bar each section starts at (1 is the first bar of the block), for the strip of sections.</summary>
    /// <param name="sections">The sections.</param>
    public static IReadOnlyList<(int Index, PatternSection Section, int Start)> Ranges(IReadOnlyList<PatternSection> sections)
    {
        ArgumentNullException.ThrowIfNull(sections);
        List<(int, PatternSection, int)> ranges = [];
        int start = 1;
        for (int i = 0; i < sections.Count; i++)
        {
            ranges.Add((i, sections[i], start));
            start += sections[i].Bars;
        }

        return ranges;
    }

    /// <summary>The pattern a bar plays, counted from the first bar of the block (0); the song repeats; no song: the plain pattern.</summary>
    /// <param name="sections">The sections.</param>
    /// <param name="bar">The bar, 0 first.</param>
    public static string NameAtBar(IReadOnlyList<PatternSection> sections, long bar)
    {
        ArgumentNullException.ThrowIfNull(sections);
        long total = sections.Sum(s => (long)s.Bars);
        if (total == 0) return Main;
        long at = ((bar % total) + total) % total;
        foreach (PatternSection s in sections)
        {
            if (at < s.Bars) return s.Name;
            at -= s.Bars;
        }

        return Main;
    }

    /// <summary>A name that is not taken yet: the base made safe, then base-2, base-3 and so on.</summary>
    /// <param name="baseName">The wished name.</param>
    /// <param name="taken">The names in use.</param>
    public static string UniqueName(string? baseName, IEnumerable<string> taken)
    {
        StringBuilder safe = new();
        bool dash = false;
        foreach (char c in baseName ?? string.Empty)
        {
            if (char.IsAsciiLetterOrDigit(c) || c is '-' or '_')
            {
                safe.Append(c);
                dash = false;
            }
            else if (!dash)
            {
                safe.Append('-');
                dash = true;
            }
        }

        string clean = safe.ToString().Trim('-');
        if (clean.Length == 0) clean = "pattern";
        HashSet<string> used = new(taken ?? [], StringComparer.Ordinal) { Main, Rest };
        foreach (string b in BuiltIn) used.Add(b);
        if (!used.Contains(clean)) return clean;
        for (int i = 2; ; i++)
        {
            string next = clean + "-" + i.ToString(CultureInfo.InvariantCulture);
            if (!used.Contains(next)) return next;
        }
    }

    /// <summary>The names a section can point at: the plain pattern, the defined ones and (for the drums) the built-in ones.</summary>
    /// <param name="patterns">The defined patterns.</param>
    /// <param name="builtIns">Whether the built-in patterns are offered (the drums; not the guitar).</param>
    public static IReadOnlyList<string> SectionNames(IEnumerable<NamedPattern> patterns, bool builtIns = true)
    {
        List<string> names = [Main, .. (patterns ?? []).Select(p => p.Name)];
        if (builtIns) names.AddRange(BuiltIn);
        if (!names.Contains(Rest)) names.Add(Rest);
        return names;
    }

    /// <summary>What would stop the engine: a section that names no pattern.</summary>
    /// <param name="patterns">The defined patterns.</param>
    /// <param name="sections">The sections.</param>
    public static IReadOnlyList<string> Check(IEnumerable<NamedPattern> patterns, IEnumerable<PatternSection> sections)
    {
        HashSet<string> known = new(SectionNames(patterns), StringComparer.Ordinal);
        return [.. (sections ?? []).Where(s => !known.Contains(s.Name)).Select(s => $"the song names '{s.Name}', which is not a pattern")];
    }

    /// <summary>Adds a pattern under a free name.</summary>
    /// <param name="patterns">The patterns.</param>
    /// <param name="name">The wished name.</param>
    /// <param name="grid">Its grids.</param>
    public static (IReadOnlyList<NamedPattern> Patterns, string Name) Add(IReadOnlyList<NamedPattern> patterns, string name, string grid)
    {
        ArgumentNullException.ThrowIfNull(patterns);
        string unique = UniqueName(name, patterns.Select(p => p.Name));
        return ([.. patterns, new NamedPattern(unique, grid)], unique);
    }

    /// <summary>A copy of a pattern (name-copy) with the grids it shows.</summary>
    /// <param name="patterns">The patterns.</param>
    /// <param name="from">The name of the pattern copied (main for the plain one).</param>
    /// <param name="grid">Its grids.</param>
    public static (IReadOnlyList<NamedPattern> Patterns, string Name) Duplicate(IReadOnlyList<NamedPattern> patterns, string from, string grid) => Add(patterns, from + "-copy", grid);

    /// <summary>Renames a pattern and every section that plays it; null when the new name is not allowed or taken.</summary>
    /// <param name="patterns">The patterns.</param>
    /// <param name="sections">The sections.</param>
    /// <param name="from">The old name.</param>
    /// <param name="to">The new name.</param>
    public static (IReadOnlyList<NamedPattern> Patterns, IReadOnlyList<PatternSection> Sections)? Rename(
        IReadOnlyList<NamedPattern> patterns, IReadOnlyList<PatternSection> sections, string from, string to)
    {
        ArgumentNullException.ThrowIfNull(patterns);
        ArgumentNullException.ThrowIfNull(sections);
        if (!IsName(to) || to is Main or Rest || BuiltIn.Contains(to, StringComparer.Ordinal) || patterns.Any(p => p.Name == to)) return null;
        if (patterns.All(p => p.Name != from)) return null;
        return ([.. patterns.Select(p => p.Name == from ? p with { Name = to } : p)], [.. sections.Select(s => s.Name == from ? s with { Name = to } : s)]);
    }

    /// <summary>Deletes a pattern and the sections that play it.</summary>
    /// <param name="patterns">The patterns.</param>
    /// <param name="sections">The sections.</param>
    /// <param name="name">The pattern.</param>
    public static (IReadOnlyList<NamedPattern> Patterns, IReadOnlyList<PatternSection> Sections) Delete(
        IReadOnlyList<NamedPattern> patterns, IReadOnlyList<PatternSection> sections, string name)
    {
        ArgumentNullException.ThrowIfNull(patterns);
        ArgumentNullException.ThrowIfNull(sections);
        return ([.. patterns.Where(p => p.Name != name)], [.. sections.Where(s => s.Name != name)]);
    }

    /// <summary>The patterns with the grids of one replaced.</summary>
    /// <param name="patterns">The patterns.</param>
    /// <param name="name">The pattern.</param>
    /// <param name="grid">Its new grids.</param>
    public static IReadOnlyList<NamedPattern> SetGrid(IReadOnlyList<NamedPattern> patterns, string name, string grid)
    {
        ArgumentNullException.ThrowIfNull(patterns);
        return [.. patterns.Select(p => p.Name == name ? p with { Grid = grid } : p)];
    }

    /// <summary>A section added at a place (the end when the place is past it).</summary>
    /// <param name="sections">The sections.</param>
    /// <param name="name">The pattern it plays.</param>
    /// <param name="bars">Its bars (1 to 999).</param>
    /// <param name="at">The place, or -1 for the end.</param>
    public static IReadOnlyList<PatternSection> AddSection(IReadOnlyList<PatternSection> sections, string name, int bars = 1, int at = -1)
    {
        ArgumentNullException.ThrowIfNull(sections);
        List<PatternSection> list = [.. sections];
        int place = at < 0 ? list.Count : Math.Min(list.Count, at);
        list.Insert(place, new PatternSection(name, Math.Clamp(bars, 1, 999)));
        return list;
    }

    /// <summary>The sections without one.</summary>
    /// <param name="sections">The sections.</param>
    /// <param name="index">The section.</param>
    public static IReadOnlyList<PatternSection> RemoveSection(IReadOnlyList<PatternSection> sections, int index)
    {
        ArgumentNullException.ThrowIfNull(sections);
        return [.. sections.Where((_, i) => i != index)];
    }

    /// <summary>A section moved to another place.</summary>
    /// <param name="sections">The sections.</param>
    /// <param name="from">Its place.</param>
    /// <param name="to">The new place.</param>
    public static IReadOnlyList<PatternSection> MoveSection(IReadOnlyList<PatternSection> sections, int from, int to)
    {
        ArgumentNullException.ThrowIfNull(sections);
        if (from < 0 || from >= sections.Count) return sections;
        List<PatternSection> list = [.. sections];
        PatternSection moved = list[from];
        list.RemoveAt(from);
        list.Insert(Math.Clamp(to, 0, list.Count), moved);
        return list;
    }

    /// <summary>A section with another number of bars (1 to 999).</summary>
    /// <param name="sections">The sections.</param>
    /// <param name="index">The section.</param>
    /// <param name="bars">The bars.</param>
    public static IReadOnlyList<PatternSection> SetBars(IReadOnlyList<PatternSection> sections, int index, int bars)
    {
        ArgumentNullException.ThrowIfNull(sections);
        return [.. sections.Select((s, i) => i == index ? s with { Bars = Math.Clamp(bars, 1, 999) } : s)];
    }

    /// <summary>A section that plays another pattern.</summary>
    /// <param name="sections">The sections.</param>
    /// <param name="index">The section.</param>
    /// <param name="name">The pattern.</param>
    public static IReadOnlyList<PatternSection> SetSectionName(IReadOnlyList<PatternSection> sections, int index, string name)
    {
        ArgumentNullException.ThrowIfNull(sections);
        return [.. sections.Select((s, i) => i == index ? s with { Name = name } : s)];
    }

    private static string Unquote(string? text) => (text ?? string.Empty).Trim().Trim('"').Trim();
}
