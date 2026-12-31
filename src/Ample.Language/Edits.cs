using System.Globalization;
using System.Text;

namespace Ample.Language;

/// <summary>A text change: replace the range (1-based, end exclusive) with new text.</summary>
/// <param name="StartLine">First line.</param>
/// <param name="StartCol">First column (UTF-16 index + 1).</param>
/// <param name="EndLine">Last line.</param>
/// <param name="EndCol">Exclusive end column.</param>
/// <param name="NewText">Replacement text.</param>
public sealed record TextEdit(int StartLine, int StartCol, int EndLine, int EndCol, string NewText);

/// <summary>The result of an editing operation: edits to apply, or the reason it was refused.</summary>
/// <param name="Edits">The edits (empty when refused).</param>
/// <param name="Error">Why the operation was refused, or null.</param>
public sealed record EditResult(IReadOnlyList<TextEdit> Edits, string? Error)
{
    /// <summary>Gets a value indicating whether the operation was accepted.</summary>
    public bool Ok => Error is null;

    /// <summary>Gets a short account of what the edit did, for the person (for example the calls that stay dynamic), or null.</summary>
    public string? Summary { get; init; }

    internal static EditResult Refuse(string error) => new([], error);

    internal static EditResult Of(params TextEdit[] edits) => new(edits, null);
}

/// <summary>Editing operations that return text edits, so graph edits and text edits are the same thing.</summary>
public static partial class Edits
{
    /// <summary>
    /// Applies edits to a text. Edits must not overlap; they are applied from the end. Every line keeps its own line end (LF or CRLF), and a line that an edit
    /// brings in gets the end of the line it comes in at.
    /// </summary>
    /// <param name="text">The text.</param>
    /// <param name="edits">The edits.</param>
    /// <returns>The new text.</returns>
    public static string Apply(string text, IEnumerable<TextEdit> edits)
    {
        string[] lines = text.Split('\n');
        int[] starts = new int[lines.Length + 1];
        for (int i = 0; i < lines.Length; i++) starts[i + 1] = starts[i] + lines[i].Length + 1;
        bool Windows(int i) => i < lines.Length - 1 && lines[i].EndsWith('\r');
        string[] bare = [.. lines.Select((line, i) => Windows(i) ? line[..^1] : line)];
        StringBuilder sb = new(text);
        foreach (TextEdit e in edits.OrderByDescending(x => x.StartLine).ThenByDescending(x => x.StartCol))
        {
            int from = Offset(starts, bare, e.StartLine, e.StartCol);
            int to = Offset(starts, bare, e.EndLine, e.EndCol);
            int at = Math.Clamp(e.StartLine - 1, 0, Math.Max(0, lines.Length - 2));   // the last line has no end of its own: the line before it says it
            string added = e.NewText.Replace("\r\n", "\n", StringComparison.Ordinal);
            sb.Remove(from, to - from).Insert(from, Windows(at) ? added.Replace("\n", "\r\n", StringComparison.Ordinal) : added);
        }

        return sb.ToString();
    }

    /// <summary>Sets a parameter of a block, adding the line when it does not exist.</summary>
    public static EditResult SetParameter(AmpleDocument doc, string block, string name, string value, SpecData? spec = null)
    {
        if (OnLines(doc, block, d => SetParameter(d, block, name, value, spec)) is { } spread) return spread;
        if (string.IsNullOrWhiteSpace(value))
        {
            // an empty value is not valid source ("name" alone breaks the block): empty means the parameter is not set
            return RemoveParameter(doc, block, name);
        }

        BlockNode? b = Find(doc, block);
        if (b is null)
        {
            return EditResult.Refuse($"There is no block named \"{block}\".");
        }

        if (SectionOption(doc, spec, b, name, value) is { } sectionEdit) return sectionEdit;
        Parameter? existing = b.Parameters.FirstOrDefault(p => p.Name == name);
        // the events of a rewind are kept as its scratch block
        if (name == "events" && b.Type == "rewind" && RewindBlock.Expand(value, "  ") is { } scratch)
        {
            string text = string.Join('\n', scratch);
            if (existing is not null) return EditResult.Of(new TextEdit(existing.Line + 1, 1, existing.EndLine + 1, doc.Lines[existing.EndLine].Length + 1, text));
            if (b.CloseLine < 0) return EditResult.Refuse($"Block \"{block}\" is not closed.");
            return EditResult.Of(InsertLineAfter(doc, b.Parameters.Count > 0 ? b.Parameters.Max(p => p.EndLine) : b.Line, text));
        }

        // a file name without quotes (old.it) looks like an output of a block, but it is a path
        if (name != "file" && existing is not null && !b.ControlRefs.Any(r => r.Parameter == name) && NotePipeline.IsPropertyExpression(existing.Value) && !NotePipeline.IsPropertyExpression(value))
        {
            return EditResult.Refuse($"AMP2081: {block}.{name} is driven by an expression ({existing.Value.Trim()}). Choose what to do with the value {value}: override (keep the expression, use this value), bake (freeze what the expression gives), literal (drop the expression) or expression (edit the expression): use setPropertyValue with that mode.");
        }

        if (existing is { MoreLines.Count: > 0 }) return OnFirstLine(doc, existing, $"{name} {value}");
        if (ExpandedPattern(doc, b, existing) is { } expanded)
        {
            if (doc.Lines.Skip(expanded.Line).Take(expanded.EndLine - expanded.Line + 1).Any(DrumPatternBlock.HasComment))
            {
                return EditResult.Refuse($"The expanded {name} of \"{block}\" has comments, which a new value would drop: edit it in the source.");
            }

            // an expanded drum pattern stays expanded (a value it cannot write, such as beat-A, goes on one line)
            string opener = doc.Lines[expanded.Line];
            string indent = opener[..(opener.Length - opener.TrimStart().Length)];
            double beats = SongPlaces.BeatsOf(doc.Project, b);
            IReadOnlyList<string>? body = DrumPatternBlock.Expand(value, DrumPatternBlock.StepsPerBar(b, beats), beats, indent);
            string text = body is null ? $"{indent}{name} {value}" : string.Join('\n', body);
            return EditResult.Of(new TextEdit(expanded.Line + 1, 1, expanded.EndLine + 1, doc.Lines[expanded.EndLine].Length + 1, text));
        }


        if (existing is not null)
        {
            string raw = doc.Lines[existing.Line];
            // notes one to a line stay one to a line: a note editor's new value keeps the lines of the notes it did not change
            if (raw.Trim() == $"{name} {{" && name == "notes" && existing.EndLine > existing.Line
                && NoteLines.Rewrite([.. doc.Lines.Skip(existing.Line).Take(existing.EndLine - existing.Line + 1)], value) is { } rewritten)
            {
                return EditResult.Of(new TextEdit(existing.Line + 1, 1, existing.EndLine + 1, doc.Lines[existing.EndLine].Length + 1, string.Join('\n', rewritten)));
            }

            if (raw.Trim() == $"{name} {{") return EditResult.Refuse($"Edit the expanded {name} body in the source or dedicated editor.");
            string source = existing.Source;
            int start = existing.ValueColumn > 0 && raw.AsSpan(existing.ValueColumn).StartsWith(source, StringComparison.Ordinal)
                ? existing.ValueColumn
                : raw.IndexOf(source, raw.IndexOf(name, StringComparison.Ordinal) + name.Length, StringComparison.Ordinal);
            if (start < 0) return EditResult.Refuse($"The source value of {name} could not be found.");
            return EditResult.Of(new TextEdit(existing.Line + 1, start + 1, existing.Line + 1, start + 1 + source.Length, value));
        }

        if (b.CloseLine < 0)
        {
            return EditResult.Refuse($"Block \"{block}\" is not closed.");
        }

        int after = b.Parameters.Count > 0 ? b.Parameters.Max(p => p.EndLine) : b.Line;
        return EditResult.Of(InsertLineAfter(doc, after, $"  {name} {value}"));
    }

    /// <summary>
    /// The song text with several parameters of one block set (D4, issue 2525): what <see cref="SetParameter"/> one value after the other writes, with as few
    /// parses as it can. Values whose edits do not touch each other are all made from <paramref name="doc"/> and written at once, without a parse; otherwise
    /// the song is parsed again between two values (never after the last one). Refused at the first value that is refused.
    /// </summary>
    /// <param name="doc">The song as it is.</param>
    /// <param name="text">Its text.</param>
    /// <param name="block">The block.</param>
    /// <param name="changes">The parameters and their values, in order.</param>
    /// <param name="parse">Parses a text of the song (only called when the values cannot be written at once).</param>
    /// <param name="spec">The language data.</param>
    /// <returns>The text, or the reason it was refused.</returns>
    public static (string? Text, string? Error) WithParameters(
        AmpleDocument doc, string text, string block, IReadOnlyList<(string Name, string Value)> changes, Func<string, AmpleDocument> parse, SpecData? spec = null)
    {
        ArgumentNullException.ThrowIfNull(doc);
        ArgumentNullException.ThrowIfNull(changes);
        ArgumentNullException.ThrowIfNull(parse);
        if (SetParametersAtOnce(doc, block, changes, spec) is { } once) return once.Ok ? (Apply(text, once.Edits), null) : (null, once.Error);
        string next = text;
        AmpleDocument model = doc;
        for (int i = 0; i < changes.Count; i++)
        {
            if (i > 0) model = parse(next);
            EditResult one = SetParameter(model, block, changes[i].Name, changes[i].Value, spec);
            if (!one.Ok) return (null, one.Error);
            next = Apply(next, one.Edits);
        }

        return (next, null);
    }

