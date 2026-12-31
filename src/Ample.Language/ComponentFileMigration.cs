using System.Globalization;
using System.Text.RegularExpressions;

namespace Ample.Language;

/// <summary>The migration of a component file to the current version: the new text, what changed, and whether the file carries a seal.</summary>
/// <param name="From">The version the file was read as (none stated: 1).</param>
/// <param name="To">The version it is moved to.</param>
/// <param name="Text">The migrated text (LF line ends).</param>
/// <param name="Changes">The changed lines (the old text against the new one).</param>
/// <param name="Sealed">Whether a component of the file is sealed: the migration leaves the seal block as it is, so it no longer matches.</param>
public sealed record ComponentMigrationPlan(int From, int To, string Text, IReadOnlyList<LineChange> Changes, bool Sealed)
{
    /// <summary>Gets a value indicating whether the migration changes the text at all.</summary>
    public bool Changed => Changes.Count > 0;

    /// <summary>Gets a value indicating whether the migration changes more than the <c>ample N</c> line.</summary>
    public bool WritesArguments => Changes.Any(c => c.Before.Length > 0);
}

/// <summary>
/// Moves a component file to the current AMPLE version and keeps its sound (the migration of a song, for a file). The blocks an audio component makes follow the version of
/// its file (<see cref="AmpleVersions.OfFile"/>); the upgrade steps that carry them to the current version in memory are written into the calls of the process
/// (<c>piano()</c> becomes <c>piano(ties=restrike, math=ample-legacy-v0.2.2)</c>), and the <c>ample N</c> line is set. The result is checked: the graph of every audio component
/// is built again from the migrated text and must be the one the old text gave, carried by the steps; anything else is refused and the file is left as it is.
/// A Notes component makes no block with a version of its own, so only the line is written for it. A module file has no such migration.
/// </summary>
public static class ComponentFileMigration
{
    private const double CheckTempo = 120;

    /// <summary>Works out the migration of a component file; nothing is written.</summary>
    /// <param name="text">The file.</param>
    /// <param name="spec">The language data.</param>
    /// <returns>The plan.</returns>
    /// <exception cref="InvalidOperationException">The migration cannot be written with the same sound; the message says why.</exception>
    public static ComponentMigrationPlan Plan(string text, SpecData spec)
    {
        ArgumentNullException.ThrowIfNull(text);
        ArgumentNullException.ThrowIfNull(spec);
        string normal = text.Replace("\r\n", "\n", StringComparison.Ordinal);
        int from = AmpleVersions.OfFile(normal);
        if (from > AmpleVersions.Current) throw new InvalidOperationException($"Not migrated: the file says ample {from}, a version this AMPLE does not know.");
        string[] lines = normal.Split('\n');
        ComponentFile file = Read(lines);
        bool sealedFile = file.Definitions.Any(d => d.Seal is not null);
        string[] written = lines;
        if (from < AmpleVersions.Current)
        {
            Dictionary<int, Dictionary<string, Site>> sites = Collect(file, spec, from, lines);
            written = Write(lines, sites);
            written = FailMigration.Rewrite(string.Join('\n', written), spec).Split('\n');   // a fail that a try caught is a require from ample 4
        }

        string body = string.Join('\n', written);
        // from ample 4 a backslash in a text takes the next character: what the old reading left out is written out, as in a song
        string kept = from < AmpleVersions.QuoteRuleFrom ? QuoteMigration.Rewrite(body) : body;
        string migrated = Stamp(kept, AmpleVersions.Current);
        if (from < AmpleVersions.QuoteRuleFrom) SameTexts(Stamp(body, from), migrated);
        if (from < AmpleVersions.Current) Verify(normal, migrated, spec, from);
        return new ComponentMigrationPlan(from, Math.Max(from, AmpleVersions.Current), migrated, Diff(lines, migrated.Split('\n')), sealedFile);
    }

