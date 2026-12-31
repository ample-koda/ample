using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;

namespace Ample.Language;

/// <summary>
/// A section inside a block (plan instrument-depth D1): <c>voice kick { preset 808-kick  decay 900ms }</c>, on one line or over several, and sections may hold sections.
/// It sits next to the flat <see cref="BlockNode.Parameters"/>, which stay exactly as they were. JavaScript twin: <c>web/lib/sections.mjs</c>; shared corpus
/// <c>spec-tests/sections/cases.json</c>.
/// </summary>
public sealed class SectionNode
{
    /// <summary>Gets or sets the kind (<c>voice</c>, <c>osc</c>, <c>unison</c>).</summary>
    public string Kind { get; set; } = string.Empty;

    /// <summary>Gets or sets the label after the kind (<c>kick</c>, <c>1</c>), or null.</summary>
    public string? Label { get; set; }

    /// <summary>Gets or sets the path of the section (<c>voice.kick</c>, <c>osc1.unison</c>): a numbered section is kind and number, a named one kind, a dot and name.</summary>
    public string Path { get; set; } = string.Empty;

    /// <summary>Gets the options of the section, in source order (their <see cref="Parameter.ValueColumn"/> is where the value starts).</summary>
    public List<Parameter> Parameters { get; } = [];

    /// <summary>Gets the sections inside it.</summary>
    public List<SectionNode> Sections { get; } = [];

    /// <summary>Gets or sets the 0-based line and column of the kind.</summary>
    public int Line { get; set; }

    /// <summary>Gets or sets the column (0-based) of the kind.</summary>
    public int Column { get; set; }

    /// <summary>Gets or sets the 0-based line of the closing brace.</summary>
    public int CloseLine { get; set; }

    /// <summary>Gets or sets the column (0-based) of the closing brace.</summary>
    public int CloseColumn { get; set; }

    /// <summary>Gets a value indicating whether the section is written on one line.</summary>
    public bool OneLine => Line == CloseLine;

    /// <summary>Every section in this one and below it, depth first.</summary>
    /// <returns>The sections.</returns>
    public IEnumerable<SectionNode> All() => Sections.SelectMany(s => s.All().Prepend(s));

    /// <summary>The path segment of a kind and label.</summary>
    /// <param name="kind">The kind.</param>
    /// <param name="label">The label or null.</param>
    /// <returns>The segment.</returns>
    public static string Segment(string kind, string? label) =>
        label is null ? kind : label.All(char.IsAsciiDigit) ? kind + label : kind + "." + label;
}

/// <summary>What a template says about the sections of a block (in the template, <c>"sections"</c>): the kinds it takes, how they are labelled and what they hold.</summary>
/// <param name="Kind">The kind.</param>
/// <param name="Label">none, name or number.</param>
/// <param name="Sections">The kinds it holds.</param>
/// <param name="Limit">The option of <see cref="VoiceLimits"/> that caps how many of these one parent may hold (oscillators, filters ...), or null.</param>
/// <param name="Options">The options the section takes (<c>"options"</c>); empty when the template does not list them, and then any option is read.</param>
public sealed record SectionSpec(string Kind, string Label, IReadOnlyList<SectionSpec> Sections, string? Limit = null, IReadOnlyList<SectionOption>? Options = null);

/// <summary>One option of a section, as the template lists it: completion offers it, hover shows its doc, and an option the list does not hold is an error.</summary>
/// <param name="Name">The name.</param>
/// <param name="Doc">What it does.</param>
/// <param name="Kind">choice, number or text.</param>
/// <param name="Choices">The words of a choice.</param>
/// <param name="Unit">The unit of a number (ms, dB, %), or null.</param>
/// <param name="Min">The lowest value of a number, or null.</param>
/// <param name="Max">The highest value of a number, or null.</param>
/// <param name="Default">The value when the section does not write the option (as written in a song), or null.</param>
public sealed record SectionOption(
    string Name, string Doc, string Kind = "text", IReadOnlyList<string>? Choices = null, string? Unit = null, double? Min = null, double? Max = null, string? Default = null)
{
    /// <summary>Gets the units the option takes when it takes more than one kind (<c>"units"</c>, as <see cref="TemplateParameterSpec.Units"/>), or null.</summary>
    public IReadOnlyList<string>? Units { get; init; }

    /// <summary>Gets a value indicating whether a number option also takes a start and an end (<c>"range"</c>: <c>cutoff 2200Hz..190Hz</c>).</summary>
    public bool Range { get; init; }
}