    /// <summary>
    /// Sets several parameters of one block from one model, as one result, when that writes what setting them one after the other writes; else null. That is so
    /// when every name is set once, no value depends on another (the expanded drum pattern reads the steps of its block) and no two edits touch, except new
    /// lines of plain parameters added at the same place, which go there in order (as one after the other would put them).
    /// </summary>
    /// <param name="doc">The song.</param>
    /// <param name="block">The block.</param>
    /// <param name="changes">The parameters and their values, in order.</param>
    /// <param name="spec">The language data.</param>
    /// <returns>The edits, the first refusal, or null when the values must be set one after the other.</returns>
    public static EditResult? SetParametersAtOnce(AmpleDocument doc, string block, IReadOnlyList<(string Name, string Value)> changes, SpecData? spec = null)
    {
        if (OneLine(doc, block)) return null;   // one after the other: the first one writes the block over several lines
        ArgumentNullException.ThrowIfNull(doc);
        ArgumentNullException.ThrowIfNull(changes);
        if (changes.Select(c => c.Name).Distinct(StringComparer.Ordinal).Count() != changes.Count) return null;
        if (changes.Any(c => c.Name == "pattern")) return null;   // its expanded form is written with the steps of the block, which another value may change
        List<(TextEdit Edit, bool Plain)> all = [];
        foreach ((string name, string value) in changes)
        {
            EditResult one = SetParameter(doc, block, name, value, spec);
            if (!one.Ok) return one;   // the first refusal, as one value after the other would give
            bool plain = !name.Contains('.', StringComparison.Ordinal);
            all.AddRange(one.Edits.Select(e => (e, plain)));
        }

        // in the order of the text; a new line at the same place as the one before joins it (in the order of the values), anything else that touches is refused
        List<(TextEdit Edit, bool Plain)> sorted = [.. all.OrderBy(e => e.Edit.StartLine).ThenBy(e => e.Edit.StartCol)];
        List<TextEdit> joined = [];
        for (int i = 0; i < sorted.Count; i++)
        {
            (TextEdit e, bool plain) = sorted[i];
            if (joined.Count > 0)
            {
                TextEdit last = joined[^1];
                bool lastInsert = last.StartLine == last.EndLine && last.StartCol == last.EndCol;
                bool insert = e.StartLine == e.EndLine && e.StartCol == e.EndCol;
                int order = (e.StartLine, e.StartCol).CompareTo((last.EndLine, last.EndCol));
                if (order == 0 && insert && lastInsert && plain && sorted[i - 1].Plain && e.NewText.StartsWith('\n') && last.NewText.StartsWith('\n'))
                {
                    joined[^1] = last with { NewText = last.NewText + e.NewText };
                    continue;
                }

                // a new line right after a value that was written (not taken away: then one after the other puts the line after the parameter before it)
                if (order < 0 || (order == 0 && !(insert && !lastInsert && last.NewText.Length > 0 && e.NewText.StartsWith('\n')))) return null;
            }

            joined.Add(e);
        }

        return EditResult.Of([.. joined]);
    }

    // an option of a section (osc1.unison.voices): the one section-aware edit function (Sections.SetOption) keeps the style of the song; null for a flat parameter.
    // A section the song does not have yet, of a kind the template takes at the top of the block (band7 of a peq), is added with the option as one line.
    private static EditResult? SectionOption(AmpleDocument doc, SpecData? spec, BlockNode b, string name, string value)
    {
        int dot = name.LastIndexOf('.');
        if (dot <= 0) return null;
        SectionNode? section = Sections.Find(b.Sections, name[..dot]);
        if (section is null && value.Length > 0 && AddSection(doc, spec, b, name[..dot], name[(dot + 1)..], value) is { } added) return added;
        if (b.Sections.Count == 0) return null;
        if (section is null) return EditResult.Refuse($"Block \"{b.Name}\" has no section {name[..dot]}.");
        return EditResult.Of([.. Sections.SetOption(doc.Lines, section, name[(dot + 1)..], value)]);
    }

    /// <summary>
    /// Adds a section of the top level of a block that the song does not hold yet, with one option, as one line (<c>band 7 { hz 5000 Hz }</c>). The path is the kind and the
    /// number (<c>band7</c>) or the kind alone; the template must list the kind (and the option), and the block version must take sections. Null when this is not such a path.
    /// </summary>
    private static EditResult? AddSection(AmpleDocument doc, SpecData? spec, BlockNode b, string path, string option, string value)
    {
        SpecData? effective = doc.Spec ?? spec;
        if (effective is null || !effective.Templates.TryGetValue(b.Type, out TemplateSpec? template)) return null;
        if (template.Sections.Count == 0 || !Sections.VersionTakes(b.Version, template.SectionsSince) || b.CloseLine < 0) return null;
        if (SectionFor(template, path) is not var (found, kind, label)) return null;
        if (found.Options is { Count: > 0 } options && options.All(o => o.Name != option)) return EditResult.Refuse($"The section {kind} has no option {option}.");
        if (value.Contains('\n', StringComparison.Ordinal) || value.IndexOfAny(['{', '}']) >= 0) return EditResult.Refuse("That value cannot be written in a section.");
        // after the last section of the same kind with a lower number, else after the last section, else after the last option of the block
        int number = int.TryParse(label, System.Globalization.NumberStyles.None, System.Globalization.CultureInfo.InvariantCulture, out int parsed) ? parsed : 0;
        SectionNode? before = b.Sections.Where(s => s.Kind == kind && (label.Length == 0 || (int.TryParse(s.Label, out int n) && n < number))).LastOrDefault();
        int after = before?.CloseLine ?? (b.Sections.Count > 0 ? b.Sections.Max(s => s.CloseLine) : b.Parameters.Count > 0 ? b.Parameters.Max(p => p.EndLine) : b.Line);
        string header = label.Length > 0 ? kind + " " + label : kind;
        return EditResult.Of(InsertLineAfter(doc, after, $"  {header} {{ {option} {value.Trim()} }}"));
    }

    /// <summary>
    /// The section of the top level that a path names, when the template has it: the kind and the number (<c>band7</c>) or the kind alone. What a write adds and what a knob that
    /// is heard drafts are the same sections.
    /// </summary>
    /// <param name="template">The template of the block.</param>
    /// <param name="path">The path of the section.</param>
    /// <returns>The section, its kind and its number (empty for one without), or null.</returns>
    public static (SectionSpec Spec, string Kind, string Label)? SectionFor(TemplateSpec template, string path)
    {
        ArgumentNullException.ThrowIfNull(template);
        ArgumentNullException.ThrowIfNull(path);
        int digits = path.Length;
        while (digits > 0 && char.IsAsciiDigit(path[digits - 1])) digits--;
        string kind = path[..digits], label = path[digits..];
        SectionSpec? found = template.Sections.FirstOrDefault(s => s.Kind == kind && (label.Length > 0 ? s.Label == "number" : s.Label == "none"));
        return found is null || (label.Length > 0 && (label.Length > 3 || label[0] == '0')) ? null : (found, kind, label);
    }

    /// <summary>Removes one simple parameter line so clearing a file field does not leave an empty value.</summary>
    public static EditResult RemoveParameter(AmpleDocument doc, string block, string name)
    {
        if (OnLines(doc, block, d => RemoveParameter(d, block, name)) is { } spread) return spread;
        BlockNode? b = Find(doc, block);
        if (b is null) return EditResult.Refuse($"There is no block named \"{block}\".");
        if (SectionOption(doc, null, b, name, string.Empty) is { } sectionEdit) return sectionEdit;
        Parameter? existing = b.Parameters.FirstOrDefault(p => p.Name == name);
        if (existing is null) return EditResult.Of();
        if (existing.MoreLines.Count > 0) return OnFirstLine(doc, existing, null);
        if (ExpandedPattern(doc, b, existing) is { } expanded)
        {
            return EditResult.Of(new TextEdit(expanded.Line + 1, 1, expanded.EndLine + 2, 1, string.Empty));
        }

        if (existing.EndLine > existing.Line && doc.Lines[existing.Line].Trim() == "scratch {") return EditResult.Of(new TextEdit(existing.Line + 1, 1, existing.EndLine + 1, doc.Lines[existing.EndLine].Length + 1, string.Empty));
        string raw = doc.Lines[existing.Line];
        if (raw.Trim() == $"{name} {{") return EditResult.Refuse($"Remove the expanded {name} body in the source or dedicated editor.");
        if (StatementOf(doc, existing) is { } part) return EditResult.Of(new TextEdit(existing.Line + 1, part.From + 1, existing.Line + 1, part.To + 1, string.Empty));
        return EditResult.Of(new TextEdit(existing.Line + 1, 1, existing.Line + 1, raw.Length + 1, string.Empty));
    }

    // the pattern of a drums block written as pattern { ... }, or null
    private static Parameter? ExpandedPattern(AmpleDocument doc, BlockNode b, Parameter? p) =>
        p is not null && b.Type == "drums" && p.Name == "pattern" && p.EndLine > p.Line && p.EndLine < doc.Lines.Count && DrumPatternBlock.IsOpener(doc.Lines[p.Line])
            ? p
            : null;

    // a parameter written on several lines of its own (choke rules): its first line becomes the text (none: it goes too), its other lines go
    private static EditResult OnFirstLine(AmpleDocument doc, Parameter p, string? text)
    {
        string raw = doc.Lines[p.Line];
        string indent = raw[..(raw.Length - raw.TrimStart().Length)];
        List<TextEdit> edits = [];
        foreach (int line in p.MoreLines.Where(l => l != p.Line).Distinct().OrderDescending())
        {
            edits.Add(new TextEdit(line + 1, 1, line + 2, 1, string.Empty));
        }

        edits.Add(text is null ? new TextEdit(p.Line + 1, 1, p.Line + 2, 1, string.Empty) : new TextEdit(p.Line + 1, 1, p.Line + 1, raw.Length + 1, indent + text));
        return EditResult.Of([.. edits]);
    }

