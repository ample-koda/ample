using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;

namespace Ample.Language;

/// <summary>A parameter a module declares, with its default value text.</summary>
/// <param name="Name">Parameter name.</param>
/// <param name="Default">Default value as written.</param>
public sealed record ModuleParam(string Name, string Default);

/// <summary>An output a module offers: the block (or nested instance) and port it comes from.</summary>
/// <param name="Name">Output name outside.</param>
/// <param name="Block">Block or nested instance inside the module.</param>
/// <param name="Port">Output port of that block.</param>
public sealed record ModuleOutput(string Name, string Block, string Port);

/// <summary>A problem with a module or a use of one. Runtime stage codes AMP5320 to AMP5328.</summary>
/// <param name="Code">Diagnostic code.</param>
/// <param name="Message">One plain sentence.</param>
/// <param name="Line">0-based line of the <c>use</c> in the song.</param>
/// <param name="Module">The module concerned, or null.</param>
/// <param name="Severity">The severity (an error unless it says otherwise).</param>
public sealed record ModuleDiagnostic(string Code, string Message, int Line, string? Module, Severity Severity = Severity.Error);

/// <summary>A module file found by a resolver.</summary>
/// <param name="Name">Name as used.</param>
/// <param name="Text">The text of the file.</param>
/// <param name="Origin">Where it came from (a path or <c>project</c>), for messages.</param>
public sealed record ModuleSource(string Name, string Text, string Origin);

/// <summary>A module that was used (for the lock file and the credits).</summary>
/// <param name="Name">Module name.</param>
/// <param name="Version">The version the file declares.</param>
/// <param name="Hash">sha256 of the file text, <c>sha256:</c>-prefixed.</param>
/// <param name="Origin">Where it came from.</param>
/// <param name="Size">The size of the file text in bytes.</param>
public sealed record ModuleUsage(string Name, string Version, string Hash, string Origin, long Size);

/// <summary>A parsed module file: <c>module &lt;name&gt; version &lt;v&gt;</c>, then <c>param</c>, <c>input</c> and <c>output</c> lines, then ordinary blocks (and nested <c>use</c> statements).</summary>
public sealed class ModuleDefinition
{
    /// <summary>Gets the module name.</summary>
    public string Name { get; init; } = string.Empty;

    /// <summary>Gets the module version.</summary>
    public string Version { get; init; } = string.Empty;

    /// <summary>Gets the ample version the file states on its own <c>ample N</c> line; a file without one is ample 1 (owner, V3 of #2021).</summary>
    public int Ample { get; init; } = AmpleVersions.Unstated;

    /// <summary>Gets the declared parameters.</summary>
    public IReadOnlyList<ModuleParam> Params { get; init; } = [];

    /// <summary>Gets the declared inputs.</summary>
    public IReadOnlyList<string> Inputs { get; init; } = [];

    /// <summary>Gets the declared outputs.</summary>
    public IReadOnlyList<ModuleOutput> Outputs { get; init; } = [];

    /// <summary>Gets the body text: the file with the declaration lines blanked, so line numbers stay.</summary>
    public string Body { get; init; } = string.Empty;

    /// <summary>Gets the problems of the file itself (AMP5326).</summary>
    public IReadOnlyList<string> Problems { get; init; } = [];

    private static readonly Regex Header = new("^module\\s+(\"(?:[^\"\\\\]|\\\\.)*\"|[\\w-]+(?:/[\\w-]+)*)\\s+version\\s+(\\d+(?:\\.\\d+)*)$", RegexOptions.None, TimeSpan.FromSeconds(2));
    private static readonly Regex ParamLine = new("^param\\s+([\\w-]+)\\s+(.+)$", RegexOptions.None, TimeSpan.FromSeconds(2));
    private static readonly Regex InputLine = new("^input\\s+([\\w-]+)$", RegexOptions.None, TimeSpan.FromSeconds(2));
    private static readonly Regex OutputLine = new("^output\\s+([\\w-]+)\\s+(\"(?:[^\"\\\\]|\\\\.)*\"|[^\\s.\"]+)\\.(\"(?:[^\"\\\\]|\\\\.)*\"|\\S+)$", RegexOptions.None, TimeSpan.FromSeconds(2));

    /// <summary>Whether a text is a module file: it has the module line and no composition line.</summary>
    /// <param name="text">The text.</param>
    /// <returns>True for a module file.</returns>
    public static bool Is(string text)
    {
        ArgumentNullException.ThrowIfNull(text);
        return text.Contains("module", StringComparison.Ordinal) && Parse(text).Name.Length > 0 && !AmpleMigration.HasSongLine(text);
    }

    /// <summary>Parses a module file; it never throws.</summary>
    public static ModuleDefinition Parse(string text)
    {
        string[] lines = text.Replace("\r\n", "\n", StringComparison.Ordinal).Split('\n');
        List<string> problems = [];
        string name = string.Empty;
        string version = string.Empty;
        List<ModuleParam> ps = [];
        List<string> inputs = [];
        List<ModuleOutput> outputs = [];
        bool headerSeen = false;
        int ample = AmpleVersions.Unstated;
        bool versionSeen = false;
        int depth = 0;
        for (int i = 0; i < lines.Length; i++)
        {
            string line = lines[i].Trim();
            if (line.Length == 0 || line[0] == '#')
            {
                continue;
            }

            if (line.EndsWith('{'))
            {
                depth++;
                continue;
            }

            if (line == "}")
            {
                depth = Math.Max(0, depth - 1);
                continue;
            }

            if (depth > 0)
            {
                continue;
            }

            Match m;
            if ((m = Header.Match(line)).Success)
            {
                if (headerSeen)
                {
                    problems.Add($"Line {i + 1}: a module file has one module line.");
                }

                headerSeen = true;
                name = Parser.Unquote(m.Groups[1].Value);
                version = m.Groups[2].Value;
                lines[i] = string.Empty;
            }
            else if (AmpleVersions.FileLine(line) is { } stated && (versionSeen = true))
            {
                ample = stated;
                lines[i] = string.Empty;
            }
            else if ((m = ParamLine.Match(line)).Success)
            {
                ps.Add(new ModuleParam(m.Groups[1].Value, m.Groups[2].Value.Trim()));
                lines[i] = string.Empty;
            }
            else if ((m = InputLine.Match(line)).Success)
            {
                inputs.Add(m.Groups[1].Value);
                lines[i] = string.Empty;
            }
            else if ((m = OutputLine.Match(line)).Success)
            {
                outputs.Add(new ModuleOutput(m.Groups[1].Value, Parser.Unquote(m.Groups[2].Value), Parser.Unquote(m.Groups[3].Value)));
                lines[i] = string.Empty;
            }
            else if (line.StartsWith("module", StringComparison.Ordinal) || line.StartsWith("param", StringComparison.Ordinal) || line.StartsWith("input", StringComparison.Ordinal) || line.StartsWith("output", StringComparison.Ordinal))
            {
                problems.Add($"Line {i + 1}: expected \"module <name> version <v>\", \"param <name> <default>\", \"input <name>\" or \"output <name> <block>.<port>\".");
                lines[i] = string.Empty;
            }
        }

        if (!headerSeen)
        {
            problems.Add("The file has no \"module <name> version <v>\" line.");
        }

        if (!versionSeen)
        {
            problems.Add($"No ample version: write it on a line of its own (ample {AmpleVersions.Current}; an older file keeps its sound with ample {AmpleVersions.Unstated}).");
        }

        foreach (string d in ps.GroupBy(p => p.Name).Where(g => g.Count() > 1).Select(g => g.Key))
        {
            problems.Add($"The parameter \"{d}\" is declared twice.");
        }

        return new ModuleDefinition { Name = name, Version = version, Ample = ample, Params = ps, Inputs = inputs, Outputs = outputs, Body = string.Join('\n', lines), Problems = problems };
    }