    /// <summary>The offer to migrate a component file, as a quick fix: null when the file cannot be migrated with the same sound.</summary>
    /// <param name="lines">The lines of the file as written.</param>
    /// <param name="spec">The language data.</param>
    /// <returns>The fix, or null.</returns>
    public static Fix? MigrateFix(IReadOnlyList<string> lines, SpecData spec)
    {
        ArgumentNullException.ThrowIfNull(lines);
        ArgumentNullException.ThrowIfNull(spec);
        ComponentMigrationPlan plan;
        try
        {
            plan = Plan(string.Join('\n', lines), spec);
        }
        catch (InvalidOperationException)
        {
            return null;   // `ample migrate` says why
        }

        string label = $"Migrate to ample {AmpleVersions.Current} (sound stays)";
        if (!plan.WritesArguments) return new Fix(label, "replace", $"ample {AmpleVersions.Current}\n", 1, 1, 1, false);
        string last = lines.Count == 0 ? string.Empty : lines[^1];
        return new Fix(label, "replace", plan.Text, 1, 1, last.EnumerateRunes().Count() + 1, true, Math.Max(1, lines.Count));
    }

    internal static ComponentFile Read(string[] original)
    {
        string[] lines = original.Any(l => l.Contains("/*", StringComparison.Ordinal)) ? Comments.BlankBlocks(string.Join('\n', original), out _).Split('\n') : original;
        return ComponentReader.Read(lines, Comments.DocsOf(original), "file");
    }

    /// <summary>The changes to the calls in the processes of a song's own components, gathered from every instance and written once (<see cref="AmpleMigration"/>).</summary>
    internal sealed class CallSites(string[] lines)
    {
        private readonly Dictionary<int, Dictionary<string, Site>> sites = [];

        /// <summary>Notes that a processor needs a value: a new argument when <paramref name="old"/> is null, else another value for the one that is written.</summary>
        public void Change(ComponentDefinition def, AudioNode node, string name, string? old, string value)
        {
            Site site = SiteOf(sites, lines, def, node);
            if (old is null) AddAgreeing(site, node, name, value);
            else ReplaceAgreeing(site, node, name, old, value);
        }

        /// <summary>The text with the changes in it; the lines stay where they are.</summary>
        public string Write() => string.Join('\n', ComponentFileMigration.Write(lines, sites));
    }

    // what to write into one call of a process: the arguments to add and the literal values to replace
    private sealed class Site
    {
        public Dictionary<string, string> Add { get; } = new(StringComparer.Ordinal);

        public Dictionary<string, (string Old, string New)> Replace { get; } = new(StringComparer.Ordinal);
    }

    private static Dictionary<string, string> DefaultValues(ComponentDefinition def)
    {
        Dictionary<string, string> values = new(StringComparer.Ordinal);
        foreach (ComponentProperty p in def.Properties)
        {
            string value = p.Default?.Trim() ?? string.Empty;
            if (value.Length >= 2 && value[0] == '"' && value[^1] == '"') value = value[1..^1];
            values[p.Name] = value;
        }

        return values;
    }

    private static AudioGraph GraphOf(ComponentDefinition def, SpecData spec, IReadOnlyList<ComponentDefinition> visible)
    {
        AudioGraph graph = AudioGraphBuilder.Build(def, spec, DefaultValues(def), CheckTempo, visible);
        if (graph.Issues.FirstOrDefault(i => i.Severity == Severity.Error) is { } issue)
        {
            throw new InvalidOperationException($"Not migrated: {def.Name} does not build as it stands (line {issue.Line}, {issue.Code}: {issue.Message}); the file is left as it is.");
        }

        return graph;
    }

    private static BlockNode BlockOf(AudioNode node, int version)
    {
        BlockNode block = new() { Type = node.Template, Name = node.Id, RawName = node.Id, Version = node.Version, Class = node.Class, AmpleVersion = version };
        int line = Math.Max(0, node.Line);
        foreach ((string name, string value) in node.Parameters) block.Parameters.Add(new Parameter(name, value, line));
        return block;
    }