    // the columns to remove for a parameter that shares its line with other statements (a ; between them), or null when it has the line to itself
    private static (int From, int To)? StatementOf(AmpleDocument doc, Parameter p)
    {
        string raw = doc.Lines[p.Line];
        if (p.ValueColumn <= 0 || p.EndLine != p.Line || NotePipeline.IsExpression(p.Source)) return null;
        IReadOnlyList<Statement> parts = Statements.Split(raw, AmpleVersions.Of(doc.Project));
        int k = -1;
        for (int j = 0; j < parts.Count; j++)
        {
            if (parts[j].Column <= p.ValueColumn) k = j;
        }

        if (parts.Count < 2 || k < 0 || !parts[k].Text.StartsWith(p.Name, StringComparison.Ordinal)) return null;
        return k < parts.Count - 1 ? (parts[k].Column, parts[k + 1].Column) : (parts[k - 1].Column + parts[k - 1].Text.Length, raw.TrimEnd().Length);
    }

    /// <summary>The last line that holds a block or a setting: not blank, not a comment, not a layout line and not inside the view block (-1 when there is none).</summary>
    private static int LastContentLine(AmpleDocument doc)
    {
        int last = -1, view = 0;
        for (int i = 0; i < doc.Lines.Count; i++)
        {
            string t = doc.Lines[i].Trim();
            if (view > 0 || (t == "view {" && doc.Blocks.All(b => i < b.Line || i > b.CloseLine)))
            {
                view = Math.Max(0, view + (t.EndsWith('{') ? 1 : 0) - (t == "}" ? 1 : 0));
                continue;
            }

            if (t.Length > 0 && !t.StartsWith("layout ", StringComparison.Ordinal) && t[0] != '#')
            {
                last = i;
            }
        }

        return last;
    }

    /// <summary>Adds a block at the end of the song (before layout lines).</summary>
    /// <param name="doc">The song.</param>
    /// <param name="spec">The language data (the song's own derived data, with its components, is used when it has some).</param>
    /// <param name="type">The block type (a component path for a component).</param>
    /// <param name="name">The block name.</param>
    /// <param name="version">The version to write in the header (for a component: the version the person chose), or null for the version of the template.</param>
    /// <param name="starter">True for a block a person adds by hand: a tracker then gets music to begin with, because without any it cannot play.</param>
    /// <returns>The edit.</returns>
    public static EditResult AddBlock(AmpleDocument doc, SpecData spec, string type, string name, string? version = null, bool starter = false)
    {
        if (!(doc.Spec ?? spec).Templates.TryGetValue(type, out TemplateSpec? t))
        {
            return EditResult.Refuse($"Unknown block type \"{type}\".");
        }

        if (Find(doc, name) is not null)
        {
            return EditResult.Refuse($"Two blocks would be called \"{name}\".");
        }

        List<string> text = [$"{type} {Quote(name)}{(string.IsNullOrWhiteSpace(version) ? string.Empty : " pinned@" + version.Trim())} {{"];
        text.AddRange(t.NewLines.Select(p => $"  {p.Key} {p.Value}"));
        if (starter && type == "tracker") text.AddRange(["  source {", .. TrackerStarter.Lines(name).Select(l => "    " + l), "  }"]);
        text.Add("}");
        int lastContent = LastContentLine(doc);
        return EditResult.Of(lastContent >= 0 ? InsertLineAfter(doc, lastContent, string.Join('\n', text)) : new TextEdit(1, 1, 1, 1, string.Join('\n', text) + "\n"));
    }

    /// <summary>Adds the text of whole blocks (for example a placed library bundle) after the last block of the song.</summary>
    public static EditResult InsertBlocks(AmpleDocument doc, string text)
    {
        ArgumentNullException.ThrowIfNull(doc);
        string body = text.TrimEnd();
        if (body.Length == 0) return EditResult.Refuse("There is nothing to add.");
        int lastContent = LastContentLine(doc);
        return EditResult.Of(lastContent >= 0 ? InsertLineAfter(doc, lastContent, "\n" + body) : new TextEdit(1, 1, 1, 1, body + "\n"));
    }

    /// <summary>Sets the canvas position of a block: changes its layout line, or adds one at the end of the song.</summary>
    public static EditResult SetLayout(AmpleDocument doc, string block, int x, int y)
    {
        if (Find(doc, block) is null)
        {
            return EditResult.Refuse($"There is no block named \"{block}\".");
        }

        string line = $"layout {Quote(block)} {x.ToString(System.Globalization.CultureInfo.InvariantCulture)} {y.ToString(System.Globalization.CultureInfo.InvariantCulture)}";
        for (int i = 0; i < doc.Lines.Count; i++)
        {
            string t = doc.Lines[i].Trim();
            if (t.StartsWith("layout ", StringComparison.Ordinal) && Parser.Unquote(LayoutRaw(t)) == block)
            {
                return EditResult.Of(new TextEdit(i + 1, 1, i + 1, doc.Lines[i].Length + 1, line));
            }
        }

        int last = Enumerable.Range(0, doc.Lines.Count).Where(i => doc.Lines[i].Trim().Length > 0).DefaultIfEmpty(-1).Max();
        return EditResult.Of(last >= 0 ? InsertLineAfter(doc, last, line) : new TextEdit(1, 1, 1, 1, line + "\n"));
    }

    /// <summary>Sets the place of many blocks at once (Auto format, align, distribute): one pass over the text, existing layout lines are replaced and new ones are added together after the last line.</summary>
    public static EditResult SetLayouts(AmpleDocument doc, IReadOnlyList<(string Block, int X, int Y)> places)
    {
        foreach ((string block, _, _) in places)
        {
            if (Find(doc, block) is null)
            {
                return EditResult.Refuse($"There is no block named \"{block}\".");
            }
        }

        Dictionary<string, int> lineOf = [];
        for (int i = 0; i < doc.Lines.Count; i++)
        {
            string t = doc.Lines[i].Trim();
            if (t.StartsWith("layout ", StringComparison.Ordinal))
            {
                lineOf[Parser.Unquote(LayoutRaw(t))] = i;
            }
        }

        string Line((string Block, int X, int Y) p) => $"layout {Quote(p.Block)} {p.X.ToString(System.Globalization.CultureInfo.InvariantCulture)} {p.Y.ToString(System.Globalization.CultureInfo.InvariantCulture)}";
        List<TextEdit> edits = [];
        List<string> added = [];
        foreach ((string Block, int X, int Y) p in places)
        {
            if (lineOf.TryGetValue(p.Block, out int i))
            {
                edits.Add(new TextEdit(i + 1, 1, i + 1, doc.Lines[i].Length + 1, Line(p)));
            }
            else
            {
                added.Add(Line(p));
            }
        }

        if (added.Count > 0)
        {
            int last = Enumerable.Range(0, doc.Lines.Count).Where(i => doc.Lines[i].Trim().Length > 0).DefaultIfEmpty(-1).Max();
            string joined = string.Join("\n", added);
            edits.Add(last >= 0 ? InsertLineAfter(doc, last, joined) : new TextEdit(1, 1, 1, 1, joined + "\n"));
        }

        return EditResult.Of([.. edits]);
    }

    /// <summary>The last bar an edit gives a part: 256, or the end of the song when its text goes on longer (the language takes parts up to its own limit).</summary>
    /// <param name="doc">The song.</param>
    /// <returns>The bar.</returns>
    public static int LastBar(AmpleDocument doc)
    {
        ArgumentNullException.ThrowIfNull(doc);
        return (int)Math.Min(int.MaxValue, doc.Blocks.SelectMany(b => b.Parts).Select(p => (long)p.At + p.Length - 1).Append(256).Max());
    }

    /// <summary>Changes a block's arrangement parts by editing its source header. Notes that begin again at every placement go along (<see cref="NotesFollow"/>).</summary>
    public static EditResult SetParts(AmpleDocument doc, string block, IReadOnlyList<Part> parts)
    {
        if (OnLines(doc, block, d => SetParts(d, block, parts)) is { } spread) return spread;
        BlockNode? b = Find(doc, block);
        if (b is null) return EditResult.Refuse($"There is no block named \"{block}\".");
        int last = LastBar(doc);
        if (parts.Count == 0 || parts.Any(p => p.At < 1 || p.Length < 1 || (long)p.At + p.Length - 1 > last))
            return EditResult.Refuse($"Arrangement parts must start at bar 1 or later, last at least one bar, and end by bar {last.ToString(CultureInfo.InvariantCulture)}.");

        EditResult made = Placed(doc, b, parts);
        return made.Ok ? EditResult.Of([.. made.Edits, .. NotesFollow(doc, b, parts)]) : made;
    }

    // the placement of a header, written new
    private static EditResult Placed(AmpleDocument doc, BlockNode b, IReadOnlyList<Part> parts)
    {
        string raw = doc.Lines[b.Line];
        int open = raw.LastIndexOf('{');
        if (open < 0) return EditResult.Refuse($"Block \"{b.Name}\" has no open header.");
        int placement = FindPlacement(raw, open);
        static string PartText(Part p)
        {
            string at = p.At.ToString(System.Globalization.CultureInfo.InvariantCulture);
            string length = p.Auto ? "auto" : p.Length.ToString(System.Globalization.CultureInfo.InvariantCulture);   // an auto length stays auto
            return $"{at} for {length}" + (p.Name.Length > 0 ? $" as {Quote(p.Name)}" : string.Empty);
        }

        string value = string.Join(", ", parts.Select(PartText));
        string words = string.Concat(b.Flags.Select(f => f + " ")) + (b.Freeze is { Length: > 0 } freeze ? $"freeze {freeze} " : string.Empty);   // they stand after the placement
        string head = placement >= 0 ? raw[..placement] : WithoutHeaderWords(raw[..open], b) + " ";
        string next = head + $"at {value} {words}" + raw[open..];
        return next == raw ? EditResult.Of() : EditResult.Of(new TextEdit(b.Line + 1, 1, b.Line + 1, raw.Length + 1, next));
    }