    /// <summary>True when a use pinned to <paramref name="pinned"/> may take a module of version <paramref name="actual"/>: the same major, and not older than the pin.</summary>
    public static bool Fits(string pinned, string actual)
    {
        if (pinned.Length == 0)
        {
            return true;
        }

        int[] a = Numbers(pinned);
        int[] b = Numbers(actual);
        if (a.Length == 0 || b.Length == 0 || a[0] != b[0])
        {
            return false;
        }

        for (int i = 1; i < Math.Max(a.Length, b.Length); i++)
        {
            int x = i < a.Length ? a[i] : 0;
            int y = i < b.Length ? b[i] : 0;
            if (y != x)
            {
                return y > x;
            }
        }

        return true;
    }

    private static int[] Numbers(string v) => [.. v.Split('.').Select(p => int.TryParse(p, NumberStyles.None, CultureInfo.InvariantCulture, out int n) ? n : -1)];
}

/// <summary>Finds the module file of a name (project folder, linked folders, packs); null when there is none.</summary>
/// <param name="name">The module name as written in the song.</param>
public delegate ModuleSource? ModuleResolver(string name);

/// <summary>The song with every <c>use</c> replaced by the blocks of its module.</summary>
/// <param name="Text">The expanded song text (parse it for building).</param>
/// <param name="Diagnostics">Problems with modules and their use.</param>
/// <param name="Used">The module files that were used.</param>
/// <param name="LineOrigin">For every line of <see cref="Text"/>, the 0-based line of the original song it stands for (a generated line stands for the <c>use</c> line).</param>
/// <param name="Components">The components the song used (their hashes are what a song pins), or null when it used none.</param>
public sealed record ExpandedSong(string Text, IReadOnlyList<ModuleDiagnostic> Diagnostics, IReadOnlyList<ModuleUsage> Used, IReadOnlyList<int> LineOrigin, IReadOnlyList<ComponentUsage>? Components = null)
{
    /// <summary>Gets the observation options of the component instances by instance name (never parameters of a block).</summary>
    public IReadOnlyDictionary<string, IReadOnlyList<BlockDirective>> Directives { get; init; } = new Dictionary<string, IReadOnlyList<BlockDirective>>();

    /// <summary>Gets the original process sites of imported Notes component helpers.</summary>
    public IReadOnlyDictionary<string, SourceSite> ObservationHelperSites { get; init; } = new Dictionary<string, SourceSite>();

    /// <summary>Gets the ample version of every block an expansion wrote from a module or component file, by its name (<see cref="ParseOptions.BlockVersions"/>).</summary>
    public IReadOnlyDictionary<string, int> BlockVersions { get; init; } = new Dictionary<string, int>();

    /// <summary>Gets the events of the expansion (the warnings of audio processes).</summary>
    public IReadOnlyList<LogEvent> Observations { get; init; } = [];

    /// <summary>The prefix of the name of a component in the list of things a song pins (<c>component:&lt;canonical id&gt;</c>, with the semantic hash as its hash).</summary>
    public const string ComponentPrefix = "component:";

    /// <summary>Gets what the song pins: its modules, and its components as entries with <see cref="ComponentPrefix"/> (the version and the semantic hash of each).</summary>
    public IReadOnlyList<ModuleUsage> LockUsages => [.. Used, .. (Components ?? []).Select(c => new ModuleUsage(ComponentPrefix + c.Id, c.Version, c.Semantic, c.Origin, 0))];
}

/// <summary>
/// Expands module instances into plain blocks. Every block of an instance is named <c>instance/block</c> (a nested instance
/// <c>outer/inner/block</c>), and a block's seed is derived from its name, so the seeds of an instance depend on the path of the
/// instance: the same module used twice gives two different, individually stable sets of seeds. Parameters are substituted
/// into values as <c>$name</c>; module inputs are written <c>from in.&lt;input&gt; -&gt; port</c> inside the module.
/// </summary>
public static class ModuleExpander
{
    private const int MaxDepth = 8;
    private static readonly Regex Plain = new("^[A-Za-z0-9_-]+$", RegexOptions.None, TimeSpan.FromSeconds(2));
    private static readonly Regex OutputAfter = new("\\G\\.([A-Za-z_]\\w*)", RegexOptions.None, TimeSpan.FromSeconds(2));

    private static readonly Regex Placeholder = new("\\$([A-Za-z_][\\w-]*)", RegexOptions.None, TimeSpan.FromSeconds(2));