    private static Dictionary<int, Dictionary<string, Site>> Collect(ComponentFile file, SpecData spec, int from, string[] lines)
    {
        Dictionary<int, Dictionary<string, Site>> sites = [];
        foreach (ComponentDefinition def in file.Definitions.Where(d => d.IsAudio && d.ProcessLine >= 0))
        {
            AudioGraph graph = GraphOf(def, spec, file.Definitions);
            foreach (AudioNode node in graph.Nodes)
            {
                if (node.Id.Contains('_', StringComparison.Ordinal)) continue;   // a nested component's processor: its own definition is migrated where it is written
                BlockNode before = BlockOf(node, from), after = AmpleVersions.UpgradeBlock(before, from);
                if (ReferenceEquals(before, after)) continue;
                Site site = SiteOf(sites, lines, def, node);
                foreach (Parameter p in after.Parameters)
                {
                    Parameter? old = before.Parameters.FirstOrDefault(o => o.Name == p.Name);
                    if (old is null) AddAgreeing(site, node, p.Name, p.Value);
                    else if (old.Value != p.Value) ReplaceAgreeing(site, node, p.Name, old.Value, p.Value);
                }
            }
        }

        return sites;
    }

    private static void AddAgreeing(Site site, AudioNode node, string name, string value)
    {
        if (site.Add.TryGetValue(name, out string? known) && known != value)
        {
            throw new InvalidOperationException($"Not migrated: the call of {node.Processor} on line {node.Line + 1} makes processors that need {name} {known} "
                + $"and {value}; write them as separate calls first.");
        }

        site.Add[name] = value;
    }

    private static void ReplaceAgreeing(Site site, AudioNode node, string name, string was, string now)
    {
        if (site.Replace.TryGetValue(name, out (string Old, string New) known) && known != (was, now))
        {
            throw new InvalidOperationException($"Not migrated: the call of {node.Processor} on line {node.Line + 1} gets different values for {name} "
                + "from its properties; write them as separate calls first.");
        }

        site.Replace[name] = (was, now);
    }

    // the one call of the processor in the statement that starts on the node's line (a pipeline goes on over lines that begin or end with |>)
    private static Site SiteOf(Dictionary<int, Dictionary<string, Site>> sites, string[] lines, ComponentDefinition def, AudioNode node)
    {
        (int first, int last) = Statement(lines, Math.Max(0, node.Line));
        List<(int Line, int Open)> found = [];
        Regex call = new(@"(?<![\w.\-])" + Regex.Escape(node.Processor) + @"\s*(?:@[^\s(]*)?\(", RegexOptions.None, TimeSpan.FromSeconds(1));
        for (int i = first; i <= last; i++)
        {
            foreach (Match m in call.Matches(Code(lines[i]))) found.Add((i, m.Index + m.Length - 1));
        }

        if (found.Count != 1)
        {
            throw new InvalidOperationException(found.Count == 0
                ? $"Not migrated: the call of {node.Processor} in {def.Name} (line {node.Line + 1}) was not found in the text; the file is left as it is."
                : $"Not migrated: {node.Processor} is called {found.Count} times in the statement on line {node.Line + 1} of {def.Name}; write each call on a line of its own first.");
        }

        string key = found[0].Line.ToString(CultureInfo.InvariantCulture) + ":" + found[0].Open.ToString(CultureInfo.InvariantCulture);
        if (!sites.TryGetValue(found[0].Line, out Dictionary<string, Site>? onLine)) sites[found[0].Line] = onLine = new(StringComparer.Ordinal);
        if (!onLine.TryGetValue(key, out Site? site)) onLine[key] = site = new Site();
        return site;
    }

    private static string Code(string line) => NotePipeline.StripComments(line);

    private static (int First, int Last) Statement(string[] lines, int start)
    {
        int last = start;
        while (last + 1 < lines.Length
            && (Code(lines[last]).TrimEnd().EndsWith("|>", StringComparison.Ordinal) || Code(lines[last + 1]).TrimStart().StartsWith("|>", StringComparison.Ordinal)))
        {
            last++;
        }
        return (start, last);
    }

    private static string[] Write(string[] lines, Dictionary<int, Dictionary<string, Site>> sites)
    {
        string[] result = [.. lines];
        foreach ((int index, Dictionary<string, Site> onLine) in sites)
        {
            // the calls of one line from the right, so that an earlier position stays where it is
            foreach ((string key, Site site) in onLine.OrderByDescending(s => int.Parse(s.Key[(s.Key.IndexOf(':', StringComparison.Ordinal) + 1)..], CultureInfo.InvariantCulture)))
            {
                int open = int.Parse(key[(key.IndexOf(':', StringComparison.Ordinal) + 1)..], CultureInfo.InvariantCulture);
                result[index] = WriteCall(result[index], open, site, index + 1);
            }
        }

        return result;
    }