    /// <summary>Takes the arrangement parts of a block away: it plays wherever its notes are.</summary>
    /// <param name="doc">The song.</param>
    /// <param name="block">The block.</param>
    /// <returns>The edit; none for a block without a place.</returns>
    public static EditResult ClearParts(AmpleDocument doc, string block)
    {
        if (OnLines(doc, block, d => ClearParts(d, block)) is { } spread) return spread;
        if (Find(doc, block) is not { } b) return EditResult.Refuse($"There is no block named \"{block}\".");
        string raw = doc.Lines[b.Line];
        int open = raw.LastIndexOf('{');
        if (open < 0) return EditResult.Refuse($"Block \"{block}\" has no open header.");
        int placement = FindPlacement(raw, open);
        if (placement < 0) return EditResult.Of();
        string words = string.Concat(b.Flags.Select(f => f + " ")) + (b.Freeze is { Length: > 0 } freeze ? $"freeze {freeze} " : string.Empty);
        return EditResult.Of(new TextEdit(b.Line + 1, 1, b.Line + 1, raw.Length + 1, raw[..placement] + words + raw[open..]));
    }

    // the header of a block with no placement, without the flags and the freeze level at its end
    private static string WithoutHeaderWords(string header, BlockNode b)
    {
        string text = header.TrimEnd();
        for (int left = b.Flags.Count + (b.Freeze is { Length: > 0 } ? 2 : 0); left > 0; left--) text = text[..text.LastIndexOfAny([' ', '\t'])].TrimEnd();
        return text;
    }

    private static int FindPlacement(string header, int open)
    {
        bool quoted = false;
        for (int i = 0; i + 3 < open; i++)
        {
            if (Quotes.Escape(header, ref i, quoted)) continue;
            char c = header[i];
            if (c == '"') { quoted = !quoted; continue; }
            if (quoted) continue;
            if (c == ' ' && header.AsSpan(i + 1, 2).SequenceEqual("at") && char.IsWhiteSpace(header[i + 3])) return i + 1;
        }
        return -1;
    }

    /// <summary>Adds a header flag (<c>bake</c>, <c>lock</c>, <c>refresh</c> or <c>disabled</c>) to a block when it is not there yet.</summary>
    public static EditResult AddFlag(AmpleDocument doc, string block, string flag)
    {
        if (OnLines(doc, block, d => AddFlag(d, block, flag)) is { } spread) return spread;
        BlockNode? b = Find(doc, block);
        if (b is null)
        {
            return EditResult.Refuse($"There is no block named \"{block}\".");
        }

        if (b.Flags.Contains(flag))
        {
            return EditResult.Of();
        }

        string header = doc.Lines[b.Line];
        int at = header.TrimEnd().EndsWith(" freeze seeds {", StringComparison.Ordinal) ? header.LastIndexOf(" freeze", StringComparison.Ordinal) : header.TrimEnd().EndsWith(" freeze plan {", StringComparison.Ordinal) ? header.LastIndexOf(" freeze", StringComparison.Ordinal) : header.LastIndexOf('{');
        if (at < 0)
        {
            return EditResult.Refuse("The block header has no opening brace.");
        }

        string insert = header[..at].EndsWith(' ') ? flag + " " : " " + flag + (header[at] == '{' ? " " : string.Empty);
        return EditResult.Of(new TextEdit(b.Line + 1, at + 1, b.Line + 1, at + 1, insert));
    }

    /// <summary>Sets the freeze level written in the block header: <c>free</c> (nothing written), <c>seeds</c> or <c>plan</c>.</summary>
    public static EditResult SetFreeze(AmpleDocument doc, string block, string level)
    {
        if (OnLines(doc, block, d => SetFreeze(d, block, level)) is { } spread) return spread;
        BlockNode? b = Find(doc, block);
        if (b is null)
        {
            return EditResult.Refuse($"There is no block named \"{block}\".");
        }

        if (level is not ("free" or "seeds" or "plan"))
        {
            return EditResult.Refuse("The freeze level must be free, seeds or plan.");
        }

        string header = doc.Lines[b.Line];
        string cleaned = System.Text.RegularExpressions.Regex.Replace(header, @"\s+freeze\s+(seeds|plan)(?=\s*\{)", string.Empty, System.Text.RegularExpressions.RegexOptions.None, TimeSpan.FromSeconds(1));
        int brace = cleaned.LastIndexOf('{');
        if (brace < 0)
        {
            return EditResult.Refuse("The block header has no opening brace.");
        }

        string result = level == "free" ? cleaned : cleaned[..brace].TrimEnd() + " freeze " + level + " " + cleaned[brace..];
        return result == header ? EditResult.Of() : EditResult.Of(new TextEdit(b.Line + 1, 1, b.Line + 1, header.Length + 1, result));
    }

    /// <summary>Removes a header flag from a block when it is there.</summary>
    public static EditResult RemoveFlag(AmpleDocument doc, string block, string flag)
    {
        if (OnLines(doc, block, d => RemoveFlag(d, block, flag)) is { } spread) return spread;
        BlockNode? b = Find(doc, block);
        if (b is null)
        {
            return EditResult.Refuse($"There is no block named \"{block}\".");
        }

        if (!b.Flags.Contains(flag))
        {
            return EditResult.Of();
        }

        string header = doc.Lines[b.Line];
        int brace = header.LastIndexOf('{');
        System.Text.RegularExpressions.Match m = System.Text.RegularExpressions.Regex.Match(header[..(brace < 0 ? header.Length : brace)], $@"\s{System.Text.RegularExpressions.Regex.Escape(flag)}(?=\s|$)", System.Text.RegularExpressions.RegexOptions.None, TimeSpan.FromSeconds(1));
        return m.Success ? EditResult.Of(new TextEdit(b.Line + 1, m.Index + 1, b.Line + 1, m.Index + m.Length + 1, string.Empty)) : EditResult.Refuse($"Flag \"{flag}\" was not found in the header of \"{block}\".");
    }

    /// <summary>
    /// Removes a block and its lines; refuses when other blocks read from it. The block also leaves its group in the view block, in the same edit; a group of fewer than two
    /// blocks goes. Only a deletion does that: typing in the text never takes a block out of a group.
    /// </summary>
    public static EditResult RemoveBlock(AmpleDocument doc, string block)
    {
        BlockNode? b = Find(doc, block);
        if (b is null)
        {
            return EditResult.Refuse($"There is no block named \"{block}\".");
        }

        if (b.CloseLine < 0)
        {
            return EditResult.Refuse($"Block \"{block}\" is not closed.");
        }

        BlockNode? reader = doc.Blocks.FirstOrDefault(x => !ReferenceEquals(x, b) && x.Froms.Any(f => f.Block == block));
        if (reader is not null)
        {
            return EditResult.Refuse($"Block \"{reader.Name}\" still reads from \"{block}\".");
        }

        List<TextEdit> edits = [new TextEdit(b.Line + 1, 1, b.CloseLine + 2, 1, string.Empty)];
        if (doc.Blocks.Count(x => x.Name == block) == 1)
        {
            edits.AddRange(ViewGroupLines.Without(doc.Lines, block).Select(p => new TextEdit(p.First + 1, 1, p.Last + 2, 1, p.Text is null ? string.Empty : p.Text + "\n")));
        }

        return new EditResult(edits, null);
    }

    /// <summary>Connects an output of one block to an input of another, checking that both ports exist and the types fit.</summary>
    public static EditResult Connect(AmpleDocument doc, SpecData spec, string fromBlock, string output, string toBlock, string input)
    {
        if (OnLines(doc, toBlock, d => Connect(d, spec, fromBlock, output, toBlock, input)) is { } spread) return spread;
        BlockNode? src = Find(doc, fromBlock);
        BlockNode? dst = Find(doc, toBlock);
        if (src is null || dst is null)
        {
            return EditResult.Refuse($"There is no block named \"{(src is null ? fromBlock : toBlock)}\".");
        }

        SpecData effective = doc.Spec ?? spec;   // a component instance has its template in the spec of the song, not in the built-in one
        if (!effective.Templates.TryGetValue(src.Type, out TemplateSpec? ts) || !effective.Templates.TryGetValue(dst.Type, out TemplateSpec? td))
        {
            return EditResult.Refuse("Unknown block type.");
        }

        td = BlockTemplates.Wider(td, dst, PortNames.LaneOf(input) + 1)!;   // audio17 and up of a mixer or bus
        PortSpec? o = PortNames.Find(ts.Outputs, output, true);
        PortSpec? i = PortNames.Find(td.Inputs, input, false) ?? td.ControlInputs.FirstOrDefault(c => c.Name == input);   // a control also connects to a parameter that can be automated
        if (o is null)
        {
            return EditResult.Refuse($"Block \"{fromBlock}\" has no output \"{output}\".");
        }

        if (i is null)
        {
            return EditResult.Refuse($"Block \"{toBlock}\" has no input \"{input}\".");
        }

        if (!(ControlTypes.Is(o.Type) && ControlTypes.Is(i.Type)) && o.Type != i.Type && (o.Type == "render" || i.Type == "render" || o.Type == "region" || i.Type == "region" || o.Type != "any" && i.Type != "any"))
        {
            return EditResult.Refuse($"Type mismatch: {fromBlock}.{output} is {o.Type} but {toBlock}.{input} wants {i.Type}.");
        }

        if (ReferenceEquals(src, dst))
        {
            return EditResult.Refuse("A block cannot read from itself.");
        }

        if (dst.Froms.Any(f => f.Input == i.Name))
        {
            return EditResult.Refuse($"Input \"{input}\" of \"{toBlock}\" already has a source.");
        }

        if (DependsOn(doc, src.Name, dst.Name))
        {
            return EditResult.Refuse("This connection would make a cycle.");
        }

        if (dst.CloseLine < 0)
        {
            return EditResult.Refuse($"Block \"{toBlock}\" is not closed.");
        }

        int after = new[] { dst.Line }.Concat(dst.Parameters.Select(p => p.Line)).Concat(dst.Froms.Select(f => f.Line)).Max();
        return EditResult.Of(InsertLineAfter(doc, after, $"  from {Quote(fromBlock)}.{Quote(PortNames.Public(o, ts.Outputs, true))} -> {Quote(PortNames.Public(i, td.Inputs, false))}"));
    }