/// <summary>One problem found while reading a section: the place (0-based) and an id (the corpus compares ids, the parser turns them into diagnostics).</summary>
/// <param name="Line">The line.</param>
/// <param name="Column">The column.</param>
/// <param name="Id">not-closed, missing-value, duplicate, bad-header, bad-item, unknown-kind, bad-label, unknown-option, bad-choice.</param>
/// <param name="Message">The message.</param>
public sealed record SectionProblem(int Line, int Column, string Id, string Message);

/// <summary>
/// The one reader and the one edit function of sections. Inside a section the items are separated by a line break or by two or more spaces (as in the
/// composition line); a <c>#</c> after a space starts a comment; text in quotes is taken as it is; <c>{</c> opens and <c>}</c> closes a section.
/// </summary>
public static partial class Sections
{
    /// <summary>The most sections inside each other.</summary>
    public const int MaxDepth = 8;

    [GeneratedRegex(@"\A([A-Za-z][\w-]*)(?:[ \t]+([A-Za-z0-9][\w.-]*))?[ \t]*\{", RegexOptions.None, matchTimeoutMilliseconds: 1000)]
    private static partial Regex HeaderPattern();

    /// <summary>Whether a block line starts a section (<c>kind [label] {</c>).</summary>
    /// <param name="trimmed">The line without its indent.</param>
    /// <returns>The kind, or null.</returns>
    public static string? StartOf(string trimmed) => HeaderPattern().Match(trimmed ?? string.Empty) is { Success: true } m ? m.Groups[1].Value : null;

    /// <summary>Reads the section that starts at a line and column (the first letter of its kind).</summary>
    /// <param name="lines">The lines of the text.</param>
    /// <param name="line">The line.</param>
    /// <param name="column">The column.</param>
    /// <param name="problems">The problems found.</param>
    /// <param name="parent">The path of the section it is in, or empty.</param>
    /// <returns>The section and the line where it ends (the line of its closing brace, or the last line when it is not closed).</returns>
    public static (SectionNode Section, int EndLine) Read(IReadOnlyList<string> lines, int line, int column, List<SectionProblem> problems, string parent = "")
    {
        ArgumentNullException.ThrowIfNull(lines);
        ArgumentNullException.ThrowIfNull(problems);
        using Quotes.Scope reading = Quotes.ForLines(lines);   // the lines of a whole song: its own version when the caller did not say one
        Cursor at = new(lines, line, column);
        SectionNode node = ReadSection(at, problems, parent, 1);
        return (node, Math.Min(at.Line, lines.Count - 1));
    }

    private sealed class Cursor(IReadOnlyList<string> lines, int line, int column)
    {
        public int Line = line;
        public int Column = column;

        public bool End => Line >= lines.Count;

        public string Text => End ? string.Empty : lines[Line];

        public char Peek => End || Column >= Text.Length ? '\n' : Text[Column];

        public void NextLine()
        {
            Line++;
            Column = 0;
        }
    }

    private static SectionNode ReadSection(Cursor at, List<SectionProblem> problems, string parent, int depth)
    {
        EvaluationAllowance.Read(1 + (parent.Length / 16));
        (int Length, string Kind, string? Label) header = HeaderAt(at.Text, at.Column);
        SectionNode node = new() { Line = at.Line, Column = at.Column, CloseLine = at.Line, CloseColumn = at.Column };
        if (header.Length == 0)
        {
            problems.Add(new SectionProblem(at.Line, at.Column, "bad-header", "a section starts with its kind, an optional name or number and {, like voice kick {"));
            at.NextLine();
            return node;
        }

        node.Kind = header.Kind;
        node.Label = header.Label;
        string segment = SectionNode.Segment(node.Kind, node.Label);
        node.Path = parent.Length == 0 ? segment : parent + "." + segment;
        at.Column += header.Length;
        if (depth > MaxDepth)
        {
            // what is in it is not read: text from outside must never decide how deep this calls itself (the stack of the process ends the whole server)
            problems.Add(new SectionProblem(node.Line, node.Column, "too-deep", $"sections may be at most {MaxDepth} deep"));
            SkipToClose(at, node, problems);
            return node;
        }

        HashSet<string> sections = new(StringComparer.Ordinal), options = new(StringComparer.Ordinal);
        while (true)
        {
            // between items: spaces, a comment, the end of a line
            while (!at.End && (at.Peek is ' ' or '\t' or ';' || at.Peek == '\n' || (at.Peek == '#' && (at.Column == 0 || at.Text[at.Column - 1] is ' ' or '\t'))))
            {
                if (at.Peek == '\n' || at.Peek == '#') at.NextLine();
                else at.Column++;
            }

            if (at.End)
            {
                NotClosed(at, node, problems);
                return node;
            }

            if (at.Peek == '}')
            {
                node.CloseLine = at.Line;
                node.CloseColumn = at.Column;
                at.Column++;
                return node;
            }

            if (HeaderAt(at.Text, at.Column).Length > 0)
            {
                SectionNode child = ReadSection(at, problems, node.Path, depth + 1);
                if (!sections.Add(child.Path))
                {
                    problems.Add(new SectionProblem(child.Line, child.Column, "duplicate", $"the section {child.Path} is written twice"));
                }

                node.Sections.Add(child);
                continue;
            }

            ReadItem(at, node, problems, options);
        }
    }