    private static string WriteCall(string line, int open, Site site, int number)
    {
        int close = Closing(line, open);
        if (close < 0) throw new InvalidOperationException($"Not migrated: the call on line {number} does not end on its line; write it on one line first.");
        string args = line[(open + 1)..close];
        foreach ((string name, (string was, string now)) in site.Replace)
        {
            Match m = Regex.Match(args, @"(?<![\w-])" + Regex.Escape(name) + @"\s*=\s*(""?)" + Regex.Escape(was) + @"\1(?=\s*(,|$))", RegexOptions.None, TimeSpan.FromSeconds(1));
            if (!m.Success) throw new InvalidOperationException($"Not migrated: the value of {name} on line {number} is not written as a plain {was}; an upgrade step cannot rewrite it.");
            // a word that became two (kit=909 is now "909 modern") is a string
            bool quoted = m.Groups[1].Length > 0 || (now.Contains(' ', StringComparison.Ordinal) && !was.Contains(' ', StringComparison.Ordinal));
            args = args[..m.Groups[1].Index] + (quoted ? "\"" + now + "\"" : now) + args[(m.Index + m.Length)..];
        }

        if (site.Add.Count > 0)
        {
            string added = string.Join(", ", site.Add.Select(a => a.Key + "=" + Written(a.Value)));
            args = args.Trim().Length == 0 ? added : args.TrimEnd() + ", " + added;
        }

        return line[..(open + 1)] + args + line[close..];
    }

    // a word with a dash or dot (the legacy math word) is a string in an argument list of a component, a number or a plain word is written as it is
    private static string Written(string value) =>
        Regex.IsMatch(value, @"^(-?[0-9]+(\.[0-9]+)?\s*[%A-Za-z]*|[A-Za-z_][A-Za-z0-9_]*)$", RegexOptions.None, TimeSpan.FromSeconds(1)) ? value : "\"" + value + "\"";

    // the ")" that closes the "(" at open, not counting those in a string
    private static int Closing(string line, int open)
    {
        int depth = 0;
        bool quoted = false;
        for (int i = open; i < line.Length; i++)
        {
            if (Quotes.EscapeFrom4(line, ref i, quoted)) continue;
            char c = line[i];
            if (c == '"') quoted = !quoted;
            else if (quoted) continue;
            else if (c == '(') depth++;
            else if (c == ')' && --depth == 0) return i;
            else if (c == '#') return -1;
        }

        return -1;
    }

    /// <summary>Writes <paramref name="version"/> into the <c>ample N</c> line of a component file, or adds the line at the top.</summary>
    private static string Stamp(string text, int version)
    {
        string[] lines = text.Split('\n');
        for (int i = 0; i < lines.Length; i++)
        {
            if (lines[i].Length > 0 && lines[i][0] == 'a' && AmpleVersions.FileLine(lines[i].Trim()) is not null)
            {
                lines[i] = "ample " + version.ToString(CultureInfo.InvariantCulture);
                return string.Join('\n', lines);
            }
        }

        return "ample " + version.ToString(CultureInfo.InvariantCulture) + "\n" + text;
    }

    // the same lines read by the version before and after: every declaration must say the same: its ports, properties and process, its attributes and what its doc
    // comments say (a Notes component makes no graph to compare)
    private static void SameTexts(string old, string migrated)
    {
        if (!old.Contains('\\', StringComparison.Ordinal)) return;   // only a backslash is read another way
        List<(string Where, string Text)> want = Texts(Read(old.Split('\n'))), got = Texts(Read(migrated.Split('\n')));
        for (int i = 0; i < Math.Max(want.Count, got.Count); i++)
        {
            if (i < want.Count && i < got.Count && want[i] == got[i]) continue;
            string was = i < want.Count ? want[i].Text : "nothing", now = i < got.Count ? got[i].Text : "nothing";
            string where = (i < want.Count ? want[i] : got[i]).Where;
            throw new InvalidOperationException($"Not migrated: {where} reads {now} instead of {was} after the migration; the file is left as it is.");
        }
    }