    /// <summary>Rewrites the source of an existing <c>from</c> line in place: the line keeps its place in the block, its input and what follows the arrow.</summary>
    internal static EditResult RewriteSource(AmpleDocument doc, string toBlock, string input, string newBlock, string newOutputPublic)
    {
        if (OnLines(doc, toBlock, d => RewriteSource(d, toBlock, input, newBlock, newOutputPublic)) is { } spread) return spread;
        FromLine? f = Find(doc, toBlock)?.Froms.FirstOrDefault(x => x.Input == input);
        if (f is null)
        {
            return EditResult.Refuse($"Input \"{input}\" of \"{toBlock}\" has no connection.");
        }

        string raw = doc.Lines[f.Line].TrimEnd('\r');
        int from = raw.IndexOf("from", StringComparison.Ordinal);
        int arrow = from < 0 ? -1 : raw.IndexOf("->", from, StringComparison.Ordinal);
        if (arrow < 0)
        {
            return EditResult.Refuse("The connection line could not be read.");
        }

        string rewritten = raw[..(from + 4)] + " " + Quote(newBlock) + "." + Quote(newOutputPublic) + " " + raw[arrow..];
        return EditResult.Of(new TextEdit(f.Line + 1, 1, f.Line + 1, raw.Length + 1, rewritten));
    }

    /// <summary>
    /// Puts a new effect block after a block: the effect reads the block, and everything that read the block now reads the effect. Returns the new text,
    /// or null with the reason in <paramref name="error"/>.
    /// </summary>
    public static string? InsertEffectAfter(string text, SpecData spec, string block, string type, string newName, IReadOnlyList<(string Name, string Value)> parameters, out string? error)
    {
        error = null;
        AmpleDocument doc = Parser.Parse(text, spec);
        BlockNode? source = Find(doc, block);
        if (source is null || !(doc.Spec ?? spec).Templates.TryGetValue(source.Type, out TemplateSpec? sourceSpec) || !(doc.Spec ?? spec).Templates.TryGetValue(type, out TemplateSpec? effectSpec))
        {
            error = $"There is no block \"{block}\" or no template \"{type}\".";
            return null;
        }

        PortSpec? from = sourceSpec.Outputs.FirstOrDefault(p => p.Type == "audio");
        PortSpec? effectIn = effectSpec.Inputs.FirstOrDefault(p => p.Type == "audio" && p.Name != "key");
        PortSpec? effectOut = effectSpec.Outputs.FirstOrDefault(p => p.Type == "audio");
        if (from is null || effectIn is null || effectOut is null)
        {
            error = $"\"{block}\" has no audio output, or \"{type}\" is not an audio effect.";
            return null;
        }

        string name = newName;
        for (int n = 2; Find(doc, name) is not null; n++)
        {
            name = newName + "-" + n.ToString(System.Globalization.CultureInfo.InvariantCulture);
        }

        List<(string To, string Input)> consumers = [.. doc.Blocks.SelectMany(b => b.Froms.Where(f => f.Block == block && f.Output == from.Name && !f.Disabled).Select(f => (b.Name, f.Input)))];
        string current = text;
        string? failure = null;
        bool Step(Func<AmpleDocument, EditResult> make)
        {
            EditResult result = make(Parser.Parse(current, spec));
            if (!result.Ok)
            {
                failure = result.Error;
                return false;
            }

            current = Apply(current, result.Edits);
            return true;
        }

        bool done = Step(d => AddBlock(d, spec, type, name));
        foreach ((string parameter, string value) in parameters)
        {
            done = done && Step(d => SetParameter(d, name, parameter, value));
        }

        done = done && Step(d => Connect(d, spec, block, from.Name, name, effectIn.Name));
        string effectOutPublic = PortNames.Public(effectOut, effectSpec.Outputs, true);
        foreach ((string to, string input) in consumers)
        {
            done = done && Step(d => RewriteSource(d, to, input, name, effectOutPublic));
        }

        error = failure;
        return done ? current : null;
    }

    /// <summary>
    /// Takes an effect out of a chain, the mirror of <see cref="InsertEffectAfter"/>: everything that read the effect now reads what the effect read, and the
    /// block goes. A sidechain key into the effect goes with it. Returns the new text, or null with the reason in <paramref name="error"/>.
    /// </summary>
    public static string? BypassEffect(string text, SpecData spec, string block, out string? error)
    {
        error = null;
        AmpleDocument doc = Parser.Parse(text, spec);
        BlockNode? effect = Find(doc, block);
        if (effect is null || !(doc.Spec ?? spec).Templates.TryGetValue(effect.Type, out TemplateSpec? effectSpec))
        {
            error = $"There is no block \"{block}\".";
            return null;
        }

        PortSpec? effectIn = effectSpec.Inputs.FirstOrDefault(p => p.Type == "audio" && p.Name != "key");
        PortSpec? effectOut = effectSpec.Outputs.FirstOrDefault(p => p.Type == "audio");
        FromLine? source = effectIn is null ? null : effect.Froms.FirstOrDefault(f => f.Input == effectIn.Name && !f.Disabled);
        if (effectIn is null || effectOut is null || source is null)
        {
            error = $"\"{block}\" has no audio coming in, so there is nothing to connect its readers to.";
            return null;
        }

        List<(string To, string Input)> consumers = [.. doc.Blocks.SelectMany(b => b.Froms.Where(f => f.Block == block && f.Output == effectOut.Name).Select(f => (b.Name, f.Input)))];
        string current = text;
        string? failure = null;
        bool Step(Func<AmpleDocument, EditResult> make)
        {
            EditResult result = make(Parser.Parse(current, spec));
            if (!result.Ok)
            {
                failure = result.Error;
                return false;
            }

            current = Apply(current, result.Edits);
            return true;
        }

        bool done = true;
        foreach ((string to, string input) in consumers)
        {
            done = done && Step(d => RewriteSource(d, to, input, source.Block, Parser.Unquote(source.RawOutput)));
        }

        done = done && Step(d => RemoveBlock(d, block));
        error = failure;
        return done ? current : null;
    }

    /// <summary>
    /// Copies a block under a new name, right after the original: the same header, parameters, notes and inputs (its `from` lines), and the same placement.
    /// Nothing reads the copy yet. The layout line is not copied.
    /// </summary>
    public static EditResult CopyBlock(AmpleDocument doc, string block, string newName)
    {
        BlockNode? b = Find(doc, block);
        if (b is null)
        {
            return EditResult.Refuse($"There is no block named \"{block}\".");
        }

        if (b.CloseLine < 0)
        {
            return EditResult.Refuse($"Block \"{block}\" is not closed.");
        }

        if (Find(doc, newName) is not null)
        {
            return EditResult.Refuse($"Two blocks would be called \"{newName}\".");
        }

        string header = doc.Lines[b.Line];
        int typeEnd = header.IndexOf(b.Type, StringComparison.Ordinal) + b.Type.Length;
        int at = header.IndexOf(b.RawName, typeEnd, StringComparison.Ordinal);
        List<string> lines = [header[..at] + Quote(newName) + header[(at + b.RawName.Length)..]];
        for (int i = b.Line + 1; i <= b.CloseLine; i++)
        {
            lines.Add(doc.Lines[i]);
        }

        int end = b.CloseLine + 1;   // 0-based line after the block
        string insert = string.Join("\n", lines) + "\n";
        return EditResult.Of(new TextEdit(end + 1, 1, end + 1, 1, insert));
    }

    /// <summary>Makes an edit that replaces the whole text of a document by another (the way an operation that works on text, such as an insert of an effect, reports its result).</summary>
    public static EditResult ReplaceText(AmpleDocument doc, string newText)
    {
        string[] parts = doc.Text.Split('\n');
        return EditResult.Of(new TextEdit(1, 1, parts.Length, parts[^1].Length + 1, newText));
    }

    /// <summary>Removes the connection into an input.</summary>
    public static EditResult SetConnectionDisabled(AmpleDocument doc, string toBlock, string input, bool disabled)
    {
        if (OnLines(doc, toBlock, d => SetConnectionDisabled(d, toBlock, input, disabled)) is { } spread) return spread;
        FromLine? connection = Find(doc, toBlock)?.Froms.FirstOrDefault(f => f.Input == input);
        if (connection is null) return EditResult.Refuse("The input has no connection.");
        string line = doc.Text.Split('\n')[connection.Line].TrimEnd('\r');
        string replacement = connection.Disabled ? line[..line.LastIndexOf(" disabled", StringComparison.Ordinal)] : line;
        if (disabled) replacement += " disabled";
        return EditResult.Of(new TextEdit(connection.Line + 1, 1, connection.Line + 1, line.Length + 1, replacement));
    }