    /// <summary>Expands the modules of a song, then the instances of its components. A song without <c>use</c> statements and without instances of components comes back unchanged.</summary>
    /// <param name="songText">The song text.</param>
    /// <param name="spec">The language data.</param>
    /// <param name="resolve">Finds module files.</param>
    /// <param name="components">The files components can come from (resolved imports), or null.</param>
    /// <param name="session">The session layer of the observation options, or null.</param>
    /// <returns>The expanded song.</returns>
    /// <param name="project">The project layer of the observation options, or null.</param>
    public static ExpandedSong Expand(string songText, SpecData spec, ModuleResolver resolve, IReadOnlyList<ComponentSource>? components = null, ConfigLayerInput? session = null, ConfigLayerInput? project = null)
    {
        // the expanders write a song line by line: a block on one line goes in over several lines, and what they say points at the line as it is written
        if (SpreadText.Of(songText, spec) is { } spread)
        {
            ExpandedSong several = Expand(spread.Text, spec, resolve, components, session, project);
            int Here(int line) => spread.Here(line).Line;
            return several with
            {
                Text = string.Equals(several.Text, spread.Text, StringComparison.Ordinal) ? songText : several.Text,
                Diagnostics = [.. several.Diagnostics.Select(d => d with { Line = Here(d.Line) })],
                LineOrigin = string.Equals(several.Text, spread.Text, StringComparison.Ordinal)
                    ? [.. Enumerable.Range(0, songText.Split('\n').Length)]
                    : [.. several.LineOrigin.Select(Here)],
                Directives = several.Directives.ToDictionary(
                    d => d.Key, d => (IReadOnlyList<BlockDirective>)[.. d.Value.Select(x => x with { Line = Here(x.Line - 1) + 1 })], StringComparer.Ordinal),
            };
        }

        ExpandedSong result = ExpandWithComponents(songText, spec, resolve, components, session, project);
        // what the expanders write uses the internal port names (in, out, mix); the text that the build reads uses the stream names (lint L010)
        return string.Equals(result.Text, songText, StringComparison.Ordinal) ? result : result with { Text = AmpleMigration.RenamePorts(result.Text, spec) };
    }

    private static ExpandedSong ExpandWithComponents(string songText, SpecData spec, ModuleResolver resolve, IReadOnlyList<ComponentSource>? components, ConfigLayerInput? session, ConfigLayerInput? project)
    {
        ExpandedSong modules = ExpandModules(songText, spec, resolve);
        ComponentExpansion expanded = ComponentExpander.Expand(modules.Text, spec, components, session, project);
        if (ReferenceEquals(expanded.Text, modules.Text) && expanded.Used.Count == 0 && expanded.Diagnostics.Count == 0) return modules;
        int Origin(int line) => modules.LineOrigin.Count == 0 ? line : modules.LineOrigin[Math.Clamp(line, 0, modules.LineOrigin.Count - 1)];
        return new ExpandedSong(
            expanded.Text,
            [.. modules.Diagnostics, .. expanded.Diagnostics.Select(d => d with { Line = Origin(d.Line) })],
            modules.Used,
            [.. expanded.LineOrigin.Select(Origin)],
            expanded.Used)
        {
            Directives = expanded.Directives,
            // an instance of a component inside a module is in both: the file of the component is the nearest one
            BlockVersions = expanded.BlockVersions.Concat(modules.BlockVersions).DistinctBy(v => v.Key).ToDictionary(StringComparer.Ordinal),
            ObservationHelperSites = expanded.ObservationHelperSites,
            Observations = expanded.Observations,
        };
    }

    private static ExpandedSong ExpandModules(string songText, SpecData spec, ModuleResolver resolve)
    {
        ArgumentNullException.ThrowIfNull(spec);
        ArgumentNullException.ThrowIfNull(resolve);
        // only the uses and the links of the song are read here: its note pipelines and its migration are for the parse of the expanded song
        AmpleDocument doc = Parser.Parse(songText, spec, new ParseOptions { Outline = true });
        string[] lines = songText.Replace("\r\n", "\n", StringComparison.Ordinal).Split('\n');
        if (doc.Uses.Count == 0)
        {
            return new ExpandedSong(songText, [], [], [.. Enumerable.Range(0, lines.Length)]);
        }

        Run run = new(spec, resolve);
        Dictionary<string, UseNode> topUses = doc.Uses.GroupBy(u => u.Instance).ToDictionary(g => g.Key, g => g.First());
        Dictionary<string, Expansion> done = [];
        HashSet<string> active = [];

        // the name of an instance in a formula of the song; a block of that name goes first, and an output that is not there is left to the check of the song
        (string Block, string Port)? OfSong(string name, string port) =>
            !run.SongNames.Contains(name) && Top(name) is { } e && e.Outputs.TryGetValue(port, out (string Block, string Port) t) ? t : null;

        Expansion? Top(string instance)
        {
            if (done.TryGetValue(instance, out Expansion? e))
            {
                return e;
            }

            if (!topUses.TryGetValue(instance, out UseNode? u))
            {
                return null;
            }

            if (!active.Add(instance))
            {
                run.Diagnostics.Add(new ModuleDiagnostic("AMP5327", $"The modules \"{instance}\" depends on use each other in a loop.", u.Line, u.Module));
                return new Expansion([], []);
            }

            Expansion result = run.ExpandUse(u, string.Empty, u.Line, Top, null, 0, []);
            active.Remove(instance);
            done[instance] = result;
            return result;
        }

        run.Song = new NameScope(OfSong, (_, _) => null);
        run.SongWords.UnionWith(SongDeclarations(doc));
        run.SongIsRead();
        run.SongReads = BlockMentions.Reads(doc, spec);
        run.SongInstances.UnionWith(topUses.Keys);
        foreach (ModuleWord w in SongTypes(doc)) run.Definitions.TryAdd(w.Name, NotePipeline.Collapse(w.Text));
        run.SongNames.UnionWith(doc.Blocks.Select(b => b.Name));
        foreach (UseNode u in doc.Uses)
        {
            Top(u.Instance);
        }

        // a formula of the song that reads an output of an instance (notes intro.tune |> ...) reads what the instance became; the cables are written below
        AmpleDocument cables = SongFormulas(doc, lines, spec, (name, port) => port.Length == 0 ? null : OfSong(name, port));
        List<string> output = [];
        List<int> origin = [];
        HashSet<int> skip = [];
        ILookup<int, UseNode> useAt = doc.Uses.ToLookup(u => u.Line);
        foreach (UseNode u in doc.Uses)
        {
            for (int l = u.Line; l <= (u.CloseLine < 0 ? lines.Length - 1 : u.CloseLine); l++)
            {
                skip.Add(l);
            }
        }

        ILookup<int, FromLine> songFroms = cables.Blocks.SelectMany(b => b.Froms).Where(f => topUses.ContainsKey(f.Block)).ToLookup(f => f.Line);
        for (int i = 0; i < lines.Length; i++)
        {
            foreach (UseNode u in useAt[i])
            {
                if (!ReferenceEquals(topUses[u.Instance], u))
                {
                    run.Diagnostics.Add(new ModuleDiagnostic("AMP2002", $"Two blocks are called \"{u.Instance}\".", i, u.Module));
                }
                else if (done.TryGetValue(u.Instance, out Expansion? e))
                {
                    output.AddRange(e.Lines);
                    origin.AddRange(e.Lines.Select(_ => u.Line));
                }
            }

            if (useAt.Contains(i)) continue;

            if (skip.Contains(i))
            {
                continue;
            }

            string line = lines[i];
            List<(FromLine From, string Text)> made = [];
            foreach (FromLine f in songFroms[i])
            {
                Expansion? e = Top(f.Block);
                if (e is not null && e.Outputs.TryGetValue(f.Output, out (string Block, string Port) target))
                {
                    made.Add((f, $"from {Q(target.Block)}.{Q(target.Port)} -> {f.RawInput}"));
                }
                else if (e is not null)
                {
                    run.Diagnostics.Add(new ModuleDiagnostic("AMP5325", $"The module instance \"{f.Block}\" has no output \"{f.Output}\". Its outputs: {string.Join(", ", e.Outputs.Keys.Order(StringComparer.Ordinal))}.", i, topUses[f.Block].Module));
                }
            }

            output.Add(ConnectionRewrite.Line(line, made));
            origin.Add(i);
        }

        return new ExpandedSong(string.Join('\n', output), run.Diagnostics, [.. run.Used.Values.OrderBy(m => m.Name, StringComparer.Ordinal)], origin) { BlockVersions = run.BlockVersions };
    }