    private static List<(string Where, string Text)> Texts(ComponentFile file) =>
        [.. file.Definitions.SelectMany(d => d.Properties.Select(p => (d.Name, $"{p.Name}: {p.Type} = {p.Default}"))
            .Concat(d.ProcessBody.Select(l => (d.Name, l.Trim())))
            .Concat(d.Inputs.Concat(d.Outputs).Select(p => (d.Name, $"{p.Name}: {p.Type}{(p.Optional ? " optional" : string.Empty)} = {p.Fallback}")))
            .Concat(d.Inputs.Concat(d.Outputs).Select(p => (p.Attributes, p.Doc)).Concat(d.Properties.Select(p => (p.Attributes, p.Doc))).Append((d.Attributes, d.Doc))
                .Select(x => (d.Name, $"{string.Join(' ', x.Attributes.Select(a => a.Name + "(" + string.Join(", ", a.Args) + ")"))} {Said(x.Doc)}")))
            .Concat(d.Requires.Select(r => (d.Name, r)))
            .Append((d.Name, $"{d.Deprecation?.Message} {d.Deprecation?.Replacement}"))
            .Prepend((d.Name, d.Id)))];

    private static string Said(DocComment? doc) => doc is null ? string.Empty
        : string.Join('\n', doc.Params.Select(p => p.ToString()).Concat(doc.Examples).Prepend(doc.Deprecated ?? string.Empty).Prepend(doc.Returns ?? string.Empty).Prepend(doc.Summary));

    // the check of the migration: every audio component of the migrated file builds the graph that the old file gave once the steps carried it
    private static void Verify(string old, string migrated, SpecData spec, int from)
    {
        ComponentFile before = Read(old.Split('\n')), after = Read(migrated.Split('\n'));
        foreach (ComponentDefinition def in before.Definitions.Where(d => d.IsAudio && d.ProcessLine >= 0))
        {
            ComponentDefinition? next = after.Definitions.FirstOrDefault(d => d.DeclaredName == def.DeclaredName && d.Version.ToString() == def.Version.ToString());
            if (next is null) throw new InvalidOperationException($"Not migrated: {def.Name} is not in the migrated file; the file is left as it is.");
            AudioGraph want = GraphOf(def, spec, before.Definitions), got = GraphOf(next, spec, after.Definitions);
            if (want.Nodes.Count != got.Nodes.Count) throw new InvalidOperationException($"Not migrated: {def.Name} would make {got.Nodes.Count} processors instead of {want.Nodes.Count}.");
            for (int i = 0; i < want.Nodes.Count; i++)
            {
                AudioNode a = want.Nodes[i], b = got.Nodes[i];
                BlockNode expected = AmpleVersions.UpgradeBlock(BlockOf(a, from), from);
                string wantText = Shape(a.Id, a.Template, a.Inputs, expected.Parameters.Select(p => (p.Name, p.Value))), gotText = Shape(b.Id, b.Template, b.Inputs, b.Parameters);
                if (wantText != gotText)
                {
                    throw new InvalidOperationException($"Not migrated: in {def.Name} the processor {a.Id} would read\n  {gotText}\ninstead of\n  {wantText}\n"
                        + "after the migration; the file is left as it is.");
                }
            }
        }
    }

    private static string Shape(string id, string template, IReadOnlyList<(string Port, string Source)> inputs, IEnumerable<(string Name, string Value)> parameters) =>
        $"{template} {id} [{string.Join("; ", parameters.OrderBy(p => p.Name, StringComparer.Ordinal).Select(p => p.Name + "=" + p.Value))}] "
        + $"from [{string.Join("; ", inputs.Select(i => i.Port + "<-" + i.Source))}]";

    private static List<LineChange> Diff(string[] before, string[] after)
    {
        List<LineChange> changes = [];
        int shift = after.Length - before.Length;   // only the ample line is ever added, at the top or in place of nothing
        int offset = shift > 0 && after[0] != before[0] ? shift : 0;
        if (offset > 0) changes.Add(new LineChange(1, string.Empty, after[0]));
        for (int i = 0; i < before.Length; i++)
        {
            if (before[i] != after[i + offset]) changes.Add(new LineChange(i + 1, before[i], after[i + offset]));
        }

        return changes;
    }
}