    /// <summary>Removes the connection into an input.</summary>
    public static EditResult Disconnect(AmpleDocument doc, string toBlock, string input)
    {
        if (OnLines(doc, toBlock, d => Disconnect(d, toBlock, input)) is { } spread) return spread;
        BlockNode? dst = Find(doc, toBlock);
        FromLine? f = dst?.Froms.FirstOrDefault(x => x.Input == input);
        return f is null ? EditResult.Refuse($"Input \"{input}\" of \"{toBlock}\" has no connection.") : EditResult.Of(new TextEdit(f.Line + 1, 1, f.Line + 2, 1, string.Empty));
    }

    /// <summary>Sets a property that is driven by an expression, with an explicit choice. Modes: override (keep the expression, write bake EXPR as VALUE @hash override), bake (freeze what the expression gives now), again (remove the bake so the expression drives it again), literal (replace the expression by the value), expression (the value is the new expression).</summary>
    /// <param name="doc">The document.</param>
    /// <param name="block">The block.</param>
    /// <param name="name">The property.</param>
    /// <param name="value">The new value (ignored by bake and again).</param>
    /// <param name="mode">The mode.</param>
    /// <returns>The edit, or the reason it was refused.</returns>
    public static EditResult SetPropertyValue(AmpleDocument doc, string block, string name, string value, string mode)
    {
        if (OnLines(doc, block, d => SetPropertyValue(d, block, name, value, mode)) is { } spread) return spread;
        BlockNode? b = Find(doc, block);
        Parameter? existing = b?.Parameters.FirstOrDefault(p => p.Name == name);
        PropertyBinding? binding = doc.Properties.FirstOrDefault(x => x.Block == block && x.Name == name);
        if (b is null || existing is null || binding is null) return SetParameter(doc, block, name, value);
        static string Compact(string text) => System.Text.RegularExpressions.Regex.Replace(text, @"\s+", string.Empty, System.Text.RegularExpressions.RegexOptions.None, TimeSpan.FromSeconds(1));
        string expression = binding.ExpressionText.Length > 0 ? binding.ExpressionText : binding.Expression;
        string? text = mode switch
        {
            "override" => $"bake {expression} as {Compact(value)} @{binding.Hash} override",
            "bake" => $"bake {expression} as {Compact(binding.SourceText ?? binding.Value ?? string.Empty)} @{binding.Hash}",
            "again" => expression,
            "literal" => value,
            "expression" => value,
            _ => null,
        };
        if (text is null) return EditResult.Refuse("Choose a mode: override, bake, again, literal or expression.");
        string raw = doc.Lines[existing.Line];
        int start = raw.IndexOf(existing.Value, raw.IndexOf(name, StringComparison.Ordinal) + name.Length, StringComparison.Ordinal);
        if (start < 0) return EditResult.Refuse($"The source value of {name} could not be found.");
        return EditResult.Of(new TextEdit(existing.Line + 1, start + 1, existing.Line + 1, start + 1 + existing.Value.Length, text));
    }

    /// <summary>Bakes the clock-dependent values of a song as they were at an instant (the clock of the last build): the dynamic helpers without parameters get " bake as VALUE" in their declaration (the bodies stay), and the places in the blocks that read the clock directly or call a dynamic helper with parameters are written as "bake EXPRESSION as VALUE". With a block name only that block is touched, and then calls of helpers without parameters are baked at the call too, so the helper stays dynamic for the others.</summary>
    /// <param name="doc">The document.</param>
    /// <param name="at">The clock of the build to bake.</param>
    /// <param name="block">The one block to bake, or null for the whole song.</param>
    /// <returns>The edits, or the reason it was refused.</returns>
    public static EditResult BakeDynamicHelpers(AmpleDocument doc, DateTime at, string? block = null)
    {
        if (OnLines(doc, block, d => BakeDynamicHelpers(d, at, block)) is { } spread) return spread;
        if (block is not null && Find(doc, block) is null) return EditResult.Refuse($"There is no block named \"{block}\".");
        NotePipeline.Context context = BakeContext(doc, at, null, false);
        List<TextEdit> edits = [];
        List<string> left = [];
        int helpers = 0, sites = 0;
        if (block is null)
        {
            List<HelperInfo> targets = [.. doc.Helpers.Where(h => h.Kind == "helper" && h.Dynamic && !h.Baked && h.Params.Count == 0 && !h.Dependencies.Contains("os-random"))];
            foreach ((string name, string value) in targets.Count == 0 ? [] : NotePipeline.DynamicHelperValues(context, targets.Select(t => t.Name)))
            {
                HelperInfo h = targets.First(t => t.Name == name);
                System.Text.RegularExpressions.Match m = System.Text.RegularExpressions.Regex.Match(doc.Lines[h.Line], @"^(.*\)\s*(?:->\s*[A-Za-z_][\w<>?]*)?)\s*\{", System.Text.RegularExpressions.RegexOptions.None, TimeSpan.FromSeconds(1));
                if (!m.Success) continue;
                int col = m.Groups[1].Length + 1;
                edits.Add(new TextEdit(h.Line + 1, col, h.Line + 1, col, " bake as " + value));
                helpers++;
            }
        }

        foreach (BlockNode b in doc.Blocks.Where(x => !x.Skipped && (block is null || x.Name == block)))
        {
            foreach (Parameter p in b.Parameters)
            {
                bool notes = b.Type == "midi-clip" && p.Name == "notes" && !p.Value.TrimStart().StartsWith('"') && !p.Value.TrimStart().StartsWith('{');
                if (!notes && !NotePipeline.IsPropertyExpression(p.Value)) continue;
                (IReadOnlyList<NotePipeline.BakeSite> found, IReadOnlyList<string> notBaked) = NotePipeline.BakeSitesIn(p.Value, BakeContext(doc, at, b, notes), block is not null);
                left.AddRange(notBaked.Select(x => b.Name + ": " + x));
                foreach (NotePipeline.BakeSite site in found)
                {
                    (int line, int col)? start = Locate(doc, p, notes, site.Start), end = Locate(doc, p, notes, site.End);
                    if (start is null || end is null) continue;
                    edits.Add(new TextEdit(start.Value.line + 1, start.Value.col + 1, start.Value.line + 1, start.Value.col + 1, "bake "));
                    edits.Add(new TextEdit(end.Value.line + 1, end.Value.col + 1, end.Value.line + 1, end.Value.col + 1, " as " + site.Value));
                    sites++;
                }
            }
        }

        if (edits.Count == 0) return EditResult.Refuse(left.Count > 0 ? "Nothing here can be baked as a single value: " + string.Join(", ", left.Distinct()) + " give notes or read other blocks (bake their notes in Jam instead)." : "There is nothing that reads the clock and can be baked (a helper that reads osRandom() cannot be baked: its value is not repeatable).");
        string summary = $"{helpers} helper(s) and {sites} place(s) baked" + (left.Count > 0 ? "; still dynamic: " + string.Join(", ", left.Distinct()) : string.Empty);
        return new EditResult(edits, null) { Summary = summary };
    }

    // a value is baked as the build works it out: the notes of a clip in the bars of that clip (HelperBars), a helper as the version of the song reads it, a property with 4 beats a bar
    private static NotePipeline.Context BakeContext(AmpleDocument doc, DateTime at, BlockNode? block, bool notes)
    {
        int version = AmpleVersions.Of(doc);
        ClipBars? bars = notes && block is not null ? ClipBars.Of(doc.Project, block) : null;
        return new NotePipeline.Context
        {
            Tempo = (doc.Project?.Tempo ?? 120).ToString(System.Globalization.CultureInfo.InvariantCulture),
            BeatsPerBar = (decimal)(doc.Project?.BeatsPerBar ?? 4.0),
            Bars = bars is { Same: false } ? bars : null,
            AmpleVersion = version,
            HelperBarsInMeter = block is null ? version >= AmpleVersions.HelperBarsMeterFrom : notes && HelperBars.InMeter(block, version),
            Helpers = doc.HelperTable,
            Limits = LangLimits.From(doc.Settings),
            Clock = () => at,
            Capabilities = doc.CapabilityPolicy,
            MasterSeed = doc.Project?.MasterSeed ?? 0,
        };
    }

    private static (int Line, int Col)? Locate(AmpleDocument doc, Parameter p, bool notes, int offset)
    {
        if (offset < 0 || offset > p.Value.Length) return null;
        if (notes)
        {
            string before = p.Value[..offset];
            int breaks = before.Count(ch => ch == '\n');
            return breaks == 0 ? (p.Line, p.ValueColumn + offset) : (p.Line + breaks, offset - before.LastIndexOf('\n') - 1);
        }

        string raw = doc.Lines[p.Line];
        int at = raw.IndexOf(p.Value, Math.Max(0, raw.IndexOf(p.Name, StringComparison.Ordinal)) + p.Name.Length, StringComparison.Ordinal);
        return at < 0 ? null : (p.Line, at + offset);
    }