    private static IEnumerable<string> SongDeclarations(AmpleDocument doc) =>
        BlockDeclarations.All(doc).Where(d => d.Kind == DeclarationKind.Helper).Select(d => d.Name);

    private static IEnumerable<ModuleWord> SongTypes(AmpleDocument doc) =>
        BlockDeclarations.All(doc).Where(d => d.Kind == DeclarationKind.Helper).Select(d => NotePipeline.DeclarationIn(d.Text)).OfType<ModuleWord>().Where(w => w.Kind is "type" or "error");

    // the lines of the song get the new names; the song is read again when there were any, because the places of its cables moved
    private static AmpleDocument SongFormulas(AmpleDocument doc, string[] lines, SpecData spec, Func<string, string, (string Block, string Port)?> find)
    {
        bool any = false;

        // the names in a text that stands from a place in the song on; the last one first, so the places before it stay
        void Write(int line, int column, string text, IEnumerable<(int Start, int End, string Block, string Output)> names)
        {
            foreach ((int start, int end, string block, string output) in names.OrderByDescending(n => n.Start))
            {
                if (output.Length == 0 || find(block, output) is not { } to) continue;
                int before = text.AsSpan(0, start).Count('\n'), from = start - (text[..start].LastIndexOf('\n') + 1) + (before == 0 ? column : 0);
                string at = lines[line + before];
                if (from + end - start > at.Length || !at.AsSpan(from, end - start).SequenceEqual(text.AsSpan(start, end - start))) continue;
                lines[line + before] = at[..from] + Q(to.Block) + "." + to.Port + at[(from + end - start)..];
                any = true;
            }
        }

        // only what the reader of that value takes for a block: "intro.tune" in a spoken text is text, and a parameter of a helper is that parameter
        foreach (BlockNode b in doc.Blocks)
        {
            foreach (Parameter p in b.Parameters.OrderByDescending(p => p.Line).ThenByDescending(p => p.ValueColumn))
            {
                string first = lines[p.Line];
                int column = p.ValueColumn > 0 ? p.ValueColumn : first.IndexOf(p.Value.Split('\n')[0], Math.Max(0, first.IndexOf(p.Name, StringComparison.Ordinal)), StringComparison.Ordinal);
                if (column < 0 || column > first.Length) continue;
                string value = p.EndLine > p.Line ? string.Join('\n', [first[column..], .. lines[(p.Line + 1)..(p.EndLine + 1)]]) : p.Value;
                Write(p.Line, column, value, FormulaNames.In(b, p.Name, value, spec));
            }
        }

        foreach (BlockDeclaration d in BlockDeclarations.All(doc).Where(d => d.Kind == DeclarationKind.Helper))
        {
            if (NotePipeline.DeclarationIn(d.Text) is not { } word) continue;
            int skipped = NotePipeline.DeclarationText(d.Text).IndexOf(word.Text, StringComparison.Ordinal);
            if (skipped < 0) continue;
            int line = d.Text.AsSpan(0, skipped).Count('\n');
            Write(d.Start + line, skipped - (d.Text[..skipped].LastIndexOf('\n') + 1), word.Text, NotePipeline.BlocksRead(word.Text));
        }

        return any ? Parser.Parse(string.Join('\n', lines), spec, new ParseOptions { Outline = true }) : doc;
    }

    internal static string Q(string name) => Plain.IsMatch(name) ? name : "\"" + name.Replace("\\", "\\\\", StringComparison.Ordinal).Replace("\"", "\\\"", StringComparison.Ordinal) + "\"";

    internal sealed record Expansion(List<string> Lines, Dictionary<string, (string Block, string Port)> Outputs);

    private sealed class Run(SpecData spec, ModuleResolver resolve)
    {
        public List<ModuleDiagnostic> Diagnostics { get; } = [];

        public Dictionary<string, ModuleUsage> Used { get; } = [];

        /// <summary>Gets or sets what a name in the text of the song stands for.</summary>
        public NameScope Song { get; set; } = new((_, _) => null, (_, _) => null);

        /// <summary>Gets the names of the helpers, constants, types and errors of the song and of the instances written so far.</summary>
        public HashSet<string> SongWords { get; } = new(StringComparer.OrdinalIgnoreCase);