    private static void NotClosed(Cursor at, SectionNode node, List<SectionProblem> problems)
    {
        problems.Add(new SectionProblem(node.Line, node.Column, "not-closed", $"the section {node.Path} is not closed with }}"));
        node.CloseLine = at.Line - 1;
        node.CloseColumn = 0;
    }

    // from just after the { of a section to just after its }, by counting braces; text in quotes (to the end of its line) and comments do not count
    private static void SkipToClose(Cursor at, SectionNode node, List<SectionProblem> problems)
    {
        int open = 1;
        for (; !at.End; at.NextLine())
        {
            EvaluationAllowance.Read();
            string text = at.Text;
            bool quoted = false;
            for (int i = at.Column; i < text.Length; i++)
            {
                if (Quotes.EscapeFrom4(text, ref i, quoted)) continue;
                char c = text[i];
                if (c == '"') quoted = !quoted;
                else if (quoted) continue;
                else if (c == '#' && (i == 0 || text[i - 1] is ' ' or '\t')) break;
                else if (c == '{') open++;
                else if (c == '}' && --open == 0)
                {
                    node.CloseLine = at.Line;
                    node.CloseColumn = i;
                    at.Column = i + 1;
                    return;
                }
            }
        }

        NotClosed(at, node, problems);
    }

    // the header (kind, an optional label and {) that starts at a column, or a length of 0. It is HeaderPattern read by hand: the pattern needs a copy of the rest of the
    // line for every item, and a long line with many items made that quadratic (issue 3269)
    private static (int Length, string Kind, string? Label) HeaderAt(string text, int column)
    {
        if (column >= text.Length || !char.IsAsciiLetter(text[column])) return default;
        int i = column + 1;
        while (i < text.Length && (WordCharacter(text[i]) || text[i] == '-')) i++;
        int kindEnd = i;
        while (i < text.Length && text[i] is ' ' or '\t') i++;
        string? label = null;
        if (i > kindEnd && i < text.Length && char.IsAsciiLetterOrDigit(text[i]))
        {
            int from = i++;
            while (i < text.Length && (WordCharacter(text[i]) || text[i] is '-' or '.')) i++;
            label = text[from..i];
            while (i < text.Length && text[i] is ' ' or '\t') i++;
        }

        return i < text.Length && text[i] == '{' ? (i + 1 - column, text[column..kindEnd], label) : default;
    }

    private static bool WordCharacter(char c) => char.IsAscii(c) ? char.IsAsciiLetterOrDigit(c) || c == '_' : WordPattern().IsMatch(c.ToString());

    [GeneratedRegex(@"\A\w\z", RegexOptions.None, matchTimeoutMilliseconds: 1000)]
    private static partial Regex WordPattern();

    // a ; followed by a space, a tab, } or the end of the line ends an option (as it ends a statement of a block); 60:100;tie=1 keeps its ;
    private static bool EndsItem(string text, int i) => text[i] == ';' && (i + 1 >= text.Length || text[i + 1] is ' ' or '\t' or '}' or ';');