    /// <summary>Bakes one call of a dynamic helper: name(args) becomes "bake name(args) as VALUE" with the value the call had at the given instant. The helper itself stays dynamic. The arguments must be values that do not read other blocks (numbers, words, constants, other calls).</summary>
    /// <param name="doc">The document.</param>
    /// <param name="line">The 1-based line of the call.</param>
    /// <param name="col">The 1-based column inside the name of the call.</param>
    /// <param name="at">The clock of the build to bake.</param>
    /// <returns>The edit, or the reason it was refused.</returns>
    public static EditResult BakeCallSite(AmpleDocument doc, int line, int col, DateTime at)
    {
        if (doc.Blocks.Any(b => b.Line == line - 1 && b.CloseLine == b.Line) && SpreadText.Of(doc.Text) is { } lines && doc.Again?.Invoke(lines.Text) is { } several)
        {
            (int there, int column) = lines.There(line - 1, col - 1);
            EditResult made = BakeCallSite(several, there + 1, column + 1, at);
            return made.Ok ? made with { Edits = lines.Back(made.Edits) } : made;
        }

        HelperInfo? h = Queries.HelperAt(doc, line, col);
        if (h is null || h.Kind != "helper" || !h.Dynamic) return EditResult.Refuse("Put the cursor on the name of a call of a dynamic helper, like phase() or hourShift(3).");
        if (h.Dependencies.Contains("os-random")) return EditResult.Refuse("A helper that reads osRandom() cannot be baked: its value is not repeatable.");
        Location? call = Queries.HelperOccurrences(doc, h).Skip(1).FirstOrDefault(l => l.Line == line && col >= l.Col && col <= l.EndCol);
        if (call is null) return EditResult.Refuse("That is not a call of the helper.");
        string code = doc.Lines[line - 1];
        if (code[..(call.Col - 1)].TrimEnd().EndsWith("bake", StringComparison.Ordinal)) return EditResult.Refuse("This call is baked already.");
        int open = call.EndCol - 1;
        while (open < code.Length && code[open] == ' ') open++;
        if (open >= code.Length || code[open] != '(') return EditResult.Refuse("Write the call with its arguments: name(...).");
        int depth = 0, close = -1;
        bool inString = false;
        for (int i = open; i < code.Length && close < 0; i++)
        {
            // quotes-ok: the note language has no escape: a text ends at the next quote
            if (code[i] == '"') inString = !inString;
            else if (!inString && code[i] == '(') depth++;
            else if (!inString && code[i] == ')' && --depth == 0) close = i;
        }

        if (close < 0) return EditResult.Refuse("The call goes over several lines: put it on one line to bake it here.");
        BlockNode? inside = doc.Blocks.LastOrDefault(b => !b.Skipped && b.Line < line && line - 1 <= b.CloseLine);
        bool ofNotes = inside?.Parameters.LastOrDefault(p => p.Line < line) is { Name: "notes" };
        NotePipeline.Context context = BakeContext(doc, at, inside, ofNotes);
        string callText = code[(call.Col - 1)..(close + 1)];
        IReadOnlyList<(string Name, string Value)> values = NotePipeline.ValuesOf(context, [callText]);
        if (values.Count == 0) return EditResult.Refuse("The call could not be evaluated here: it gives notes, or its arguments read other blocks (bake the notes in Jam instead).");
        return EditResult.Of(new TextEdit(line, call.Col, line, close + 2, $"bake {callText} as {values[0].Value}"));
    }

    /// <summary>Renames a helper (or constant): its declaration and every call, in one step.</summary>
    /// <param name="doc">The document.</param>
    /// <param name="oldName">The current name.</param>
    /// <param name="newName">The new name (lowerCamelCase).</param>
    /// <returns>The edits, or the reason it was refused.</returns>
    public static EditResult RenameHelper(AmpleDocument doc, string oldName, string newName)
    {
        HelperInfo? h = doc.Helpers.FirstOrDefault(x => string.Equals(x.Name, oldName, StringComparison.OrdinalIgnoreCase));
        if (h is null) return EditResult.Refuse($"There is no helper named \"{oldName}\".");
        if (!System.Text.RegularExpressions.Regex.IsMatch(newName, "^[A-Za-z_][A-Za-z0-9_]*$", System.Text.RegularExpressions.RegexOptions.None, TimeSpan.FromSeconds(1))) return EditResult.Refuse("A helper name is letters, digits and underscores, starting with a letter (lowerCamelCase).");
        if (doc.Helpers.Any(x => !ReferenceEquals(x, h) && string.Equals(x.Name, newName, StringComparison.OrdinalIgnoreCase))) return EditResult.Refuse($"Two declarations would be called \"{newName}\".");
        if (NoteCatalog.Signatures.ContainsKey(newName) || newName is "Int" or "Float" or "String" or "sprintf" or "Round" or "Floor" or "Ceil" or "Truncate" or "count" or "span" or "min" or "max" or "abs" or "at" or "len" or "Note" or "currentTime" or "currentDate" or "osRandom" or "environment") return EditResult.Refuse($"\"{newName}\" is the name of an operator or a built-in.");
        return new EditResult([.. Queries.HelperOccurrences(doc, h).Select(l => new TextEdit(l.Line, l.Col, l.Line, l.EndCol, newName))], null);
    }

    /// <summary>Renames a block: its header, every from line that reads it, its layout line, and with the language data every value and kit voice that names it.</summary>
    /// <param name="doc">The song.</param>
    /// <param name="oldName">The name of the block.</param>
    /// <param name="newName">Its new name.</param>
    /// <param name="spec">The language data, to follow the values that read the block; without it (and without the data of the song itself) only cables are followed.</param>
    /// <returns>The edits, or why it is refused.</returns>
    public static EditResult RenameBlock(AmpleDocument doc, string oldName, string newName, SpecData? spec)
    {
        if (OnLines(doc, null, d => RenameBlock(d, oldName, newName, spec)) is { } spread) return spread;
        BlockNode? b = Find(doc, oldName);
        if (b is null)
        {
            return EditResult.Refuse($"There is no block named \"{oldName}\".");
        }

        if (newName.Contains('"', StringComparison.Ordinal))
        {
            return EditResult.Refuse("The name of a block cannot have a quote (\") in it: a formula that reads the block could not name it.");
        }

        if (Find(doc, newName) is not null)
        {
            return EditResult.Refuse($"Two blocks would be called \"{newName}\".");
        }

        List<TextEdit> edits = [];
        string header = doc.Lines[b.Line];
        int typeEnd = header.IndexOf(b.Type, StringComparison.Ordinal) + b.Type.Length;
        int at = header.IndexOf(b.RawName, typeEnd, StringComparison.Ordinal);
        edits.Add(new TextEdit(b.Line + 1, at + 1, b.Line + 1, at + 1 + b.RawName.Length, Quote(newName)));
        foreach (BlockNode other in doc.Blocks)
        {
            foreach (FromLine f in other.Froms.Where(x => x.Block == oldName))
            {
                int p = doc.Lines[f.Line].IndexOf(f.RawBlock, doc.Lines[f.Line].IndexOf("from", StringComparison.Ordinal) + 4, StringComparison.Ordinal);
                edits.Add(new TextEdit(f.Line + 1, p + 1, f.Line + 1, p + 1 + f.RawBlock.Length, Quote(newName)));
            }
        }

        for (int i = 0; i < doc.Lines.Count; i++)
        {
            string t = doc.Lines[i].TrimStart();
            if (t.StartsWith("layout ", StringComparison.Ordinal) && Parser.Unquote(LayoutRaw(t)) == oldName)
            {
                string raw = LayoutRaw(t);
                int p = doc.Lines[i].IndexOf(raw, doc.Lines[i].IndexOf("layout", StringComparison.Ordinal) + 6, StringComparison.Ordinal);
                edits.Add(new TextEdit(i + 1, p + 1, i + 1, p + 1 + raw.Length, Quote(newName)));
            }
        }

        // a value that reads an output of the block (notes riff.notes |> ..., cutoff 600 + 3000 * sweep.level) and a voice of a kit (kit synth:snap) name it too: the
        // one reading of the language finds them, so a kind of reader that is added there is followed here. It asks the language data which outputs a block has.
        if ((doc.Spec ?? spec) is { } data)
        {
            Func<string, string, bool> reads = BlockMentions.Reads(doc, data);
            foreach (BlockNode other in doc.Blocks.Where(x => x.CloseLine >= x.Line))
            {
                foreach ((int line, BlockMention m) in BlockMentions.Of(doc, other, data, reads))
                {
                    if (m.Kind != BlockMentionKind.Link && m.Block == oldName) edits.Add(new TextEdit(line + 1, m.Column + 1, line + 1, m.Column + 1 + m.Length, Quote(newName)));
                }
            }

            // a constant or a helper of the song stands outside every block and may read one too (let motif = theme.notes |> transpose(+7))
            using Quotes.Scope reading = Quotes.For(doc.Project?.Ample ?? AmpleVersions.Unstated);   // the quotes as the version of this song reads them
            IReadOnlyList<bool> note = Comments.InNoteLanguage(string.Join('\n', doc.Lines));
            bool view = false, group = false, song = false;
            for (int i = 0; i < doc.Lines.Count; i++)
            {
                // without its comment: a comment behind a brace does not hide the brace
                string t = (NotePipeline.CommentStart(doc.Lines[i], note: i < note.Count && note[i]) is >= 0 and int hash ? doc.Lines[i][..hash] : doc.Lines[i]).Trim();
                if (doc.Blocks.Any(x => i >= x.Line && i <= Math.Max(x.Line, x.CloseLine))) continue;
                // the view block as the parser follows it: only a group line opens (a title that is a lone brace does not), and a brace alone on its line closes
                // the group or, outside one, the view; what stands below is song again
                if (view || t == "view {")
                {
                    if (!view) view = true;
                    else if (t == "}") (view, group) = (group, false);
                    else if (t.Length > 0 && t[0] != '#') group |= ViewBlock.CheckLine(t, group).Opens;
                    continue;
                }

                // the lines of the composition name no block
                if (!song)
                {
                    song = t.EndsWith('}');
                    continue;
                }

                foreach (BlockMention m in BlockMentions.InLine(doc.Lines[i], reads))
                {
                    if (m.Kind != BlockMentionKind.Link && m.Block == oldName) edits.Add(new TextEdit(i + 1, m.Column + 1, i + 1, m.Column + 1 + m.Length, Quote(newName)));
                }
            }
        }

        RenameInView(doc, oldName, newName, edits);

        return new EditResult(edits, null);
    }