        /// <summary>Gets the names of the blocks of the song.</summary>
        public HashSet<string> SongNames { get; } = new(StringComparer.Ordinal);

        /// <summary>Gets the names of the instances in the song.</summary>
        public HashSet<string> SongInstances { get; } = new(StringComparer.Ordinal);

        /// <summary>Gets or sets whether a block of the song has an output.</summary>
        public Func<string, string, bool> SongReads { get; set; } = (_, _) => false;

        /// <summary>Gets the types and errors of the song and of the instances written so far, with their text: an equal one is not written twice.</summary>
        public Dictionary<string, string> Definitions { get; } = new(StringComparer.OrdinalIgnoreCase);

        private readonly HashSet<(string Module, string Name)> namedTwice = [];

        // a module reads the song through its inputs and parameters only (page 07): what to write instead
        private void OnlyInSong(string module, string written, string what, string wayOut, int line)
        {
            if (!namedTwice.Add((module, "song " + written))) return;
            Diagnostics.Add(new ModuleDiagnostic("AMP2302", $"The module \"{module}\" uses {written} in a formula, but only the song has {what}. {wayOut}", line, module));
        }

        private void BlockOnlyInSong(string module, string name, string port, int line)
        {
            string word = Plain.IsMatch(name) ? name : "tune";
            string wayOut = port.Length == 0
                ? "Write that block in the module too."
                : SongInstances.Contains(name) || SongReads(name, port)
                    ? $"Give the module an input: write \"input {word}\" and in.{word} in the module, and \"from {Q(name)}.{port} -> {word}\" where the song uses it."
                    : $"Give the module a parameter: write \"param {port}\" with a value and ${port} in the module, and \"{port} {Q(name)}.{port}\" where the song uses it.";
            OnlyInSong(module, port.Length == 0 ? "synth:" + name : $"{Q(name)}.{port}", $"a block \"{name}\"", wayOut, line);
        }

        private static readonly string Advice = $"Write ample {ModuleNames.OwnFrom} in the module file and it reads its own; check the rest of the module then too, "
            + $"because ample {ModuleNames.OwnFrom} also changes other things in how the file is read.";

        // the names of the song itself, without the copies of the modules
        private HashSet<string>? wordsOfSong;

        private bool SongHas(string name) => (wordsOfSong ?? SongWords).Contains(name);

        /// <summary>The names in <see cref="SongWords"/> are those of the song; what comes later is a copy.</summary>
        public void SongIsRead() => wordsOfSong = new(SongWords, StringComparer.OrdinalIgnoreCase);

        // intro/deep: intro_deep; a helper begins with a small letter
        private static string InstanceWord(string path)
        {
            string word = string.Concat(path.Select(c => char.IsAsciiLetterOrDigit(c) ? c : '_'));
            return char.IsAsciiLetter(word[0]) ? char.ToLowerInvariant(word[0]) + word[1..] : "m" + word;
        }

        /// <summary>Gets the ample version of every block written from a module file, by its name in the song.</summary>
        public Dictionary<string, int> BlockVersions { get; } = new(StringComparer.Ordinal);

        private readonly Dictionary<string, ModuleDefinition?> definitions = [];