    private static void ReadItem(Cursor at, SectionNode node, List<SectionProblem> problems, HashSet<string> options)
    {
        EvaluationAllowance.Read();
        string text = at.Text;
        int start = at.Column, i = start;
        while (i < text.Length && (char.IsAsciiLetterOrDigit(text[i]) || text[i] is '-' or '_')) i++;
        if (i == start)
        {
            problems.Add(new SectionProblem(at.Line, start, "bad-item", $"\"{text[start]}\" does not start an option (a name and a value, like decay 900ms)"));
            at.Column = start + 1;
            return;
        }

        string name = text[start..i];
        if (i < text.Length && text[i] is ' ' or '\t' && !(i + 1 < text.Length && text[i + 1] is ' ' or '\t')) i++;   // one space before the value; two end the option
        int valueStart = i, valueEnd = i;
        bool quoted = false;
        while (i < text.Length)
        {
            if (Quotes.EscapeFrom4(text, ref i, quoted))
            {
                valueEnd = ++i;
                continue;
            }

            char c = text[i];
            if (c == '"') quoted = !quoted;
            else if (!quoted && (c is '{' or '}' || (c is ' ' or '\t' && i + 1 < text.Length && text[i + 1] is ' ' or '\t') || (c == '#' && text[i - 1] is ' ' or '\t') || EndsItem(text, i)))
            {
                break;
            }

            i++;
            if (c is not (' ' or '\t')) valueEnd = i;
        }

        at.Column = i < text.Length && text[i] == '{' ? i + 1 : i;   // a stray { is reported below and skipped
        string value = text[valueStart..valueEnd];
        if (i < text.Length && text[i] == '{')
        {
            problems.Add(new SectionProblem(at.Line, i, "bad-header", $"\"{name} {value}\" is not a section header: write kind, an optional name or number and {{"));
            return;
        }

        if (value.Length == 0)
        {
            problems.Add(new SectionProblem(at.Line, start, "missing-value", $"the option {name} of {node.Path} has no value"));
            return;
        }

        if (!options.Add(name))
        {
            problems.Add(new SectionProblem(at.Line, start, "duplicate", $"the option {name} of {node.Path} is written twice"));
            return;
        }

        node.Parameters.Add(new Parameter(name, value, at.Line) { ValueColumn = valueStart });
    }

    /// <summary>Checks the sections of a block against what its template takes: unknown kinds, a label of the wrong sort, the same path twice.</summary>
    /// <param name="sections">The sections.</param>
    /// <param name="specs">What the template takes.</param>
    /// <param name="problems">The problems found.</param>
    public static void Check(IReadOnlyList<SectionNode> sections, IReadOnlyList<SectionSpec> specs, List<SectionProblem> problems)
    {
        ArgumentNullException.ThrowIfNull(sections);
        ArgumentNullException.ThrowIfNull(problems);
        HashSet<string> seen = new(StringComparer.Ordinal);
        foreach (SectionNode s in sections)
        {
            EvaluationAllowance.Read(1 + s.Parameters.Count);
            if (!seen.Add(s.Path)) problems.Add(new SectionProblem(s.Line, s.Column, "duplicate", $"the section {s.Path} is written twice"));
            SectionSpec? spec = specs?.FirstOrDefault(x => x.Kind == s.Kind);
            if (spec is null)
            {
                string known = specs is { Count: > 0 } ? "it takes " + string.Join(", ", specs.Select(x => x.Kind)) : "it takes none here";
                problems.Add(new SectionProblem(s.Line, s.Column, "unknown-kind", $"there is no section \"{s.Kind}\" here ({known})"));
                continue;
            }

            bool labelOk = spec.Label switch
            {
                "none" => s.Label is null,
                "number" => s.Label is not null && s.Label.All(char.IsAsciiDigit),
                _ => s.Label is not null,
            };
            if (!labelOk) problems.Add(new SectionProblem(s.Line, s.Column, "bad-label", $"a {s.Kind} section is written {Example(spec)}"));
            if (spec.Options is { Count: > 0 } options)
            {
                foreach (Parameter p in s.Parameters)
                {
                    // a word a choice option does not take (preset 808-kik) would be read as nothing at all, as AMP2104 for a block
                    if (options.FirstOrDefault(o => o.Name == p.Name) is { Choices: { Count: > 0 } words } && !words.Contains(p.Value.Trim().Trim((char)34), StringComparer.Ordinal))
                    {
                        problems.Add(new SectionProblem(p.Line, s.Column, "bad-choice", $"{p.Name} {p.Value.Trim()}: a {s.Kind} section takes {string.Join(", ", words)}"));
                    }
                }

                foreach (Parameter p in s.Parameters.Where(p => options.All(o => o.Name != p.Name)))
                {
                    string takes = string.Join(", ", options.Select(o => o.Name));
                    problems.Add(new SectionProblem(p.Line, s.Column, "unknown-option", $"a {s.Kind} section has no option \"{p.Name}\" (it takes {takes})"));
                }
            }

            Check(s.Sections, spec.Sections, problems);
        }
    }