    /// <summary>The view block names blocks in <c>member</c>, <c>size</c> and <c>pin</c> lines; a rename follows them there, so a group does not lose its member.</summary>
    private static void RenameInView(AmpleDocument doc, string oldName, string newName, List<TextEdit> edits)
    {
        bool inView = false;
        for (int i = 0; i < doc.Lines.Count; i++)
        {
            string raw = doc.Lines[i], trimmed = raw.Trim();
            if (!inView)
            {
                inView = trimmed == "view {" && doc.Blocks.All(b => i < b.Line || i > b.CloseLine);
                continue;
            }

            if (raw == "}")
            {
                inView = false;
                continue;
            }

            string[] words = [.. System.Text.RegularExpressions.Regex.Matches(trimmed, "\"(?:[^\"\\\\]|\\\\.)*\"|\\S+").Select(m => m.Value)];
            // The words of a line that are block names: member/pin/size/line/color have one (the second word), on has the third, order has all after the first.
            bool second = words.Length == 2 && words[0] is "member" or "pin" || words.Length == 3 && words[0] is "size" or "line" || words.Length == 4 && words[0] == "color";
            int last = second ? 1 : words.Length >= 2 && words[0] == "order" ? words.Length - 1 : 0;
            int first = 1;
            if (words.Length is 3 or 4 && words[0] == "on") first = last = 2;
            int from = first == 2 ? raw.IndexOf(words[0], StringComparison.Ordinal) + words[0].Length + 1 + words[1].Length : 0;
            for (int k = first; k <= last; k++)
            {
                if (Parser.Unquote(words[k]) != oldName)
                {
                    continue;
                }

                int p = raw.IndexOf(words[k], from > 0 ? from : raw.IndexOf(words[0], StringComparison.Ordinal) + words[0].Length, StringComparison.Ordinal);
                edits.Add(new TextEdit(i + 1, p + 1, i + 1, p + 1 + words[k].Length, ViewBlock.Word(newName)));
                from = p + words[k].Length;
            }
        }
    }

    /// <summary>Sets one plugin setting of the song (<c>plugin.name</c>) in the settings line, which is created after the project line when the song has none.</summary>
    public static EditResult SetSetting(AmpleDocument doc, string key, string value)
    {
        System.Text.RegularExpressions.Regex shape = new("^[a-z][a-z0-9-]*\\.[A-Za-z][A-Za-z0-9]*$", System.Text.RegularExpressions.RegexOptions.None, TimeSpan.FromSeconds(1));
        if (!shape.IsMatch(key))
        {
            return EditResult.Refuse($"A setting is written as plugin.name (found \"{key}\").");
        }

        Dictionary<string, string> all = new(doc.Settings, StringComparer.Ordinal) { [key] = value };
        return WriteSettings(doc, all);
    }

    /// <summary>Removes one plugin setting from the song (the plugin's own default applies again).</summary>
    public static EditResult RemoveSetting(AmpleDocument doc, string key)
    {
        if (!doc.Settings.ContainsKey(key))
        {
            return EditResult.Of();
        }

        Dictionary<string, string> all = new(doc.Settings, StringComparer.Ordinal);
        all.Remove(key);
        return WriteSettings(doc, all);
    }

    private static EditResult WriteSettings(AmpleDocument doc, Dictionary<string, string> all)
    {
        string line = all.Count == 0 ? string.Empty : "settings { " + string.Join("  ", all.OrderBy(p => p.Key, StringComparer.Ordinal).Select(p => p.Key + " " + Quote(p.Value))) + " }";
        if (doc.SettingsLine >= 0)
        {
            return line.Length == 0
                ? EditResult.Of(new TextEdit(doc.SettingsLine + 1, 1, doc.SettingsLine + 2, 1, string.Empty))
                : EditResult.Of(new TextEdit(doc.SettingsLine + 1, 1, doc.SettingsLine + 1, doc.Lines[doc.SettingsLine].Length + 1, line));
        }

        if (line.Length == 0)
        {
            return EditResult.Of();
        }

        int after = doc.Project?.Line ?? -1;
        return EditResult.Of(new TextEdit(after + 2, 1, after + 2, 1, line + "\n"));
    }

    /// <summary>Quotes a name when it is not a plain identifier.</summary>
    public static string Quote(string name) => name.Length > 0 && name.All(c => char.IsAsciiLetterOrDigit(c) || c is '_' or '-')
        ? name
        // the escapes that Parser.Unquote reads: it knows no \u0000
        : "\"" + name.Replace("\\", "\\\\", StringComparison.Ordinal).Replace("\"", "\\\"", StringComparison.Ordinal)
            .Replace("\r", string.Empty, StringComparison.Ordinal).Replace("\n", "\\n", StringComparison.Ordinal)
            .Replace("\t", "\\t", StringComparison.Ordinal) + "\"";

    private static string LayoutRaw(string trimmed)
    {
        string rest = trimmed["layout ".Length..].TrimStart();
        if (rest.StartsWith('"'))
        {
            int end = 1;
            while (end < rest.Length && (Quotes.Escape(rest, ref end, quoted: true) || rest[end] != '"'))
            {
                end++;
            }

            return rest[..Math.Min(end + 1, rest.Length)];
        }

        return rest.Split(' ')[0];
    }

    /// <summary>
    /// An edit of a song in which a block stands on one line (<see cref="OneLineBlock"/>): it is made on the text with that block over several lines, and a block that it touches is written
    /// that way. Several edits of one text that go together are one edit here, else each would write the lines of the block.
    /// </summary>
    /// <param name="doc">The song.</param>
    /// <param name="block">The block that is edited, or null when the edit may touch any.</param>
    /// <param name="edit">The edit.</param>
    /// <returns>The edits of the text as written, or null when no such block is on one line: the edit is then made as it is.</returns>
    public static EditResult? OnLines(AmpleDocument doc, string? block, Func<AmpleDocument, EditResult> edit)
    {
        ArgumentNullException.ThrowIfNull(doc);
        ArgumentNullException.ThrowIfNull(edit);
        if (!OneLine(doc, block)) return null;
        if (doc.Again is null || SpreadText.Of(doc.Text) is not { } spread) return EditResult.Refuse("This block stands on one line. Write it over several lines first.");
        EditResult made = edit(doc.Again(spread.Text));
        return made.Ok ? made with { Edits = spread.Back(made.Edits) } : made;
    }

    /// <summary>The same for a change that gives the new text, or several edits of one text that go together.</summary>
    /// <param name="doc">The song.</param>
    /// <param name="text">The text of the song.</param>
    /// <param name="block">The block that is changed, or null when the change may touch any.</param>
    /// <param name="change">The change: the song and its text in, the new text or the reason it was refused out.</param>
    /// <returns>What the change made, with the blocks it did not touch on their line; or null when no such block is on one line.</returns>
    public static (string? Text, string? Error)? OnLines(AmpleDocument doc, string text, string? block, Func<AmpleDocument, string, (string? Text, string? Error)> change)
    {
        ArgumentNullException.ThrowIfNull(doc);
        ArgumentNullException.ThrowIfNull(change);
        if (!OneLine(doc, block)) return null;
        if (doc.Again is null || SpreadText.Of(text) is not { } spread) return (null, "This block stands on one line. Write it over several lines first.");
        (string? made, string? error) = change(doc.Again(spread.Text), spread.Text);
        return (made is null ? null : spread.Back(made), error);
    }

    // whether a block (or any, for null) stands on one line
    private static bool OneLine(AmpleDocument doc, string? block) => block is null
        ? doc.Blocks.Any(b => b.CloseLine == b.Line) || doc.Uses.Any(u => u.CloseLine == u.Line)
        : Find(doc, block) is { } found ? found.CloseLine == found.Line : doc.Uses.Any(u => u.Instance == block && u.CloseLine == u.Line);

    private static BlockNode? Find(AmpleDocument doc, string name) => doc.Blocks.FirstOrDefault(b => !b.Skipped && b.Name == name);

    private static bool DependsOn(AmpleDocument doc, string block, string candidate)
    {
        HashSet<string> seen = [];
        Stack<string> pending = new([block]);
        while (pending.Count > 0)
        {
            string name = pending.Pop();
            if (!seen.Add(name) || Find(doc, name) is not { } b) continue;
            foreach (FromLine from in b.Froms)
            {
                if (from.Block == candidate) return true;
                pending.Push(from.Block);
            }
        }

        return false;
    }

    private static TextEdit InsertLineAfter(AmpleDocument doc, int zeroBasedLine, string text) =>
        new(zeroBasedLine + 1, doc.Lines[zeroBasedLine].Length + 1, zeroBasedLine + 1, doc.Lines[zeroBasedLine].Length + 1, "\n" + text);

    private static int Offset(int[] starts, string[] lines, int line, int col)
    {
        int l = Math.Clamp(line, 1, lines.Length);
        int offset = starts[l - 1] + Math.Min(col - 1, lines[l - 1].Length);
        return line > lines.Length ? starts[lines.Length - 1] + lines[^1].Length : offset;
    }
}