        /// <summary>Expands one use. <paramref name="prefix"/> is the path of the enclosing instance; <paramref name="sources"/> finds the outputs of other top-level instances; <paramref name="inner"/> resolves names inside an enclosing module.</summary>
        public Expansion ExpandUse(
            UseNode use, string prefix, int reportLine, Func<string, Expansion?> sources, Func<FromLine, (string Block, string Port)?>? inner, int depth,
            Dictionary<string, ScopedText> outerParams, NameScope? outer = null)
        {
            string path = prefix.Length == 0 ? use.Instance : prefix + "/" + use.Instance;
            if (depth > MaxDepth)
            {
                Diagnostics.Add(new ModuleDiagnostic("AMP5327", $"Modules are nested more than {MaxDepth.ToString(CultureInfo.InvariantCulture)} deep at \"{path}\".", reportLine, use.Module));
                return new Expansion([], []);
            }

            ModuleDefinition? def = Definition(use, reportLine);
            if (def is null)
            {
                return new Expansion([], []);
            }

            // Parameters.
            Func<string, string, (string Block, string Port)?> named = (_, _) => null;   // Named, when the body is read
            Func<string, bool, string?> worded = (_, _) => null;
            NameScope own = new((name, port) => named(name, port), (name, call) => worded(name, call));
            Dictionary<string, ScopedText> values = def.Params.ToDictionary(p => p.Name, p => new ScopedText([(p.Default, own)]));
            foreach (Parameter p in use.Parameters)
            {
                if (!values.ContainsKey(p.Name))
                {
                    Diagnostics.Add(new ModuleDiagnostic("AMP5322", $"The module \"{def.Name}\" has no parameter \"{p.Name}\". Its parameters: {(def.Params.Count == 0 ? "none" : string.Join(", ", def.Params.Select(x => x.Name)))}.", reportLine, def.Name));
                }
                else
                {
                    values[p.Name] = Substitute(p.Value, outer ?? Song, outerParams, reportLine, def.Name, false);
                }
            }

            // Input bindings: where the module's inputs come from.
            Dictionary<string, (string Block, string Port)> bindings = [];
            foreach (FromLine f in use.Froms)
            {
                if (!def.Inputs.Contains(f.Input))
                {
                    Diagnostics.Add(new ModuleDiagnostic("AMP5323", $"The module \"{def.Name}\" has no input \"{f.Input}\". Its inputs: {(def.Inputs.Count == 0 ? "none" : string.Join(", ", def.Inputs))}.", reportLine, def.Name));
                    continue;
                }

                (string Block, string Port)? source = Source(f, prefix, sources, inner, reportLine, def.Name);
                if (source is not null)
                {
                    bindings[f.Input] = source.Value;
                }
            }

            foreach (string input in def.Inputs.Where(i => !bindings.ContainsKey(i)))
            {
                Diagnostics.Add(new ModuleDiagnostic("AMP5323", $"The input \"{input}\" of the module instance \"{path}\" is not connected. Add: from <block>.<output> -> {input}", reportLine, def.Name));
            }

            // The body.
            // a block on one line is written over several lines in the song, read as the parser reads it (with the block types): a line it does not guess at
            // stays as it is and gets its message, in a module as in a song
            string bodyText = SpreadText.Of(def.Body, spec)?.Text ?? def.Body;
            AmpleDocument body = Parser.Parse(bodyText, spec, new ParseOptions { RequireProjectLine = false });
            string[] bodyLines = bodyText.Split('\n');
            List<string> lines = [];
            Dictionary<string, Expansion> nested = [];
            HashSet<string> innerBlocks = [.. body.Blocks.Select(b => b.Name)];
            HashSet<string> innerUses = [.. body.Uses.Select(u => u.Instance)];

            (string Block, string Port)? Inside(FromLine f)
            {
                if (f.Block == "in")
                {
                    return bindings.TryGetValue(f.Output, out (string Block, string Port) b) ? b : null;
                }

                if (innerUses.Contains(f.Block))
                {
                    Expansion e = NestedFor(f.Block);
                    if (e.Outputs.TryGetValue(f.Output, out (string Block, string Port) t))
                    {
                        return t;
                    }

                    Diagnostics.Add(new ModuleDiagnostic("AMP5325", $"The module instance \"{f.Block}\" inside \"{def.Name}\" has no output \"{f.Output}\".", reportLine, def.Name));
                    return null;
                }

                return (path + "/" + f.Block, f.Output);
            }

            // a name in a formula of this module: what a cable with that name reads. The type of the output is not asked: a name that is not there gets the message of the check.
            string reader = string.Empty;
            (string Block, string Port)? Named(string name, string port)
            {
                // a field of a constant (let r = { steps: 4 }) is no block; a voice of a kit can be one of another module only through a parameter
                if (body.Helpers.Any(h => h.Kind == "const" && string.Equals(h.Name, name, StringComparison.OrdinalIgnoreCase))) return null;
                bool isOwn = innerBlocks.Contains(name), known = isOwn || (port.Length > 0 && (name == "in" || innerUses.Contains(name)));
                if (def.Ample >= ModuleNames.OwnFrom && !known && (SongNames.Contains(name) || SongInstances.Contains(name))) BlockOnlyInSong(def.Name, name, port, reportLine);
                if (def.Ample >= ModuleNames.OwnFrom) return known ? Inside(new FromLine(name, port, string.Empty, 0, name, port, string.Empty)) : (path + "/" + name, port);
                if (!known) return null;
                (string Block, string Port)? there = isOwn ? (path + "/" + name, port) : name == "in"
                    ? (bindings.TryGetValue(port, out (string Block, string Port) b) ? b : null)
                    : NestedFor(name).Outputs.TryGetValue(port, out (string Block, string Port) t) ? t : null;
                if (there is { } meant && namedTwice.Add((def.Name, name)))
                {
                    string song = SongNames.Contains(name) ? $"is \"{name}\" of the song" : $"is looked for in the song, which has no block \"{name}\"";
                    Diagnostics.Add(new ModuleDiagnostic("AMP2300", $"The module \"{def.Name}\" says ample {def.Ample}, so \"{name}\" in a formula of its block \"{reader}\" {song}, "
                        + $"not \"{meant.Block}\" of the module. " + Advice, reportLine, def.Name, Severity.Warning));
                }

                return null;
            }

            HashSet<string> activeNested = [];
            Expansion NestedFor(string instance)
            {
                if (nested.TryGetValue(instance, out Expansion? e))
                {
                    return e;
                }

                UseNode u = body.Uses.First(x => x.Instance == instance);
                if (!activeNested.Add(instance))
                {
                    Diagnostics.Add(new ModuleDiagnostic("AMP5327", $"The instances \"{instance}\" inside \"{def.Name}\" depend on each other in a loop.", reportLine, def.Name));
                    return new Expansion([], []);
                }

                // Parameter values of the nested use may use this module's parameters.
                UseNode substituted = new() { Module = u.Module, Version = u.Version, Instance = u.Instance, RawInstance = u.RawInstance, Line = u.Line, CloseLine = u.CloseLine };
                substituted.Froms.AddRange(u.Froms);
                substituted.Parameters.AddRange(u.Parameters);
                Expansion result = ExpandUse(substituted, path, reportLine, sources, Inside, depth + 1, values, own);
                activeNested.Remove(instance);
                nested[instance] = result;
                return result;
            }

            // the helpers, constants, types and errors of the module: each instance has a copy of the ones it uses, because they can read its blocks. A helper or constant gets
            // the name of the instance in front, always, so its name does not change when the song gets one like it.
            List<ModuleWord> declared = [.. BlockDeclarations.All(body).Where(d => d.Kind == DeclarationKind.Helper).Select(d => NotePipeline.DeclarationIn(d.Text)).OfType<ModuleWord>()];
            Dictionary<string, string> copies = new(StringComparer.OrdinalIgnoreCase);
            Queue<ModuleWord> ahead = new();
            string? Copy(ModuleWord? word)
            {
                if (word is null) return null;
                if (copies.TryGetValue(word.Name, out string? name)) return name;
                if (word.Kind is "type" or "error") return CopyType(word);
                string wanted = InstanceWord(path) + "_" + word.Name.Replace('-', '_');
                name = wanted;
                for (int i = 2; !SongWords.Add(name); i++) name = $"{wanted}_{i.ToString(CultureInfo.InvariantCulture)}";
                copies[word.Name] = name;
                ahead.Enqueue(word);
                return name;
            }

            // a type or an error is the same one for everybody that writes it with the same text, so an error of one instance is caught by its name in another
            List<string> types = [];
            ModuleWord? TypeOf(string name) => declared.FirstOrDefault(w => w.Kind is "type" or "error" && string.Equals(w.Name, name, StringComparison.OrdinalIgnoreCase));

            HashSet<ModuleWord> TypesReadBy(ModuleWord word)
            {
                HashSet<ModuleWord> read = [];
                Queue<ModuleWord> next = new([word]);
                while (next.TryDequeue(out ModuleWord? at))
                {
                    foreach (ModuleWord to in NotePipeline.TypeNamesIn(at).Skip(1).Select(n => TypeOf(n.Name)).OfType<ModuleWord>().Where(read.Add)) next.Enqueue(to);
                }

                return read;
            }

            string CopyType(ModuleWord word)
            {
                // types that name each other get their names together: another name for one changes the text of the others, and that can ask for another name there
                List<ModuleWord> circle = [word, .. TypesReadBy(word).Where(w => w != word && TypesReadBy(w).Contains(word))];
                Dictionary<ModuleWord, int> tried = circle.ToDictionary(w => w, _ => 1);
                foreach (ModuleWord w in circle) copies[w.Name] = w.Name;
                bool Taken(ModuleWord w)
                {
                    string name = copies[w.Name];
                    if (circle.Any(o => o != w && string.Equals(copies[o.Name], name, StringComparison.OrdinalIgnoreCase))) return true;
                    return Definitions.TryGetValue(name, out string? known) ? known != NotePipeline.Collapse(Declaration(w)) : SongWords.Contains(name);
                }

                while (circle.Find(Taken) is { } w) copies[w.Name] = $"{w.Name}_{(++tried[w]).ToString(CultureInfo.InvariantCulture)}";
                foreach (ModuleWord w in circle)
                {
                    string name = copies[w.Name], text = Declaration(w);
                    if (Definitions.TryAdd(name, NotePipeline.Collapse(text)))
                    {
                        SongWords.Add(name);
                        types.AddRange(text.Split('\n'));
                    }

                    if (tried[w] == 1 || !namedTwice.Add((def.Name, "type " + w.Name))) continue;
                    string compared = w.Kind == "error" ? $" Code that compares e.type with a text sees \"{name}\" for the one of this module." : string.Empty;
                    Diagnostics.Add(new ModuleDiagnostic("AMP2301", $"The {w.Kind} \"{w.Name}\" of the module \"{def.Name}\" is not the same as the \"{w.Name}\" that the song or another "
                        + $"module has, so it is called \"{name}\" in this song.{compared} Give one of the two another name.", reportLine, def.Name, Severity.Warning));
                }

                return copies[word.Name];
            }

            string? Worded(string name, bool call)
            {
                if (def.Ample >= ModuleNames.OwnFrom && TypeOf(name) is { } type)
                {
                    return Copy(type);
                }

                ModuleWord? word = declared.FirstOrDefault(w => (w.Kind == "helper") == call && w.Kind is "helper" or "const" && string.Equals(w.Name, name, StringComparison.OrdinalIgnoreCase));
                if (def.Ample >= ModuleNames.OwnFrom)
                {
                    // one that only the song has is not the module's: its name is written as one of the module, and the check says that it is not there
                    if (word is not null || !SongHas(name) || NotePipeline.BuiltinStepNames.Contains(name) || (!call && NotePipeline.IsLanguageWord(name))) return Copy(word);
                    OnlyInSong(def.Name, call ? name + "()" : name, "it", $"Write the {(call ? "helper" : "constant")} in the module.", reportLine);
                    return InstanceWord(path) + "_" + name;
                }

                if (word is not null && namedTwice.Add((def.Name, "word " + name)))
                {
                    string song = SongHas(name) ? $"is \"{name}\" of the song" : $"is looked for in the song, which has no \"{name}\"";
                    Diagnostics.Add(new ModuleDiagnostic("AMP2300", $"The module \"{def.Name}\" says ample {def.Ample}, so \"{name}\" in a formula of its block \"{reader}\" {song}, "
                        + "not the one that the module declares. " + Advice, reportLine, def.Name, Severity.Warning));
                }

                return null;
            }

            string Declaration(ModuleWord word)
            {
                List<(int Start, int End, string Name)> made = [];
                void Made(int start, int end, Func<string?> named)
                {
                    if (!made.Any(m => start < m.End && end > m.Start) && named() is { } name) made.Add((start, end, name));
                }

                IReadOnlyList<(int Start, int End, string Name)> names = NotePipeline.TypeNamesIn(word);
                Made(names[0].Start, names[0].End, () => copies[word.Name]);
                foreach ((int start, int end, string block, string port) in NotePipeline.BlocksRead(word.Text))
                {
                    Made(start, end, () => Named(block, port) is { } to ? $"{Q(to.Block)}.{to.Port}" : null);
                }

                foreach ((int start, int end, string name) in names.Skip(1))
                {
                    Made(start, end, () => Copy(TypeOf(name)));
                }

                // after the types: the name of an error is written as a call (throw TooHigh("..."))
                foreach ((int start, int end, string name, bool call) in NotePipeline.WordsRead(word.Text)) Made(start, end, () => Worded(name, call));

                string text = word.Text;
                foreach ((int start, int end, string name) in made.OrderByDescending(m => m.Start)) text = text[..start] + name + text[end..];
                return text;
            }

            named = Named;
            worded = Worded;
            foreach (BlockNode b in body.Blocks.Where(x => !x.Skipped))
            {
                string header = bodyLines[b.Line].Trim();
                int at = header.IndexOf(b.RawName, b.Type.Length, StringComparison.Ordinal);
                string newName = path + "/" + b.Name;
                BlockVersions[newName] = def.Ample;
                reader = b.Name;
                lines.Add(at < 0 ? header : header[..at] + Q(newName) + header[(at + b.RawName.Length)..]);
                foreach (Parameter p in b.Parameters)
                {
                    string value = Substitute(p.Value, own, values, reportLine, def.Name, true).Resolved(b, p.Name, spec);
                    if (RawBodies.IsWritten(b.Type, p)) lines.AddRange(RawBodies.Write(p.Name, value, 2));
                    else lines.Add($"  {p.Name} {value}");
                }

                // the sections of a block, as the module writes them; an older module file played without them (ModuleSections)
                bool kept = ModuleSections.Kept(b.Type, def.Ample);
                if (!kept && b.Sections.Count > 0)
                {
                    string kinds = string.Join(", ", b.Sections.Select(s => s.Kind).Distinct(StringComparer.Ordinal));
                    string left = $"The module \"{def.Name}\" says ample {def.Ample}, so the sections of its block \"{b.Name}\" ({kinds}) are left out. "
                        + $"With ample {ModuleSections.KeptFrom} they play.";
                    if (!Diagnostics.Any(d => d.Code == "AMP2294" && d.Message == left)) Diagnostics.Add(new ModuleDiagnostic("AMP2294", left, reportLine, def.Name, Severity.Warning));
                }

                foreach (SectionNode section in kept ? b.Sections : [])
                {
                    foreach (string written in SectionText(bodyLines, section)) lines.Add("  " + Substitute(written, own, values, reportLine, def.Name, true).Resolved(b, string.Empty, spec));
                }

                foreach (FromLine f in b.Froms)
                {
                    (string Block, string Port)? s = Inside(f);
                    if (s is null)
                    {
                        if (f.Block == "in")
                        {
                            // The missing binding was reported above.
                            continue;
                        }

                        continue;
                    }

                    lines.Add($"  from {Q(s.Value.Block)}.{Q(s.Value.Port)} -> {f.RawInput}");
                }

                lines.Add("}");
            }

            // Nested instances not reached through an output or an input are still part of the module.
            foreach (UseNode u in body.Uses)
            {
                _ = NestedFor(u.Instance);
            }

            foreach (Expansion e in nested.Values)
            {
                lines.AddRange(e.Lines);
            }

            // a declaration can use another one, which then stands in the row too
            while (ahead.TryDequeue(out ModuleWord? word)) lines.AddRange(Declaration(word).Split('\n'));
            lines.AddRange(types);

            Dictionary<string, (string Block, string Port)> outputs = [];
            foreach (ModuleOutput o in def.Outputs)
            {
                if (innerUses.Contains(o.Block))
                {
                    if (NestedFor(o.Block).Outputs.TryGetValue(o.Port, out (string Block, string Port) t))
                    {
                        outputs[o.Name] = t;
                    }
                    else
                    {
                        Diagnostics.Add(new ModuleDiagnostic("AMP5325", $"The output \"{o.Name}\" of the module \"{def.Name}\" points at \"{o.Block}.{o.Port}\", which does not exist.", reportLine, def.Name));
                    }
                }
                else if (innerBlocks.Contains(o.Block))
                {
                    outputs[o.Name] = (path + "/" + o.Block, o.Port);
                }
                else
                {
                    Diagnostics.Add(new ModuleDiagnostic("AMP5325", $"The output \"{o.Name}\" of the module \"{def.Name}\" points at the block \"{o.Block}\", which does not exist.", reportLine, def.Name));
                }
            }

            return new Expansion(lines, outputs);
        }