    /// <summary>The sections over a limit of the project (plan instrument-depth D3): per parent, the sections of a kind whose spec has a limit are counted.</summary>
    /// <param name="sections">The sections of one parent.</param>
    /// <param name="specs">What the template takes there.</param>
    /// <param name="project">The <c>limits</c> of the project settings, or null.</param>
    /// <param name="where">The parent, for the message.</param>
    /// <returns>The first section past each limit and the sentence.</returns>
    public static IReadOnlyList<(SectionNode Section, string Message)> OverLimits(
        IReadOnlyList<SectionNode> sections, IReadOnlyList<SectionSpec> specs, IReadOnlyDictionary<string, string>? project, string where)
    {
        List<(SectionNode, string)> over = [];
        foreach (SectionSpec spec in specs ?? [])
        {
            SectionNode[] same = [.. (sections ?? []).Where(s => s.Kind == spec.Kind)];
            if (spec.Limit is not null && VoiceLimits.Over(spec.Limit, same.Length, project, where) is { } message) over.Add((same[VoiceLimits.Max(spec.Limit, project)], message));
            foreach (SectionNode s in same) over.AddRange(OverLimits(s.Sections, spec.Sections, project, s.Path));
        }

        return over;
    }

    /// <summary>
    /// The sections over a limit of the project when one section more is written in a block: what <see cref="OverLimits(IReadOnlyList{SectionNode}, IReadOnlyList{SectionSpec},
    /// IReadOnlyDictionary{string, string}?, string)"/> finds in and at that section, without going over the ones before it again.
    /// </summary>
    /// <param name="section">The section.</param>
    /// <param name="place">How many sections of its kind the block has with it.</param>
    /// <param name="specs">What the template takes.</param>
    /// <param name="project">The <c>limits</c> of the project settings, or null.</param>
    /// <param name="where">The block, for the message.</param>
    /// <returns>The first section past each limit and the sentence.</returns>
    internal static IReadOnlyList<(SectionNode Section, string Message)> OverLimits(
        SectionNode section, int place, IReadOnlyList<SectionSpec> specs, IReadOnlyDictionary<string, string>? project, string where)
    {
        List<(SectionNode, string)> over = [];
        foreach (SectionSpec spec in specs.Where(s => s.Kind == section.Kind))
        {
            if (spec.Limit is not null && VoiceLimits.Max(spec.Limit, project) == place - 1 && VoiceLimits.Over(spec.Limit, place, project, where) is { } message) over.Add((section, message));
            over.AddRange(OverLimits(section.Sections, spec.Sections, project, section.Path));
        }

        return over;
    }

    private static string Example(SectionSpec spec) => spec.Label switch
    {
        "none" => spec.Kind + " { ... }",
        "number" => spec.Kind + " 1 { ... }",
        _ => spec.Kind + " name { ... }",
    };

    /// <summary>Finds a section by its path.</summary>
    /// <param name="sections">The sections of a block.</param>
    /// <param name="path">The path.</param>
    /// <returns>The section or null.</returns>
    public static SectionNode? Find(IEnumerable<SectionNode> sections, string path) =>
        (sections ?? []).SelectMany(s => s.All().Prepend(s)).FirstOrDefault(s => s.Path == path);