        private (string Block, string Port)? Source(FromLine f, string prefix, Func<string, Expansion?> sources, Func<FromLine, (string Block, string Port)?>? inner, int reportLine, string module)
        {
            if (inner is not null)
            {
                return inner(f);
            }

            Expansion? other = sources(f.Block);
            if (other is null)
            {
                return (f.Block, f.Output);
            }

            if (other.Outputs.TryGetValue(f.Output, out (string Block, string Port) t))
            {
                return t;
            }

            Diagnostics.Add(new ModuleDiagnostic("AMP5325", $"The module instance \"{f.Block}\" has no output \"{f.Output}\".", reportLine, module));
            return null;
        }

        private ModuleDefinition? Definition(UseNode use, int reportLine)
        {
            if (!definitions.TryGetValue(use.Module, out ModuleDefinition? def))
            {
                ModuleSource? source = resolve(use.Module);
                if (source is null)
                {
                    Diagnostics.Add(new ModuleDiagnostic("AMP5320", $"There is no module \"{use.Module}\" in the project, its linked folders or the packs.", reportLine, use.Module));
                    definitions[use.Module] = null;
                    return null;
                }

                def = ModuleDefinition.Parse(source.Text);
                if (def.Problems.Count > 0)
                {
                    Diagnostics.Add(new ModuleDiagnostic("AMP5326", $"The module file for \"{use.Module}\" ({source.Origin}) is damaged: {def.Problems[0]}", reportLine, use.Module));
                    definitions[use.Module] = null;
                    return null;
                }

                definitions[use.Module] = def;
                Used[use.Module] = new ModuleUsage(use.Module, def.Version, "sha256:" + Convert.ToHexStringLower(System.Security.Cryptography.SHA256.HashData(Encoding.UTF8.GetBytes(source.Text))), source.Origin, Encoding.UTF8.GetByteCount(source.Text));
            }

            if (def is null)
            {
                return null;
            }

            if (!ModuleDefinition.Fits(use.Version, def.Version))
            {
                Diagnostics.Add(new ModuleDiagnostic("AMP5321", $"The song wants module \"{use.Module}\" {use.Version} but the file is version {def.Version} (same major version and not older is needed).", reportLine, use.Module));
                return null;
            }

            return def;
        }