    /// <summary>
    /// The one edit function of a section option, for every writer (Studio controls, quick fixes, the assistant tools): the text edits that set, add or (with an
    /// empty value) remove one option. The author's style is kept: a one-line section stays on one line, unless the line gets longer than
    /// <paramref name="maxLine"/>; then that section is written over several lines.
    /// </summary>
    /// <param name="lines">The lines of the song.</param>
    /// <param name="section">The section (as read from these lines).</param>
    /// <param name="name">The option.</param>
    /// <param name="value">The new value, or empty to remove it.</param>
    /// <param name="maxLine">The longest line an edit may make before the section is broken into lines.</param>
    /// <returns>The edits (1-based, as <see cref="TextEdit"/>).</returns>
    public static IReadOnlyList<TextEdit> SetOption(IReadOnlyList<string> lines, SectionNode section, string name, string value, int maxLine = 140)
    {
        ArgumentNullException.ThrowIfNull(lines);
        ArgumentNullException.ThrowIfNull(section);
        using Quotes.Scope reading = Quotes.ForLines(lines);
        value = (value ?? string.Empty).Trim();
        Parameter? existing = section.Parameters.FirstOrDefault(p => p.Name == name);
        string raw = lines[existing?.Line ?? section.CloseLine];
        if (existing is not null && value.Length > 0)
        {
            string changed = raw[..existing.ValueColumn] + value + raw[(existing.ValueColumn + existing.Source.Length)..];
            if (!section.OneLine || changed.Length <= maxLine || existing.Line != section.Line) return [Line(existing.Line, raw, changed)];
            return Broken(lines, section, name, value);
        }

        if (existing is not null)
        {
            int nameColumn = raw.LastIndexOf(name, existing.ValueColumn, StringComparison.Ordinal);
            if (!section.OneLine && raw[..nameColumn].Trim().Length == 0 && raw[(existing.ValueColumn + existing.Source.Length)..].Trim().Length == 0)
            {
                return [new TextEdit(existing.Line + 1, 1, existing.Line + 2, 1, string.Empty)];   // the whole line
            }

            int from = nameColumn, to = existing.ValueColumn + existing.Source.Length;
            while (from > 0 && raw[from - 1] is ' ' or '\t') from--;
            string removed = raw[..from] + raw[to..];
            if (raw[..from].TrimEnd().EndsWith('{')) removed = raw[..from] + raw[to..].TrimStart(' ', '\t').Insert(0, " ");
            return [Line(existing.Line, raw, removed)];
        }

        if (value.Length == 0) return [];
        if (section.OneLine)
        {
            string closeLine = lines[section.CloseLine];
            string before = closeLine[..section.CloseColumn].TrimEnd();
            string added = before + (before.EndsWith('{') ? " " : "  ") + name + " " + value + " " + closeLine[section.CloseColumn..];
            return added.Length <= maxLine ? [Line(section.CloseLine, closeLine, added)] : Broken(lines, section, name, value);
        }

        string indent = Indent(lines, section) + "  ";
        string close = lines[section.CloseLine];
        if (close[..section.CloseColumn].Trim().Length == 0)
        {
            return [new TextEdit(section.CloseLine + 1, 1, section.CloseLine + 1, 1, indent + name + " " + value + "\n")];
        }

        string head = close[..section.CloseColumn].TrimEnd();
        return [Line(section.CloseLine, close, head + "  " + name + " " + value + " " + close[section.CloseColumn..])];
    }

    private static string Indent(IReadOnlyList<string> lines, SectionNode s) => new(' ', lines[s.Line].Length - lines[s.Line].TrimStart().Length);

    private static TextEdit Line(int line, string before, string after) => new(line + 1, 1, line + 1, before.Length + 1, after);

    // a one-line section that would get too long is written over several lines, one option per line, its child sections as they were written
    private static IReadOnlyList<TextEdit> Broken(IReadOnlyList<string> lines, SectionNode section, string name, string value)
    {
        string raw = lines[section.Line];
        string indent = Indent(lines, section);
        int open = raw.IndexOf('{', section.Column);
        StringBuilder sb = new();
        sb.Append(raw[..(open + 1)].TrimEnd()).Append('\n');
        bool written = false;
        List<(int Column, string Text)> items = [.. section.Parameters.Select(p =>
        {
            int col = raw.LastIndexOf(p.Name, p.ValueColumn, StringComparison.Ordinal);
            string v = p.Name == name ? value : p.Value;
            written |= p.Name == name;
            return (col, p.Name + " " + v);
        })];
        items.AddRange(section.Sections.Select(c => (c.Column, raw[c.Column..(c.CloseColumn + 1)])));
        if (!written) items.Add((int.MaxValue, name + " " + value));
        foreach ((_, string text) in items.OrderBy(x => x.Column)) sb.Append(indent).Append("  ").Append(text).Append('\n');
        sb.Append(indent).Append('}').Append(raw[(section.CloseColumn + 1)..]);
        return [new TextEdit(section.Line + 1, 1, section.Line + 1, raw.Length + 1, sb.ToString())];
    }