        // the text of a section, from its kind to its closing brace
        private static IEnumerable<string> SectionText(string[] source, SectionNode section)
        {
            for (int i = section.Line; i <= section.CloseLine && i < source.Length; i++)
            {
                int from = i == section.Line ? section.Column : 0, to = i == section.CloseLine ? section.CloseColumn + 1 : source[i].Length;
                yield return source[i][Math.Min(from, to)..Math.Min(to, source[i].Length)].TrimEnd();
            }
        }

        // the values of the parameters in a text, each with who wrote it
        private ScopedText Substitute(string value, NameScope scope, Dictionary<string, ScopedText> values, int reportLine, string module, bool inModule)
        {
            List<(string Text, NameScope Scope)> parts = [];
            int at = 0;
            foreach (Match m in Placeholder.Matches(value))
            {
                if (values.TryGetValue(m.Groups[1].Value, out ScopedText? v))
                {
                    parts.Add((value[at..m.Index], scope));
                    // src "my riff" is read without its quotes, and $src.notes needs them
                    if (OutputAfter.Match(value, m.Index + m.Length) is { Success: true } port && v.Parts is [var given] && given.Scope == Song
                        && !Plain.IsMatch(given.Text) && SongNames.Contains(given.Text) && SongReads(given.Text, port.Groups[1].Value)) parts.Add((Q(given.Text), Song));
                    else parts.AddRange(v.Parts);
                    at = m.Index + m.Length;
                }
                else if (inModule)
                {
                    Diagnostics.Add(new ModuleDiagnostic("AMP5324", $"The module \"{module}\" uses ${m.Groups[1].Value}, which it does not declare as a parameter.", reportLine, module));
                }
            }

            parts.Add((value[at..], scope));
            return new ScopedText(parts);
        }
    }
}