    /// <summary>Reads the section kinds of a template (<c>"sections"</c>: kinds as text, or objects with kind, label and sections).</summary>
    /// <param name="element">The JSON element.</param>
    /// <returns>The specs.</returns>
    public static IReadOnlyList<SectionSpec> SpecsOf(System.Text.Json.JsonElement element)
    {
        List<SectionSpec> specs = [];
        if (element.ValueKind != System.Text.Json.JsonValueKind.Array) return specs;
        foreach (System.Text.Json.JsonElement e in element.EnumerateArray())
        {
            if (e.ValueKind == System.Text.Json.JsonValueKind.String) specs.Add(new SectionSpec(e.GetString()!, "any", []));
            else if (e.ValueKind == System.Text.Json.JsonValueKind.Object && e.TryGetProperty("kind", out System.Text.Json.JsonElement kind))
            {
                string label = e.TryGetProperty("label", out System.Text.Json.JsonElement l) ? l.GetString() ?? "any" : "any";
                string? limit = e.TryGetProperty("limit", out System.Text.Json.JsonElement lim) ? lim.GetString() : null;
                IReadOnlyList<SectionSpec> inner = e.TryGetProperty("sections", out System.Text.Json.JsonElement innerSections) ? SpecsOf(innerSections) : [];
                specs.Add(new SectionSpec(kind.GetString()!, label, inner, limit, e.TryGetProperty("options", out System.Text.Json.JsonElement o) ? OptionsOf(o) : null));
            }
        }

        return specs;
    }

    private static List<SectionOption> OptionsOf(System.Text.Json.JsonElement element)
    {
        static string Text(System.Text.Json.JsonElement e, string name) =>
            e.TryGetProperty(name, out System.Text.Json.JsonElement v) && v.ValueKind == System.Text.Json.JsonValueKind.String ? v.GetString()! : string.Empty;

        List<SectionOption> options = [];
        if (element.ValueKind != System.Text.Json.JsonValueKind.Array) return options;
        foreach (System.Text.Json.JsonElement e in element.EnumerateArray().Where(e => e.ValueKind == System.Text.Json.JsonValueKind.Object && Text(e, "name").Length > 0))
        {
            List<string>? choices = e.TryGetProperty("options", out System.Text.Json.JsonElement c) && c.ValueKind == System.Text.Json.JsonValueKind.Array
                ? [.. c.EnumerateArray().Select(x => x.ToString())]
                : null;
            string kind = Text(e, "kind");
            double? Number(string name) => e.TryGetProperty(name, out System.Text.Json.JsonElement v) && v.ValueKind == System.Text.Json.JsonValueKind.Number ? v.GetDouble() : null;
            string? defaultText = e.TryGetProperty("default", out System.Text.Json.JsonElement dv) ? dv.ToString() : null;
            options.Add(new SectionOption(
                Text(e, "name"), Text(e, "doc"), kind.Length > 0 ? kind : "text", choices, Text(e, "unit") is { Length: > 0 } unit ? unit : null, Number("min"), Number("max"), defaultText)
            {
                Units = e.TryGetProperty("units", out System.Text.Json.JsonElement u) && u.ValueKind == System.Text.Json.JsonValueKind.Array ? [.. u.EnumerateArray().Select(x => x.ToString())] : null,
                Range = e.TryGetProperty("range", out System.Text.Json.JsonElement r) && r.ValueKind == System.Text.Json.JsonValueKind.True,
            });
        }

        return options;
    }

    /// <summary>Whether a block pinned to a version may hold sections: the template takes them since <paramref name="since"/> (a block without a version is the newest).</summary>
    /// <param name="blockVersion">The version the block pins, or empty.</param>
    /// <param name="since">The first template version with sections.</param>
    /// <returns>True when it may.</returns>
    public static bool VersionTakes(string blockVersion, string since)
    {
        if (string.IsNullOrWhiteSpace(blockVersion) || string.IsNullOrWhiteSpace(since)) return true;
        return Version.TryParse(Normal(blockVersion), out Version? pinned) && Version.TryParse(Normal(since), out Version? first) ? pinned >= first : true;
    }

    private static string Normal(string v) => v.Trim().Contains('.', StringComparison.Ordinal) ? v.Trim() : v.Trim() + ".0";

    internal static string Invariant(int n) => n.ToString(CultureInfo.InvariantCulture);
}
