using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;

namespace Ample.Language;

/// <summary>Options for parsing and analysing a document.</summary>
public sealed partial class ParseOptions
{
    /// <summary>Gets or sets whether a project declaration is required (module bodies do not have one).</summary>
    public bool RequireProjectLine { get; set; } = true;

    /// <summary>These options for a text made from the one that was read: what was found outside that text, and the cancellation of its parse, do not go along.</summary>
    /// <param name="keepPreflight">Whether the checks of the host and the cancellation stay: the other text is read in the same parse.</param>
    internal ParseOptions ForAnotherText(bool keepPreflight = false)
    {
        ParseOptions copy = (ParseOptions)MemberwiseClone();
        copy.ExtraDiagnostics = [];
        if (!keepPreflight) (copy.Preflight, copy.SongPreflight, copy.Cancel) = (null, null, default);
        return copy;
    }

    /// <summary>Gets or sets whether the text is a component file checked on its own: it must state its version on an <c>ample N</c> line (AMP1118, owner 2026-12-14).</summary>
    public bool ComponentFile { get; set; }

    /// <summary>Gets or sets the plugins that are installed; a block whose template needs another plugin gets AMP5001.</summary>
    public IReadOnlySet<string> InstalledPlugins { get; set; } = new HashSet<string>(StringComparer.Ordinal) { "acestep", "voice-clone", "fprint" };

    /// <summary>Gets or sets the settings every song must state for a plugin (plugin id, then setting name and the value the quick fix writes). Empty for plain parsing; the editor uses <see cref="Editor"/>.</summary>
    public IReadOnlyDictionary<string, IReadOnlyDictionary<string, string>> SongRequirements { get; set; } = new Dictionary<string, IReadOnlyDictionary<string, string>>();

    /// <summary>Gets or sets whether values that the chosen model cannot use are reported (AMP2014). The editors turn it on; plain parsing leaves the build to refuse them.</summary>
    public bool ModelRules { get; set; }

    /// <summary>Gets or sets what the host that knows the project says about a <c>set</c> value (the semitones its note names are off):
    /// the migration then writes the tuning word only where it matters.</summary>
    public Func<string, int, int>? SetShift { get; set; }

    /// <summary>Gets or sets what the host says about the notes of a sequencer, for the migration (<see cref="SongFacts.SequenceBends"/>); null: its file is not read.</summary>
    public SequenceAnswers? SequenceBends { get; set; }

    /// <summary>Gets or sets what the host says about the SFZ files of a block, for the migration (<see cref="SongFacts.SfzOffsets"/>); null: they are not read.</summary>
    public Func<BlockNode, bool?>? SfzOffsets { get; set; }

    /// <summary>Gets or sets the largest number of notes a note pipeline may hold while the parser checks it (the build uses a larger limit).</summary>
    public int NoteLimit { get; set; } = 100_000;

    /// <summary>Gets or sets how a project file is read (a note bake that keeps its notes in a file), or null.</summary>
    public Func<string, string?>? ReadFile { get; set; }

    /// <summary>Gets or sets how the notes of a <c>midi</c> block (a MIDI file) are read for a note pipeline, or null (the editors then use a placeholder).</summary>
    public Func<BlockNode, PipeValue?>? MidiSource { get; set; }

    /// <summary>Gets or sets the components that come from elsewhere (imported files, the library): the song may use them as block types. The host resolves the <c>import</c> lines of the song; the parser only reads them.</summary>
    public IReadOnlyList<ComponentDefinition>? Components { get; set; }

    /// <summary>Gets or sets diagnostics that the host found outside the text (the problems of putting imported components together); they are added to the ones of the parse.</summary>
    public IReadOnlyList<Diagnostic> ExtraDiagnostics { get; set; } = [];

    /// <summary>Gets or sets what the host decides about capabilities above every project and song (null: the policy of a local server).</summary>
    public ServerCapabilities? ServerCapabilities { get; set; }

    /// <summary>Gets or sets the <c>experimental</c> list of the project settings (names of features that are implemented but not shipped), or null. The environment variable adds to it.</summary>
    public IReadOnlyList<string>? Experimental { get; set; }

    /// <summary>Gets or sets the <c>limits</c> of the project settings (plan instrument-depth D3), for THIS parse only; null: the defaults.</summary>
    public IReadOnlyDictionary<string, string>? ProjectLimits { get; set; }

    /// <summary>Gets or sets what the project says about capabilities (capability to on or off), or null.</summary>
    public IReadOnlyDictionary<string, string>? ProjectCapabilities { get; set; }   // the project layer of THIS parse only (null: no project layer); never shared between parses

    /// <summary>Gets or sets how environment(name) reads a value (tests give a fake one), or null for the process environment. Only reachable when the capability environment is on.</summary>
    public Func<string, string?>? Environment { get; set; }

    /// <summary>Gets or sets checks that need more than the text, by the host (what a drums block asks of its kit): they get the blocks and the lines and return diagnostics that are added to the ones of the parser (and can be silenced like them), or null.</summary>
    public Func<IReadOnlyList<BlockNode>, IReadOnlyList<string>, IReadOnlyList<Diagnostic>>? Preflight { get; set; }

    /// <summary>Gets or sets checks of the host that need the whole song and its templates (the curves the build refuses); what they return is added as with <see cref="Preflight"/>.</summary>
    public Func<AmpleDocument, SpecData, IReadOnlyList<Diagnostic>>? SongPreflight { get; set; }

    /// <summary>
    /// Gets or sets what ends a parse that nobody waits for any more (a newer check of the same text came, the editor closed the song). The parse then ends with an
    /// <see cref="OperationCanceledException"/>, never with a part of the problems. It is looked at before and during <see cref="Preflight"/>, where the work on files is; what the
    /// document asks later (<see cref="TrackerMusic"/>) does not end with it.
    /// </summary>
    public CancellationToken Cancel { get; set; }

    /// <summary>
    /// Gets or sets what reads the music of a tracker block that plays a file, for completion, help and going to a definition; null when no project is known. It is asked only when an
    /// editor asks for help at such a block, never by the parser.
    /// </summary>
    public Func<BlockNode, TrackerScore?>? TrackerMusic { get; set; }

    /// <summary>Gets or sets the clock that currentTime() and currentDate() read, or null for the system clock (tests give a fixed one).</summary>
    public Func<DateTime>? Clock { get; set; }

    /// <summary>Gets or sets what earlier parses of this document made of its note pipelines, or null to work every pipeline out (the host makes one per document and never shares it).</summary>
    public NoteFlowCache? NoteFlowCache { get; set; }

    /// <summary>Gets or sets the observation sink used during Notes analysis, or null for no observation output.</summary>
    public ObservationSink? Observations { get; set; }

    /// <summary>Gets or sets the server and project defaults used before song and instance options.</summary>
    public IReadOnlyList<ConfigLayerInput> ObservationDefaults { get; set; } = [];

    /// <summary>Gets or sets the observation directives carried by expanded component instances.</summary>
    public IReadOnlyDictionary<string, IReadOnlyList<BlockDirective>>? InstanceDirectives { get; set; }

    /// <summary>Gets or sets the ample version of the blocks an expansion wrote from a module or component file, by block name (<see cref="BlockNode.AmpleVersion"/>).</summary>
    public IReadOnlyDictionary<string, int>? BlockVersions { get; set; }

    /// <summary>Gets or sets source sites preserved by component expansion.</summary>
    public IReadOnlyDictionary<string, SourceSite>? ObservationHelperSites { get; set; }

    /// <summary>Gets or sets the optional highest-priority observation override.</summary>
    public ConfigLayerInput? ObservationOverride { get; set; }

    /// <summary>Gets or sets whether the project asks for strict checks (<c>"strict": true</c> in the settings of project.json): every warning counts as an error.
    /// The song's own <c>strict on</c> or <c>strict off</c> goes before it.</summary>
    public bool ProjectStrict { get; set; }

    /// <summary>Gets or sets whether the check directives and strict are left to the caller: a parse of an expanded song, whose caller applies them on the song's own
    /// lines after it moved the diagnostics there (<see cref="CheckDirectives.Apply"/>).</summary>
    public bool DeferCheckDirectives { get; set; }

    /// <summary>Gets or sets whether the notes of a note pipeline replace the expression in the parsed blocks (what the build needs; the editors keep the text).</summary>
    public bool ApplyNoteFlow { get; set; }

    /// <summary>
    /// Gets or sets whether only the shape of the text is read: its blocks, links, uses, imports and settings. The note pipelines and the value expressions are not
    /// worked out and the migration is not checked, so the problems are not complete: for a caller that reads no problems (the uses of a song, the options of Pulse,
    /// the imports of the Toolbox). Not with <see cref="ApplyNoteFlow"/>: the blocks would differ, so the pipelines are worked out then.
    /// </summary>
    public bool Outline { get; set; }

    /// <summary>
    /// Gets or sets whether the migration that the version problems offer as their fix is checked: one more parse, of the migrated song. Off for a host that checks
    /// the fix when it is chosen (the Studio while typing): the problems and the fixes are the same, the migration is marked <see cref="Fix.Unchecked"/> and
    /// <see cref="AmpleMigration.CheckFix"/> makes the check; a migration that the check would refuse is offered too, and refused when it is chosen.
    /// </summary>
    public bool MigrationCheck { get; set; } = true;

    /// <summary>
    /// A copy for the parses of a migration: what says how the song reads (its components, its project settings and limits, the files, the clock, the hooks of the migration)
    /// is kept; what belongs to one parse of the host (its own checks and diagnostics, its cache and its log) is left out, and so are the note pipelines written into the
    /// blocks. The check directives and strict are applied by the check itself, on both songs alike.
    /// </summary>
    /// <returns>The copy; these options stay as they are.</returns>
    internal ParseOptions ForMigration()
    {
        ParseOptions copy = (ParseOptions)MemberwiseClone();
        copy.RequireProjectLine = false;
        copy.MigrationCheck = false;
        copy.Outline = false;
        copy.ApplyNoteFlow = false;
        copy.DeferCheckDirectives = true;
        copy.ExtraDiagnostics = [];
        copy.Preflight = null;
        copy.SongPreflight = null;
        copy.NoteFlowCache = null;
        copy.Observations = null;
        return copy;
    }

    // what the parse leaves out
    internal bool Outlined => Outline && !ApplyNoteFlow;

    /// <summary>Gets the options of the editors (source editor, node editor): a song that uses the ACE-Step plugin must say how the sound is made (acestep.backend), with a quick fix that writes the project default (server).</summary>
    public static ParseOptions Editor => new() { ModelRules = true, SongRequirements = new Dictionary<string, IReadOnlyDictionary<string, string>> { ["acestep"] = new Dictionary<string, string> { ["backend"] = "server" } } };
}

/// <summary>Error-tolerant parser and analyser for the AMPLE source language (spec 0.1). It never throws on any input.</summary>
public static partial class Parser
{
    /// <summary>Where a fix of a value may start: right after the first whole-word <paramref name="name"/> on the line (0 when it is not there).</summary>
    /// <param name="line">The line.</param>
    /// <param name="name">The name of the parameter.</param>
    internal static int NameEnd(string line, string name)
    {
        string whole = @"(?<![\w-])" + System.Text.RegularExpressions.Regex.Escape(name) + @"(?![\w-])";
        System.Text.RegularExpressions.Match m = System.Text.RegularExpressions.Regex.Match(line, whole, System.Text.RegularExpressions.RegexOptions.None, TimeSpan.FromSeconds(2));
        return m.Success ? m.Index + m.Length : 0;
    }

    private static readonly string[] AssistLevels = ["off", "diff", "button", "auto"];
    private static readonly string[] LintLevels = ["off", "info", "warning", "error"];
    private static readonly string[] HeaderFlags = ["bake", "lock", "refresh", "disabled"];

    /// <summary>The colours a block can be tinted with (the tint parameter, any block type, cosmetic only).</summary>
    public static readonly string[] TintNames =
    [
        "red", "orange", "yellow", "green", "teal", "blue", "purple", "pink",
        "lightcoral", "sandybrown", "khaki", "lightgreen", "paleturquoise", "lightskyblue", "plum", "lightpink",
        "firebrick", "saddlebrown", "darkgoldenrod", "seagreen", "darkcyan", "royalblue", "rebeccapurple", "mediumvioletred",
    ];

    /// <summary>Whether a word is a colour of a block: a name of <see cref="TintNames"/>, or a colour of one's own as <c>#rrggbb</c>.</summary>
    /// <param name="word">The word, without quotes.</param>
    /// <returns>True when it is.</returns>
    public static bool IsTint(string word)
    {
        ArgumentNullException.ThrowIfNull(word);
        return TintNames.Contains(word) || (word.Length == 7 && word[0] == '#' && word.AsSpan(1).IndexOfAnyExcept(HexDigits) < 0);
    }

    /// <summary>The colour a tint line holds: without its quotes and without a comment behind it. From ample 2 the reader takes the quotes off, so a <c>#</c> in front is no comment.</summary>
    /// <param name="value">The value as it was read.</param>
    /// <returns>The word.</returns>
    public static string TintWord(string? value)
    {
        string text = (value ?? string.Empty).Trim();
        if (text.StartsWith('#')) return text.Split(' ', '\t')[0];
        int end = Statements.QuotedLength(text) - 1;
        return end > 0 ? text[1..end].Trim() : Comments.WithoutTrailing(text).Trim().Trim('"').Trim();
    }

    private static readonly System.Buffers.SearchValues<char> HexDigits = System.Buffers.SearchValues.Create("0123456789abcdefABCDEF");

    /// <summary>Parses and analyses a song text.</summary>
    /// <remarks>Under an <see cref="EvaluationAllowance"/> a text that costs too much to read gives a document with only the stop (AMP5701), never a request that goes on.</remarks>
    public static AmpleDocument Parse(string text, SpecData spec, ParseOptions? options = null)
    {
        try
        {
            return ParseText(text, spec, options);
        }
        catch (ReadingStoppedException stopped)
        {
            string[] read = text.Replace("\r\n", "\n", StringComparison.Ordinal).Split('\n');
            Diagnostic stop = new("AMP5701", Severity.Error, 1, 1, Math.Max(2, read[0].Length + 1), stopped.Message + ".", string.Empty, null, null);
            return new AmpleDocument { Text = text, Lines = read, Diagnostics = [stop] };
        }
    }

    private static AmpleDocument ParseText(string text, SpecData spec, ParseOptions? options)
    {
        options ??= new ParseOptions();
        List<string> unknownExperimental = [];
        SyntaxFeatures projectFeatures = SyntaxGate.FromNames(options.Experimental, unknownExperimental);
        _ = SyntaxGate.FromNames(SyntaxGate.EnvironmentNames, unknownExperimental);
        unknownExperimental = [.. unknownExperimental.Distinct(StringComparer.Ordinal)];
        using IDisposable? experimentalScope = projectFeatures == SyntaxFeatures.None || SyntaxGate.IsScoped ? null : SyntaxGate.Use(SyntaxGate.Enabled | projectFeatures);
        string[] original = text.Replace("\r\n", "\n", StringComparison.Ordinal).Split('\n');
        using Quotes.Scope reading = Quotes.For(AmpleVersions.OfLines(original));   // a song of ample 1 to 3 is read as it was
        // a block comment is blanked before the parser reads the lines (same lines, same columns); the document keeps the original lines, so the editors and the edits see the comment
        string[] lines = original;
        int openComment = -1;
        if (original.Any(l => l.Contains("/*", StringComparison.Ordinal))) lines = Comments.BlankBlocks(string.Join('\n', original), out openComment).Split('\n');

        // a comment after a header or a brace (synth lead {  # the lead) is blanked the same way
        lines = Comments.BlankTrailingOnBraceLines(lines);
        Dictionary<int, DocComment> docs = Comments.DocsOf(original);
        // components (declarations of reusable typed blocks) are read first: their lines are not song lines, and the components become block types of this song
        ComponentFile components = ComponentReader.Read(lines, docs, "song");
        List<ComponentDefinition> available = [.. components.Definitions, .. options.Components ?? []];
        string[] songLines = lines;
        if (components.Blank.Count > 0)
        {
            songLines = [.. lines];
            foreach (int blankLine in components.Blank.Where(b => b < songLines.Length)) songLines[blankLine] = string.Empty;
        }

        SpecData effective = available.Count == 0 ? spec : spec.WithTemplates(available.GroupBy(c => c.Name, StringComparer.Ordinal).Select(g => ComponentChecker.TemplateOf(ComponentVersions.Default(g)!)));
        // what is wrong with a song that has blocks on one line is found in the text with those blocks over several lines, so that every message and every fix (which writes
        // lines) is the one that the song would have then. The blocks themselves are read as they are written
        SpreadText? spread = SpreadText.Of(text, effective);
        IReadOnlyList<Diagnostic> extra = options.ExtraDiagnostics;
        ParseOptions? overLines = null;
        if (spread is not null)
        {
            options = options.ForAnotherText(keepPreflight: true);
            // the check directives and strict are applied once, below, on the lines as they are written: over several lines a directive stands on
            // another line than what it is about, and the messages of the host are not there
            overLines = options.ForAnotherText(keepPreflight: true);
            overLines.DeferCheckDirectives = true;
        }

        Run run = new(songLines, effective, options) { Docs = docs, Original = original, Components = components, NoteLanguage = Comments.InNoteLanguage(string.Join('\n', original)) };
        run.Execute();
        run.AttachBlobsToBlocks();
        run.AddExternal(Run.ProjectObservations(run.ObservationEvents));
        if (options.ExtraDiagnostics.Count > 0) run.AddExternal(options.ExtraDiagnostics);
        foreach (string name in unknownExperimental)
        {
            string hint = SyntaxGate.Experimental == SyntaxFeatures.None
                ? "No feature is experimental in this version: every feature is on, so the setting can be removed."
                : $"The features that can be switched on: {SyntaxGate.NamesOf(SyntaxGate.Experimental)}, or all.";
            run.AddExternal([new Diagnostic("AMP6022", Severity.Warning, 1, 1, 2, $"The experimental setting names \"{name}\", which is not an experimental feature.", hint, null, null)]);
        }
        if (openComment >= 0) run.AddExternal([new Diagnostic("AMP1116", Severity.Error, openComment + 1, 1, original[openComment].Length + 1, "This block comment is never closed: it runs to the end of the file.", "Close it with */, or use # for a comment that ends with the line.", null, null)]);
        options.Cancel.ThrowIfCancellationRequested();
        if (options.Preflight is not null && spread is null) run.AddPreflight(options.Preflight(run.BlockList, lines));
        DateTime parsedAt = run.StartedValue;
        if (run.Project is { } song)
        {
            // what the migration check compares with: the song as read here (no second parse)
            AmpleDocument seen = new()
            {
                Text = text,
                Lines = original,
                Project = song,
                Features = run.Features,
                Blocks = run.Blocks,
                Uses = run.Uses,
                Settings = run.Settings,
                Lint = run.LintOverrides,
                Spec = ReferenceEquals(effective, spec) ? null : effective,
                HelperTable = run.HelperTableValue,
                Diagnostics = run.Sorted(),
                // what the blocks can read: without these the offered migration did not know a helper that bends, and left the old word out
                Helpers = run.HelperInfos,
                Components = components.Definitions,
                ComponentImports = components.Imports,
                ImportedComponents = options.Components ?? [],
                ParsedAt = parsedAt,
            };
            if (options.SongPreflight is not null && spread is null) run.AddExternal(options.SongPreflight(seen, effective));
            // a parse inside a migration offers none (the check of the offer compares the songs without these)
            if (!AmpleMigration.Running && spread is null)
            {
                List<Diagnostic> offered = VersionOffer(original, song, seen, spec, options);
                run.AddExternal(offered);
                if (TimelineVersion(original, song, seen, spec, offered, options) is { } older) run.AddExternal([older]);
            }
        }

        if (options.ComponentFile && run.Project is null) run.AddExternal(FileVersion(original, effective));

        // the song's strict, else the strict line of a module or component file, else the project's
        bool strict = run.Project?.Strict ?? run.FileStrict ?? options.ProjectStrict;
        IReadOnlyList<Diagnostic> found = spread is null ? run.Sorted() : spread.Messages(ParseText(spread.Text, spec, overLines), extra);
        return new AmpleDocument
        {
            Text = text,
            Lines = original,
            Again = t => Parse(t, spec, options.ForAnotherText()),
            Docs = docs,
            Components = components.Definitions,
            ComponentImports = components.Imports,
            ComponentReexports = components.Reexports,
            EmbeddedModules = components.Modules,
            ImportedComponents = options.Components ?? [],
            Spec = ReferenceEquals(effective, spec) ? null : effective,
            TrackerMusic = options.TrackerMusic ?? (options.ReadFile is { } read ? block => TrackerLanguage.FromText(block, read) : null),
            Project = run.Project,
            Features = run.Features,
            Assist = run.Assist,
            Lint = run.LintOverrides,
            ParameterUi = run.ParameterUi,
            Blobs = run.Blobs,
            Blocks = run.Blocks,
            Uses = run.Uses,
            Layout = run.Layout,
            Settings = run.Settings,
            SettingLines = run.SettingLines,
            Observations = run.ObservationEvents,
            Helpers = run.HelperInfos,
            Capabilities = run.CapabilityStates,
            HelperTable = run.HelperTableValue,
            CapabilityPolicy = run.PolicyValue,
            ProjectLayers = options.ProjectCapabilities is null && options.ProjectLimits is null && options.Experimental is null && !options.ProjectStrict
                    && options.ObservationDefaults.Count == 0 && options.ObservationOverride is null
                ? null
                : new ProjectLayers(options.ProjectCapabilities, options.ProjectLimits, options.Experimental, options.ProjectStrict,
                    options.ObservationDefaults, options.ObservationOverride),
            ParsedAt = parsedAt,
            CapabilitySettings = run.CapabilitySettings,
            Properties = run.PropertyBindings,
            Limits = LangLimits.Describe(run.Settings),
            Stability = run.StabilityState,
            StabilityNotes = run.StabilityNotes,
            SettingsLine = run.SettingsLine,
            Diagnostics = options.DeferCheckDirectives ? found : CheckDirectives.Apply(found, text, strict, effective, run.LintOverrides),
        };
    }

    // whether a line names one of the block types or another name of one (a cheap test before the migration)
    private static bool NamesAny(string[] lines, IReadOnlySet<string> types, SpecData spec)
    {
        string[] names = [.. types, .. types.SelectMany(t => spec.Templates.TryGetValue(t, out TemplateSpec? template) ? template.Aliases : [])];
        return names.Length > 0 && lines.Any(line => names.Any(name => line.Contains(name, StringComparison.Ordinal)));
    }

    // a song without `ample N` (AMP1118) and a song written for ample 1 (AMP1133): a warning, most likely a mistake.
    // The migration is its quick fix; another fix writes the ample-ignore comment.
    /// <summary>
    /// A component file without its own <c>ample N</c> line: the error AMP1118 (the version is required, owner 2026-12-14). As for a song (owner,
    /// 2026-12-15) the first fix is the migration, which keeps the sound (<see cref="ComponentFileMigration"/>); the second writes the current version, with "sound
    /// may change" in its title. A file whose migration cannot be written with the same sound (`ample migrate` says why) gets <c>ample 1</c>, the version it was
    /// read as until now, as its first fix instead.
    /// </summary>
    internal static List<Diagnostic> FileVersion(string[] lines, SpecData spec)
    {
        if (lines.Any(l => l.Length > 0 && l[0] == 'a' && AmpleVersions.FileLine(l.Trim()) is not null)) return [];
        string unstated = AmpleVersions.Unstated.ToString(CultureInfo.InvariantCulture), current = AmpleVersions.Current.ToString(CultureInfo.InvariantCulture);
        Fix now = new($"Add ample {current} (sound may change)", "replace", $"ample {current}\n", 1, 1, 1, false);
        Fix? migrate = ComponentFileMigration.MigrateFix(lines, spec);
        Fix keep = migrate ?? new($"Add ample {unstated} (sound stays)", "replace", $"ample {unstated}\n", 1, 1, 1, false);
        int width = Math.Max(1, lines.Length == 0 ? 1 : lines[0].Length);
        return [new Diagnostic("AMP1118", Severity.Error, 1, 1, width + 1,
            $"No ample version: write it on a line of its own (ample {current}).",
            $"Migrate to ample {current}: an older file, written before files stated a version, keeps its sound (`ample migrate`). "
            + $"Adding ample {current} alone may change the sound.",
            keep, null, unstated == current ? [] : [now])];
    }

    // a tempo or a meter with at in a song of before ample 4 (AMP7132), with the migration as its fix: the one that is offered already, or its own
    private static Diagnostic? TimelineVersion(string[] lines, ProjectInfo song, AmpleDocument read, SpecData spec, List<Diagnostic> offered, ParseOptions options)
    {
        if (song.Timeline is not { Entries.Count: > 0 } timeline || AmpleVersions.Of(song) >= AmpleVersions.TimelineFrom) return null;
        TimelineEntry first = timeline.Entries[0];
        if (first.Line < 0 || first.Line >= lines.Length) return null;
        string current = AmpleVersions.Current.ToString(CultureInfo.InvariantCulture);
        Fix? fix = offered.SelectMany(d => new[] { d.Fix }.Concat(d.Alternatives ?? [])).OfType<Fix>()
                .FirstOrDefault(f => f.Label.StartsWith("Migrate", StringComparison.Ordinal))
            ?? AmpleMigration.MigrateFix(
                lines, song, read.Blocks, spec, read, options.ForMigration(), quietFolders: false, verify: options.MigrationCheck && !options.Outlined, out _, out _);
        string raw = lines[first.Line];
        string message = $"\"{first}\" needs ample {AmpleVersions.TimelineFrom} or later.";
        string hint = $"Migrate the song to ample {current}: it keeps its sound.";
        return new Diagnostic("AMP7132", Severity.Error, first.Line + 1,
            Run.CodePointColumn(raw, first.Column) + 1, Run.CodePointColumn(raw, first.Column + first.Length) + 1,
            message, hint, fix, null);
    }

    private static List<Diagnostic> VersionOffer(string[] lines, ProjectInfo song, AmpleDocument read, SpecData spec, ParseOptions options)
    {
        if (song.Line < 0 || song.Line >= lines.Length || AmpleVersions.Of(song) >= AmpleVersions.Current) return [];
        // a song that gets only a note: without a block type a later step touches, the migration (a second full parse) cannot change a line
        // the step that reads every block counts only where the text may hold its case (a spaced curve)
        bool spacedCurve = song.Ample is { } known && AmpleVersions.TouchesEveryType(known) && CurveCalls.MayHaveSpaced(lines);
        // and a step that says how to see its case in the text counts only where it may be (a clip level with decimals)
        if (song.Ample >= AmpleVersions.NotesOnlyFrom && !spacedCurve
            && !NamesAny(lines, AmpleVersions.TouchedTypes(song.Ample.Value, AmpleVersions.StepsFor(lines)), spec)) return [];
        string line = lines[song.Line];
        bool check = options.MigrationCheck && !options.Outlined;
        ParseOptions context = options.ForMigration();
        if (context.Clock is not null) context.Clock = () => read.ParsedAt;   // the time this parse was read at: the host's clock is asked once
        if (check) ParseWork.MigrationCheck();
        Fix? migrate = AmpleMigration.MigrateFix(lines, song, read.Blocks, spec, read, context, quietFolders: false, verify: check, out _, out bool differs);
        string current = AmpleVersions.Current.ToString(CultureInfo.InvariantCulture);
        int braceAt = line.IndexOf('{', StringComparison.Ordinal);
        bool stated = braceAt >= 0 && Tokenize(line[(braceAt + 1)..]).Contains("ample", StringComparer.Ordinal);   // a number it does not know is AMP1119
        if (song.Ample is null && stated) return [];
        // the person can say "on purpose": a comment above the composition line (the quick fix writes it)
        Fix Quiet(string code) => new($"Keep ample {song.Ample ?? AmpleVersions.Unstated} on purpose (# ample-ignore {code})", "replace", $"# ample-ignore {code}\n", song.Line + 1, 1, 1, false);
        if (song.Ample is null)
        {
            string word = line.StartsWith("project", StringComparison.Ordinal) ? "project" : "composition";
            int at = Math.Max(0, line.IndexOf(word, StringComparison.Ordinal));
            int brace = line.IndexOf('{', StringComparison.Ordinal);
            // the version is required (owner, 2026-12-14): an error. The first fix is the migration, which keeps the
            // old sound (owner, 2026-12-15, after #2591); writing the current version alone ("sound may change") is the second
            int spaces = 0;
            while (brace >= 0 && brace + 1 + spaces < line.Length && line[brace + 1 + spaces] == ' ') spaces++;
            string unstated = AmpleVersions.Unstated.ToString(CultureInfo.InvariantCulture);
            bool empty = brace >= 0 && line.IndexOf('}', brace) is int close && close > brace && line[(brace + 1)..close].Trim().Length == 0;
            string addLabel = $"Add ample {current} (sound may change)";
            Fix? write = brace < 0 ? null : empty
                ? new Fix(addLabel, "replace", $"{{ ample {current} ", song.Line + 1, brace + 1, brace + 2 + spaces, false)
                : new Fix(addLabel, "replace", $"{{ ample {current}  ", song.Line + 1, brace + 1, brace + 2 + spaces, false);
            // the first fix keeps the sound (owner, 2026-12-15): writing the current version of a song that was read as ample 1 can change it (a measured song
            // went from PCM 58ef6947bfc5575f to 16d6467d262f59ba, the peak from -9.6 to -1.0 dBFS)
            if (migrate is not null) migrate = migrate with { Label = $"Migrate to ample {current} (sound stays)" };
            Fix? first = migrate ?? write;
            List<Fix> others = [.. new[] { write, migrate }.OfType<Fix>().Where(f => !ReferenceEquals(f, first))];
            return [new Diagnostic("AMP1118", Severity.Error, song.Line + 1, at + 1, at + word.Length + 1,
                $"No ample version: write it in the composition line (ample {current}).",
                $"Migrate to ample {current}: a very old .amplet file, written before songs stated a version, keeps its sound with ample {unstated}. "
                + $"Adding ample {current} alone may change the sound.",
                first, null, others)];
        }

        int number = Math.Max(0, line.IndexOf("ample", StringComparison.Ordinal));
        differs &= migrate is not null;
        // without a host that knows the files, a project folder gets the tuning word because it may be a copy of a pack; that alone is no change of sound to tell about
        // and a sequence file or an SFZ file that is not read, or an import, keeps the old reading only because it may matter
        if (differs && ((options.SetShift is null && read.Blocks.Any(SetTuning.FolderOnly)) || (options.SequenceBends is null && read.Blocks.Any(b => b.Type == "sequencer"))
            || (options.SfzOffsets is null && read.Blocks.Any(SfzKeys.NamesSfz)) || SongFacts.Of(read).ReadsElsewhere))
        {
            differs = AmpleMigration.MigrateFix(lines, song, read.Blocks, spec, read, context, quietFolders: true, verify: false, out _, out bool reads) is not null && reads;
        }
        // a song of a released version after ample 1 (ample 2 while 3 is current) is on purpose: a note only where blocks read differently now, with the migration
        if (song.Ample >= AmpleVersions.NotesOnlyFrom)
        {
            return !differs ? [] : [new Diagnostic("AMP1150", Severity.Info, song.Line + 1, number + 1, number + 6,
                $"Written for ample {song.Ample}; some of its blocks read differently in ample {current}. It plays as written.",
                $"Migrate to ample {current} (`ample migrate`); the old reading is written into those blocks.", migrate, null, null)];
        }

        // an ample 1 song always gets the warning (most likely a mistake); the sound is unchanged
        string detail = differs ? $" Some of its blocks read differently in AMPLE {current}; it plays as it did, and migrating writes them with the same sound." : "";
        Fix quietOne = Quiet("AMP1133");
        return [new Diagnostic("AMP1133", Severity.Warning, song.Line + 1, number + 1, number + 6,
            $"Written for ample {song.Ample}; this is most likely not on purpose. Migrate to ample {current} (`ample migrate`), "
            + $"or add `# ample-ignore AMP1133` above the composition line to keep ample {song.Ample} on purpose.{detail}",
            $"The sound and the build do not change; this is a warning only.", migrate ?? quietOne, null, migrate is null ? null : [quietOne])];
    }

    /// <summary>Splits a header, features or lint line into words, quoted strings and commas.</summary>
    public static IReadOnlyList<string> Tokenize(string s)
    {
        ArgumentNullException.ThrowIfNull(s);
        List<string> words = [];
        foreach (ValueMatch word in WordPattern().EnumerateMatches(s)) words.Add(s.Substring(word.Index, word.Length));   // every block has a header: no Match objects
        return words;
    }

    /// <summary>Splits the inside of a settings, features or lint line: as <see cref="Tokenize"/>, with a semicolon as a separator.</summary>
    public static IReadOnlyList<string> TokenizePairs(string s) => [.. PairPattern().Matches(s).Select(m => m.Value)];

    /// <summary>Removes the quotes of a quoted name and unescapes it (a backslash before a quote, a backslash, n or t; any other escaped character stands for itself).</summary>
    public static string Unquote(string token)
    {
        if (token.Length == 0 || token[0] != '"')
        {
            return token;
        }

        System.Text.StringBuilder sb = new();
        int end = token.Length > 1 && token[^1] == '"' ? token.Length - 1 : token.Length;
        for (int i = 1; i < end; i++)
        {
            char c = token[i];
            if (c == '\\' && i + 1 < end)
            {
                char next = token[++i];
                sb.Append(next switch { 'n' => '\n', 't' => '\t', _ => next });
            }
            else
            {
                sb.Append(c);
            }
        }

        return sb.ToString();
    }

    /// <summary>Gets the closest word of the list within edit distance 3, or null.</summary>
    public static string? Nearest(string word, IEnumerable<string> list)
    {
        string? best = null;
        int bestDistance = 99;
        string lower = word.ToLowerInvariant();
        foreach (string candidate in list)
        {
            int d = Levenshtein(lower, candidate.ToLowerInvariant());
            if (d < bestDistance)
            {
                bestDistance = d;
                best = candidate;
            }
        }

        return bestDistance <= 3 ? best : null;
    }

    private static int Levenshtein(string a, string b)
    {
        int[,] d = new int[a.Length + 1, b.Length + 1];
        for (int i = 0; i <= a.Length; i++)
        {
            d[i, 0] = i;
        }

        for (int j = 0; j <= b.Length; j++)
        {
            d[0, j] = j;
        }

        for (int i = 1; i <= a.Length; i++)
        {
            for (int j = 1; j <= b.Length; j++)
            {
                d[i, j] = Math.Min(Math.Min(d[i - 1, j] + 1, d[i, j - 1] + 1), d[i - 1, j - 1] + (a[i - 1] == b[j - 1] ? 0 : 1));
            }
        }

        return d[a.Length, b.Length];
    }

    [GeneratedRegex(@"^(?:dynamic\s+helper|helper)\s+\S|^type\s+[A-Za-z][\w-]*\s*=|^error\s+[A-Za-z]|^let\s+\S", RegexOptions.None, 1000)]
    internal static partial Regex HelperStart();

    [GeneratedRegex(@"^\s*random-stream\s+([A-Za-z][A-Za-z0-9_-]*)\s+(\S.*?)\s*$", RegexOptions.None, 1000)]
    private static partial Regex StreamLine();

    [GeneratedRegex("\"(?:[^\"\\\\]|\\\\.)*\"|,|[^\\s{},\"]+", RegexOptions.None, matchTimeoutMilliseconds: 2000)]
    private static partial Regex WordPattern();

    [GeneratedRegex(@"[\w-]+", RegexOptions.None, 1000)]
    private static partial Regex WordRun();

    // a line of pairs in braces: there a semicolon separates as a space does (never in a block header)
    [GeneratedRegex("\"(?:[^\"\\\\]|\\\\.)*\"|,|[^\\s{},\";]+", RegexOptions.None, matchTimeoutMilliseconds: 2000)]
    private static partial Regex PairPattern();

    [GeneratedRegex("^#\\s*ample-ignore\\s+(.+)$", RegexOptions.None, matchTimeoutMilliseconds: 2000)]
    private static partial Regex IgnorePattern();

    [GeneratedRegex("^features\\s*\\{(.*)\\}$", RegexOptions.None, matchTimeoutMilliseconds: 2000)]
    private static partial Regex FeaturesPattern();

    [GeneratedRegex("^lint\\s*\\{(.*)\\}$", RegexOptions.None, matchTimeoutMilliseconds: 2000)]
    private static partial Regex LintPattern();

    [GeneratedRegex("^settings\\s*\\{(.*)\\}$", RegexOptions.None, matchTimeoutMilliseconds: 2000)]
    private static partial Regex SettingsPattern();

    [GeneratedRegex("^[a-z][a-z0-9-]*\\.[A-Za-z][A-Za-z0-9-]*$", RegexOptions.None, matchTimeoutMilliseconds: 2000)]
    private static partial Regex SettingKey();

    [GeneratedRegex("^layout\\s+(\"(?:[^\"\\\\]|\\\\.)*\"|\\S+)\\s+(-?\\d+)\\s+(-?\\d+)$", RegexOptions.None, matchTimeoutMilliseconds: 2000)]
    private static partial Regex LayoutPattern();

    [GeneratedRegex("^view\\s*\\{$", RegexOptions.None, matchTimeoutMilliseconds: 2000)]
    private static partial Regex ViewOpen();

    [GeneratedRegex("^timeline\\s*\\{$", RegexOptions.None, matchTimeoutMilliseconds: 2000)]
    private static partial Regex TimelineOpen();

    [GeneratedRegex("^from\\s+(\"(?:[^\"\\\\]|\\\\.)*\"|[^\\s.\"]+)\\.(\"(?:[^\"\\\\]|\\\\.)*\"|[^\\s\"]+)\\s*->\\s*(\"(?:[^\"\\\\]|\\\\.)*\"|\\S+)$", RegexOptions.None, matchTimeoutMilliseconds: 2000)]
    private static partial Regex FromPattern();

    [GeneratedRegex("^([\\w-]+)\\s+(.+)$", RegexOptions.None, matchTimeoutMilliseconds: 2000)]
    private static partial Regex ParameterPattern();

    [GeneratedRegex("^(stable|pinned|live)@(\\d+(?:\\.\\d+)*)$", RegexOptions.None, matchTimeoutMilliseconds: 2000)]
    private static partial Regex ClassVersionPattern();

    // the version of an instance of a component is a request: 1.8, 1.8.0, ^1.2, ~1.2 or 4.0.0-beta.1
    [GeneratedRegex("^(stable|pinned|live)(?:@([~^]?\\d+(?:\\.\\d+){0,2}(?:-[0-9A-Za-z.-]+)?))?$", RegexOptions.None, matchTimeoutMilliseconds: 2000)]
    private static partial Regex ComponentClassVersionPattern();

    [GeneratedRegex("^use\\s", RegexOptions.None, matchTimeoutMilliseconds: 2000)]
    private static partial Regex UseWord();

    [GeneratedRegex("^(\"(?:[^\"\\\\]|\\\\.)*\"|[\\w-]+(?:/[\\w-]+)*)(?:@(\\d+(?:\\.\\d+)*))?$", RegexOptions.None, matchTimeoutMilliseconds: 2000)]
    private static partial Regex UseModulePattern();

    [GeneratedRegex("^\\s*(?:project|composition)\\b", RegexOptions.None, matchTimeoutMilliseconds: 2000)]
    private static partial Regex ProjectWord();

    // Whether a line of a midi-clip starts its notes expression (notes <expression>), and where the expression starts.
    internal static bool NotesExpressionStart(string raw, out int column)
    {
        column = 0;
        string t = raw.TrimStart();
        int indent = raw.Length - t.Length;
        if (!t.StartsWith("notes", StringComparison.Ordinal) || t.Length < 7 || !char.IsWhiteSpace(t[5])) return false;
        int k = 5;
        while (k < t.Length && char.IsWhiteSpace(t[k])) k++;
        column = indent + k;
        return NotePipeline.IsExpression(t[k..]);
    }

    private sealed partial class Run(string[] lines, SpecData spec, ParseOptions options)
    {
        private readonly List<Diagnostic> diagnostics = [];
        private readonly Dictionary<int, List<string>> ignoreFor = [];
        private readonly Dictionary<string, bool> features = [];
        private int statedAmple = AmpleVersions.Unstated;   // the version of the composition line (what a later features line is judged by)
        private readonly Dictionary<string, string> lintOverrides = [];
        private readonly Dictionary<string, IReadOnlyDictionary<string, string>> parameterUi = [];
        private readonly Dictionary<string, string> blobs = [];

        /// <summary>Block headers written in the pre-release form (<c>stable@1.1</c>, <c>live@0.4</c>): line and the word, for lint L011.</summary>
        private readonly Dictionary<int, string> preReleaseHeaders = [];
        private readonly Dictionary<string, (int, int)> layout = [];
        private readonly List<BlockNode> blocks = [];
        private readonly List<UseNode> uses = [];
        private readonly Dictionary<string, string> settings = new(StringComparer.Ordinal);

        private readonly Dictionary<string, int> settingLines = new(StringComparer.Ordinal);

        public ProjectInfo? Project { get; private set; }

        public IReadOnlyDictionary<string, string> Settings => settings;

        public IReadOnlyDictionary<string, int> SettingLines => settingLines;

        public IReadOnlyList<HelperInfo> HelperInfos => helperTable.Infos;

        public IReadOnlyList<PropertyBinding> PropertyBindings => propertyBindings;

        public string StabilityState { get; private set; } = "stable";

        public IReadOnlyList<string> StabilityNotes => stabilityNotes;

        private readonly List<PropertyBinding> propertyBindings = [];

        private readonly List<string> stabilityNotes = [];

        private IReadOnlyDictionary<string, FlowEntry>? flowResults;
        private ObservationSink? observationSink;

        public IReadOnlyList<LogEvent> ObservationEvents => observationSink?.Events ?? [];

        private readonly DateTime started = DateTime.Now;   // currentTime() is read once per parse: one instant for the whole song

        private readonly List<(string Text, int Line)> helperSources = [];

        // the value of an expanded notes body that cannot be read: the structured notes check reports it (AMP2012)
        private const string InvalidExpandedNotes = "__invalid_expanded_notes__";

        // the expanded notes bodies of the clips: compacted again once the whole file is read (CompactExpandedNotes)
        private readonly List<(BlockNode Block, Parameter Notes, string Source)> expandedNotes = [];

        private readonly List<(string Name, string Value, int Line)> capabilityEntries = [];

        private CapabilityPolicy capabilityPolicy = CapabilityPolicy.AllowAll;

        public IReadOnlyList<CapabilityState> CapabilityStates => capabilityPolicy.States;

        public NotePipeline.HelperTable HelperTableValue => helperTable;

        public CapabilityPolicy PolicyValue => capabilityPolicy;

        public DateTime StartedValue => options.Clock?.Invoke() ?? started;

        public IReadOnlyList<(string Name, string Value, int Line)> CapabilitySettings => capabilityEntries;

        private NotePipeline.HelperTable helperTable = NotePipeline.HelperTable.Empty;

        public int SettingsLine { get; private set; } = -1;

        /// <summary>Gets the strict line of a module or component file (<c>strict on</c>), or null.</summary>
        public bool? FileStrict { get; private set; }

        public string? Assist { get; private set; }

        public IReadOnlyDictionary<string, bool> Features => features;

        public IReadOnlyDictionary<string, string> LintOverrides => lintOverrides;

        /// <summary>Gets the display lines of the song: per block type, per parameter, what its line says.</summary>
        public IReadOnlyDictionary<string, IReadOnlyDictionary<string, string>> ParameterUi => parameterUi;

        public IReadOnlyDictionary<string, string> Blobs => blobs;

        public IReadOnlyDictionary<string, (int, int)> Layout => layout;

        public IReadOnlyList<BlockNode> Blocks => blocks;

        public IReadOnlyList<UseNode> Uses => uses;

        public IReadOnlyList<BlockNode> BlockList => blocks;

        public void AddExternal(IEnumerable<Diagnostic> items) => diagnostics.AddRange(items);

        // what the readers of the build refuse (AMP5351), left out on a line where the parser gave an error already: one fault is one message
        public void AddPreflight(IReadOnlyList<Diagnostic> items)
        {
            HashSet<int> wrong = [.. diagnostics.Where(d => d.Severity == Severity.Error).Select(d => d.Line)];
            diagnostics.AddRange(items.Where(d => d.Code != "AMP5351" || !wrong.Contains(d.Line)));
        }

        // a song that uses a feature that is implemented but not shipped (switched on by AMPLE_EXPERIMENTAL or the project setting) says so, once
        private void NoteExperimental(int line, string needle, string what)
        {
            if ((SyntaxGate.Shipped & SyntaxFeatures.Sections) != 0 || diagnostics.Any(d => d.Code == "AMP6021")) return;
            Add(line, "AMP6021", Severity.Info, $"{what} is an experimental feature here: AMPLE_EXPERIMENTAL or the project setting experimental switched it on.",
                new Opts { Needle = needle, Hint = "A song that needs it reads differently on a machine that has not switched it on." });
        }

        public IReadOnlyList<Diagnostic> Sorted() => [.. diagnostics.Where(d => !Silenced(d)).Select((d, i) => (d, i)).OrderBy(x => x.d.Line).ThenBy(x => x.d.Col).ThenBy(x => x.i).Select(x => x.d)];

        /// <summary>Whether the line of a warning or a note ends with a comment "# ample-ignore CODE" that names its code: the person said they know. An error is never silenced.</summary>
        private bool Silenced(Diagnostic d)
        {
            if (d.Severity == Severity.Error || d.Line < 1 || d.Line > lines.Length) return false;
            if (ignoreFor.TryGetValue(d.Line - 1, out List<string>? above) && above.Contains(d.Code, StringComparer.OrdinalIgnoreCase)) return true;   // the comment line above a block header
            if (!silencedOn.TryGetValue(d.Line, out string[]? codes)) silencedOn[d.Line] = codes = IgnoredAfter(Original.Length >= d.Line ? Original[d.Line - 1] : lines[d.Line - 1]);
            return codes.Contains(d.Code, StringComparer.OrdinalIgnoreCase);
        }

        // the codes a line silences, read once: a line can have thousands of diagnostics
        private readonly Dictionary<int, string[]> silencedOn = [];

        // a blanked comment after a brace can silence too, so this reads the line as it was written
        private static string[] IgnoredAfter(string text)
        {
            bool inString = false;
            for (int k = 0; k < text.Length; k++)
            {
                if (Quotes.EscapeFrom4(text, ref k, inString)) continue;
                if (text[k] == '"') inString = !inString;
                else if (!inString && text[k] == '#' && !(k > 0 && char.IsLetterOrDigit(text[k - 1])))
                {
                    Match m = IgnorePattern().Match(text[k..]);
                    return m.Success ? m.Groups[1].Value.Split([',', ' ', '\t'], StringSplitOptions.RemoveEmptyEntries) : [];
                }
            }

            return [];
        }

        public void Execute()
        {
            BlockNode? cur = null;
            UseNode? curUse = null;
            List<string>? pending = null;
            List<int> legacyView = [];
            // the statements still to read on the current line (a ; or, from ample 2, a } ends a statement): the loop stays on the line until they are read
            Queue<Statement> queued = [];
            for (int i = 0; i < lines.Length; i += queued.Count > 0 ? 0 : 1)
            {
                EvaluationAllowance.Read();
                bool queuedStatement = queued.Count > 0;
                string line;
                if (queuedStatement)
                {
                    Statement next = queued.Dequeue();
                    line = next.Text;
                    stmtLine = i;
                    stmtStart = next.Column;
                    stmtEnd = stmtStart + line.Length;
                }
                else
                {
                    line = lines[i].Trim();
                    stmtLine = -1;
                }

                if (line.Length == 0)
                {
                    continue;
                }

                if (line[0] == '#')
                {
                    if (cur is null && curUse is null && ViewBlock.IsLegacyLine(line))
                    {
                        legacyView.Add(i);
                    }

                    Match im = IgnorePattern().Match(line);
                    if (im.Success)
                    {
                        pending = [.. im.Groups[1].Value.Split([',', ' ', '\t'], StringSplitOptions.RemoveEmptyEntries)];
                    }

                    continue;
                }

                if (pending is not null)
                {
                    ignoreFor[i] = pending;
                    pending = null;
                }

                if (curUse is not null)
                {
                    if (!queuedStatement && !SplitLine(i, ref line, queued, null)) continue;
                    bodyTemplate = null;
                    if (line == "}")
                    {
                        curUse.CloseLine = i;
                        curUse = null;
                        continue;
                    }

                    BodyLine(curUse.Parameters, curUse.Froms, line, i);
                    continue;
                }

                if (cur is not null)
                {
                    bool single = queuedStatement && cur.Line == i;   // a setting of a block on one line: only this statement is its line
                    if (cur.Type == "midi-clip" && StreamLine().Match(single ? line : lines[i]) is { Success: true } streamMatch)
                    {
                        string streamName = streamMatch.Groups[1].Value;
                        if (cur.Parameters.Any(p => p.Name == "random-stream:" + streamName)) Add(i, "AMP2040", Severity.Error, $"The random-stream \"{streamName}\" is declared twice in this clip.", new Opts { Needle = streamName });
                        else cur.Parameters.Add(new Parameter("random-stream:" + streamName, streamMatch.Groups[2].Value.Trim(), i));
                        continue;
                    }

                    if (single && cur.Type == "midi-clip" && NotesExpressionStart(line, out int singleColumn))
                    {
                        Parameter? given = cur.Parameters.FirstOrDefault(p => p.Name == "notes");
                        if (given is not null) Add(i, "AMP1109", Severity.Error, "Parameter \"notes\" is given twice.",
                            new Opts { Needle = "notes", Related = new Related(given.Line + 1, "first given here") });
                        cur.Parameters.RemoveAll(p => p.Name == "notes");
                        cur.Parameters.Add(new Parameter("notes", line[singleColumn..], i) { EndLine = i, ValueColumn = stmtStart + singleColumn });
                        continue;
                    }

                    if (!single && cur.Type == "midi-clip" && NotesExpressionStart(lines[i], out int exprColumn))
                    {
                        int exprStart = i, exprLast = i, exprDepth = Depth(lines[i][exprColumn..], 0);
                        StringBuilder exprText = new(lines[i][exprColumn..]);
                        while (true)
                        {
                            int next = exprLast + 1;
                            while (next < lines.Length && (lines[next].Trim().Length == 0 || lines[next].Trim()[0] == '#')) next++;
                            if (next >= lines.Length) break;
                            bool goes = exprDepth > 0 ? lines[next] != "}" : lines[next].TrimStart().StartsWith("|>", StringComparison.Ordinal);
                            if (!goes) break;
                            for (int k = exprLast + 1; k <= next; k++)
                            {
                                exprText.Append('\n').Append(lines[k]);
                                exprDepth = Depth(lines[k], exprDepth);
                            }

                            exprLast = next;
                        }

                        Parameter? firstNotes = cur.Parameters.FirstOrDefault(p => p.Name == "notes");
                        if (firstNotes is not null) Add(exprStart, "AMP1109", Severity.Error, "Parameter \"notes\" is given twice.", new Opts { Needle = "notes", Related = new Related(firstNotes.Line + 1, "first given here") });
                        cur.Parameters.RemoveAll(p => p.Name == "notes");
                        cur.Parameters.Add(new Parameter("notes", exprText.ToString(), exprStart) { EndLine = exprLast, ValueColumn = exprColumn });
                        i = exprLast;
                        continue;
                    }

                    if (cur.Type == "midi-clip" && line == "notes {")
                    {
                        int start = i;
                        int depth = 1;
                        for (i++; i < lines.Length; i++)
                        {
                            string part = lines[i].Trim();
                            if (part == "note {") depth++;
                            else if (part == "}")
                            {
                                if (depth == 1 && lines[i].Length == part.Length) break;
                                depth--;
                                if (depth == 0) break;
                            }
                        }
                        int end = Math.Min(i, lines.Length - 1);
                        string source = string.Join('\n', lines[start..(end + (depth == 0 ? 1 : 0))]);
                        int oneLine = Array.FindIndex(lines, start + 1, Math.Max(0, end - start), x => NoteLines.IsNoteLine(x.Trim()));
                        if (oneLine >= 0 && SongVersion < NoteLines.From)
                        {
                            const string oneLineHint = "Notes one to a line come with ample 2: change the version, or write the notes on the notes line.";
                            Add(oneLine, "AMP1147", Severity.Error, "A note on its own line needs ample 2 or later.", new Opts { Needle = "note", Hint = oneLineHint });
                        }

                        Parameter? first = cur.Parameters.FirstOrDefault(p => p.Name == "notes");
                        if (first is not null) Add(start, "AMP1109", Severity.Error, "Parameter \"notes\" is given twice.", new Opts { Needle = "notes", Related = new Related(first.Line + 1, "first given here") });
                        cur.Parameters.RemoveAll(p => p.Name == "notes");
                        // the value comes when the whole file is read (CompactExpandedNotes): a ppq line below the body counts too
                        Parameter expandedParameter = new("notes", InvalidExpandedNotes, start) { EndLine = depth == 0 ? end : Math.Max(start, end - 1) };
                        cur.Parameters.Add(expandedParameter);
                        if (depth == 0) expandedNotes.Add((cur, expandedParameter, source));
                        if (depth != 0) i = Math.Max(start, end - 1);
                        continue;
                    }
                    // a sequence or a module kept in the song itself: the lines up to the closing brace at the same indent are text of another language, taken as they are
                    if (RawBodies.NameOf(cur.Type, line) is { } rawName)
                    {
                        i = ReadRawBody(cur, rawName, i);
                        continue;
                    }

                    // the expanded pattern of a drums block (ample 2): one voice per line, read into the compact pattern text
                    if (cur.Type == "drums" && !queuedStatement && DrumPatternBlock.IsOpener(line))
                    {
                        i = ExpandedPattern(cur, i);
                        continue;
                    }

                    // the scratch block of a rewind: the readable form of its events text
                    if (cur.Type == "rewind" && line == "scratch {")
                    {
                        int opener = i, indent = lines[i].Length - lines[i].TrimStart().Length, closer = -1;
                        for (int k = i + 1; k < lines.Length; k++)
                        {
                            if (lines[k].Trim() == "}" && lines[k].Length - lines[k].TrimStart().Length == indent) { closer = k; break; }
                        }

                        int last = closer < 0 ? lines.Length - 1 : closer;
                        if (!RewindBlock.TryCompact(lines.Skip(opener + 1).Take(Math.Max(0, (closer < 0 ? lines.Length : closer) - opener - 1)), out string compactEvents, out string why))
                        {
                            Add(opener, "AMP1115", Severity.Error, "The scratch block of this rewind cannot be read.", new Opts { Hint = why });
                            compactEvents = string.Empty;
                        }

                        cur.Parameters.RemoveAll(p => p.Name == "events");
                        cur.Parameters.Add(new Parameter("events", compactEvents, opener) { EndLine = last });
                        i = last;
                        continue;
                    }

                    spec.Templates.TryGetValue(cur.Type, out TemplateSpec? curTemplate);
                    bodyTemplate = curTemplate;
                    if (!queuedStatement && !SplitLine(i, ref line, queued, name => Statements.IsProse(curTemplate, name))) continue;
                    if (line == "}")
                    {
                        cur.CloseLine = i;
                        DefaultKit(cur);
                        LegacyKitSpelling(cur);
                        MelodyWordsCheck(cur);
                        cur = null;
                        continue;
                    }

                    if (ObservationDirectivePattern.Match(line) is { Success: true } directive)
                    {
                        Directive(cur, directive.Groups[1].Value, directive.Groups[2].Value.Trim(), i);
                        continue;
                    }

                    // a section (plan instrument-depth D1): only where the template takes sections; a known parameter whose value starts with { stays a parameter,
                    // unless the template also has a section of that kind (the eq has the flat option low and the section low)
                    if (Sections.StartOf(line) is { } sectionKind
                        && !(spec.Templates.TryGetValue(cur.Type, out TemplateSpec? owner) && owner.Parameters.ContainsKey(sectionKind) && owner.Sections.All(s => s.Kind != sectionKind)))
                    {
                        int sectionLine = i;
                        (i, SectionNode? read) = Section(cur, owner, lines, i, stmtLine == i ? stmtStart : lines[i].Length - lines[i].TrimStart().Length);
                        AfterSection(read, sectionLine, stmtLine == sectionLine ? stmtEnd : lines[sectionLine].Length, queued);
                        continue;
                    }

                    BodyLine(cur.Parameters, cur.Froms, line, i);
                    continue;
                }

                if (HelperStart().IsMatch(line) && lines[i].Length == lines[i].TrimStart().Length)
                {
                    // a helper, a type alias or a constant of the file: collected here, resolved after the whole file is read (so the order does not matter)
                    int declStart = i, declDepth = Depth(lines[i], 0);
                    StringBuilder declText = new(lines[i]);
                    while (i + 1 < lines.Length && (declDepth > 0 || lines[i + 1].TrimStart().StartsWith("|>", StringComparison.Ordinal)))
                    {
                        i++;
                        declText.Append('\n').Append(lines[i]);
                        declDepth = Depth(lines[i], declDepth);
                    }

                    helperSources.Add((declText.ToString(), declStart));
                    continue;
                }

                // a block on one line: its header, then its settings and its closing brace as the statements of the line
                if (!queuedStatement && OneLine(i, line, queued) is { } single1)
                {
                    if (single1.Header is { } oneHeader)
                    {
                        if (UseWord().IsMatch(oneHeader)) curUse = UseHeader(i, oneHeader);
                        else cur = Header(i, oneHeader);
                    }

                    continue;
                }

                // a block header alone on its line is not split: its own check says that a header takes no ";" (AMP1102)
                bool headerAlone = line.EndsWith('{') && !line.Contains('}', StringComparison.Ordinal);
                if (!queuedStatement && !headerAlone && !SplitLine(i, ref line, queued, null)) continue;
                Match mm;
                // a composition line without its tempo or master-seed: one error that names what is missing, with a fix that adds it; the line is then read
                // with the values of the fix, so the song gets no AMP1001 and keeps its ample version
                if (CompositionLine.Read(line) is null && CompositionLine.Missing(line) is { Count: > 0 } missing)
                {
                    line = MissingSettings(i, line, missing);
                }

                // the settings in the braces may come in any order (CompositionLine)
                if (CompositionLine.Read(line) is { } composition)
                {
                    string rawTempo = composition.Tempo;
                    double tempo = double.Parse(rawTempo, CultureInfo.InvariantCulture);
                    if (tempo < spec.MinTempo || tempo > spec.MaxTempo)
                    {
                        string use = (tempo < spec.MinTempo ? spec.MinTempo : spec.MaxTempo).ToString(CultureInfo.InvariantCulture);
                        Add(i, "AMP1002", Severity.Error, $"Tempo must be between {Fmt(spec.MinTempo)} and {Fmt(spec.MaxTempo)} (found {rawTempo}).", new Opts { Needle = rawTempo, Hint = "Typical songs sit between 60 and 180.", FixLabel = "Use " + use, FixText = use });
                    }

                    string rawSeed = composition.Seed;
                    if (!ulong.TryParse(rawSeed, NumberStyles.None, CultureInfo.InvariantCulture, out ulong seed) || seed > spec.MaxSeed)
                    {
                        Add(i, "AMP1009", Severity.Error, $"The master seed must be a whole number from 0 to {spec.MaxSeed.ToString(CultureInfo.InvariantCulture)} (found {rawSeed}).", new Opts { Needle = rawSeed, Hint = "Use a whole number in the supported unsigned 64-bit range." });
                        seed = 0;
                    }

                    // meter 3/4: how many beats a bar has (numerator 1 to 16 over 2, 4, 8 or 16); the default is 4/4
                    int meterNumerator = 4, meterDenominator = 4;
                    if (composition.MeterTop is not null)
                    {
                        // a number of more than ten digits does not fit an int: it is "not allowed" like any other wrong number (it used to end the parse with an OverflowException)
                        int n = int.TryParse(composition.MeterTop, NumberStyles.None, CultureInfo.InvariantCulture, out int tn) ? tn : int.MaxValue;
                        int d = int.TryParse(composition.MeterBottom, NumberStyles.None, CultureInfo.InvariantCulture, out int td) ? td : int.MaxValue;
                        if (n is < 1 or > 16 || d is not (2 or 4 or 8 or 16))
                        {
                            string meterText = composition.MeterTop + "/" + composition.MeterBottom;
                            Add(
                                i,
                                "AMP1120",
                                Severity.Error,
                                $"The meter {meterText} is not allowed: the top number is 1 to 16 and the bottom number is 2, 4, 8 or 16.",
                                new Opts { Needle = meterText, Hint = "Write for example meter 3/4, 6/8 or 5/4. Without a meter a song is in 4/4." });
                        }
                        else
                        {
                            (meterNumerator, meterDenominator) = (n, d);
                        }
                    }

                    int? ample = null;
                    if (composition.Ample is { } ampleText)
                    {
                        if (!int.TryParse(ampleText, NumberStyles.None, CultureInfo.InvariantCulture, out int stated) || !AmpleVersions.IsKnown(stated))
                        {
                            // a newer version is not offered the current one: that would move the song down without its steps (it is opened with a newer AMPLE)
                            bool newer = int.TryParse(ampleText, NumberStyles.None, CultureInfo.InvariantCulture, out int asked) && asked > AmpleVersions.Current;
                            Opts versionOpts = new()
                            {
                                ColStart = composition.AmpleIndex,
                                ColEnd = composition.AmpleIndex + ampleText.Length,
                                Hint = AmpleVersionHint,
                                FixLabel = newer ? null : "Use " + AmpleVersions.Current,
                                FixText = newer ? null : AmpleVersions.Current.ToString(CultureInfo.InvariantCulture),
                                FixFrom = composition.AmpleIndex,
                                FixNeedle = ampleText,
                            };
                            Add(i, "AMP1119", Severity.Error, AmpleVersionMessage(ampleText), versionOpts);
                        }
                        else
                        {
                            ample = stated;
                        }
                    }
                    // AMP1118 (no version) and AMP1133 (an older version) are added at the end of the parse, with the migration as their fix (VersionOffer)

                    // takes: float (ample 2 on), 16, or float ample-legacy-v0.2.2 (the four float blocks of ample 2, kept in an ample 3 song);
                    // nothing written: 16-bit takes, and from ample 3 float takes everywhere (TakePrecision)
                    int songVersion = ample ?? AmpleVersions.Unstated;
                    bool floatTakes = songVersion >= AmpleVersions.FloatAllFrom, floatAll = floatTakes;
                    if (composition.Takes is { } takesText)
                    {
                        int takesEnd = composition.TakesIndex + takesText.Length;
                        string[] takesWords = takesText.Split([' ', '\t'], StringSplitOptions.RemoveEmptyEntries);
                        Opts takesOpts = new() { ColStart = composition.TakesIndex, ColEnd = takesEnd, Hint = "Write takes float, takes 16, or leave it out." };
                        if (takesWords[0] == "16" && takesWords.Length == 1)
                        {
                            floatTakes = floatAll = false;
                        }
                        else if (takesWords[0] != "float")
                        {
                            Add(i, "AMP1142", Severity.Error, $"takes {takesText} is not a take format: they are float and 16.", takesOpts);
                            floatTakes = floatAll = false;
                        }
                        else if (songVersion < 2)
                        {
                            takesOpts = new() { ColStart = composition.TakesIndex, ColEnd = takesEnd, Hint = "Float takes come with ample 2: change the version, or leave takes float out." };
                            Add(i, "AMP1143", Severity.Error, "takes float needs ample 2 or later.", takesOpts);
                            floatTakes = floatAll = false;
                        }
                        else if (takesWords.Length > 1 && takesWords[1] != AmpleVersions.LegacyFloat)
                        {
                            takesOpts = new() { ColStart = composition.TakesIndex, ColEnd = takesEnd, Hint = "Write takes float " + AmpleVersions.LegacyFloat + ", or takes float." };
                            Add(i, "AMP1155", Severity.Error, $"{takesWords[1]} is not a legacy float word.", takesOpts);
                            floatTakes = floatAll = false;
                        }
                        else
                        {
                            floatTakes = true;
                            floatAll = songVersion >= AmpleVersions.FloatAllFrom && takesWords.Length == 1;
                        }
                    }

                    // the feature switches may also stand in the braces of the composition line: features { plugins on }
                    statedAmple = ample ?? AmpleVersions.Unstated;
                    if (composition.Features is { } inlineFeatures) FeaturesLine(i, inlineFeatures);

                    // strict on: every warning counts as an error (CheckDirectives); strict off goes before a project that says strict
                    bool? strict = null;
                    if (composition.Strict is { } strictText)
                    {
                        if (strictText is "on" or "off")
                        {
                            strict = strictText == "on";
                        }
                        else
                        {
                            const string strictHint = "Write strict on or strict off, or leave it out to follow the project.";
                            Opts strictOpts = new() { ColStart = composition.StrictIndex, ColEnd = composition.StrictIndex + strictText.Length, Hint = strictHint };
                            Add(i, "AMP1144", Severity.Error, $"strict {strictText} is not a value of strict: it is on or off.", strictOpts);
                        }
                    }

                    Project = new ProjectInfo(Unquote(composition.Name), tempo, seed, i, ample, meterNumerator, meterDenominator, floatTakes) { Strict = strict, FloatAll = floatAll };
                    int indent = lines[i].Length - lines[i].TrimStart().Length;
                    timelineOnLine.AddRange(composition.Timeline.Select(t => (i, t with { Index = t.Index + indent })));
                    if (line.StartsWith("project", StringComparison.Ordinal))
                    {
                        // the old word still works (the song builds as it is); the error offers the new one
                        Add(i, "AMP1117", Severity.Error, "\"project\" is the old word for the first line of a song: write \"composition\".", new Opts { Needle = "project", FixLabel = "Use composition", FixNeedle = "project", FixText = "composition", Hint = "Both words are read the same way. \"project\" also names the folder of songs, so the song line is called composition now." });
                    }

                    continue;
                }

                if (ProjectWord().IsMatch(line) && (line.StartsWith("project", StringComparison.Ordinal) || line.StartsWith("composition", StringComparison.Ordinal)))
                {
                    string expected = "Expected: composition \"name\" { " + AmpleVersions.Stated + "  takes float  tempo N  meter N/N  master-seed N }"
                        + " (the settings in any order; ample, takes and meter may be left out, each one only once;"
                        + " a later tempo or meter is written with its bar: tempo 140 at 17  meter 7/8 at 9)";
                    Add(i, "AMP1003", Severity.Error, expected, new Opts());
                    continue;
                }

                if (AmpleVersions.FileLine(line) is { } fileVersion)
                {
                    // a module or component file states its own version on a line of its own (owner, V3 of #2021);
                    // a song states it in its composition line
                    const string fileLineHint = "ample N on a line of its own is for module and component files.";
                    string stated = fileVersion.ToString(CultureInfo.InvariantCulture);
                    if (Project is not null) Add(i, "AMP1100", Severity.Error, "A song states its version in its composition line.", new Opts { Hint = fileLineHint });
                    else if (fileVersion < 1 || fileVersion > AmpleVersions.Current) Add(i, "AMP1119", Severity.Error, AmpleVersionMessage(stated), new Opts());
                    continue;
                }

                if (CheckDirectives.FileStrict(line) is { } strictLine)
                {
                    // a module or component file says strict on a line of its own, as its ample N; a song says it in its composition line
                    if (Project is not null)
                    {
                        Add(i, "AMP1100", Severity.Error, "A song states strict in its composition line.", new Opts { Hint = "strict on a line of its own is for module and component files." });
                    }
                    else if (strictLine.On is null)
                    {
                        Opts valueOpts = new() { Needle = strictLine.Word, Hint = "Write strict on or strict off." };
                        Add(i, "AMP1144", Severity.Error, $"strict {strictLine.Word} is not a value of strict: it is on or off.", valueOpts);
                    }
                    else
                    {
                        FileStrict = strictLine.On;
                    }

                    continue;
                }

                if ((mm = FeaturesPattern().Match(line)).Success)
                {
                    FeaturesLine(i, mm.Groups[1].Value);
                    continue;
                }

                if ((mm = LintPattern().Match(line)).Success)
                {
                    LintLine(i, mm.Groups[1].Value);
                    continue;
                }

                if ((mm = SettingsPattern().Match(line)).Success)
                {
                    SettingsLine = i;
                    SettingsBody(i, mm.Groups[1].Value);
                    continue;
                }

                if (ViewOpen().IsMatch(line))
                {
                    i = ViewBody(i);
                    continue;
                }

                if (TimelineOpen().IsMatch(line))
                {
                    i = TimelineBody(i);
                    continue;
                }

                if ((mm = LayoutPattern().Match(line)).Success)
                {
                    // a position that does not fit an int is left out: the block gets its automatic place (it used to end the parse with an OverflowException)
                    if (int.TryParse(mm.Groups[2].Value, NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture, out int layoutX)
                        && int.TryParse(mm.Groups[3].Value, NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture, out int layoutY))
                    {
                        layout[Unquote(mm.Groups[1].Value)] = (layoutX, layoutY);
                    }

                    continue;
                }

                if (UseWord().IsMatch(line))
                {
                    curUse = UseHeader(i, line);
                    continue;
                }

                bool spans = false;
                ExtraBody(ref i, line, ref spans);
                if (spans) continue;

                if (line.EndsWith('{'))
                {
                    cur = Header(i, line);
                    continue;
                }

                bool extra = false;
                ExtraLine(i, line, ref extra);
                if (extra) continue;

                Add(i, "AMP1100", Severity.Error, "Unexpected text.", new Opts { Hint = "Expected a composition, features, lint or layout line, a comment, or a block header ending with \"{\"." });
            }

            stmtLine = -1;
            if (curUse is not null)
            {
                string raw = lines[curUse.Line];
                diagnostics.Add(new Diagnostic("AMP1101", Severity.Error, curUse.Line + 1, 1, CodePointColumn(raw, raw.Length) + 1, $"Block \"{curUse.Instance}\" is not closed (missing \"}}\").", "Every block opened with { needs a } on its own line.", new Fix("Add the missing \"}\" at the end of the file", "append", "}", 0, 0, 0, false), null));
            }

            if (cur is not null)
            {
                string raw = lines[cur.Line];
                diagnostics.Add(new Diagnostic("AMP1101", Severity.Error, cur.Line + 1, 1, CodePointColumn(raw, raw.Length) + 1, $"Block \"{cur.Name}\" is not closed (missing \"}}\").", "Every block opened with { needs a } on its own line.", new Fix("Add the missing \"}\" at the end of the file", "append", "}", 0, 0, 0, false), null));
            }

            if (Project is null && options.RequireProjectLine)
            {
                string startLine = "Start the file with: composition \"name\" { " + AmpleVersions.Stated + "  tempo 92  master-seed 424242 }";
                Fix insert = new("Insert a composition line", "insert-top", "composition \"song\" { " + AmpleVersions.Stated + "  tempo 92  master-seed 424242 }", 0, 0, 0, false);
                diagnostics.Add(new Diagnostic("AMP1001", Severity.Error, 1, 1, 2, "Missing the composition line.", startLine, insert, null));
            }

            ReadTimeline();
            CompactExpandedNotes();
            NotesOverBars();
            ParameterAliases();
            LegacyView(legacyView);
            Semantic();
            Lint();
            RequiredSongSettings();
            AutotuneMethod();
            if (options.ModelRules)
            {
                TurboGuidance();
            }
        }

        // An expanded notes body is read with the ppq and the meter of the whole clip and song: a ppq line below the body counts too.
        // While the block was read only the lines above the body were known, and ticks were taken as beats (#2187 review).
        private void CompactExpandedNotes()
        {
            foreach ((BlockNode block, Parameter notes, string source) in expandedNotes)
            {
                int at = block.Parameters.FindIndex(p => ReferenceEquals(p, notes));
                if (at < 0) continue;   // a later notes line replaced the body (AMP1109)
                int ppq = block.Parameters.FirstOrDefault(p => p.Name == "ppq") is { } scale
                    && int.TryParse(scale.Value, NumberStyles.None, CultureInfo.InvariantCulture, out int parsedScale) ? parsedScale : StructuredMidiNotes.MicrobeatsPerBeat;
                bool valid = ExpandedMidiNotes.TryCompact(source, ppq, out string compact, ClipBars.Of(Project, block));
                block.Parameters[at] = notes with { Value = valid ? compact : InvalidExpandedNotes };
            }
        }

        // The notes of a clip that end after their bar become tied pieces (ample 4), before anything reads the notes; a text that is not all notes stays as it is
        // and AMP2012 names its first wrong entry.
        private void NotesOverBars()
        {
            foreach (BlockNode block in blocks.Where(b => b.Type == "midi-clip" && AmpleVersions.OfBlock(b, AmpleVersions.Of(Project)) >= OverBarNotes.From))
            {
                int at = block.Parameters.FindIndex(p => p.Name == "notes");
                if (at < 0 || NotePipeline.IsExpression(block.Parameters[at].Value)) continue;
                Parameter notes = block.Parameters[at];
                int ppq = PpqOf(block);
                ClipBars bars = ClipBars.Of(Project, block);
                if (StructuredMidiNotes.TryParse(notes.Value, ppq, out _, bars) || OverBarNotes.Tied(notes.Value, ppq, bars) is not { } tied) continue;
                block.Parameters[at] = notes with { Value = tied, Written = notes.Source, Untied = notes.Value };
            }
        }

        private static int PpqOf(BlockNode clip) => clip.Parameters.FirstOrDefault(p => p.Name == "ppq") is { } scale
            && int.TryParse(scale.Value, NumberStyles.None, CultureInfo.InvariantCulture, out int ticks) ? ticks : StructuredMidiNotes.MicrobeatsPerBeat;

        // The view block (groups, sizes and pins of the canvas): every line is checked, and the song does not depend on it. Returns the index of its closing line.
        // a parameter that reads controls: "cutoff 600 + 3000 * traffic.level"
        /// <summary>Rewrites a parameter written under an accepted extra name (a consistent name such as <c>rate</c>) to the real name, so every later step sees one spelling.</summary>
        private void ParameterAliases()
        {
            foreach (BlockNode b in blocks)
            {
                if (!spec.Templates.TryGetValue(b.Type, out TemplateSpec? t)) continue;
                for (int i = 0; i < b.Parameters.Count; i++)
                {
                    Parameter p = b.Parameters[i];
                    if (t.Parameters.ContainsKey(p.Name)) continue;
                    foreach (TemplateParameterSpec ps in t.ParameterSpecs.Values)
                    {
                        ParameterAlias? a = ps.Aliases?.FirstOrDefault(x => x.Name == p.Name);
                        if (a is null) continue;
                        string value = p.Value;
                        if (a.Convert == "hz-to-period-ms")
                        {
                            string raw = value.Trim().Trim('"');
                            if (raw.EndsWith("Hz", StringComparison.OrdinalIgnoreCase)) raw = raw[..^2].Trim();
                            if (double.TryParse(raw, NumberStyles.Float, CultureInfo.InvariantCulture, out double hz) && hz > 0) value = (1000.0 / hz).ToString("0.###", CultureInfo.InvariantCulture) + " ms";
                        }

                        b.Parameters[i] = p with { Name = ps.Name, Value = value };
                        break;
                    }
                }
            }
        }

        private void CheckControlExpression(BlockNode b, TemplateSpec t, TemplateParameterSpec spec1, Parameter p, List<BlockNode> blocks, HashSet<string> useNames, string[] titles)
        {
            ControlExpression? expression = ControlExpression.TryParse(p.Value, out string? error);
            if (expression is null)
            {
                Add(p.Line, "AMP2251", Severity.Error, $"The value of {p.Name} is not a valid control expression: {error}.", new Opts { Needle = p.Name, Hint = "Numbers with a unit, + - *, brackets and block.output, for example: 600 + 3000 * traffic.level" });
                return;
            }

            if (b.Froms.Any(f => !f.Disabled && f.Input == p.Name))
            {
                Add(p.Line, "AMP2254", Severity.Error, $"{p.Name} has a connection and an expression: a parameter has one source.", new Opts { Needle = p.Name, Hint = "Remove the from line or write the value without a control." });
            }

            foreach (string unit in expression.Units.Distinct())
            {
                if (spec1.Unit is not null && unit != spec1.Unit)
                {
                    Add(p.Line, "AMP2253", Severity.Error, $"Wrong unit: {p.Name} is in {spec1.Unit} but the expression has {unit}.", new Opts { Needle = unit, Hint = "Use numbers in the unit of the parameter." });
                }
            }

            foreach (ControlExpression.Reference r in expression.References)
            {
                if (useNames.Contains(r.Block)) continue;
                BlockNode? src = blocks.FirstOrDefault(x => x.Name == r.Block && !x.Skipped);
                if (src is null)
                {
                    string? near = Nearest(r.Block, titles);
                    Add(p.Line, "AMP2004", Severity.Error, $"There is no block named \"{r.Block}\".", new Opts { Needle = r.Block, Hint = near is null ? string.Empty : DidYou(near) });
                    continue;
                }

                if (ReferenceEquals(src, b))
                {
                    Add(p.Line, "AMP2009", Severity.Error, "A block cannot read from itself.", new Opts { Needle = r.Block });
                    continue;
                }

                IReadOnlyList<PortSpec> outs = Ports(src).Outputs;
                int oi = IndexOf(outs, r.Output);
                if (oi < 0)
                {
                    string? near = Nearest(r.Output, outs.Where(o => ControlTypes.Is(o.Type)).Select(o => o.Name));
                    Add(p.Line, "AMP2005", Severity.Error, $"Block \"{r.Block}\" has no output \"{r.Output}\".", new Opts { Needle = r.Output, Hint = near is null ? string.Empty : DidYou(near) });
                    continue;
                }

                string type = ControlTypes.ResolveOutput(src, outs[oi].Type);
                if (!ControlTypes.Is(type))
                {
                    Add(p.Line, "AMP2252", Severity.Error, $"{r.Block}.{r.Output} is {type}, not a control: only a control can steer a parameter.", new Opts { Needle = r.Output, Hint = "Use a follow, curve or map block and read its level." });
                    continue;
                }

                string? unitOfType = ControlTypes.UnitOf(type);
                if (unitOfType is not null && spec1.Unit is not null && unitOfType != spec1.Unit)
                {
                    Add(p.Line, "AMP2253", Severity.Error, $"Wrong unit: {r.Block}.{r.Output} is in {unitOfType} but {p.Name} is in {spec1.Unit}.", new Opts { Needle = r.Output, Hint = "Convert it with a map block." });
                    continue;
                }

                b.ControlRefs.Add(new ControlRef(r.Block, r.Output, p.Name, p.Line));
            }
        }

        // the control an expression reads (block.output of a curve, map, follow or drums block), or null when the value is something else
        private static string? ReadsControl(string value, List<BlockNode> blocks)
        {
            string text = ControlExpression.Bare(value);
            if (!ControlExpression.LooksLike(text) || ControlExpression.TryParse(text, out _) is not { } expression) return null;
            return expression.References.Where(r => blocks.Any(x => x.Name == r.Block && !x.Skipped)).Select(r => $"{r.Block}.{r.Output}").FirstOrDefault();
        }

        private static string AmpleVersionMessage(string stated) => int.TryParse(stated, NumberStyles.None, CultureInfo.InvariantCulture, out int n) && n > AmpleVersions.Current
            ? $"This song asks for AMPLE {stated}, but this AMPLE only knows versions up to {AmpleVersions.Current}: open it with a newer AMPLE."
            : $"AMPLE {stated} is not a version this AMPLE knows (it reads {AmpleVersions.Oldest} to {AmpleVersions.Current}).";

        private const string AmpleVersionHint = "The version is a whole number; a song that leaves it out is read as AMPLE 1.";

        // The sections of the view block must stay inside bars 1 to 256, have a length and not overlap; two with one name is only a warning.
        private void CheckSections(List<(int Line, string Name, int At, int Length)> sections)
        {
            foreach ((int line, string name, int at, int length) in sections)
            {
                if (at < 1 || length < 1 || at + length - 1 > ViewBlock.LastBar)
                {
                    Add(line, "AMP1121", Severity.Error, $"The section \"{name}\" is outside the bars 1 to {ViewBlock.LastBar}.", new Opts { Hint = "A section starts at bar 1 or later, lasts at least one bar and ends by bar 256." });
                }
            }

            for (int a = 0; a < sections.Count; a++)
            {
                for (int b = a + 1; b < sections.Count; b++)
                {
                    (int Line, string Name, int At, int Length) x = sections[a], y = sections[b];
                    if (x.Length >= 1 && y.Length >= 1 && x.At < y.At + y.Length && y.At < x.At + x.Length)
                    {
                        Add(y.Line, "AMP1122", Severity.Error, $"The sections \"{x.Name}\" and \"{y.Name}\" overlap.", new Opts { Hint = "Sections are stretches of bars one after the other; shorten one or move it." });
                    }
                }

                if (sections.Take(a).Any(s => s.Name == sections[a].Name))
                {
                    Add(sections[a].Line, "AMP1123", Severity.Warning, $"Two sections are called \"{sections[a].Name}\".", new Opts { Hint = "Give each section its own name." });
                }
            }
        }

        // the later tempos and meters as written: on the composition line, and in a timeline block
        private readonly List<(int Line, CompositionLine.TimelineText Text)> timelineOnLine = [];
        private readonly List<(int Line, CompositionLine.TimelineText Text)> timelineInBlock = [];
        private (int Open, int Close)? timelineBlock;

        // the body of timeline { }: one tempo or meter per line; returns the line of its closing brace
        private int TimelineBody(int open)
        {
            bool second = timelineBlock is not null;
            if (second)
            {
                const string one = "Put every later tempo and meter in one timeline block, right under the composition line.";
                Add(open, "AMP7131", Severity.Error, "This song has two timeline blocks.", new Opts { Hint = one });
            }

            for (int i = open + 1; i < lines.Length; i++)
            {
                string line = Comments.WithoutTrailing(lines[i]);
                string text = line.Trim();
                if (text.Length == 0) continue;
                if (text == "}")
                {
                    if (!second) timelineBlock = (open, i);
                    return i;
                }

                if (CompositionLine.ReadEntry(line.TrimEnd()) is { } entry)
                {
                    if (!second) timelineInBlock.Add((i, entry));
                    continue;
                }

                const string how = "Write one entry on a line: tempo 140 at 17, tempo 90 at 33 over 4 or meter 7/8 at 9.";
                Add(i, "AMP7130", Severity.Error, "This line does not belong in the timeline block.", new Opts { Hint = how });
            }

            string raw = lines[open];
            const string message = "The timeline block is not closed (missing \"}\").", close = "Every block opened with { needs a } on its own line.";
            diagnostics.Add(new Diagnostic("AMP1101", Severity.Error, open + 1, 1, CodePointColumn(raw, raw.Length) + 1, message, close, null, null));
            return lines.Length - 1;
        }

        // the later tempos and meters go to the composition line of the song, checked (SongTimeline)
        private void ReadTimeline()
        {
            if (Project is null) return;
            List<(int Line, CompositionLine.TimelineText Text)> written = timelineOnLine;
            if (timelineOnLine.Count == 0)
            {
                written = timelineInBlock;
            }
            else if (timelineBlock is { } both)
            {
                const string one = "Keep them on the composition line or in the timeline block, not in both.";
                Add(both.Open, "AMP7131", Severity.Error, "The composition line has later tempos or meters too.", new Opts { Hint = one });
            }

            List<TimelineProblem> problems = [];
            SongTimeline? timeline = SongTimeline.Read(written, Project, spec.MinTempo, spec.MaxTempo, problems);
            (int Open, int Close)? block = timelineOnLine.Count == 0 ? timelineBlock : null;

            // a block without an entry is kept too: the editors write into it
            if (timeline is not null || block is not null) Project = Project with { Timeline = new SongTimeline(timeline?.Entries ?? []) { Block = block } };

            foreach (TimelineProblem p in problems)
            {
                Add(p.Line, p.Code, Severity.Error, p.Message, new Opts { ColStart = p.Column, ColEnd = p.Column + p.Length, Hint = p.Hint });
            }
        }

        private int ViewBody(int open)
        {
            bool inGroup = false;
            List<(int Line, string Name, int At, int Length)> sections = [];
            for (int i = open + 1; i < lines.Length; i++)
            {
                string line = lines[i].Trim();
                if (line.Length == 0 || line[0] == '#')
                {
                    continue;
                }

                if (line == "}")
                {
                    if (!inGroup)
                    {
                        CheckSections(sections);
                        return i;
                    }

                    inGroup = false;
                    continue;
                }

                if (!inGroup && ViewBlock.TryParseSection(line, out string sectionName, out int sectionAt, out int sectionLength))
                {
                    sections.Add((i, sectionName, sectionAt, sectionLength));
                }

                (bool opens, string error) = ViewBlock.CheckLine(line, inGroup);
                if (error.Length > 0)
                {
                    Add(i, "AMP1114", Severity.Error, "This line does not belong in the view block.", new Opts { Hint = error });
                }

                inGroup |= opens;
            }

            string raw = lines[open];
            diagnostics.Add(new Diagnostic("AMP1101", Severity.Error, open + 1, 1, CodePointColumn(raw, raw.Length) + 1, "The view block is not closed (missing \"}\").", "Every block opened with { needs a } on its own line.", new Fix("Add the missing \"}\" at the end of the file", "append", "}", 0, 0, 0, false), null));
            return lines.Length - 1;
        }

        // The old comment lines that kept the view: one hint per run of them, with a fix that turns the run into a view block.
        private void LegacyView(List<int> legacy)
        {
            for (int k = 0; k < legacy.Count;)
            {
                int first = legacy[k], last = first;
                for (k++; k < legacy.Count && lines.Skip(last + 1).Take(legacy[k] - last - 1).All(l => l.Trim().Length == 0); k++)
                {
                    last = legacy[k];
                }

                string firstRaw = lines[first], lastRaw = lines[last];
                Fix fix = new("Upgrade the view lines to a view { } block", "replace", ViewBlock.Upgrade(lines.Skip(first).Take(last - first + 1).Where(l => l.Trim().Length > 0)), first + 1, 1, CodePointColumn(lastRaw, lastRaw.Length) + 1, false, last + 1);
                diagnostics.Add(new Diagnostic("AMP1113", Severity.Info, first + 1, 1, CodePointColumn(firstRaw, firstRaw.Length) + 1, "The view of the canvas is kept in comment lines.", "Upgrade them to a view { } block, which is checked like the rest of the song.", fix, null));
            }
        }

        // A turbo model is distilled for CFG 1; the ACE-Step plugin refuses another value at build time, so the editor says so at the line and offers to set it.
        // Same rule as web/lib/ace-generation.mjs aceFamily: the file name wins (family followed by - . _ or the end); without a file the synthModel counts (xl- ignored); anything else is "unknown", and unknown is free.
        internal static string AceFamily(IReadOnlyDictionary<string, string> settings)
        {
            string file = settings.GetValueOrDefault("acestep.synthModelFile", string.Empty).Replace("\"", string.Empty, StringComparison.Ordinal);
            if (file.Length > 0)
            {
                System.Text.RegularExpressions.Match m = System.Text.RegularExpressions.Regex.Match(file, "(?:^|[-._])(sft|base|turbo)(?:[-._]|$)", System.Text.RegularExpressions.RegexOptions.IgnoreCase | System.Text.RegularExpressions.RegexOptions.CultureInvariant);
                return m.Success ? m.Groups[1].Value.ToLowerInvariant() : "unknown";
            }

            string kind = settings.GetValueOrDefault("acestep.synthModel", string.Empty).Replace("\"", string.Empty, StringComparison.Ordinal).Trim().ToLowerInvariant();
            if (kind.StartsWith("xl-", StringComparison.Ordinal))
            {
                kind = kind[3..];
            }

            return kind is "sft" or "base" or "turbo" ? kind : "unknown";
        }

        // The model a block names in its engine parameter (route:model) wins over the settings of the song, like at build time: a family replaces a model file of the song.
        private static IReadOnlyDictionary<string, string> WithEngineModel(IReadOnlyDictionary<string, string> settings, BlockNode block)
        {
            string engine = block.Parameters.FirstOrDefault(p => p.Name == "engine")?.Value.Trim().Trim('"').Trim() ?? string.Empty;
            int colon = engine.IndexOf(':', StringComparison.Ordinal);
            string model = colon < 0 ? string.Empty : engine[(colon + 1)..].Trim();
            if (model.Length == 0)
            {
                return settings;
            }

            Dictionary<string, string> merged = new(settings, StringComparer.Ordinal);
            if (model.EndsWith(".gguf", StringComparison.OrdinalIgnoreCase))
            {
                merged["acestep.synthModelFile"] = model;
            }
            else
            {
                merged["acestep.synthModel"] = model;
                merged.Remove("acestep.synthModelFile");
            }

            return merged;
        }

        private void TurboGuidance()
        {
            foreach (BlockNode block in blocks.Where(b => !b.Skipped && spec.Templates.TryGetValue(b.Type, out TemplateSpec? t) && t.Plugin == "acestep"))
            {
                Parameter? guidance = block.Parameters.FirstOrDefault(p => p.Name == "guidance");
                if (AceFamily(WithEngineModel(settings, block)) != "turbo")
                {
                    continue;
                }

                if (guidance is null || !double.TryParse(guidance.Value.Trim(), NumberStyles.Float, CultureInfo.InvariantCulture, out double value) || value == 1)
                {
                    continue;
                }

                string text = lines[guidance.Line], token = guidance.Value.Trim();
                int indent = text.Length - text.TrimStart().Length;
                int start = CodePointColumn(text, indent) + 1, end = CodePointColumn(text, text.Length) + 1;
                int nameAt = text.IndexOf("guidance", indent, StringComparison.Ordinal);
                int valueAt = nameAt >= 0 && token.Length > 0 ? text.IndexOf(token, nameAt + "guidance".Length, StringComparison.Ordinal) : -1;
                Fix? fix = valueAt < 0
                    ? null
                    : new Fix("Set guidance to 1 (what a turbo model uses)", "replace", "1", guidance.Line + 1, CodePointColumn(text, valueAt) + 1, CodePointColumn(text, valueAt + token.Length) + 1, false);
                diagnostics.Add(new Diagnostic("AMP2014", Severity.Error, guidance.Line + 1, start, end, $"A turbo model works with CFG 1 only, and this block asks for {token}: the build would refuse it.", "Use the quick fix, or choose a Base or SFT model in the settings of this song.", fix, null));
            }
        }

        // an autotune block says which method it uses (the sound depends on it a lot): a block without it gets an error with a quick fix that writes the spectral method
        private void AutotuneMethod()
        {
            foreach (BlockNode b in blocks.Where(b => !b.Skipped && b.Type == "autotune" && b.Parameters.All(p => p.Name != "method")))
            {
                string header = lines[b.Line];
                Fix? fix = header.TrimEnd().EndsWith('{') ? new Fix("Add method spectral", "replace", "  method spectral\n", b.Line + 2, 1, 1, false) : null;
                diagnostics.Add(new Diagnostic("AMP2016", Severity.Error, b.Line + 1, 1, CodePointColumn(header, header.Length) + 1, $"The autotune block \"{b.Name}\" does not say its method: write method spectral (keeps the colour of the voice, the default) or method psola.", "Use the quick fix: it writes method spectral.", fix, null));
            }
        }

        private void RequiredSongSettings()
        {
            foreach ((string plugin, IReadOnlyDictionary<string, string> needs) in options.SongRequirements)
            {
                BlockNode? first = blocks.FirstOrDefault(b => !b.Skipped && spec.Templates.TryGetValue(b.Type, out TemplateSpec? t) && t.Plugin == plugin);
                List<KeyValuePair<string, string>> missing = [.. needs.Where(n => !settings.ContainsKey(plugin + "." + n.Key))];
                if (first is null || missing.Count == 0)
                {
                    return;
                }

                Dictionary<string, string> all = new(settings, StringComparer.Ordinal);
                foreach (KeyValuePair<string, string> m in missing)
                {
                    all[plugin + "." + m.Key] = m.Value;
                }

                string text = "settings { " + string.Join("  ", all.OrderBy(p => p.Key, StringComparer.Ordinal).Select(p => p.Key + " " + Edits.Quote(p.Value))) + " }";
                string names = string.Join(", ", missing.Select(m => plugin + "." + m.Key));
                Fix fix;
                if (SettingsLine >= 0)
                {
                    fix = new Fix($"Add {names} (the project default)", "replace", text, SettingsLine + 1, 1, CodePointColumn(lines[SettingsLine], lines[SettingsLine].Length) + 1, false);
                }
                else
                {
                    fix = new Fix($"Add {names} (the project default)", "replace", text + "\n", (Project?.Line ?? -1) + 2, 1, 1, false);
                }

                string header = lines[first.Line];
                diagnostics.Add(new Diagnostic("AMP2013", Severity.Warning, first.Line + 1, 1, CodePointColumn(header, header.Length) + 1, $"This song uses the {plugin} plugin but does not state {names}: every song says it itself (the project value is only the default for new songs).", "Use the quick fix, or choose it in the plugin settings of this song. A song without it fails to build with AMP5370.", fix, null));
                return;
            }
        }

        private static string Fmt(double d) => d.ToString("0.##########", CultureInfo.InvariantCulture);

        private void FeaturesLine(int i, string inner)
        {
            IReadOnlyList<string> tk = TokenizePairs(inner);
            for (int k = 0; k < tk.Count; k += 2)
            {
                string key = tk[k];
                string? val = k + 1 < tk.Count ? tk[k + 1] : null;
                if (key == "assist")
                {
                    if (val is null || !AssistLevels.Contains(val))
                    {
                        string? near = val is null ? null : Nearest(val, AssistLevels);
                        Add(i, "AMP1006", Severity.Error, $"assist must be off, diff, button or auto (found \"{val}\").", new Opts { Needle = val, FixLabel = near is null ? null : $"Replace with \"{near}\"", FixText = near });
                    }
                    else
                    {
                        Assist = val;
                    }
                }
                else if (!spec.Modules.Contains(key))
                {
                    string? near = Nearest(key, spec.Modules);
                    // from ample 3 an unknown feature switch is a warning (for now): it may come from a newer AMPLE and the song still builds
                    Severity unknownSeverity = statedAmple >= 3 ? Severity.Warning : Severity.Error;
                    Opts unknownOpts = new()
                    {
                        Needle = key,
                        Hint = DidYou(near) + "  Modules: " + string.Join(", ", spec.Modules),
                        FixLabel = near is null ? null : $"Replace with \"{near}\"",
                        FixText = near,
                    };
                    Add(i, "AMP1004", unknownSeverity, $"Unknown module \"{key}\".", unknownOpts);
                }
                else if (val is not ("on" or "off"))
                {
                    Add(i, "AMP1005", Severity.Error, $"Module \"{key}\" must be on or off.", new Opts { Needle = val ?? key });
                }
                else
                {
                    features[key] = val == "on";
                }
            }
        }

        private void SettingsBody(int i, string inner)
        {
            IReadOnlyList<string> tk = TokenizePairs(inner);
            for (int k = 0; k < tk.Count; k += 2)
            {
                if (!SettingKey().IsMatch(tk[k]) || k + 1 >= tk.Count)
                {
                    Add(i, "AMP1112", Severity.Error, "Expected pairs like: settings { acestep.synthModel sft }", new Opts { Needle = tk[k], Hint = "A setting is <plugin>.<name> followed by its value; text with spaces goes in quotes." });
                    continue;
                }

                settings[tk[k]] = Unquote(tk[k + 1]);
                settingLines[tk[k]] = i + 1;
                CheckObservationOption(i, tk[k], Unquote(tk[k + 1]));
                if (tk[k].StartsWith("pulse.", StringComparison.Ordinal) && PulseOptions.SongProblem(tk[k]["pulse.".Length..], Unquote(tk[k + 1])) is { } wrong)
                    Add(i, "AMP1112", Severity.Error, wrong, new Opts { Needle = tk[k] });
                if (tk[k].StartsWith("capabilities.", StringComparison.Ordinal)) capabilityEntries.Add((tk[k]["capabilities.".Length..], Unquote(tk[k + 1]), i));
            }
        }

        /// <summary>The options of logging and assertions: valid values, and not before the feature that reads them is on (a setting that is never read would be ignored silently).</summary>
        private void CheckObservationOption(int i, string key, string value)
        {
            bool logging = key.StartsWith("logging.", StringComparison.Ordinal), assertions = key == "diagnostics.assertions";
            if (!logging && !assertions && !key.StartsWith("diagnostics.", StringComparison.Ordinal)) return;
            if (!SyntaxGate.Supports(assertions ? SyntaxFeatures.Assert : SyntaxFeatures.Observe))
            {
                Add(i, "AMP6020", Severity.Error, $"{key} is not supported yet in this AMPLE version.", new Opts { Needle = key });
                return;
            }

            if (ObservationConfig.Validate(key, value) is { } problem)
                Add(i, "AMP6030", Severity.Error, problem, new Opts { Needle = key, Hint = "The options: " + string.Join(", ", ObservationConfig.Defaults.Keys) + "." });
        }

        private void LintLine(int i, string inner)
        {
            IReadOnlyList<string> tk = TokenizePairs(inner);
            for (int k = 0; k < tk.Count; k += 2)
            {
                string code = tk[k];
                string? level = k + 1 < tk.Count ? tk[k + 1] : null;
                if (!spec.LintRules.ContainsKey(code))
                {
                    string? near = Nearest(code, spec.LintRules.Keys);
                    Add(i, "AMP1007", Severity.Error, $"Unknown lint rule \"{code}\".", new Opts { Needle = code, Hint = DidYou(near), FixLabel = near is null ? null : $"Replace with \"{near}\"", FixText = near });
                }
                else if (level is null || !LintLevels.Contains(level))
                {
                    string? near = level is null ? null : Nearest(level, LintLevels);
                    Add(i, "AMP1008", Severity.Error, "Level must be off, info, warning or error.", new Opts { Needle = level ?? code, FixLabel = near is null ? null : $"Replace with \"{near}\"", FixText = near });
                }
                else
                {
                    lintOverrides[code] = level;
                }
            }
        }

        private BlockNode Header(int i, string line)
        {
            IReadOnlyList<string> tk = Tokenize(line[..^1].Trim());
            if (tk.Count < 2)
            {
                Add(i, "AMP1102", Severity.Error, "Expected a block header: <type> <name> [pinned@<version>] [at ...] {", new Opts { Hint = "For example: drums beats at 1 for 16 {" });
                return new BlockNode { Name = "?", RawName = "?", Line = i, Skipped = true };
            }

            BlockNode b = new() { Type = spec.TypeOf(tk[0]), Name = Unquote(tk[1]), RawName = tk[1], Line = i };   // another name of a type is read as the type
            if (tk.FirstOrDefault(t => !t.StartsWith('"') && t.Contains(';')) is { } semicolon)
                Add(i, "AMP1102", Severity.Error, "A block header takes no \";\".", new Opts { Needle = semicolon });
            if (!spec.Templates.ContainsKey(b.Type))
            {
                // a version stands behind the name of the block, not behind its type
                int at = b.Type.IndexOf('@', StringComparison.Ordinal);
                string? known = at > 0 && spec.Templates.ContainsKey(b.Type[..at]) ? b.Type[..at] : null;
                string? near = known is null ? Nearest(b.Type, spec.Templates.Keys) : null;
                string hint = known is null
                    ? DidYou(near) + "  Types: " + string.Join(", ", spec.Templates.Keys)
                    : $"The version comes after the name: {known} {b.RawName} pinned{b.Type[at..]}";
                Add(i, "AMP2001", Severity.Error, $"Unknown block type \"{b.Type}\".",
                    new Opts { Needle = b.Type, Hint = hint, FixLabel = near is null ? null : $"Replace with \"{near}\"", FixText = near });
            }

            // v1: <type> <name> [pinned@<version>] [at ...] [flags] [freeze ...] {; the class comes from the definition of the block.
            // The pre-release form <type> <name> <class>@<version> is still read (lint L011 names it, ample migrate converts it).
            bool component = spec.Templates.TryGetValue(b.Type, out TemplateSpec? headerTemplate) && headerTemplate.Component;
            int k = 2;
            Match cv = tk.Count > 2 ? (component ? ComponentClassVersionPattern() : ClassVersionPattern()).Match(tk[2]) : Match.Empty;
            if (cv.Success)
            {
                k = 3;
                b.Class = cv.Groups[1].Value;
                b.Version = cv.Groups[2].Value;
                if (b.Class != "pinned")
                {
                    preReleaseHeaders[i] = tk[2];
                }
            }
            else if (tk.Count > 2 && tk[2].Contains('@', StringComparison.Ordinal))
            {
                k = 3;
                Add(i, "AMP1103", Severity.Error, "Expected pinned@<version>, for example pinned@1.2.", new Opts { Needle = tk[2], Hint = "Only a pinned block states a version (major.minor); any other block follows its definition." });
            }
            else
            {
                b.Class = headerTemplate?.Class == "live" ? "live" : "stable";
                b.Version = component ? string.Empty : headerTemplate?.Version ?? string.Empty;
            }

            if (k < tk.Count && tk[k] == "at")
            {
                k++;
                while (true)
                {
                    string atText = k < tk.Count ? tk[k] : string.Empty;
                    string kw = k + 1 < tk.Count ? tk[k + 1] : string.Empty;
                    string lenText = k + 2 < tk.Count ? tk[k + 2] : string.Empty;
                    int len = 1;
                    bool autoLength = lenText == "auto";
                    if (!int.TryParse(atText, NumberStyles.None, CultureInfo.InvariantCulture, out int at) || kw != "for" || (!autoLength && !int.TryParse(lenText, NumberStyles.None, CultureInfo.InvariantCulture, out len)))
                    {
                        Add(i, "AMP1104", Severity.Error, "Expected: at <bar> for <bars> [as <name>] (several, separated by commas).", new Opts { Needle = atText.Length > 0 ? atText : "at", Hint = "For example: at 1 for 8 as verse, 9 for 8 as chorus" + (atText.Contains('.', StringComparison.Ordinal) || lenText.Contains('.', StringComparison.Ordinal) ? ". A placement is in whole bars: to start a sound seconds or beats later use a shift block, to leave pauses between clips a join block (or [pause 800 ms] in voice-clone text)." : string.Empty) });
                        break;
                    }

                    if (at < 1)
                    {
                        Add(i, "AMP1106", Severity.Error, "A bar number starts at 1.", new Opts { Needle = atText });
                    }

                    if (len < 1)
                    {
                        Add(i, "AMP1106", Severity.Error, "A length is at least 1 bar.", new Opts { Needle = lenText });
                    }

                    if (at + len > spec.MaxBar + 1)
                    {
                        string shorter = (spec.MaxBar + 1 - at).ToString(CultureInfo.InvariantCulture);
                        bool canShorten = at >= 1 && at <= spec.MaxBar;
                        Add(i, "AMP5002", Severity.Warning, $"This part reaches past bar {spec.MaxBar}.", canShorten ? new Opts { Needle = lenText, FixLabel = $"Shorten to {shorter} bar(s)", FixNeedle = lenText, FixText = shorter } : new Opts { Needle = lenText });
                    }

                    k += 3;
                    string name = string.Empty;
                    if (k < tk.Count && tk[k] == "as")
                    {
                        name = k + 1 < tk.Count ? Unquote(tk[k + 1]) : string.Empty;
                        k += 2;
                    }

                    b.Parts.Add(new Part(at, len, name) { Auto = autoLength });
                    if (k < tk.Count && tk[k] == ",")
                    {
                        k++;
                        continue;
                    }

                    break;
                }
            }

            while (k < tk.Count)
            {
                if (tk[k] == "freeze")
                {
                    string? level = k + 1 < tk.Count ? tk[k + 1] : null;
                    if (level is not ("seeds" or "plan"))
                    {
                        string? near = level is null ? null : Nearest(level, ["seeds", "plan"]);
                        Add(i, "AMP1105", Severity.Error, "freeze must be followed by seeds or plan.", new Opts { Needle = "freeze", Hint = "seeds fixes both seeds; plan stores the melody codes too. The rendered take is frozen with the word bake.", FixLabel = near is null ? null : $"Replace with \"{near}\"", FixText = near });
                    }
                    else
                    {
                        b.Freeze = level;
                    }

                    k += 2;
                    continue;
                }

                if (HeaderFlags.Contains(tk[k]))
                {
                    b.Flags.Add(tk[k]);
                }
                else
                {
                    string? near = Nearest(tk[k], HeaderFlags);
                    Add(i, "AMP1105", Severity.Error, $"Unknown word \"{tk[k]}\" in the block header.", new Opts { Needle = tk[k], Hint = "After the placement only bake, lock, refresh and disabled are allowed." + (near is null ? string.Empty : $"  Did you mean \"{near}\"?"), FixLabel = near is null ? null : $"Replace with \"{near}\"", FixText = near });
                }

                k++;
            }

            if (options.BlockVersions is { } versions && versions.TryGetValue(b.Name, out int own)) b.AmpleVersion = own;   // written in a module or component file
            if (SongVersion >= DefaultKeyword.From && DefaultKeyword.IsName(b.Name))
            {
                Add(i, "AMP1141", Severity.Error, "\"default\" is a reserved word and cannot name a block.",
                    new Opts { Needle = b.RawName, Hint = $"Give the block another name; \"Migrate to ample {AmpleVersions.Current}\" writes default-1 and follows every line that reads it." });
            }

            blocks.Add(b);
            return b;
        }

        private UseNode? UseHeader(int i, string line)
        {
            IReadOnlyList<string> tk = Tokenize(line.EndsWith('{') ? line[..^1].Trim() : line);
            Match module = tk.Count == 4 ? UseModulePattern().Match(tk[1]) : Match.Empty;
            if (!line.EndsWith('{') || tk.Count != 4 || tk[2] != "as" || !module.Success)
            {
                Add(i, "AMP1110", Severity.Error, "Expected: use <module>[@version] as <name> {", new Opts { Hint = "For example: use drum-groove@1.0 as intro {" });
                return line.EndsWith('{') ? new UseNode { Module = tk.Count > 1 ? Unquote(tk[1]) : string.Empty, Instance = "?", RawInstance = "?", Line = i } : null;
            }

            UseNode u = new() { Module = Unquote(module.Groups[1].Value), Version = module.Groups[2].Value, Instance = Unquote(tk[3]), RawInstance = tk[3], Line = i };
            uses.Add(u);
            return u;
        }

        private static readonly Regex ObservationDirectivePattern = new("^((?:logging|diagnostics)\\.[A-Za-z][A-Za-z0-9-]*)\\s+(\\S.*)$", RegexOptions.None, TimeSpan.FromSeconds(1));

        /// <summary>An option of observation on a component instance: validated, kept apart from the parameters (plan D22), and not before its feature is on.</summary>
        private void Directive(BlockNode block, string key, string value, int i)
        {
            if (!SyntaxGate.Supports(key == "diagnostics.assertions" ? SyntaxFeatures.Assert : SyntaxFeatures.Observe))
            {
                Add(i, "AMP6020", Severity.Error, $"{key} is not supported yet in this AMPLE version.", new Opts { Needle = key });
                return;
            }

            if (!spec.Templates.TryGetValue(block.Type, out TemplateSpec? template) || !template.Component)
            {
                Add(i, "AMP6032", Severity.Error, $"{key} belongs to an instance of a component: {block.Type} is not one.", new Opts { Needle = key });
                return;
            }

            if (ObservationConfig.Validate(key, value) is { } problem) Add(i, "AMP6030", Severity.Error, problem, new Opts
            {
                Needle = key,
                Hint = "The options: " + string.Join(", ", ObservationConfig.Defaults.Keys) + "."
            });
            else block.Directives.Add(new BlockDirective(key, value.Trim('\"'), i + 1));
        }

        // the paths of the sections of the block that is read, and how many it has of a kind
        private readonly HashSet<string> sectionPaths = new(StringComparer.Ordinal);
        private readonly Dictionary<string, int> sectionKinds = new(StringComparer.Ordinal);
        private BlockNode? sectionsOf;

        // reads one section of a block and checks it against the template; gives the line where it ends
        private (int End, SectionNode Section) Section(BlockNode block, TemplateSpec? owner, string[] lines, int i, int column)
        {
            List<SectionProblem> problems = [];
            (SectionNode section, int end) = Sections.Read(lines, i, column, problems);
            if (SongVersion >= Statements.BraceEndsFrom)
            {
                if (owner is not null) DefaultKeyword.Resolve(section, owner.Sections);   // before the quotes come off: "default" is the plain word
                Statements.Unquote(section);
                foreach (SectionNode named in section.All().Prepend(section).Where(s => DefaultKeyword.IsName(s.Label)))
                {
                    Add(named.Line, "AMP1141", Severity.Error, $"\"default\" is a reserved word and cannot name a section ({named.Kind}).",
                        new Opts { Needle = named.Label, Hint = $"Give the section another name; \"Migrate to ample {AmpleVersions.Current}\" writes default-1." });
                }
            }
            if (owner is null) return (end, section);   // an unknown block type is reported elsewhere
            ExtendSections(block, ref owner);
            if (owner.Sections.Count == 0 || !Sections.VersionTakes(block.Version, owner.SectionsSince))
            {
                string why = owner.Sections.Count == 0
                    ? $"A {block.Type} block takes no sections"
                    : $"A {block.Type} block takes sections since version {owner.SectionsSince}, and this one is pinned to {block.Version}";
                const string fix = "Remove the section, or use a version of the block that takes it.";
                Add(i, "AMP1124", Severity.Error, $"{why}: \"{section.Kind}\" cannot be written here.", new Opts { Needle = section.Kind, Hint = fix });
                return (end, section);
            }

            if (!SyntaxGate.Supports(SyntaxFeatures.Sections))
            {
                Add(i, "AMP6020", Severity.Error, "Sections inside a block are not supported yet in this AMPLE version.", new Opts { Needle = section.Kind });
                return (end, section);
            }

            NoteExperimental(i, section.Kind, "Sections inside a block");

            Sections.Check([section], owner.Sections, problems);
            SectionNumbers((block.AmpleVersion ?? SongVersion) >= 2, section, owner.Sections);
            if (block.Type == "tracker") TrackerSectionNumber(block, section);
            if (!ReferenceEquals(sectionsOf, block))
            {
                sectionsOf = block;
                sectionPaths.Clear();
                sectionKinds.Clear();
            }

            if (!sectionPaths.Add(section.Path) && block.Type != "tracker") problems.Add(new SectionProblem(section.Line, section.Column, "duplicate", $"the section {section.Path} is written twice"));
            foreach (SectionProblem p in problems)
            {
                if (p.Id == "missing-value" && p.Message.StartsWith("the option self of ", StringComparison.Ordinal) && p.Message.Contains("choke", StringComparison.Ordinal))
                {
                    // choke { self } is the one flag written without its value: the fix writes "self on"
                    int after = CodePointColumn(lines[p.Line], p.Column + "self".Length) + 1;
                    Add(p.Line, "AMP1128", Severity.Error, "A choke needs \"self on\" or \"self off\"; \"self\" alone has no value.",
                        new Opts { Hint = "Write choke { self on }.", Explicit = new Fix("Write \"self on\"", "replace", " on", p.Line + 1, after, after, false) });
                    continue;
                }

                const string shape = "A section is kind, an optional name or number and { options }, on one line or over several.";
                Add(p.Line, "AMP1125", Severity.Error, $"This section cannot be read: {p.Message}.", new Opts { Hint = shape });
            }

            block.Sections.Add(section);
            int place = sectionKinds[section.Kind] = sectionKinds.GetValueOrDefault(section.Kind) + 1;
            foreach ((SectionNode node, string message) in Sections.OverLimits(section, place, owner.Sections, options.ProjectLimits, block.Name))
            {
                Add(node.Line, "AMP1126", Severity.Error, $"Over a limit of the project: {message}.", new Opts { Needle = node.Kind });
            }

            return (end, section);
        }

        // the statement being read when a line holds more than one (stmtLine is -1 otherwise): diagnostics and values point into it
        private int stmtLine = -1;
        private int stmtStart;
        private int stmtEnd;

        private int SongVersion => Project?.Ample ?? AmpleVersions.Unstated;

        // the template of the block whose body is read (null in a use body): what the keyword default reads as
        private TemplateSpec? bodyTemplate;

        // reads line i as a block on one line: its header, with the settings and the closing brace queued. Null when the line is something else; no header when it was refused
        private (string? Header, bool Read)? OneLine(int i, string line, Queue<Statement> queued)
        {
            if (OneLineBlock.Read(lines[i]) is not { } form) return null;
            string word = spec.TypeOf(OneLineBlock.FirstWord(line));
            TemplateSpec? template = null;
            // a known component with its version behind the type is no block over several lines either: Header says how the version is written
            bool versioned = word.IndexOf('@', StringComparison.Ordinal) is > 0 and var at && spec.Templates.ContainsKey(word[..at]);
            if (word != "use" && !spec.Templates.TryGetValue(word, out template) && !versioned) return null;
            OneLineProblem? problem = form.Problem ?? (template is null ? null : OneLineBlock.Doubt(form, word, template));
            if (problem is not null)
            {
                Add(i, "AMP1100", Severity.Error, problem.Message, new Opts { ColStart = problem.Column, ColEnd = problem.Column + problem.Text.Length, Hint = problem.Hint });
                return (null, true);
            }

            foreach (Statement item in form.Items) queued.Enqueue(item);
            queued.Enqueue(new Statement("}", form.Close));
            int start = lines[i].Length - lines[i].TrimStart().Length;
            (stmtLine, stmtStart, stmtEnd) = (i, start, form.Open + 1);
            return (lines[i][start..(form.Open + 1)], true);
        }

        // splits line i into its statements when it holds more than one: line becomes the first, the others are queued; false when nothing is left to read
        private bool SplitLine(int i, ref string line, Queue<Statement> queued, Func<string, bool>? prose)
        {
            if (!Statements.Splits(lines[i], SongVersion, prose)) return true;
            IReadOnlyList<Statement> parts = Statements.Split(lines[i], SongVersion, prose);
            if (parts.Count == 0) return false;
            line = parts[0].Text;
            stmtLine = i;
            stmtStart = parts[0].Column;
            stmtEnd = stmtStart + line.Length;
            foreach (Statement part in parts.Skip(1)) queued.Enqueue(part);
            return true;
        }

        // the text after a section's closing } on its line: from ample 2 the next statements; in an older song it is not read (as before), with a warning
        private void AfterSection(SectionNode? section, int openLine, int openEnd, Queue<Statement> queued)
        {
            if (section is null || section.CloseLine < openLine || section.CloseLine >= lines.Length) return;
            string close = lines[section.CloseLine];
            if (section.CloseColumn >= close.Length || close[section.CloseColumn] != '}') return;   // not closed
            int limit = section.CloseLine == openLine ? Math.Min(openEnd, close.Length) : close.Length;
            int rest = Statements.TextAfter(close[..limit], section.CloseColumn + 1);
            if (rest < 0) return;
            if (SongVersion >= Statements.BraceEndsFrom)
            {
                if (section.CloseLine == openLine) return;   // the line was split already
                foreach (Statement s in Statements.Split(close[rest..], SongVersion)) queued.Enqueue(s with { Column = s.Column + rest });
                return;
            }

            string text = close[rest..limit].TrimEnd();
            string indent = close[..(close.Length - close.TrimStart().Length)];
            int col = CodePointColumn(close, rest) + 1, endCol = CodePointColumn(close, rest + text.Length) + 1;
            int after = CodePointColumn(close, section.CloseColumn + 1) + 1;
            Fix own = new("Read it: put it on its own line (changes the sound)", "replace", "\n" + indent + text, section.CloseLine + 1, after, endCol, true);
            diagnostics.Add(new Diagnostic(
                "AMP1140",
                Severity.Warning,
                section.CloseLine + 1,
                col,
                endCol,
                $"Text after the }} of a section is not read in an ample {SongVersion} song: \"{text}\".",
                "From ample 2 on it is read as the next setting. Put it on its own line to read it now, or migrate the song (the text then becomes a comment).",
                own,
                null));
        }

        private void BodyLine(List<Parameter> parameters, List<FromLine> froms, string line, int i)
        {
            if (line.StartsWith("from", StringComparison.Ordinal) && (line.Length == 4 || char.IsWhiteSpace(line[4])))
            {
                line = WithoutTrailingComment(line);   // from a.audio -> audio  # the wire
                bool disabled = line.EndsWith(" disabled", StringComparison.Ordinal);
                Match fm = FromPattern().Match(disabled ? line[..^9].TrimEnd() : line);
                if (!fm.Success)
                {
                    Add(i, "AMP1107", Severity.Error, "Expected: from <block>.<output> -> <input>", new Opts { Hint = "For example: from chords.notes -> notes" });
                }
                else
                {
                    froms.Add(new FromLine(Unquote(fm.Groups[1].Value), Unquote(fm.Groups[2].Value), Unquote(fm.Groups[3].Value), i, fm.Groups[1].Value, fm.Groups[2].Value, fm.Groups[3].Value) { Disabled = disabled });
                }

                return;
            }

            Match pm = ParameterPattern().Match(line);
            if (!pm.Success)
            {
                Add(i, "AMP1108", Severity.Error, "Expected \"<parameter> <value>\", \"from ...\" or \"}\".", new Opts { Hint = "A parameter is a name followed by its value, for example: kit kit/tape" });
                return;
            }

            string name = pm.Groups[1].Value;
            Parameter? first = parameters.FirstOrDefault(p => p.Name == name);
            if (name == "choke" && bodyTemplate is { } chokeOf && DrumChoke.HasRules(chokeOf.Id))
            {
                string rules = pm.Groups[2].Value.Trim();
                if (DrumChoke.SelfError(rules) is { } selfError) Add(i, "AMP2290", Severity.Error, selfError, new Opts { Needle = DrumChoke.Self });
                if (first is not null)
                {
                    // several choke lines: one rule each, joined in their order; a voice may have one rule
                    string given = first.Value.Trim().Trim('"');
                    foreach (string voice in DrumChoke.Voices(rules).Where(v => DrumChoke.Voices(given).Contains(v)))
                    {
                        Add(i, "AMP1109", Severity.Error, $"The choke rule of {voice} is given twice.",
                            new Opts { Needle = voice, Hint = "Write the voices that cut it in one rule, for example open: hat, pedal.", Related = new Related(first.Line + 1, "first given here") });
                    }

                    parameters.Remove(first);
                    parameters.Add(first with { Value = given + "; " + rules.Trim('"'), Written = null, MoreLines = [.. first.MoreLines, i] });
                    return;
                }
            }

            if (first is not null)
            {
                Add(i, "AMP1109", Severity.Error, $"Parameter \"{name}\" is given twice.", new Opts { Needle = name, Related = new Related(first.Line + 1, "first given here") });
            }

            parameters.RemoveAll(p => p.Name == name);
            string value = pm.Groups[2].Value.Trim();
            // a comment after a value (gain -13.6 dB  # FL dry keys, notes 1:0:1:60:100 # first note) is not part of it:
            // the renderers read Value as it is, and
            // a hand-made unit reader (mda-piano) lost the whole option to it. A value that is only a # text (a colour) keeps it.
            string code = WithoutTrailingComment(value);
            Parameter added = new(name, code.Length > 0 || name == "notes" ? code : value, i);
            if (stmtLine == i) added = added with { ValueColumn = stmtStart + pm.Groups[2].Index };
            if (SongVersion >= DefaultKeyword.From && DefaultKeyword.Is(added.Value))
            {
                if (DefaultKeyword.Resolve(added, bodyTemplate) is { } resolved) parameters.Add(resolved);
                return;
            }

            parameters.Add(SongVersion >= Statements.BraceEndsFrom ? Statements.Unquoted(added) : added);
        }

        /// <summary>The text without a trailing comment: a # outside a string that does not follow a letter or a digit starts it (as everywhere in the language).</summary>
        private static string WithoutTrailingComment(string text)
        {
            return Comments.WithoutTrailing(text);
        }

        private static int Depth(string text, int depth)
        {
            bool inString = false;
            for (int k = 0; k < text.Length; k++)
            {
                char c = text[k];
                // quotes-ok: the note language has no escape: a text ends at the next quote
                if (c == '"') inString = !inString;
                else if (!inString && c == '#' && !(k > 0 && char.IsLetterOrDigit(text[k - 1]))) break;
                else if (!inString && c is '{' or '(') depth++;
                else if (!inString && c is '}' or ')') depth = Math.Max(0, depth - 1);
            }

            return depth;
        }

        private static (string Code, Severity Severity) FlowCode(string id) => id switch
        {
            "syntax" => ("AMP1111", Severity.Error),
            "feature-off" => ("AMP6020", Severity.Error),
            "throw" => ("AMP6003", Severity.Error),
            "assert" => ("AMP6004", Severity.Error),
            "assert-unavailable" => ("AMP6018", Severity.Error),
            "error-decl" => ("AMP6040", Severity.Error),
            "fail" => ("AMP6002", Severity.Error),
            "finally-flow" => ("AMP6011", Severity.Error),
            "unwind-reserve" => ("AMP6014", Severity.Info),
            "require" => ("AMP6005", Severity.Error),
            "unknown-field" => ("AMP2067", Severity.Error),
            "reserved-name" => ("AMP6016", Severity.Warning),
            "unknown-operator" => ("AMP2023", Severity.Error),
            "wrong-unit" or "bad-argument" => ("AMP2024", Severity.Error),
            "type-mismatch" => ("AMP2044", Severity.Error),
            "lossy-conversion" => ("AMP2052", Severity.Error),
            "conversion" => ("AMP2053", Severity.Error),
            "emit-return" => ("AMP2054", Severity.Error),
            "shared-stable" => ("AMP2055", Severity.Info),
            "while-limit" => ("AMP2056", Severity.Error),
            "helper-effect" => ("AMP2060", Severity.Error),
            "diagnostic-volatile" => ("AMP6012", Severity.Error),
            "helper-naming" => ("AMP2078", Severity.Warning),
            "helper-shadows-step" => ("AMP2112", Severity.Warning),
            "constant-shadows-word" => ("AMP2121", Severity.Warning),
            "deprecated-name" => ("AMP2079", Severity.Warning),
            "capability-denied" => ("AMP2077", Severity.Error),
            "unknown-helper" => ("AMP2061", Severity.Error),
            "helper-casing" => ("AMP2062", Severity.Warning),
            "duplicate-helper" => ("AMP2064", Severity.Error),
            "recursion-needs-type" => ("AMP2065", Severity.Error),
            "unknown-type" => ("AMP2066", Severity.Error),
            "undefined-variable" or "immutable-variable" or "duplicate-variable" or "cycle" or "divide-by-zero" => ("AMP2067", Severity.Error),
            "stale-value-bake" => ("AMP2069", Severity.Warning),
            "value-bake-override" => ("AMP2070", Severity.Info),
            "dirty-value-bake" => ("AMP2072", Severity.Warning),
            "unreachable-code" => ("AMP2058", Severity.Info),
            "undefined-name" => ("AMP2082", Severity.Warning),
            "no-value" => ("AMP2083", Severity.Warning),
            "unused-variable" => ("AMP2084", Severity.Info),
            "no-effect" => ("AMP2085", Severity.Info),
            "unused-helper" => ("AMP2086", Severity.Info),
            "helper-broken" => ("AMP2087", Severity.Info),
            "unknown-name" or "ambiguous-name" => ("AMP2074", Severity.Error),
            "unsupported" => ("AMP2075", Severity.Error),
            "dynamic-property" => ("AMP2073", Severity.Info),
            "bake-upstream-dynamic" => ("AMP2096", Severity.Warning),
            "loop-limit" => ("AMP5710", Severity.Error),
            "fuel" => ("AMP5711", Severity.Error),
            "stack-depth" => ("AMP5712", Severity.Error),
            "memory" => ("AMP5713", Severity.Error),
            "quoted-word" => ("AMP2045", Severity.Warning),
            "missing-unit" => ("AMP2046", Severity.Error),
            "fractional-interval" => ("AMP2048", Severity.Error),
            "span-mismatch" => ("AMP2049", Severity.Info),
            "not-whole" => ("AMP2050", Severity.Error),
            "wrong-dimension" => ("AMP2051", Severity.Error),
            "range-reversed" => ("AMP2025", Severity.Error),
            "fractional-bar" => ("AMP2026", Severity.Warning),
            "before-origin" => ("AMP2027", Severity.Warning),
            "unknown-reference" => ("AMP2028", Severity.Error),
            "reference-cycle" => ("AMP2029", Severity.Error),
            "stale-bake" => ("AMP2030", Severity.Warning),
            "dirty-bake" => ("AMP2031", Severity.Warning),
            "bad-notes" => ("AMP2012", Severity.Error),
            "missing-file" => ("AMP2033", Severity.Error),
            "unbaked" => ("AMP2034", Severity.Info),
            "cap-events" or "cap-time" => ("AMP5701", Severity.Error),
            "missing-seed" => ("AMP2024", Severity.Error),
            "cost-estimate" => ("AMP2037", Severity.Warning),
            "seed-error" => ("AMP2038", Severity.Error),
            "unresolved-random-seed" => ("AMP2039", Severity.Error),
            "stream-error" => ("AMP2040", Severity.Error),
            "seed-typo" => ("AMP2041", Severity.Warning),
            "same-seed" => ("AMP2042", Severity.Info),
            "unused-stream" => ("AMP2043", Severity.Info),
            _ => ("AMP2024", Severity.Error),
        };

        /// <summary>The call stack as one line: <c>Called from: gain (song:12:5) &lt;- main (song:8:3)</c>, innermost first.</summary>
        internal static string StackText(IReadOnlyList<StackFrameInfo> frames)
            => "Called from: " + string.Join(" <- ", frames.Select(f => f.Name + (f.Site is null ? string.Empty : " (" + f.Site + ")")))
            + (frames[0].Instance is null ? string.Empty : " in " + frames[0].Instance);

        /// <summary>The events of the observations as diagnostics (plan D2, WP6): user warnings are AMP6001,
        /// an observation that could not be evaluated is AMP6006, a budget notice is AMP6007; events of other files stay in the observations.</summary>
        internal static IEnumerable<Diagnostic> ProjectObservations(IReadOnlyList<LogEvent> events)
        {
            foreach (LogEvent e in events)
            {
                if (e.Site is not { Origin: "song" } site) continue;
                bool engine = e.Code is { } c && c.StartsWith("AMP", StringComparison.Ordinal);
                bool failed = e.Code is { Length: > 0 } f && char.IsLower(f[0]);
                string? code = engine && e.Code == "AMP6007" ? "AMP6007" : failed ? "AMP6006" : e.Level == EventLevel.Warning && !engine ? "AMP6001" : null;
                if (code is null) continue;
                Severity severity = code == "AMP6001" ? Severity.Warning : Severity.Info;
                string message = code switch { "AMP6001" => e.Message + (e.Code is { } user ? " [" + user + "]" : string.Empty), "AMP6006" => e.Message + " (" + e.Code + ")", _ => e.Message };
                string hint = (e.Hint ?? string.Empty) + (e.Stack.Count > 0 ? (e.Hint is null ? string.Empty : " ") + StackText(e.Stack) : string.Empty);
                yield return new Diagnostic(code, severity, site.Line, site.Col, Math.Max(site.EndCol, site.Col + 1), message, hint, null, null);
            }
        }

        private void ReportFlow(Parameter p, PipeIssue issue, string? strictStage = null)
        {
            (string code, Severity severity) = FlowCode(issue.Id);
            if (issue.Strict) severity = Severity.Error;
            string value = p.Value;
            int s = Math.Clamp(issue.Start, 0, value.Length);
            EvaluationAllowance.Read(1 + (s / 256));
            int nl = 0, lineStart = 0;
            for (int k = 0; k < s; k++)
            {
                if (value[k] == '\n') { nl++; lineStart = k + 1; }
            }

            int lineEnd = value.IndexOf('\n', s);
            int e = Math.Clamp(issue.End, s, lineEnd < 0 ? value.Length : lineEnd);
            int baseCol = nl == 0 ? p.ValueColumn : 0;
            string hint = issue.Id switch
            {
                "unknown-operator" => issue.Suggestion is { Length: > 0 } ? $"Did you mean {issue.Suggestion}?" : "Operators: bars, beats, time, mask, remove, cut, replace, transpose, shift, concat, merge, bake.",
                "fractional-bar" => "A position inside a bar is allowed, but check that you meant it (1 is the start of bar 1, 1.5 the middle of it).",
                "stale-bake" => "Bake the stage again, or detach it into plain notes.",
                "dirty-bake" => "Bake the stage again to go back, or accept the change by baking it as editable.",
                "unbaked" => "Bake it to store the notes of this pipeline up to here.",
                "seed-typo" => "A stable name is only a label: use the same name to stay in the same random family.",
                "unresolved-random-seed" => "Pick a seed (the button of the tooltip, or ample seeds --pick): it is written into the song as a number, so the song stays reproducible.",
                "same-seed" => "Give the second one its own fork, for example seed=stable(\"verse\").fork(\"second\"), if they should differ.",
                "helper-effect" => "A helper that reads the clock, OS randomness or the environment is dynamic: its result can differ between builds. Mark it dynamic, or bake the dependency (bake currentTime() as ...).",
                "helper-casing" => "Names are compared ignoring case; the declaration spells it the other way.",
                "shared-stable" => "Pass the seed in (RandomSource seed) and fork it per call, for example seed.fork(\"voice\", i).",
                "while-limit" => "A while loop always has a max. Raise it, or write max N stop when stopping there is intended.",
                "stale-value-bake" => "Bake the value again, or make it dynamic again by removing bake ... as ....",
                "dirty-value-bake" => "Write override to keep the number on purpose, or bake it again.",
                "type-mismatch" => "The catalogue says what each argument is (hover the operator, or see docs/language/15-musical-types.md).",
                "undefined-name" => "A word that is not a parameter, a variable, a constant or a word of the language is a symbol, and that is rarely meant. Declare it with let, or fix the spelling.",
                "no-value" => "Every path of a helper that says what it returns must end with return VALUE (or an expression). Add an else.",
                "unused-variable" => "Remove it, or use it.",
                "no-effect" => "A statement is run for what it does: a call, a return, an emit, a let or an assignment.",
                "unused-helper" => "Call it from a clip or a property, remove it, or silence this with # ample-ignore AMP2086 on the line above.",
                "helper-broken" => "The error is in the declaration of the helper; this call follows once it is fixed.",
                "quoted-word" => "Pitch classes, scales and modes are bare words: walk(C, minor, ...).",
                "missing-unit" => "A length needs a unit: beat, bar, tick, ms or s (the choice changes the music, so it is not made for you).",
                "wrong-dimension" => "Pitch distances use st, oct or cents; lengths use bar, beat, tick; times use ms or s.",
                "not-whole" => "Use Round, Floor or Ceil of the value in your head and write the whole number.",
                "fractional-interval" => "Use a whole number of semitones for now.",
                "span-mismatch" => "Write for auto to follow the notes that feed this block.",
                "cost-estimate" => "Make the pipeline smaller, or raise the limit of the song: settings { notes.maxEvents 500000 } (never more than the limit of the server, 2000000).",
                _ => string.Empty,
            };
            if (issue.Stack is { Count: > 0 } frames) hint = (hint.Length > 0 ? hint + " " : string.Empty) + StackText(frames);
            string? typoName = issue.Id == "seed-typo" && issue.Suggestion is not null ? System.Text.RegularExpressions.Regex.Match(value.Substring(s, e - s), "\"([^\"]*)\"", System.Text.RegularExpressions.RegexOptions.None, TimeSpan.FromSeconds(1)).Groups[1].Value : null;
            Opts opts = typoName is { Length: > 0 }
                ? new Opts { ColStart = baseCol + (s - lineStart), ColEnd = baseCol + (e - lineStart), Hint = hint, FixLabel = $"Use \"{issue.Suggestion}\"", FixNeedle = "\"" + typoName + "\"", FixFrom = baseCol + (s - lineStart), FixText = "\"" + issue.Suggestion + "\"" }
                : issue.Id is "type-mismatch" or "quoted-word" or "not-whole" or "bad-argument" or "helper-casing" or "unknown-helper" or "helper-effect" or "lossy-conversion" or "unknown-name" or "undefined-name" or "ambiguous-name" or "deprecated-name" or "stale-value-bake" or "dirty-value-bake" or "unknown-type" or "reserved-name" && issue.Suggestion is { Length: > 0 }
                ? new Opts { ColStart = baseCol + (s - lineStart), ColEnd = baseCol + (e - lineStart), Hint = hint, FixLabel = issue.Id switch { "helper-effect" => "Mark the helper dynamic", "reserved-name" => $"Rename it to {issue.Suggestion} (its calls follow with their own fix)", "stale-value-bake" or "dirty-value-bake" => "Bake this value again", "lossy-conversion" => "Say how: Round(...)", _ => $"Change to {issue.Suggestion}" }, FixNeedle = value.Substring(s, e - s), FixFrom = baseCol + (s - lineStart), FixText = issue.Suggestion, Risky = issue.Id == "reserved-name" }
                : issue.Id == "unknown-operator" && issue.Suggestion is { Length: > 0 }
                ? new Opts { ColStart = baseCol + (s - lineStart), ColEnd = baseCol + (e - lineStart), Hint = hint, FixLabel = $"Replace with {issue.Suggestion}", FixNeedle = value.Substring(s, e - s), FixFrom = baseCol + (s - lineStart), FixText = issue.Suggestion }
                : new Opts { ColStart = baseCol + (s - lineStart), ColEnd = baseCol + (e - lineStart), Hint = hint };
            Add(p.Line + nl, code, severity, issue.Message + ".", opts);
            _ = strictStage;
        }

        // the clips without a placement of their own that feed the notes of a block
        private IEnumerable<BlockNode> FeedingClips(BlockNode b) =>
            b.Froms.Where(x => !x.Disabled && x.Output == "notes")
                .Select(x => blocks.FirstOrDefault(y => !y.Skipped && y.Name == x.Block && y.Type == "midi-clip" && y.Parts.Count == 0))
                .OfType<BlockNode>();

        // the last bar of the notes of a clip written as bar:beat:length:pitch:velocity events (0 when the text is not that)
        private static int LastBarOfText(BlockNode clip)
        {
            string text = clip.Parameters.FirstOrDefault(p => p.Name == "notes")?.Value.Trim('"') ?? string.Empty;
            int last = 0;
            foreach (string word in text.Split(' ', StringSplitOptions.RemoveEmptyEntries))
            {
                int colon = word.IndexOf(':', StringComparison.Ordinal);
                if (colon > 0 && int.TryParse(word[..colon], NumberStyles.None, CultureInfo.InvariantCulture, out int bar)) last = Math.Max(last, bar);
            }

            return last;
        }

        // the first note of a clip that begins inside the bars and ends after them, as the song writes it; null when there is none or a note begins after them.
        // begins is the bar of the last note, 0 for a clip without a note over a bar line
        private string? LongNote(BlockNode clip, int room, out int begins)
        {
            begins = 0;
            if (clip.Parameters.FirstOrDefault(p => p.Name == "notes") is not { Untied: { } text }) return null;
            IReadOnlyList<(int Index, string Entry, int Bar)> pieces = OverBarNotes.Pieces(text, PpqOf(clip), ClipBars.Of(Project, clip));
            begins = pieces.GroupBy(p => p.Index).Select(g => g.Min(p => p.Bar)).DefaultIfEmpty(0).Max();
            return begins > room ? null : pieces.FirstOrDefault(p => p.Bar > room).Entry;
        }

        // a value written as a curve: auto(...), lfo(...), env(...) or a control expression
        private bool IsCurveText(BlockNode block, string name, string value)
        {
            string text = Curve(block, name, value).Trim().Trim('"').Trim();
            return NoteCatalog.CurveFunctions.Any(f => text.StartsWith(f + "(", StringComparison.Ordinal))
                || ControlExpression.LooksLike(value);
        }

        // the value as the block reads it: from ample 4 a curve call with a space before its bracket is the call (CurveCalls), so the checks see the same text either way
        private string Curve(BlockNode block, string name, string value) =>
            CurveCalls.Reads(block, AmpleVersions.Of(Project)) ? CurveCalls.Canonical(block, name, value) : value;

        /// <summary>AMP2264: a note, a curve point or a drum song beyond the length of its block.
        /// Bars count from 1 inside a placed block, so a block at bar 5 for 4 bars knows bars 1 to 4.</summary>
        private void OutOfBlock(IReadOnlyDictionary<string, FlowEntry>? flow)
        {
            foreach (BlockNode b in blocks.Where(x => !x.Skipped && !IsComponentBlock(x) && x.Parts.Count > 0 && x.Parts.All(p => !p.Auto)))
            {
                int length = b.Parts.Max(p => p.Length);
                string size = length == 1 ? "1 bar" : $"{length} bars";
                const string Rule = "bars count from 1 inside a placed block";
                foreach (Parameter p in b.Parameters)
                {
                    string value = Curve(b, p.Name, p.Value).Trim().Trim('"').Trim();
                    if (value.StartsWith("auto(", StringComparison.Ordinal) && value.EndsWith(')'))
                    {
                        // the curve of a clip (its bend) goes on over its placements as its notes do, unless the clip begins again at each
                        bool goesOn = b.Type == "midi-clip" && b.Parts.Count > 1 && !ClipPlaces.Restarts(b);
                        int span = b.Parts.Max(x => x.At + x.Length) - b.Parts.Min(x => x.At);
                        string where = goesOn ? $"this block, whose placements span {span} bars; {Rule}" : $"this block, which is {size} long; {Rule}";
                        CurveOutside(p, value, goesOn ? span : length, where);
                    }
                    else if (p.Name == "song" && b.Type is "drums" or "drum-voice")
                    {
                        int total = 0;
                        foreach (string word in value.Split(' ', StringSplitOptions.RemoveEmptyEntries))
                        {
                            int star = word.IndexOf('*', StringComparison.Ordinal);
                            total += star > 0 && int.TryParse(word[(star + 1)..], NumberStyles.None, CultureInfo.InvariantCulture, out int times) ? times : 1;
                        }

                        string songText = $"The song of this block is {total} bars long, the block is {size} long: the last {total - length} bars never play; {Rule}.";
                        if (total > length) Add(p.Line, "AMP2264", Severity.Warning, songText, new Opts { Needle = p.Value.Trim() });
                    }
                    else if (p.Name == "pattern" && b.Type is "drums" or "drum-voice")
                    {
                        ClipBars bars = ClipBars.Of(Project, b);
                        int perBar = DrumPatternBlock.StepsPerBar(b, bars.FirstBeats);   // the steps parameter, else four for every beat
                        int room = (int)Math.Round((double)perBar * bars.Start(length + 1) / bars.First);
                        foreach (string lane in value.Split(' ', StringSplitOptions.RemoveEmptyEntries))
                        {
                            int colon = lane.IndexOf(':', StringComparison.Ordinal), at = lane.IndexOf('@', StringComparison.Ordinal);
                            if (colon <= 0) continue;
                            int steps = DrumGrid.ParseLenient(at > colon ? lane[(colon + 1)..at] : lane[(colon + 1)..], AmpleVersions.OfBlock(b, AmpleVersions.Of(Project))).Count;
                            if (steps > room)
                            {
                                string laneText = $"The pattern of {lane[..colon]} has {steps} steps, this block is {size} long ({room} steps): the rest never plays; {Rule}.";
                                Add(LaneLine(p, lane[..colon]), "AMP2264", Severity.Warning, laneText, new Opts { Needle = p.EndLine > p.Line ? lane[..colon] : lane });
                                break;
                            }
                        }
                    }
                }

                // notes: of the clip itself, or of the clip that feeds this block (a clip with a placement of its own keeps the time of the song)
                IEnumerable<BlockNode> sources = b.Type == "midi-clip" ? [b] : FeedingClips(b);
                foreach (BlockNode source in sources)
                {
                    using IDisposable meter = NotePipeline.UseMeter(ClipBars.Of(Project, source));
                    // the notes of a clip that begins again are counted once, for its longest placement; other notes go on, so they may stand in every bar up to the last placement
                    bool again = ClipPlaces.Restarts(source);
                    FlowEntry? entry = flow?.GetValueOrDefault(source.Name);
                    PipeValue? known = ((again ? entry?.Unlooped : null) ?? entry?.Result)?.Value;
                    int room = again ? length : b.Parts.Max(p => p.At + p.Length) - b.Parts.Min(p => p.At);
                    // the text still has the bars that the clip hides, and so have the notes from before the placements
                    int hidden = ClipWindow.Hidden(source);
                    string? longNote = LongNote(source, room + hidden, out int begins);
                    int last = begins > 0 ? begins : known is null ? LastBarOfText(source) : (known.Events.Count == 0 ? 0 : NotePipeline.PlaceOf(known.Events.Max(e => e.At)).Bar);
                    if (begins > 0 || known is null || (again && entry?.Unlooped is not null)) last -= hidden;
                    if (last <= room && longNote is null) continue;
                    string what = longNote is not null
                        ? $"The note {longNote} goes on after the end of this block, which is {size} long: it stops there."
                        : $"A note at bar {last} is outside this block, which is {size} long; {Rule}.";
                    Add(b.Line, "AMP2264", Severity.Warning, what, new Opts());
                    break;
                }
            }

            // a block with no placement of its own that follows a placed block (an effect after an import-audio at bar 3) is made on the bars of that block
            // (#2597): its curves count from 1 where that block starts, as in the placed block itself
            Dictionary<string, BlockNode> byName = [];
            foreach (BlockNode x in blocks) byName.TryAdd(x.Name, x);
            foreach (BlockNode b in blocks.Where(x => !x.Skipped && !IsComponentBlock(x) && x.Parts.Count == 0 && x.Parameters.Any(p => IsAutoCurve(x, p))))
            {
                if (PlacedAhead(b, byName) is not { } placed) continue;
                int length = placed.Parts.Max(p => p.Length);
                string size = length == 1 ? "1 bar" : $"{length} bars";
                string where = $"this block, which follows {placed.Name} ({size} from bar {placed.Parts.Min(p => p.At)}); its bars count from 1 where {placed.Name} starts";
                foreach (Parameter p in b.Parameters.Where(p => IsAutoCurve(b, p)))
                {
                    string value = Curve(b, p.Name, p.Value).Trim().Trim('"').Trim();
                    if (!CurveOutside(p, value, length, where)) CurveInSongBars(p, value, placed);
                }
            }
        }

        private bool IsAutoCurve(BlockNode block, Parameter p)
        {
            string value = Curve(block, p.Name, p.Value).Trim().Trim('"').Trim();
            return value.StartsWith("auto(", StringComparison.Ordinal) && value.EndsWith(')');
        }

        // the furthest point of a curve beyond a block of this length (a point on bar length + 1 closes the curve and is fine)
        private bool CurveOutside(Parameter p, string value, int length, string where)
        {
            double furthest = 0;
            string? furthestPoint = null;
            foreach (string point in value[5..^1].Split(','))
            {
                int colon = point.IndexOf(':', StringComparison.Ordinal);
                if (colon < 0 || !double.TryParse(point[..colon].Trim(), NumberStyles.Float, CultureInfo.InvariantCulture, out double bar)) continue;
                if (bar <= length + 1 || bar <= furthest) continue;
                furthest = bar;
                furthestPoint = point.Trim();
            }

            if (furthestPoint is null) return false;
            Add(p.Line, "AMP2264", Severity.Warning, $"The point at bar {Fmt(furthest)} of {p.Name} is outside {where}.", new Opts { Needle = furthestPoint });
            return true;
        }

        // AMP1161: a curve that fits in its block, but whose first point is not before the bar where that block starts: most likely written in bars of the song.
        // A curve that starts at bar 1 is quiet: it can be meant either way, and bar 1 of the block is the usual one.
        private void CurveInSongBars(Parameter p, string value, BlockNode placed)
        {
            if (placed.Parts.Count != 1 || placed.Parts[0].At is not (> 1 and var start)) return;
            if (!AutoPoints.TrySplit(value, false, out List<(string Position, string Value)> points) || points.Count == 0) return;
            List<decimal> bars = [];
            foreach ((string position, _) in points)
            {
                if (!decimal.TryParse(position.Trim(), NumberStyles.AllowDecimalPoint, CultureInfo.InvariantCulture, out decimal bar)) return;   // a time in seconds
                bars.Add(bar);
            }

            if (bars.Min() < start) return;
            static string Number(decimal bar) => bar.ToString("0.############", CultureInfo.InvariantCulture);
            string moved = "auto(" + string.Join(", ", points.Select((point, i) => $"{Number(bars[i] - start + 1)}:{point.Value.Trim()}")) + ")";
            string message = $"Bar {Number(bars[0])} of {p.Name} is bar {Number(bars[0] + start - 1)} of the song: this block counts from 1 where {placed.Name} starts (bar {start}).";
            Add(p.Line, "AMP1161", Severity.Info, message, new Opts
            {
                Needle = points[0].Position.Trim() + ":",
                From = NameEnd(lines[p.Line], p.Name),
                Hint = $"Leave it when that is meant. For bar {Number(bars[0])} of the song, write {moved}.",
                FixLabel = "Read the bars as bars of the song",
                FixNeedle = value,
                FixText = moved,
                FixFrom = NameEnd(lines[p.Line], p.Name),
                Risky = true,
            });
        }

        // the placed block whose bars a block without a placement is made on: up its main input (BlockTiming.Origin of the build), null when the chain
        // reaches a mixer, a bus or the master (the song's time) or a block with no input
        // (the song may still carry the written port names here: audio, audio1; they are resolved as the model does)
        private BlockNode? PlacedAhead(BlockNode block, Dictionary<string, BlockNode> byName)
        {
            HashSet<string> seen = [block.Name];
            BlockNode current = block;
            while (true)
            {
                IReadOnlyList<PortSpec> inputs = Ports(current).Inputs;
                FromLine? input = current.Froms.Where(f => !f.Disabled)
                    .FirstOrDefault(f => PortNames.Resolve(inputs, f.Input, false) is "in" or "render_in" or "notes");
                BlockNode? parent = input is not null && byName.TryGetValue(input.Block, out BlockNode? up) ? up : null;
                if (parent is null || parent.Type is "mixer" or "bus" or "master" || !seen.Add(parent.Name)) return null;
                if (parent.Parts.Count > 0) return parent.Parts.All(p => !p.Auto) ? parent : null;
                current = parent;
            }
        }

        private string SongTempo => (Project?.Tempo ?? 120).ToString(CultureInfo.InvariantCulture);

        /// <summary>The written tail of a block in micro-beats (0 without one, with a value that is not a length, or when its type has a tail parameter of its own).
        /// Call it inside the song's meter scope.</summary>
        private long TailOf(BlockNode b)
        {
            if (spec.Templates.TryGetValue(b.Type, out TemplateSpec? own) && own.Parameters.ContainsKey("tail")) return 0;
            Parameter? tail = b.Parameters.LastOrDefault(p => p.Name == "tail");
            return tail is null ? 0 : NotePipeline.TailTicks(tail.Value, SongTempo) ?? 0;
        }

        /// <summary>
        /// A block that is fed by notes (an instrument, an effect): "for auto" takes the length of those notes (the longest, in whole bars) plus the block's
        /// <c>tail</c>, and a fixed length that differs from the length of its only, statically known source plus its tail gets the info AMP2049, with the
        /// autofix "add tail" (the exact difference) and the suggestion "for auto", which is not an autofix.
        /// </summary>
        private void DownstreamSpans(IReadOnlyDictionary<string, FlowEntry> flow)
        {
            using IDisposable meterScope = NotePipeline.UseMeter((decimal)(Project?.BeatsPerBar ?? 4.0));

            // whether the notes of a block have a span that follows without running anything dynamic: plain notes, a clip written with chords or a melody, or a
            // pipeline whose sources are such clips (repeat, merge, shift, transpose, concat, bars ... over them). A MIDI file, a component instance, a reference
            // that loops back and anything dynamic stay unresolved: their span is not derived, and no hint is guessed from it.
            // one walk budget for this pass (#2557): a tangled graph stops at the limit with one AMP2017 instead of running for hours
            int steps = 0, cuts = 0;
            bool spent = false;
            Dictionary<string, BlockNode> byName = new(StringComparer.Ordinal);   // the first block of a name that is not skipped, as the lookups found it
            foreach (BlockNode x in blocks)
            {
                if (!x.Skipped) byName.TryAdd(x.Name, x);
            }

            bool Step() => !spent && !(spent = ++steps > MaxGraphWalkSteps);
            HashSet<string> clipPath = new(StringComparer.Ordinal);
            Dictionary<string, bool> staticKnown = new(StringComparer.Ordinal);
            bool StaticClip(string name)
            {
                if (staticKnown.TryGetValue(name, out bool known)) return known;
                if (!Step()) return false;
                if (!clipPath.Add(name))
                {
                    cuts++;
                    return false;
                }

                int cutsBefore = cuts;
                try
                {
                    bool result;
                    if (!byName.TryGetValue(name, out BlockNode? clip) || clip.Type != "midi-clip" || IsComponentBlock(clip)) result = false;
                    else
                    {
                        string? notes = clip.Parameters.FirstOrDefault(p => p.Name == "notes")?.Value;
                        result = notes is null || !NotePipeline.IsExpression(notes) || NotePipeline.SpanClass(notes, StaticClip) != "unresolved";
                    }

                    if (cuts == cutsBefore && !spent) staticKnown[name] = result;   // a result that a loop cut short depends on the path: never kept
                    return result;
                }
                finally
                {
                    clipPath.Remove(name);
                }
            }

            // a block whose length its sources give without looking further: a component, a clip, a midi file with bars (handled false: walk its sources)
            (bool Handled, (long Span, bool Static, bool Single)? Value) Leaf(BlockNode b)
            {
                if (IsComponentBlock(b)) return (true, null);   // a component makes its own length (a loop of 4 bars repeated 4 times is 16): what feeds it says nothing about what it gives
                if (b.Type == "midi-clip")
                {
                    if (!flow.TryGetValue(b.Name, out FlowEntry? e) || e.Result.Value is null) return (true, null);
                    long clipSpan = e.Result.Value.Span;
                    // a clip that says bars 44 is 44 bars long, whatever its last note is
                    if (b.Parameters.FirstOrDefault(p => p.Name == "bars") is { Number: double ownBars and >= 1 })
                        clipSpan = Math.Max(clipSpan, ClipBars.Of(Project, b).Start((int)Math.Min(ownBars, SongTimeline.LastBar) + 1));
                    return (true, (clipSpan, StaticClip(b.Name), true));
                }

                if (b.Type == "midi" && b.Parameters.FirstOrDefault(p => p.Name == "bars") is { Number: double fileBars and >= 1 })
                {
                    long end = ClipBars.Of(Project, b).Start((int)Math.Min(fileBars, SongTimeline.LastBar) + 1);
                    return (true, (end, true, true));
                }

                return (false, null);
            }

            List<BlockNode> SourcesOf(BlockNode b) =>
                [.. b.Froms.Where(x => !x.Disabled && NoteOutputs.Is(x.Output)).Select(f => byName.GetValueOrDefault(f.Block)).OfType<BlockNode>()];

            (long Span, bool Static, bool Single)? Fed(List<(long Span, bool Static, bool Single)> fed) =>
                fed.Count == 0 ? null : (fed.Max(x => x.Span), fed.All(x => x.Static), fed.Count == 1 && fed[0].Single);

            // the span the notes of a block reach it with: a walk up its sources with an explicit stack (a chain of thousands of blocks needs no deep stack). A block
            // already on the path is a loop and gives nothing; a result is kept per block only when no loop was cut below it (then no other path can see a
            // different one), and never for a root that is a later block of a name (the sources resolve to the first one)
            Dictionary<BlockNode, (long Span, bool Static, bool Single)?> memo = new(ReferenceEqualityComparer.Instance);
            (long Span, bool Static, bool Single)? Upstream(BlockNode root)
            {
                if (spent) return null;
                (bool handled, (long Span, bool Static, bool Single)? leaf) = Leaf(root);
                if (handled) return leaf;
                bool useMemo = byName.GetValueOrDefault(root.Name) == root;
                if (useMemo && memo.TryGetValue(root, out var had)) return had;
                HashSet<string> path = new(StringComparer.Ordinal) { root.Name };
                Stack<WalkFrame> stack = new();
                stack.Push(new WalkFrame(root, SourcesOf(root)));
                while (true)
                {
                    WalkFrame top = stack.Peek();
                    if (top.Next < top.Sources.Count)
                    {
                        BlockNode source = top.Sources[top.Next++];
                        if (path.Contains(source.Name))
                        {
                            top.Cut = true;
                            continue;
                        }

                        if (useMemo && memo.TryGetValue(source, out var kept))
                        {
                            if (kept is not null) top.Fed.Add(kept.Value);
                            continue;
                        }

                        if (!Step()) return null;
                        (bool isLeaf, (long Span, bool Static, bool Single)? value) = Leaf(source);
                        if (isLeaf)
                        {
                            if (value is not null) top.Fed.Add(value.Value);
                            continue;
                        }

                        path.Add(source.Name);
                        stack.Push(new WalkFrame(source, SourcesOf(source)));
                        continue;
                    }

                    stack.Pop();
                    path.Remove(top.Block.Name);
                    (long Span, bool Static, bool Single)? result = Fed(top.Fed);
                    if (useMemo && !top.Cut && !spent) memo[top.Block] = result;
                    if (stack.Count == 0) return result;
                    WalkFrame parent = stack.Peek();
                    parent.Cut |= top.Cut;
                    if (result is not null) parent.Fed.Add(result.Value);
                }
            }

            bool PlaysNotes(BlockNode x) => !x.Skipped && x.Type is not ("midi-clip" or "midi") && !IsComponentBlock(x) && x.Froms.Any(f => !f.Disabled && NoteOutputs.Is(f.Output));
            bool AsksLength(BlockNode x) => x.Parts.Count > 0 || x.Froms.Any(f => f.Output == "sequence") || !x.Parameters.Any(p => p.Name == "bars");
            foreach (BlockNode b in blocks.Where(x => PlaysNotes(x) && AsksLength(x)))
            {
                bool wasSpent = spent;
                using IDisposable own = NotePipeline.UseMeter(ClipBars.Of(Project, b));   // the bars from the place of this block on
                (long Span, bool Static, bool Single)? up = Upstream(b);
                if (spent && !wasSpent)
                {
                    string limit = MaxGraphWalkSteps.ToString("N0", System.Globalization.CultureInfo.InvariantCulture);
                    Add(b.Line, "AMP2017", Severity.Warning, $"The blocks that feed notes to \"{b.Name}\" make a graph too tangled to follow (more than {limit} steps): "
                        + "the lengths of this block and the blocks after it are not taken from their notes.", new Opts { Hint = "Untangle the from lines, or give the blocks a length (for 8)." });
                }

                long tail = TailOf(b);
                int needed = up is null ? 1 : NoteFlow.BarsOf(up.Value.Span + tail);   // the notes and the ring-out after them, in whole bars
                if (b.Parts.Count == 0)
                {
                    // no placement and no bars of its own: music longer than the default 8 bars is not cut off, the block follows it ("for auto" by default)
                    if (up is { Static: true, Single: true } && needed > 8 && !b.Parameters.Any(p => p.Name == "bars")) b.AutoBars = needed;
                    continue;
                }

                for (int k = 0; k < b.Parts.Count; k++)
                {
                    if (b.Parts[k].Auto)
                    {
                        if (up is null) Add(b.Line, "AMP2036", Severity.Warning, "For auto needs notes that feed this block (a midi-clip connected with from ... -> notes): the length is taken as 1 bar until there are.", new Opts { Needle = "auto" });
                        else b.Parts[k] = b.Parts[k] with { Length = needed };
                    }
                    else if (up is { Static: true, Single: true } known && b.Parts.Count == 1 && needed != b.Parts[k].Length
                        // the clip plays again where another block wants it
                        && !b.Froms.Any(f => byName.TryGetValue(f.Block, out BlockNode? from) && from.Parts.Count > 1 && ClipPlaces.Restarts(from)))
                    {
                        SpanHint(b, b.Parts[k].Length, known.Span, tail);
                    }
                }
            }
        }

        /// <summary>The most steps the walks of one pass of <see cref="DownstreamSpans"/> take before they stop with AMP2017 (#2557).</summary>
        internal const int MaxGraphWalkSteps = 1_000_000;

        // a block on the walk stack of DownstreamSpans: its sources, the next one to visit, what they gave, and whether a loop was cut below it
        private sealed class WalkFrame(BlockNode block, List<BlockNode> sources)
        {
            public BlockNode Block { get; } = block;

            public List<BlockNode> Sources { get; } = sources;

            public List<(long Span, bool Static, bool Single)> Fed { get; } = [];

            public int Next { get; set; }

            public bool Cut { get; set; }
        }

        // AMP2049 on a block whose part (for len) differs from its notes plus its tail. The autofix writes the exact difference as the tail (or corrects the tail
        // there is); "for auto" is offered next to it as a suggestion that is not an autofix (Risky: no "fix all", not preferred), because it can cut a ring-out.
        // When the notes alone reach the end of the part, there is no tail to write and the suggestion is the only fix.
        private void SpanHint(BlockNode b, int len, long span, long tail)
        {
            string raw = b.Line >= 0 && b.Line < lines.Length ? lines[b.Line] : string.Empty;
            string lenText = len.ToString(CultureInfo.InvariantCulture);
            int forAt = raw.IndexOf(" for ", StringComparison.Ordinal);
            int lenAt = forAt < 0 ? -1 : raw.IndexOf(lenText, forAt + 5, StringComparison.Ordinal);
            Fix? useAuto = lenAt < 0 ? null : new Fix("Use auto span", "replace", "auto", b.Line + 1, CodePointColumn(raw, lenAt) + 1, CodePointColumn(raw, lenAt + lenText.Length) + 1, true);
            int noteBars = NoteFlow.BarsOf(span);
            string message = tail == 0
                ? $"The notes that feed this block are {noteBars} bar(s) long, this part says {len}."
                : $"The notes that feed this block are {noteBars} bar(s) long and its tail is {NotePipeline.TailText(tail)}, together {NoteFlow.BarsOf(span + tail)} bar(s); this part says {len}.";
            long missing = NotePipeline.BarStart(len + 1) - span;
            Fix? addTail = null;
            if (missing > 0)
            {
                string text = NotePipeline.TailText(missing);
                Parameter? written = b.Parameters.LastOrDefault(p => p.Name == "tail");
                if (written is not null && written.Line >= 0 && written.Line < lines.Length)
                {
                    string line = lines[written.Line];
                    string value = written.Value.Trim();
                    int name = line.IndexOf("tail", StringComparison.Ordinal);
                    int at = name < 0 || value.Length == 0 ? -1 : line.IndexOf(value, name + 4, StringComparison.Ordinal);
                    if (at >= 0) addTail = new Fix($"Set tail to {text}", "replace", text, written.Line + 1, CodePointColumn(line, at) + 1, CodePointColumn(line, at + value.Length) + 1, false);
                }
                else if (b.CloseLine > b.Line + 1 && b.Line + 1 < lines.Length)
                {
                    string first = lines[b.Line + 1];
                    string indent = first[..(first.Length - first.TrimStart().Length)];
                    addTail = new Fix($"Add tail {text}", "replace", $"{indent}tail {text}\n", b.Line + 2, 1, 1, false);
                }
            }

            Fix? main = addTail ?? useAuto;
            IReadOnlyList<Fix>? others = addTail is not null && useAuto is not null ? [useAuto] : null;
            Add(b.Line, "AMP2049", Severity.Info, message, new Opts { Needle = lenText, From = forAt < 0 ? 0 : forAt + 5, Explicit = main, Alternatives = others });
        }

        /// <summary>The <c>block.notes</c> that note pipelines read, collected before the note flow replaces a pipeline by its value (the unused-output lint needs them).</summary>
        private readonly HashSet<string> notePipelineSources = [];

        private IReadOnlyDictionary<string, FlowEntry> AnalyzeNotes(string tempo, int limit, LangLimits limits)
        {
            ObservationSink? sink = observationSink ?? options.Observations;
            if (sink is null && SyntaxGate.Supports(SyntaxFeatures.Observe))
            {
                ObservationConfig global = ResolveObservation(null);
                sink = new ObservationSink(global.Budgets, global.Level);
            }
            observationSink = sink;

            return NoteFlow.Analyze(
                blocks, tempo, limit, options.ReadFile,
                midiSource: options.MidiSource,
                masterSeed: Project?.MasterSeed ?? 0,
                helpers: helperTable,
                limits: limits,
                clock: options.Clock ?? (() => started),
                capabilities: capabilityPolicy,
                environment: options.Environment,
                isComponent: IsComponentBlock,
                beatsPerBar: Project?.BeatsPerBar ?? 4.0,
                observations: sink,
                observationOptions: sink is null ? null : ResolveObservation,
                observationHelperSites: options.ObservationHelperSites,
                version: AmpleVersions.Of(Project),
                cache: options.NoteFlowCache,
                bars: b => ClipBars.Of(Project, b));
        }

        private ObservationConfig ResolveObservation(BlockNode? block)
        {
            List<ConfigLayerInput> layers = [.. options.ObservationDefaults];
            Dictionary<string, (string Value, int Line)> song = settings.Where(pair => ObservationConfig.IsOption(pair.Key))
                .ToDictionary(pair => pair.Key, pair => (pair.Value, settingLines.GetValueOrDefault(pair.Key)), StringComparer.Ordinal);
            layers.Add(new ConfigLayerInput(new ConfigSource(ConfigLayer.Song), song));
            if (block is not null)
            {
                IReadOnlyList<BlockDirective> directives = options.InstanceDirectives?.GetValueOrDefault(block.Name) ?? block.Directives;
                if (directives.Count > 0)
                {
                    Dictionary<string, (string Value, int Line)> values = new(StringComparer.Ordinal);
                    foreach (BlockDirective directive in directives) values[directive.Name] = (directive.Value, directive.Line);
                    layers.Add(new ConfigLayerInput(new ConfigSource(ConfigLayer.Instance, block.Name), values));
                }
            }
            if (options.ObservationOverride is { } session) layers.Add(session);
            return ObservationConfig.Resolve(layers);
        }

        private void NoteFlowDiagnostics()
        {
            foreach (BlockNode clipBlock in blocks.Where(x => !x.Skipped && x.Type == "midi-clip"))
                foreach (Parameter notesParameter in clipBlock.Parameters.Where(p => p.Name == "notes"))
                    foreach (System.Text.RegularExpressions.Match source in System.Text.RegularExpressions.Regex.Matches(notesParameter.Value, @"(?<![\w.-])([A-Za-z_][\w-]*)\.(notes)\b"))
                        notePipelineSources.Add(source.Groups[1].Value + "." + source.Groups[2].Value);
            bool any = blocks.Any(b => !b.Skipped && b.Type == "midi-clip" && (b.Parameters.Any(p => p.Name == "notes" && NotePipeline.IsExpression(p.Value)) || b.Parts.Any(x => x.Auto)
                || ClipWindow.Hidden(b) > 0))
                || blocks.Any(b => !b.Skipped && b.Type != "midi-clip" && b.Parts.Count > 0 && b.Froms.Any(f => NoteOutputs.Is(f.Output)))
                || blocks.Any(b => !b.Skipped && b.Type != "midi" && b.Parts.Count == 0 && b.Froms.Any(f => !f.Disabled && f.Output == "sequence"))
                || blocks.Any(b => !b.Skipped && b.Type == "midi-clip" && OpenLength.IsOpen(b));
            if (!any)
            {
                OpenLengths(null);
                OutOfBlock(null);
                return;
            }

            string tempo = (Project?.Tempo ?? 120).ToString(CultureInfo.InvariantCulture);
            // the limit of the song (settings { notes.maxEvents N }) replaces the default, but never goes past the limit of the server
            int limit = options.NoteLimit;
            if (settings.TryGetValue("notes.maxEvents", out string? raw) && int.TryParse(raw.Trim('"'), NumberStyles.None, CultureInfo.InvariantCulture, out int fromSong) && fromSong > 0) limit = fromSong;
            limit = Math.Min(limit, NotePipeline.HardCap);
            ParseWork.NoteFlow();
            IReadOnlyDictionary<string, FlowEntry> flow = flowResults = AnalyzeNotes(tempo, limit, LangLimits.From(settings));
            foreach ((FlowEntry owner, PipeIssue typo) in NoteFlow.SeedLint([.. flow.Values])) ReportFlow(owner.Parameter, typo);
            foreach (FlowEntry entry in flow.Values.Where(x => x.IsExpression))
            {
                IReadOnlyList<PipeIssue> typed = options.NoteFlowCache is { } kept
                    ? kept.CheckTypes(entry.Parameter.Value, helperTable) : NotePipeline.CheckTypes(entry.Parameter.Value, helperTable);
                foreach (PipeIssue issue in typed) ReportFlow(entry.Parameter, issue);
                bool Explained(PipeIssue i) => typed.Any(t => i.Start < t.End && t.Start < i.End && t.Id != "quoted-word");
                if (entry.Estimate > limit) ReportFlow(entry.Parameter, new PipeIssue("cost-estimate", $"This pipeline may make up to {entry.Estimate} notes; the limit is {limit}", 0, entry.Parameter.Value.Length));
                foreach (PipeIssue issue in entry.Result.Errors.Where(i => !Explained(i))) ReportFlow(entry.Parameter, issue);
                foreach (PipeIssue issue in entry.Result.Warnings) ReportFlow(entry.Parameter, issue);
                foreach (PipeIssue issue in entry.StageIssues) ReportFlow(entry.Parameter, issue);
            }

            foreach (BlockNode b in blocks.Where(x => !x.Skipped && x.Type == "midi-clip" && x.Parts.Any(p => p.Auto)))
            {
                flow.TryGetValue(b.Name, out FlowEntry? mine);
                for (int k = 0; k < b.Parts.Count; k++)
                {
                    if (!b.Parts[k].Auto) continue;
                    int bars;
                    // the notes and its tail
                    using (NotePipeline.UseMeter(ClipBars.Of(Project, b))) bars = (ClipPlaces.Restarts(b) ? mine?.Unlooped ?? mine?.Result : mine?.Result)?.Value is { } v
                        ? Math.Max(1, NoteFlow.BarsOf(v.Span + TailOf(b)) - (ClipPlaces.Restarts(b) ? ClipWindow.Hidden(b) : 0)) : 1;
                    if (mine?.Result.Value is null) Add(b.Line, "AMP2036", Severity.Warning, "For auto needs the notes of this clip to be valid: the length is taken as 1 bar until they are.", new Opts { Needle = "auto" });
                    b.Parts[k] = b.Parts[k] with { Length = bars };
                }
            }

            HiddenNotes(flow);
            OpenLengths(flow);
            DownstreamSpans(flow);
            OutOfBlock(flow);
            if (!options.ApplyNoteFlow) return;
            foreach (FlowEntry entry in flow.Values.Where(x => x.IsExpression && x.Result.Notes is not null))
            {
                int at = entry.Block.Parameters.FindIndex(p => p.Name == "notes");
                // a clip that begins again at every placement keeps its notes once: the renderer plays them again (ClipPlaces). So does one with loop N, from ample 4 on (LoopCount);
                // loop on and until give the same notes either way
                // and one that hides its first bars (ClipWindow): the renderer lays the window on the notes
                bool again = ClipPlaces.Restarts(entry.Block) || ClipWindow.Hidden(entry.Block) > 0
                    || (LoopCount.Times(entry.Block) is not null && LoopCount.IsExact(entry.Block, AmpleVersions.Of(Project)));
                string once = (again ? entry.Unlooped?.Notes : null) ?? entry.Result.Notes!;
                if (at < 0) continue;
                entry.Block.NotesFormula = entry.Block.Parameters[at].Value;
                entry.Block.Parameters[at] = entry.Block.Parameters[at] with { Value = once };
            }
        }

        // a clip that hides all its notes (ClipWindow) is silent, and nothing else says why
        private void HiddenNotes(IReadOnlyDictionary<string, FlowEntry> flow)
        {
            foreach (FlowEntry entry in flow.Values.Where(e => ClipWindow.Hidden(e.Block) > 0
                && (e.Unlooped ?? e.Result).Value is { Events.Count: > 0 } && e.Result.Value is { Events.Count: 0 }))
            {
                Nothing(entry.Block);
            }

            // a melody, chords and a clip in ticks are not in the note flow
            int version = AmpleVersions.Of(Project);
            foreach (BlockNode b in blocks.Where(b => !b.Skipped && ClipWindow.Hidden(b) > 0 && flow.GetValueOrDefault(b.Name)?.Result.Value is null))
            {
                BlockNode clip = AmpleVersions.UpgradeBlock(b, version);
                if (ClipSilence.BarsWithNotes(clip, ClipBars.Of(Project, b), version) is { Count: 0 }) Nothing(b);
            }

            void Nothing(BlockNode b) =>
                Add(b.Parameters.Last(p => p.Name == ClipWindow.Parameter).Line, "AMP2270", Severity.Warning,
                    $"{b.Name} hides the first {ClipWindow.Hidden(b)} bar(s) of its notes, and none begins after them: nothing is heard.",
                    new Opts { Needle = ClipWindow.Parameter, Hint = "Hide fewer bars, or take the line away." });
        }

        // the length of a midi-clip, a drums block and a send that say none (OpenLength): what they hold, or the 8 bars of an older song, which the check then says
        private void OpenLengths(IReadOnlyDictionary<string, FlowEntry>? flow)
        {
            int version = AmpleVersions.Of(Project);
            int last = blocks.Where(b => !b.Skipped && b.Parts.Count > 0).Select(b => b.Parts.Max(p => p.At + p.Length) - 1).DefaultIfEmpty(OpenLength.Default).Max();
            foreach (BlockNode b in blocks.Where(x => !x.Skipped && !IsComponentBlock(x) && OpenLength.Word.Types.Contains(x.Type) && OpenLength.IsOpen(x)))
            {
                bool said = b.Parameters.Any(p => p.Name == OpenLength.Parameter), follows = OpenLength.Word.IsNew(b, version);
                if (b.Type == "send")
                {
                    if (!follows && !said && last > OpenLength.Default && OpenLength.HearsTheSong(b, blocks)) Short(b, last, "The sound that reaches it from a bus or a mixer");
                    continue;
                }

                int bars = b.Type == "drums" ? OpenLength.SongLineBars(b) : 0;
                if (b.Type == "midi-clip" && flow?.GetValueOrDefault(b.Name)?.Result.Value is { } notes)
                {
                    using IDisposable own = NotePipeline.UseMeter(ClipBars.Of(Project, b));
                    bars = NoteFlow.BarsOf(notes.Span);
                }

                if (bars <= OpenLength.Default) continue;
                b.ContentBars = bars;
                if (follows) b.AutoBars = bars;
                else if (!said) Short(b, bars, b.Type == "drums" ? "Its song" : "What it plays");
            }

            void Short(BlockNode b, int bars, string what) =>
                Add(b.Line, "AMP2293", Severity.Warning, $"{b.Type} \"{b.Name}\" says no length, so in ample {version} it stops after {OpenLength.Default} bars. {what} goes on to bar {bars}.",
                    new Opts { Hint = b.Type == "send" ? $"Place it: at 1 for {bars}." : $"Write bars {bars}." });
        }

        private bool IsPropertyFormula(BlockNode b, Parameter p, TemplateParameterSpec ps) => ps.Kind == "number"
            && (NotePipeline.IsPropertyExpression(p.Value) || helperTable.IsConstant(p.Value.Trim())) && !BeginsWithControl(b, p, ps);

        // "sweep.level * 3000" is written like a property of a block, and it steers the parameter as "3000 * sweep.level" does. Only when every name is a control output and
        // no property of that block: a formula that reads a property keeps its meaning.
        private bool BeginsWithControl(BlockNode b, Parameter p, TemplateParameterSpec ps)
        {
            if (!ps.Automatable || !ControlExpression.LooksLike(p.Value) || WidthControl.Ignores(b, p.Name, AmpleVersions.Of(Project))) return false;
            return ControlExpression.TryParse(p.Value, out _) is { References.Count: > 0 } read && read.References.All(IsControlOnly);
        }

        private bool IsControlOnly(ControlExpression.Reference r)
        {
            if (blocks.FirstOrDefault(x => x.Name == r.Block && !x.Skipped) is not { } source || source.Parameters.Any(x => x.Name == r.Output)) return false;
            if (BlockTemplates.Wider(spec.Templates.GetValueOrDefault(source.Type), source)?.ParameterSpecs.ContainsKey(r.Output) == true) return false;
            return Ports(source).Outputs.FirstOrDefault(o => o.Name == r.Output) is { } output && ControlTypes.Is(ControlTypes.ResolveOutput(source, output.Type));
        }

        /// <summary>The numeric properties of blocks that are expressions: each is evaluated with the helpers and the other blocks, reported, and (for a build) replaced by the value the block takes.</summary>
        private void PropertyFlow()
        {
            List<(BlockNode Block, Parameter Param, TemplateParameterSpec Spec)> targets = [];
            foreach (BlockNode b in blocks.Where(x => !x.Skipped && spec.Templates.ContainsKey(x.Type)))
            {
                foreach (Parameter p in b.Parameters)
                {
                    if (spec.Templates[b.Type].ParameterSpecs.TryGetValue(p.Name, out TemplateParameterSpec? ps) && IsPropertyFormula(b, p, ps)) targets.Add((b, p, ps));
                }
            }

            if (targets.Count == 0) return;
            string tempo = (Project?.Tempo ?? 120).ToString(CultureInfo.InvariantCulture);
            int limit = Math.Min(options.NoteLimit, NotePipeline.HardCap);
            LangLimits limits = LangLimits.From(settings);
            IReadOnlyDictionary<string, FlowEntry> flow = flowResults ?? AnalyzeNotes(tempo, limit, limits);
            Dictionary<string, PropertyResult> resolved = new(StringComparer.Ordinal);
            HashSet<string> chain = new(StringComparer.Ordinal);

            PropertyRead Read(string block, string prop)
            {
                BlockNode? b = blocks.FirstOrDefault(x => !x.Skipped && x.Name == block);
                if (b is null) return new PropertyRead(null, $"There is no block \"{block}\"");
                TemplateSpec? template = BlockTemplates.Wider(spec.Templates.GetValueOrDefault(b.Type), b);
                TemplateParameterSpec? ps = null;
                template?.ParameterSpecs.TryGetValue(prop, out ps);
                Parameter? p = b.Parameters.FirstOrDefault(x => x.Name == prop);
                if (p is null) return ps is null ? new PropertyRead(null, $"\"{block}\" has no property \"{prop}\"") : new PropertyRead(ps.Default, null);
                if (ps is null || !IsPropertyFormula(b, p, ps)) return new PropertyRead(p.Value.Trim().Trim('"'), null);
                PropertyResult r = Resolve(b, p, ps);
                return r.Value is null ? new PropertyRead(null, (r.Errors.Count > 0 ? r.Errors[0].Message : null) ?? $"\"{block}.{prop}\" has no value") : new PropertyRead(r.Value, null);
            }

            NotePipeline.Context Ctx() => new()
            {
                Tempo = tempo,
                Limit = limit,
                MasterSeed = Project?.MasterSeed ?? 0,
                Helpers = helperTable,
                Limits = limits,
                Clock = options.Clock ?? (() => started),
                Capabilities = capabilityPolicy,
                Environment = options.Environment,
                Property = Read,
                Source = name => flow.TryGetValue(name, out FlowEntry? e) && e.Result.Value is { } v ? new NotePipeline.SourceInfo(v, e.Result.Recipe, null) : new NotePipeline.SourceInfo(null, null, $"There is no block \"{name}\" with notes"),
            };

            PropertyResult Resolve(BlockNode b, Parameter p, TemplateParameterSpec ps)
            {
                string key = b.Name + "." + p.Name;
                if (resolved.TryGetValue(key, out PropertyResult? known)) return known;
                if (!chain.Add(key))
                {
                    string cycle = "cycle: " + string.Join(" -> ", chain.Append(key));
                    return new PropertyResult(null, ps.Type, false, [], [new PipeIssue("cycle", cycle, 0, p.Value.Length)], [], "expression", null, null);
                }

                try
                {
                    string type = p.Name == "program" ? "Program" : ps.Unit switch { "dB" => "Gain", "ms" or "s" => "Time", "%" => "Percent", "Hz" => "Frequency", _ => "Number" };
                    PropertyShape shape = new(p.Name, type, ps.Unit, ps.Default, ps.Min, ps.Max);
                    PropertyResult result = NotePipeline.EvaluateProperty(p.Value, Ctx(), shape);
                    resolved[key] = result;
                    return result;
                }
                finally
                {
                    chain.Remove(key);
                }
            }

            foreach ((BlockNode b, Parameter p, TemplateParameterSpec ps) in targets)
            {
                PropertyResult r = Resolve(b, p, ps);
                int at = lines[p.Line].IndexOf(p.Value.Split('\n')[0], StringComparison.Ordinal);
                Parameter shown = p with { ValueColumn = Math.Max(0, at) };
                foreach (PipeIssue issue in r.Errors) ReportFlow(shown, issue);
                foreach (PipeIssue issue in r.Warnings) ReportFlow(shown, issue);
                if (r.Dynamic) ReportFlow(shown, new PipeIssue("dynamic-property", $"{b.Name}.{p.Name} depends on a volatile value ({string.Join(", ", r.DynamicInputs)}): it can differ between builds until it is baked", 0, p.Value.Length));
                propertyBindings.Add(new PropertyBinding(b.Name, p.Name, p.Value.Trim(), r.Value, r.State, r.Dynamic, r.BakedText, r.SourceText, p.Line) { Hash = r.Hash, ExpressionText = r.ExpressionText });
                if (r.Dynamic) stabilityNotes.AddRange(r.DynamicInputs.Select(i => $"{b.Name}.{p.Name}: {i}"));
                if (r.BakedDynamic) bakedDynamicSeen = true;
                if (r.State is "stale" or "dirty") staleSeen = true;
                if (options.ApplyNoteFlow && r.Value is not null)
                {
                    int index = b.Parameters.FindIndex(x => x.Name == p.Name);
                    if (index >= 0) b.Parameters[index] = b.Parameters[index] with { Value = r.Value };
                }
            }
        }

        private bool bakedDynamicSeen;

        private bool staleSeen;

        // AMP2111: the target of a master is only written down; the level changes only through a normalize block that feeds the master (every ample version)
        private void MasterTarget()
        {
            Dictionary<string, BlockNode> byName = new(StringComparer.Ordinal);
            foreach (BlockNode x in blocks.Where(x => !x.Skipped)) byName.TryAdd(x.Name, x);
            foreach (BlockNode master in blocks.Where(x => !x.Skipped && x.Type == "master"))
            {
                if (master.Parameters.FirstOrDefault(p => p.Name == "target") is not { } target || NormalizeReaches(master)) continue;
                Add(target.Line, "AMP2111", Severity.Warning, "target does not change the level; add a normalize block.",
                    new Opts { Needle = "target", Hint = "A normalize block in loudness mode that feeds the master sets the level." });
            }

            // a component is not looked into: what it does inside is not known here
            bool NormalizeReaches(BlockNode master)
            {
                HashSet<string> seen = new(StringComparer.Ordinal) { master.Name };
                Queue<BlockNode> next = new([master]);
                while (next.TryDequeue(out BlockNode? b))
                {
                    foreach (FromLine f in b.Froms.Where(f => !f.Disabled))
                    {
                        if (!seen.Add(f.Block) || !byName.TryGetValue(f.Block, out BlockNode? source)) continue;
                        bool off = source.Parameters.Any(p => p.Name == "enabled" && p.Value.Trim() == "off");
                        if ((source.Type == "normalize" && !off) || IsComponentBlock(source)) return true;
                        next.Enqueue(source);
                    }
                }

                return false;
            }
        }

        private void Stability()
        {
            foreach (FlowEntry entry in (flowResults ?? new Dictionary<string, FlowEntry>()).Values)
            {
                if (entry.Result.Dynamic) stabilityNotes.AddRange(entry.Result.DynamicInputs.Select(i => $"{entry.Block.Name}: {i}"));
                if (entry.Result.BakedDynamic) bakedDynamicSeen = true;
                if (entry.StageIssues.Any(i => i.Id is "stale-bake" or "dirty-bake") || entry.Result.Warnings.Any(i => i.Id is "stale-value-bake" or "dirty-value-bake")) staleSeen = true;
            }

            bool dynamic = stabilityNotes.Count > 0;
            StabilityState = staleSeen ? "stale" : dynamic ? "dynamic" : bakedDynamicSeen ? "baked-dynamic" : "stable";
        }

        // the settings of the flite voice next to another engine: the build refuses them (AMP5351), so the check says it too; a value that is the default of the template is no setting
        // a plain number with a unit its parameter does not take: the build reads the number and drops the unit. Ample 1 keeps that with the warning
        // AMP2099; ample 2 refuses it (AMP2113, owner 2026-12-08). The fix writes the number alone, cut to the range as the build cuts it.
        // strict: the version of the song (or of the module file of the block) is 2 or more, also for a block with sections, so an ample 1 song keeps building
        private void UnitNotTaken(bool strict, Parameter p, string? declared, double? min, double? max, string unit, string? after = null)
        {
            string written = p.Value.Trim();
            string low = min is double lowest ? Fmt(lowest) : "...", high = max is double highest ? Fmt(highest) : "...";
            string range = min is null && max is null ? string.Empty : $" ({low}..{high}{(string.IsNullOrEmpty(declared) ? string.Empty : " " + declared)})";
            string number = written.Trim('"').Trim();
            number = number[..(number.Length - unit.Length)].TrimEnd();
            string message = string.IsNullOrEmpty(declared)
                ? $"{p.Name} has no unit: write {p.Name} {number}{range}."
                : $"{p.Name} takes {declared}, not {unit}: write {p.Name} {number} {declared}{range}.";
            NumberDiagnostic(p, strict ? "AMP2113" : "AMP2099", strict, strict ? message : message[..^1] + $"; the {unit} is ignored.", declared, min, max, after);
        }

        // the value without the comment at the end of its line (gain 5 dB  # loud, wave saw  # bright): the build reads the value before it, so the checks
        // of numbers (unit, text after the number, range), of choice words (AMP2104), of one setting per line (AMP2110) and of level lists (AMP2098) do too.
        // A value that was one quoted text has no comment in it.
        private static Parameter NumberPart(Parameter p) => p.Written is not null ? p : p with { Value = Comments.WithoutTrailing(p.Value) };

        // text after a number that the build does not read (pan 20 30, pan 12.5.3, cutoff 1 kHz 3): AMP2114 in ample 2, AMP2115 in ample 1
        private void TextAfterNumber(bool strict, Parameter p, string? declared, double? min, double? max, string extra, string? after = null)
        {
            string text = p.Value.Trim().Trim('"').Trim();
            string number = text[..(text.Length - extra.Length)].TrimEnd();
            string unit = UnitValues.LeadingUnit(text);
            bool unitTaken = unit.Length > 0 && UnitValues.NotTaken(number, "number", declared) is null;
            string meant = unitTaken ? number : number[..(number.Length - unit.Length)].TrimEnd();
            string ignored = text[meant.Length..].Trim();
            string message = $"{p.Name} {text}: \"{ignored}\" after the number is not read";
            NumberDiagnostic(p, strict ? "AMP2114" : "AMP2115", strict, strict ? $"{message}: write {p.Name} {meant}." : message + ".", declared, min, max, after);
        }

        // the fix writes the number the build played, without the unit and cut to the range, as the migration does (UnitValues.Played)
        private void NumberDiagnostic(Parameter p, string code, bool strict, string message, string? declared, double? min, double? max, string? after)
        {
            string written = p.Value.Trim();
            string played = UnitValues.Played(written, "number", declared, min, max) ?? written;
            int nameAt = NameEnd(lines[p.Line], p.Name);
            if (after is not null && lines[p.Line].IndexOf(after, nameAt, StringComparison.Ordinal) is >= 0 and int start) nameAt = start + after.Length;
            bool quoted = written.StartsWith('"');
            Add(p.Line, code, strict ? Severity.Error : Severity.Warning, message, new Opts
            {
                Needle = p.Name,
                FixNeedle = quoted ? null : written,
                FixFrom = nameAt,
                FixLabel = quoted ? null : "Write " + played,
                FixText = quoted ? null : played,
            });
        }

        // a plain number where more than one kind of unit is possible (fade start 5: bars or seconds; delay left 375: ms or a note value), also a position
        // of a fade (fadein(5, 2)): it keeps its meaning, in both versions, and the warning AMP2116 has a fix that writes the unit (owner, 2026-12-08)
        private void UnitsUnstated(Parameter p, IReadOnlyList<string>? units, bool events = false)
        {
            string written = p.Value.Trim();
            string bare = written.Trim('"').Trim();
            string? fixedText = null, message = null;
            if (UnitValues.Unstated(written, units) is { } unit)
            {
                fixedText = UnitValues.WithUnit(bare, unit);
                message = $"{p.Name} {bare} has no unit: write {p.Name} {fixedText} ({string.Join(" or ", units!)}).";
            }
            else if (UnitValues.FadeUnstated(bare) is { } fade)
            {
                fixedText = fade;
                message = $"{p.Name} {bare}: a fade position without a unit is bars: write {p.Name} {fade}.";
            }
            else if (events && UnitValues.EventsUnstated(bare) is { } timed)
            {
                // the times of rewind events (at 15.5 scratch 500ms): a time without a unit is bars; the unit is written onto the number there (15.5bars)
                fixedText = timed;
                message = $"{p.Name}: a time without a unit is bars: write {timed}.";
            }

            if (fixedText is null || message is null) return;
            string fixedValue = written.StartsWith('"') ? "\"" + fixedText + "\"" : fixedText;
            Add(p.Line, "AMP2116", Severity.Warning, message, new Opts
            {
                Needle = p.Name,
                FixNeedle = written,
                FixFrom = NameEnd(lines[p.Line], p.Name),
                FixLabel = "Write " + fixedText,
                FixText = fixedValue,
            });
        }

        // the numbers of the options of a section, as for a flat parameter: a unit the option does not take, text after the number
        private void SectionNumbers(bool strict, SectionNode section, IReadOnlyList<SectionSpec> specs)
        {
            if (specs.FirstOrDefault(x => x.Kind == section.Kind) is not { } spec) return;
            foreach (Parameter p in section.Parameters.Select(NumberPart))
            {
                if (spec.Options?.FirstOrDefault(o => o.Name == p.Name) is not { } o || p.Line < 0 || p.Line >= lines.Length) continue;
                UnitsUnstated(p, o.Units);
                if (o.Kind != "number") continue;
                if (o.Range && UnitValues.RangeParts(p.Value) is var (start, end))
                {
                    // a start and an end (cutoff 2200Hz..190Hz): the renderer reads each as a number, so each follows the rules of one
                    SectionNumber(strict, p with { Value = start }, o);
                    SectionNumber(strict, p with { Value = end }, o, after: start);
                }
                else SectionNumber(strict, p, o);
            }

            foreach (SectionNode inner in section.Sections) SectionNumbers(strict, inner, spec.Sections);
        }

        // no option inside a section follows a fade or a control: it is read, and the sound does not move
        private void IgnoredInSection(BlockNode block, SectionNode section, IReadOnlyList<SectionSpec> specs)
        {
            if (specs.FirstOrDefault(x => x.Kind == section.Kind) is not { } spec) return;
            foreach (Parameter p in section.Parameters.Where(p => CurveParameters.IsOption(block.Type, section.Kind, p.Name)))
            {
                string option = $"{section.Kind} {p.Name} of {block.Type} {block.Name}";
                if (FadeTargets.IsFade(p.Value))
                {
                    Add(p.Line, "AMP2265", Severity.Warning, $"{option} does not follow a fade: the build plays none.", new Opts { Needle = p.Name, Hint = FadeTargets.Places });
                }
                else if (ReadsControl(p.Value, blocks) is { } control)
                {
                    Add(p.Line, "AMP2295", Severity.Warning, $"{option} does not follow {control}: an option inside a section follows no control.",
                        new Opts { Needle = p.Name, Hint = "Write a plain number, or steer a parameter that stands outside a section." });
                }
            }

            foreach (SectionNode inner in section.Sections) IgnoredInSection(block, inner, spec.Sections);
        }

        // one number of a section option; after: the text on the line it stands after (the start of a range), so the fix finds the end and not the start
        private void SectionNumber(bool strict, Parameter p, SectionOption o, string? after = null)
        {
            if (UnitValues.NotTaken(p.Value, o.Kind, o.Unit, o.Units) is { } unit) UnitNotTaken(strict, p, o.Unit, o.Min, o.Max, unit, after);
            else if (UnitValues.Trailing(p.Value, o.Kind) is { } extra) TextAfterNumber(strict, p, o.Unit, o.Min, o.Max, extra, after);
        }

        // ample 2 and later: a compressor, chorus, gate or limiter without sections refuses a value outside its 1.x range at build (AMP5351,
        // Effects.OldRange); the check says it first (AMP2291). A curve or a control is not refused there, so not here either.
        // A block from a component or module file follows the version of that file: an ample 1 file is cut to the range, also in a newer song.
        private void OldRangeRefusals(BlockNode b)
        {
            if (AmpleVersions.OfBlock(b, AmpleVersions.Of(Project)) < 2 || !OldRanges.Apply(b)) return;
            foreach ((string name, double min, double max) in OldRanges.Of(b.Type))
            {
                Parameter? p = b.Parameters.LastOrDefault(x => x.Name == name);
                if (p is null) continue;
                string value = p.Value.Trim().Trim('"');
                if (OldRanges.Cut(UnitValues.Of(b.Type, name, value), min, max) is null) continue;   // in the declared unit, as the build: 0.3 s is 300 ms. A curve is not refused
                string range = $"{Fmt(min)} to {Fmt(max)}";
                Add(p.Line, "AMP2291", Severity.Error,
                    $"{name} {value} is outside {range} for a {b.Type} without sections: the build refuses it (AMP5351).",
                    new Opts
                    {
                        Needle = name,
                        Hint = $"Use a value from {range}, or write the block with sections for the 2.0 range.",
                    });
            }
        }

        // a value of lfo(...) or env(...) takes dB or no unit: the build refuses another (AMP5371, Automation.Point); the check says it first (AMP2292, CurveUnits)
        private void CurveUnitRefusals(BlockNode b)
        {
            if (string.Equals(b.Parameters.LastOrDefault(x => x.Name == "enabled")?.Value.Trim().Trim('"'), "off", StringComparison.Ordinal)) return;
            foreach (Parameter p in b.Parameters)
            {
                foreach ((string value, string unit) in CurveUnits.ForeignIn(Curve(b, p.Name, p.Value).Trim().Trim('"').Trim()))
                {
                    Add(p.Line, "AMP2292", Severity.Error,
                        $"{p.Name}: the value {value} of a curve has the unit {unit}; a curve takes dB or a plain number, and the build refuses it (AMP5371).",
                        new Opts { Needle = value, Hint = "Write the number alone, or in dB." });
                }
            }
        }

        private void SpeechEngineSettings(BlockNode b, TemplateSpec t)
        {
            string Written(string name) => b.Parameters.FirstOrDefault(p => p.Name == name)?.Value.Trim().Trim('"') ?? string.Empty;
            string engine = Written("engine").ToLowerInvariant();
            if (engine.Length == 0) engine = t.ParameterSpecs.TryGetValue("engine", out TemplateParameterSpec? chosen) ? chosen.Default : "humanico";
            if (engine == "flite") return;
            foreach (Parameter p in b.Parameters.Where(p => p.Name is "voice" or "pitch_range" or "lead_trim" or "pause_scale" or "brightness" or "lexicon" or "spell"))
            {
                string value = p.Value.Trim().Trim('"');
                string normal = t.ParameterSpecs.TryGetValue(p.Name, out TemplateParameterSpec? spec) ? spec.Default : string.Empty;
                bool same = p.Name is "lexicon" or "spell" ? value.Length == 0 : SameSetting(value, normal);
                if (same) continue;
                AddIgnored(p.Line, "AMP2103", $"{p.Name} belongs to the flite engine: it is ignored here, because this block uses the engine {engine}.",
                    new Opts { Needle = p.Name, Hint = "Remove the line, or write engine flite." });
            }
        }

        private static bool SameSetting(string value, string normal) =>
            double.TryParse(value.Split(' ')[0], NumberStyles.Float, CultureInfo.InvariantCulture, out double now)
            && double.TryParse(normal, NumberStyles.Float, CultureInfo.InvariantCulture, out double usual)
                ? now == usual
                : string.Equals(value, normal, StringComparison.OrdinalIgnoreCase);

        private void HelperDiagnostics()
        {
            if (SettingsLine >= 0)
            {
                foreach ((string key, long requested, long cap) in LangLimits.Overruns(settings))
                    Add(SettingsLine, "AMP2071", Severity.Warning, $"{key} {requested} is above the cap of the server ({cap}): {cap} is used.", new Opts { Needle = key, Hint = "A song may lower a limit or raise it up to the cap of the server, never above it." });
            }

            List<HelperIssue> issues = [];
            List<CapabilityIssue> capabilityIssues = [];
            capabilityPolicy = CapabilityPolicy.Resolve(options.ServerCapabilities ?? ServerCapabilities.Current, options.ProjectCapabilities, capabilityEntries, capabilityIssues);
            foreach (CapabilityIssue ci in capabilityIssues)
                Add(Math.Max(0, ci.Line), "AMP2076", Severity.Error, ci.Line < 0 ? "In the project file (.ample/project.json): " + ci.Message : ci.Message, ci.Line < 0 ? new Opts() : new Opts { Needle = ci.Needle, FixLabel = ci.Suggestion is null ? null : $"Use {ci.Suggestion}", FixNeedle = ci.Suggestion is null ? null : ci.Needle, FixText = ci.Suggestion });
            // a capability that is off by default and that the project switches on is never silent: every song of the project says so (AMP2097)
            ServerCapabilities host = options.ServerCapabilities ?? ServerCapabilities.Current;
            foreach (CapabilityState state in capabilityPolicy.States.Where(c => c.Effective && c.Scope == "project" && !host.DefaultOn.Contains(c.Name)))
                Add(0, "AMP2097", Severity.Info, $"The capability {state.Name} is switched on by the project (.ample/project.json), not by this song.", new Opts { Hint = $"To keep it off for this song: settings {{ capabilities.{state.Name} off }}." });
            // the process of every component of this text is a helper like any other (its lines stand where the process lines stand), so that it is checked, typed and evaluated by the helper system
            List<ComponentDefinition> visibleComponents = [.. Components.Definitions, .. (options.Components ?? []).Concat(ImportedByFile()).Where(x => !Components.Definitions.Contains(x))];
            List<NestIssue> nestIssues = [];
            foreach (ComponentDefinition component in Components.Definitions.Where(c => c.ProcessLine >= 0 && !c.IsAudio)) helperSources.Add((ComponentHelper.Text(component, visibleComponents, nestIssues), component.ProcessLine));
            // the components that these call and that this text does not declare (the ones it imports): their helpers are needed for the check, without a line of their own
            HashSet<ComponentDefinition> calledComponents = [];
            Queue<ComponentDefinition> toCheck = new(Components.Definitions.Where(c => c.ProcessLine >= 0 && !c.IsAudio));
            while (toCheck.Count > 0)
                foreach (ComponentDefinition callee in ComponentNesting.Callees(toCheck.Dequeue(), visibleComponents))
                    if (!Components.Definitions.Contains(callee) && calledComponents.Add(callee)) toCheck.Enqueue(callee);
            foreach (ComponentDefinition callee in calledComponents.Where(c => c.ProcessLine >= 0)) helperSources.Add((ComponentHelper.Text(callee, visibleComponents), -1));
            foreach (NestIssue nest in nestIssues.Concat(ComponentNesting.Analyze(visibleComponents).Where(i => Components.Definitions.Contains(i.Component))))
                Add(Math.Max(0, nest.Component.ProcessLine), nest.Code, nest.Severity, nest.Message, new Opts());
            helperTable = NotePipeline.HelperTable.Build(helperSources, issues, visibleComponents);
            foreach ((int line, int start, int end, string call, string capability) in helperTable.VolatileUses())
            {
                if (capabilityPolicy.Allowed(capability)) continue;
                ReportFlow(new Parameter("helper", helperSources.First(x => x.Line == line).Text, line) { ValueColumn = 0 }, new PipeIssue("capability-denied", $"{call}() needs the capability `{capability}`, which is {capabilityPolicy.Why(capability)}", start, end));
            }

            Dictionary<int, string> sourceAt = [];   // the declaration that starts on a line, the first of them
            foreach ((string text, int line) in helperSources) sourceAt.TryAdd(line, text);
            foreach (HelperIssue h in issues)
            {
                string declText = sourceAt[h.Line];
                ReportFlow(new Parameter("helper", declText, h.Line) { ValueColumn = 0 }, h.Issue);
            }

            // a helper that nothing calls (only in a song: a library of helpers has no blocks to call them)
            if (blocks.Count > 0)
            {
                Dictionary<string, List<int>> words = CodeWords();
                foreach (HelperInfo info in helperTable.Infos.Where(i => i.Kind == "helper" && !i.Name.StartsWith("__c_", StringComparison.Ordinal)))
                {
                    string? text = sourceAt.GetValueOrDefault(info.Line);
                    int first = text is null ? 0 : info.Line;
                    int last = first + (text?.Count(ch => ch == '\n') ?? 0);
                    // the lines of a word are in order, so one outside the declaration is the first or the last of them
                    bool called = words.TryGetValue(info.Name, out List<int>? at) && (at[0] < first || at[^1] > last);
                    if (!called) ReportFlow(new Parameter("helper", text ?? string.Empty, info.Line) { ValueColumn = 0 }, new PipeIssue("unused-helper", $"\"{info.Name}\" is never called in this song", (text ?? string.Empty).IndexOf(info.Name, StringComparison.Ordinal), (text ?? string.Empty).IndexOf(info.Name, StringComparison.Ordinal) + info.Name.Length));
                }
            }
        }

        // the words of the song outside comments (letters, digits, _ and -; in any casing) with the lines they stand on, gone over once for all the helpers
        private Dictionary<string, List<int>> CodeWords()
        {
            Dictionary<string, List<int>> words = new(StringComparer.OrdinalIgnoreCase);
            for (int k = 0; k < lines.Length; k++)
            {
                EvaluationAllowance.Read(1 + (lines[k].Length / 16));
                int comment = NotePipeline.CommentStart(lines[k], k < NoteLanguage.Count && NoteLanguage[k]);
                foreach (ValueMatch m in WordRun().EnumerateMatches(comment < 0 ? lines[k] : lines[k].AsSpan(0, comment)))
                {
                    string word = lines[k].Substring(m.Index, m.Length);
                    if (!words.TryGetValue(word, out List<int>? at)) words[word] = at = [];
                    if (at.Count == 0 || at[^1] != k) at.Add(k);
                }
            }

            return words;
        }

        /// <summary>The doc comments of the file by the line of the declaration under them (read from the original text, comments included).</summary>
        public Dictionary<int, DocComment> Docs { get; init; } = [];

        /// <summary>The components read from this text.</summary>
        public ComponentFile Components { get; init; } = ComponentFile.Empty;

        /// <summary>The lines of the original text, comments included (the lines the parser reads have the block comments blanked).</summary>
        public string[] Original { get; init; } = [];

        /// <summary>For every line whether it is in the note language (<see cref="Comments.InNoteLanguage"/>).</summary>
        public IReadOnlyList<bool> NoteLanguage { get; init; } = [];

        /// <summary>Whether a documented type says the same as a declared one: unions are compared as sets of members, aliases (type X = A | B) are written out, an optional type (Int?) is the type itself, the arguments of a generic are compared as types of their own, and case is ignored.</summary>
        private bool SameType(string documented, string declared) => DocTypes.Canonical(documented, AliasMembers).SetEquals(DocTypes.Canonical(declared, AliasMembers));

        private IReadOnlyList<string>? AliasMembers(string name) => helperTable.TryType(name, out List<string> members) ? members : null;

        private bool KnownType(string member)
        {
            string name = member.TrimEnd('?');
            return name.EndsWith("[]", StringComparison.Ordinal) || NoteCatalog.Types.ContainsKey(name) || Comments.BuiltinTypes.Contains(name) || helperTable.TryType(name, out _) || name is "Value" or "None" or "Null" or "Any";
        }

        /// <summary>What a doc comment says about a helper against what the declaration says (AMP2090 to AMP2094), and the calls of a helper that is deprecated (AMP2093). Only a helper that has a doc comment is checked, so a song without doc comments has nothing new to say.</summary>
        private void DocDiagnostics()
        {
            Fix? Replace(string label, int line, int start, int end, string text) => start < 0 || line >= Original.Length ? null : new Fix(label, "replace", text, line + 1, CodePointColumn(Original[line], start) + 1, CodePointColumn(Original[line], end) + 1, false);
            string? NearestType(string unknown)
            {
                IEnumerable<string> known = NoteCatalog.Types.Keys.Concat(Comments.BuiltinTypes).Concat(helperTable.TypeNames);
                return known.Select(k => (Name: k, Distance: NotePipeline.Distance(unknown.ToLowerInvariant(), k.ToLowerInvariant()))).Where(x => x.Distance <= 2).OrderBy(x => x.Distance).Select(x => x.Name).FirstOrDefault();
            }

            foreach (HelperInfo info in helperTable.Infos.Where(i => i.Kind == "helper"))
            {
                if (!Docs.TryGetValue(info.Line, out DocComment? doc)) continue;
                string names = string.Join(", ", info.Params.Select(p => p.Name));
                foreach (DocParam documented in doc.Params)
                {
                    HelperParamInfo? declared = info.Params.FirstOrDefault(p => string.Equals(p.Name, documented.Name, StringComparison.OrdinalIgnoreCase));
                    Comments.TagSpan? tag = Comments.FindTag(Original, doc, "param", documented.Name);
                    if (declared is null)
                    {
                        string? suggestion = info.Params.Select(p => p.Name).Where(n => doc.ParamText(n) is null).Select(n => (Name: n, Distance: NotePipeline.Distance(n.ToLowerInvariant(), documented.Name.ToLowerInvariant()))).Where(x => x.Distance <= 2).OrderBy(x => x.Distance).Select(x => x.Name).FirstOrDefault();
                        Fix? fix = null;
                        if (tag is not null && suggestion is not null) fix = Replace($"Rename @param {documented.Name} to {suggestion}", tag.Line, tag.NameStart, tag.NameEnd, suggestion);
                        else if (tag is { StandsAlone: true }) fix = new Fix("Remove this @param line", "replace", string.Empty, tag.Line + 1, 1, 1, true, tag.EndLine + 2);   // risky: it removes text, so "Fix all" leaves it alone
                        Add(info.Line, "AMP2090", Severity.Warning, $"The doc comment of \"{info.Name}\" describes a parameter \"{documented.Name}\" that it does not have ({(names.Length == 0 ? "it has none" : "it has " + names)}).", new Opts { Needle = info.Name, Explicit = fix, Hint = "Fix the name, or remove the @param line (a parameter that was renamed or removed leaves its note behind)." });
                        continue;
                    }

                    if (documented.Type is { } type && !SameType(type, declared.Type))
                        Add(info.Line, "AMP2091", Severity.Warning, $"The doc comment says \"{documented.Name}\" is {type}, the declaration says {declared.Type}.", new Opts { Needle = info.Name, Explicit = tag is null ? null : Replace($"Use {declared.Type} in the comment", tag.Line, tag.TypeStart, tag.TypeEnd, declared.Type), Hint = $"Use {declared.Type} in the comment, or change the declaration to {type}." });
                    if (documented.Type is { } written && tag is { TypeStart: >= 0 })
                    {
                        foreach (string member in DocTypes.Names(written).Distinct(StringComparer.OrdinalIgnoreCase).Where(m => !KnownType(m)))
                        {
                            string? near = NearestType(member);
                            int at = Original[tag.Line].IndexOf(member, tag.TypeStart, StringComparison.Ordinal);
                            Add(info.Line, "AMP2092", Severity.Warning, $"The doc comment of \"{info.Name}\" uses a type that does not exist: {member}.", new Opts { Needle = info.Name, Explicit = near is null || at < 0 ? null : Replace($"Change {member} to {near}", tag.Line, at, at + member.Length, near), Hint = "The types are Int, Float, Notes, Interval, Duration ... (docs/language/15-musical-types.md) and the type aliases of the file." });
                        }
                    }
                }

                if (doc.ReturnType is { } returned)
                {
                    Comments.TagSpan? returnTag = Comments.FindTag(Original, doc, "return", null);
                    if (info.Returns is { } declaredReturn && !SameType(returned, declaredReturn))
                        Add(info.Line, "AMP2091", Severity.Warning, $"The doc comment says \"{info.Name}\" returns {returned}, the declaration says {declaredReturn}.", new Opts { Needle = info.Name, Explicit = returnTag is null ? null : Replace($"Use {declaredReturn} in the comment", returnTag.Line, returnTag.TypeStart, returnTag.TypeEnd, declaredReturn), Hint = $"Use {declaredReturn} in the comment, or change the declaration to {returned}." });
                    foreach (string member in DocTypes.Names(returned).Distinct(StringComparer.OrdinalIgnoreCase).Where(m => !KnownType(m)))
                    {
                        string? near = NearestType(member);
                        int at = returnTag is { TypeStart: >= 0 } ? Original[returnTag.Line].IndexOf(member, returnTag.TypeStart, StringComparison.Ordinal) : -1;
                        Add(info.Line, "AMP2092", Severity.Warning, $"The doc comment of \"{info.Name}\" uses a type that does not exist: {member}.", new Opts { Needle = info.Name, Explicit = near is null || at < 0 || returnTag is null ? null : Replace($"Change {member} to {near}", returnTag.Line, at, at + member.Length, near), Hint = "The types are Int, Float, Notes, Interval, Duration ... (docs/language/15-musical-types.md) and the type aliases of the file." });
                    }
                }

                if (doc.Params.Count > 0)
                {
                    string[] missing = [.. info.Params.Where(p => doc.ParamText(p.Name) is null).Select(p => p.Name)];
                    if (missing.Length > 0)
                    {
                        // add the missing lines after the last @param (and the text that goes on under it), in the same style
                        Comments.TagSpan? last = doc.Params.Select(p => Comments.FindTag(Original, doc, "param", p.Name)).Where(t => t is not null).OrderBy(t => t!.Line).LastOrDefault();
                        Fix? add = last is null || Original[last.EndLine].Contains("*/", StringComparison.Ordinal) ? null : new Fix($"Add @param for {string.Join(", ", missing)}", "replace", string.Concat(missing.Select(m => "\n" + last.Prefix + "@param " + m + " ")), last.EndLine + 1, CodePointColumn(Original[last.EndLine], Original[last.EndLine].Length) + 1, CodePointColumn(Original[last.EndLine], Original[last.EndLine].Length) + 1, false);
                        Add(info.Line, "AMP2094", Severity.Info, $"The doc comment of \"{info.Name}\" describes some parameters but not {string.Join(", ", missing)}.", new Opts { Needle = info.Name, Explicit = add, Hint = "Add a @param line for it, or silence this with # ample-ignore AMP2094 on the line above." });
                    }
                }

                if (doc.Deprecated is { } why)
                {
                    int declaredLines = helperSources.FirstOrDefault(x => x.Line == info.Line).Text?.Count(ch => ch == '\n') ?? 0;
                    System.Text.RegularExpressions.Regex call = new(@"(?<![\w-])" + System.Text.RegularExpressions.Regex.Escape(info.Name) + @"\s*\(", System.Text.RegularExpressions.RegexOptions.IgnoreCase, TimeSpan.FromSeconds(1));
                    for (int k = 0; k < lines.Length; k++)
                    {
                        if (k >= info.Line && k <= info.Line + declaredLines) continue;
                        int comment = NotePipeline.CommentStart(lines[k], k < NoteLanguage.Count && NoteLanguage[k]);
                        string code = comment < 0 ? lines[k] : lines[k][..comment];
                        if (call.IsMatch(code)) Add(k, "AMP2093", Severity.Warning, $"\"{info.Name}\" is deprecated{(why.Length > 0 ? ": " + why : ".")}", new Opts { Needle = info.Name, Hint = "Use what the doc comment points to, or silence this with # ample-ignore AMP2093 on the line above." });
                    }
                }
            }
        }

        /// <summary>The components a component file imports, when the file is read on its own (the editor, <c>ample components check</c>) and the host gave no resolved ones: the nested calls in its audio processes need them.</summary>
        private IReadOnlyList<ComponentDefinition> ImportedByFile() => Components.Imports.Count > 0 && options.ReadFile is not null && (options.Components ?? []).Count == 0 ? ComponentRegistry.Resolve(string.Join('\n', Original), "file", t => options.ReadFile(t), spec).Visible : [];

        private bool IsComponentBlock(BlockNode b) => spec.Templates.TryGetValue(b.Type, out TemplateSpec? t) && t.Component;

        private void AddComponentIssue(ComponentIssue i) => diagnostics.Add(new Diagnostic(i.Code, i.Severity, i.Line + 1, i.Col + 1, Math.Max(i.EndCol, i.Col + 1) + 1, i.Message, i.Hint, null, null));

        /// <summary>The problems of the component declarations of this text and of the instances of components in it.</summary>
        private void ComponentDiagnostics()
        {
            string tempo = (Project?.Tempo ?? 120).ToString("0.###", CultureInfo.InvariantCulture);
            foreach (ComponentIssue issue in Components.Issues) AddComponentIssue(issue);
            foreach (ComponentDefinition d in Components.Definitions)
            {
                foreach (ComponentIssue issue in ComponentChecker.Check(d, spec)) AddComponentIssue(issue);
                foreach (ComponentIssue issue in ComponentChecker.CheckDefaults(d, tempo)) AddComponentIssue(issue);
                if (d.IsAudio && !d.Outputs.Any(p => p.Type.TrimEnd('?') == "Notes"))
                {
                    // the process of an audio component is a graph of processors: read it once with the defaults, so that its problems are shown where they are written
                    AudioGraph graph = AudioGraphBuilder.Build(d, spec, new Dictionary<string, string>(StringComparer.Ordinal), Project?.Tempo ?? 120, [.. Components.Definitions, .. options.Components ?? [], .. ImportedByFile()]);
                    foreach (ComponentIssue issue in graph.Issues) AddComponentIssue(issue);
                    if (!graph.ClientPreview && !graph.Issues.Any(i => i.Severity == Severity.Error))
                        AddComponentIssue(new ComponentIssue(d.ProcessLine, 0, 1, "AMP2236", Severity.Info, $"The browser cannot preview {string.Join(", ", graph.NoPreview)}: the component is rendered by the server only.", string.Empty));
                    if (ComponentUiReader.Effective(d).Preview == "live" && !graph.Issues.Any(i => i.Severity == Severity.Error) && !graph.LivePreview)
                        AddComponentIssue(new ComponentIssue(d.ProcessLine, 0, 1, "AMP2245", Severity.Info, $"The live preview needs a real-time chain for every processor; {string.Join(", ", graph.NoLive)} {(graph.NoLive.Count == 1 ? "has" : "have")} none, so the Live switch stays off for this component.", "Use processors the browser can run live (eq, filter, compressor, distortion, delay, reverb, chorus, gain), or take preview live out."));
                    if (graph.LatencyMs > 0)
                        AddComponentIssue(new ComponentIssue(d.ProcessLine, 0, 1, "AMP2236", Severity.Info, $"The component adds {graph.LatencyMs.ToString("0.##", CultureInfo.InvariantCulture)} ms of latency (its branches are lined up inside it); to line it up with other tracks too, write settings {{ audio.latencyCompensation on }}.", string.Empty));
                }
            }

            foreach (BlockNode block in blocks.Where(b => !b.Skipped && spec.Templates.TryGetValue(b.Type, out TemplateSpec? t) && t.Component)) ComponentInstance(block, spec.Templates[block.Type], tempo);
        }

        private void ComponentInstance(BlockNode block, TemplateSpec template, string tempo)
        {
            foreach (Parameter p in block.Parameters)
            {
                if (!template.ParameterSpecs.TryGetValue(p.Name, out TemplateParameterSpec? ps)) continue;
                string value = p.Value.Trim();
                if (ps.Type == "Notes")
                {
                    if (NotePipeline.IsExpression(value)) continue;
                    List<PipeIssue> bad = [];
                    NotePipeline.ReadNotes(value.Trim('"'), bad);
                    if (bad.Count > 0) Add(p.Line, "AMP2218", Severity.Error, $"The notes of \"{p.Name}\" cannot be read: {bad[0].Message}.", new Opts { Needle = p.Name });
                    continue;
                }

                if (NotePipeline.IsPropertyExpression(value)) continue;
                // a component property of another kind than a number: a switch is true or false, a text is any text; the number evaluator below is not for them
                if (ps.Type == "Bool")
                {
                    if (value is not ("true" or "false")) Add(p.Line, "AMP2218", Severity.Error, $"\"{value}\" is not a Bool for \"{p.Name}\" of {block.Type}: write true or false.", new Opts { Needle = value.Length > 0 ? value : p.Name });
                    continue;
                }

                if (ps.Type is "String" or "Text") continue;
                PropertyResult result = NotePipeline.EvaluateProperty(value, new NotePipeline.Context { Tempo = tempo, BeatsPerBar = (decimal)(Project?.BeatsPerBar ?? 4.0) }, new PropertyShape(p.Name, ps.Type, ps.Unit, ps.Default, ps.Min, ps.Max));
                if (result.Errors.Count > 0)
                {
                    Add(p.Line, "AMP2218", Severity.Error, $"\"{value}\" is not a {ps.Type} for \"{p.Name}\" of {block.Type}: {result.Errors[0].Message}.", new Opts { Needle = value.Length > 0 ? value : p.Name });
                    continue;
                }

                Match number = Regex.Match(value, @"^([+-]?\d+(?:\.\d+)?)", RegexOptions.None, TimeSpan.FromSeconds(1));
                if (number.Success && double.TryParse(number.Groups[1].Value, NumberStyles.Float, CultureInfo.InvariantCulture, out double n))
                {
                    if (ps.Min is { } lo && n < lo) Add(p.Line, "AMP2218", Severity.Error, $"{p.Name} {value} is below the lowest value of this property ({lo.ToString(CultureInfo.InvariantCulture)}).", new Opts { Needle = value });
                    else if (ps.Max is { } hi && n > hi) Add(p.Line, "AMP2218", Severity.Error, $"{p.Name} {value} is above the highest value of this property ({hi.ToString(CultureInfo.InvariantCulture)}).", new Opts { Needle = value });
                }
            }
        }

        private void Semantic()
        {
            HelperDiagnostics();
            ComponentDiagnostics();
            DocDiagnostics();
            if (!options.Outlined)
            {
                NoteFlowDiagnostics();
                PropertyFlow();
            }

            Stability();
            MasterTarget();
            Dictionary<string, int> seen = [];
            foreach (BlockNode b in blocks.Where(x => !x.Skipped))
            {
                if (seen.TryGetValue(b.Name, out int firstLine))
                {
                    Add(b.Line, "AMP2002", Severity.Error, $"Two blocks are called \"{b.Name}\".", new Opts { Needle = b.RawName, Related = new Related(firstLine + 1, "first used here"), Hint = "Block names are unique. Rename one of them." });
                }
                else
                {
                    seen[b.Name] = b.Line;
                }
            }

            HashSet<string> useNames = [.. uses.Select(u => u.Instance)];
            foreach (UseNode u in uses)
            {
                if (seen.TryGetValue(u.Instance, out int firstLine))
                {
                    Add(u.Line, "AMP2002", Severity.Error, $"Two blocks are called \"{u.Instance}\".", new Opts { Needle = u.RawInstance, Related = new Related(firstLine + 1, "first used here"), Hint = "Block names are unique. Rename one of them." });
                }
                else
                {
                    seen[u.Instance] = u.Line;
                }
            }

            string[] titles = [.. blocks.Where(x => !x.Skipped).Select(x => x.Name).Concat(useNames)];
            foreach (BlockNode b in blocks)
            {
                if (!spec.Templates.TryGetValue(b.Type, out TemplateSpec? t))
                {
                    continue;
                }

                t = BlockTemplates.Wider(t, b)!;   // a mixer or bus with more inputs than the template lists

                // a block type this build extends reads its own parameters (it may change the template, or leave unknown lines alone)
                bool looseParameters = false;
                ExtendBlock(b, ref t, ref looseParameters);

                // the variants block has no renderer in a build (AMP5251 for its pick): it is deprecated and goes away with ample 4 (plan/open-followups.md V1)
                if (b.Type == "variants" && !b.Skipped && (b.AmpleVersion ?? AmpleVersions.Of(Project)) < 4)
                {
                    Add(b.Line, "AMP2117", Severity.Warning, "The variants block is deprecated: it builds nothing. Use the variants window (ample variants). "
                        + "It goes away with ample 4.", new Opts { Needle = "variants", Hint = "Use the variants window, or `ample variants`." });
                }
                else if (b.Type == "variants" && !b.Skipped)
                {
                    Add(b.Line, "AMP2118", Severity.Error, "There is no variants block in ample 4: it built nothing. Use the variants window (ample variants).",
                        new Opts { Needle = "variants", Hint = "Delete the block and link what read its pick to what fed it; the migration to ample 4 does that." });
                }

                if (b.Type == "eq") CheckEqFlatAndSection(b);
                foreach (SectionNode section in b.Sections) IgnoredInSection(b, section, t.Sections);
                foreach (Parameter p in b.Parameters)
                {
                    if (t.ParameterSpecs.TryGetValue(p.Name, out TemplateParameterSpec? automatable) && automatable.Automatable && ControlExpression.LooksLike(p.Value)
                        && !WidthControl.Ignores(b, p.Name, AmpleVersions.Of(Project)))
                    {
                        CheckControlExpression(b, t, automatable, p, blocks, useNames, titles);
                        continue;
                    }

                    // a control on a parameter that takes none: the build reads the first number and leaves out the rest
                    if (t.ParameterSpecs.TryGetValue(p.Name, out TemplateParameterSpec? steered) && steered.Kind == "number" && ReadsControl(p.Value, blocks) is { } control)
                    {
                        string message = $"{p.Name} of {b.Type} {b.Name} does not follow {control}: the build reads its first number.";
                        string hint = b.Type == "width" && p.Name == "width" ? "Remove the line width-control, or write a plain number." : "Write a plain number or a curve like auto(1:0, 8:100).";
                        Add(p.Line, "AMP2295", Severity.Warning, message, new Opts { Needle = p.Name, Hint = hint });
                    }

                    if (t.ParameterSpecs.TryGetValue(p.Name, out TemplateParameterSpec? followsNoCurve)
                        && !followsNoCurve.Automatable && string.IsNullOrEmpty(followsNoCurve.Follows) && followsNoCurve.Kind == "number" && IsCurveText(b, p.Name, p.Value))
                    {
                        string advice = p.Name == "cutoff" ? "Put a filter block after this one and write the curve there." : "Write a plain value, or use a block whose parameter follows curves.";
                        Add(p.Line, "AMP2265", Severity.Warning, $"{p.Name} of {b.Type} {b.Name} does not follow a curve: the build ignores it.", new Opts { Needle = p.Name, Hint = advice });
                    }

                    if (CurveParameters.IsParameter(b.Type, p.Name) && !FadeTargets.Follows(b.Type, p.Name) && FadeTargets.IsFade(Curve(b, p.Name, p.Value)))
                    {
                        Add(p.Line, "AMP2265", Severity.Warning, $"{p.Name} of {b.Type} {b.Name} does not follow a fade: the build plays none.",
                            new Opts { Needle = p.Name, Hint = FadeTargets.Places });
                    }

                    if (p.Name == "tint")
                    {
                        // every block can have a tint; it only colours the card and never changes the sound
                        string tint = TintWord(p.Value);
                        if (!IsTint(tint))
                        {
                            string hint = $"Use one of: {string.Join(", ", TintNames)}, or a colour like \"#ff8800\".";
                            Add(p.Line, "AMP2022", Severity.Error, $"Unknown tint \"{tint}\" on {b.Name}.", new Opts { Needle = p.Name, Hint = hint });
                        }

                        continue;
                    }

                    if (p.Name == "takes" && !t.Parameters.ContainsKey("takes"))
                    {
                        // a block can keep its own take format (ample 3): takes 16 keeps a lo-fi effect 16-bit in a float song, takes float asks for float
                        string word = p.Value.Trim().Trim('"');
                        if (SongVersion < AmpleVersions.FloatAllFrom)
                        {
                            Opts old = new() { Needle = p.Name, Hint = "Change the version, or write takes on the composition line." };
                            Add(p.Line, "AMP1151", Severity.Error, $"takes on {b.Name} needs ample 3 or later.", old);
                        }
                        else if (AmpleVersions.IsFloatInputLegacy(word))
                        {
                            // ample 4: the take rule of v0.3.0 (float only after a float input), which the migration writes into the blocks whose rule changed
                            if (!AmpleVersions.FloatInputTypes.Contains(b.Type))
                            {
                                Opts notHere = new() { Needle = p.Name, Hint = "Only " + string.Join(", ", AmpleVersions.FloatInputTypes.Order(StringComparer.Ordinal)) + " take it." };
                                Add(p.Line, "AMP1154", Severity.Error, $"takes {AmpleVersions.FloatInputLegacy} is not a take rule of a {b.Type}.", notHere);
                            }
                        }
                        else if (word is not ("16" or "float"))
                        {
                            Opts bad = new() { Needle = p.Name, Hint = "Write takes 16 or takes float (or takes " + AmpleVersions.FloatInputLegacy + " in an effect whose rule changed in ample 4)." };
                            Add(p.Line, "AMP1154", Severity.Error, $"takes {word} is not a take format of a block: float or 16.", bad);
                        }

                        continue;
                    }

                    if (p.Name == CurveCalls.Parameter && !t.Parameters.ContainsKey(p.Name))
                    {
                        // every block may keep the reading of ample 3 for a spaced curve call; the one word is the legacy word. Any other word (a typo, another case, no word)
                        // is an error: it must never be read as "not legacy", which would switch the new sound on without a word
                        string word = CurveCalls.Word(p.Value);
                        if (word != CurveCalls.Legacy)
                        {
                            string? near = word.Length > 0 && Nearest(word, [CurveCalls.Legacy]) is { } close ? close : null;
                            Add(p.Line, "AMP2119", Severity.Error, $"{CurveCalls.Parameter} takes the word {CurveCalls.Legacy}, not \"{word}\".", new Opts
                            {
                                Needle = near is null ? p.Name : word,
                                Hint = "Write " + CurveCalls.Parameter + " " + CurveCalls.Legacy + " to keep the reading of ample 3 (a curve with a space before its bracket is no curve), "
                                    + "or remove the line to read it as a curve.",
                                FixLabel = near is null ? null : $"Use {CurveCalls.Legacy}",
                                FixText = near is null ? null : CurveCalls.Legacy,
                            });
                        }

                        continue;
                    }

                    if (p.Name == "tail" && !t.Parameters.ContainsKey("tail"))
                    {
                        // every block can say that it runs on past its last note on purpose (a ring-out): AMP2049 counts it and for auto adds it; it never changes the sound
                        // (a block type with a tail parameter of its own, the master, keeps its meaning)
                        long? tailTicks;
                        using (NotePipeline.UseMeter(ClipBars.Of(Project, b))) tailTicks = NotePipeline.TailTicks(p.Value, SongTempo);
                        if (tailTicks is null)
                        {
                            const string TailHint = "For example tail 1bar, tail 2beats or tail 500ms: how far this block runs on past its last note on purpose.";
                            Add(p.Line, "AMP2268", Severity.Error, $"A tail is a length, not \"{p.Value.Trim()}\".", new Opts { Needle = p.Name, Hint = TailHint });
                        }

                        continue;
                    }

                    ComponentDefinition? ownerOf = Components.Definitions.Concat(options.Components ?? []).FirstOrDefault(c => c.Name == b.Type);
                    if (!t.Parameters.ContainsKey(p.Name) && ownerOf is { } owner && owner.PrivateProperties.Any(q => q.Name == p.Name))
                    {
                        string known = t.Parameters.Count > 0 ? "Its public properties: " + string.Join(", ", t.Parameters.Keys) : "It has no public properties.";
                        Add(p.Line, "AMP2261", Severity.Error, $"\"{p.Name}\" is a private property of {b.Type}: it cannot be set from outside.", new Opts { Needle = p.Name, Hint = known });
                        continue;
                    }

                    if (b.Type == "compressor" && p.Name == "detector")
                    {
                        AddRemovedDetector(b, p);
                        continue;
                    }

                    if (b.Type is "master" or "delay-llama" && p.Name == "math" && !t.Parameters.ContainsKey(p.Name))
                    {
                        // #2790: nothing in a master or Delay Llama block reads the word (constants; EngineMath always);
                        // songs migrated before still carry the line
                        AddIgnored(
                            p.Line,
                            "AMP2106",
                            "math does nothing in a " + b.Type + " block: its samples do not depend on the maths, so the line is ignored.",
                            new Opts { Needle = p.Name, Hint = "Remove the line." });
                        continue;
                    }

                    if (b.Type == "drums" && !t.Parameters.ContainsKey(p.Name) && DrumHelpers.IsVoiceLine(p.Value))
                    {
                        continue;   // NT12: a voice line (hat = every(1/8) | chance(85%)) is evaluated with the pattern below (AMP2102)
                    }

                    if (MixChannels.Has(b.Type) && MixChannels.Of(p.Name) is { } channel && t.Parameters.ContainsKey(p.Name) && MixChannels.Inputs(b) is var has && channel.Input > has)
                    {
                        Add(p.Line, "AMP2120", Severity.Warning, $"{p.Name} belongs to input {channel.Input}, and {b.Name} has {has} inputs: it does nothing.", new Opts
                        {
                            Needle = p.Name,
                            Hint = b.Type == "send" ? "A send has four inputs." : $"Write inputs {channel.Input}, or connect something to audio{channel.Input}.",
                        });
                    }

                    if (!t.Parameters.ContainsKey(p.Name) && !looseParameters && !p.Name.StartsWith("random-stream:", StringComparison.Ordinal))
                    {
                        string? near = Nearest(p.Name, t.Parameters.Keys);
                        Add(p.Line, "AMP2003", Severity.Error, $"Unknown parameter \"{p.Name}\" for {b.Type}.",
                            new Opts
                            {
                                Needle = p.Name,
                                Hint = (near is null ? string.Empty : DidYou(near) + "  ") + (t.Parameters.Count > 0 ? "Known parameters: "
                            + string.Join(", ", t.Parameters.Keys.Where(k => !MixChannels.Has(b.Type) || MixChannels.Of(k) is null)) + MixChannels.Range(b.Type)
                            : "This block has no parameters."),
                                FixLabel = near is null ? null : $"Replace with \"{near}\"",
                                FixText = near
                            });
                    }
                }

                // AMP2104: a word that a choice parameter does not take (shape squre) was read as the first choice without a word (review of NT8);
                // every template is strict in ample 2, an ample 1 song keeps the reading of 0.1.32 (OldChoices) unless 0.1.32 refused the word
                int songVersion = AmpleVersions.Of(Project);
                foreach (Parameter p in b.Parameters.Select(NumberPart))
                {
                    if (!t.ParameterSpecs.TryGetValue(p.Name, out TemplateParameterSpec? choice) || choice.Kind != "choice" || choice.Options is not { Count: > 0 } words) continue;
                    string word = p.Value.Trim().Trim('"');
                    if (word.Length == 0 || words.Contains(word, StringComparer.Ordinal) || word.Contains('(', StringComparison.Ordinal) || word.StartsWith("ctl:", StringComparison.Ordinal)) continue;
                    if (choice.LegacyWords.TryGetValue(word, out string? modern))
                    {
                        Add(p.Line, "AMP2108", Severity.Warning, $"{p.Name} {word}: write {modern} ({b.Type} {p.Name} takes {string.Join(", ", words)}; {word} is read as {modern}).", new Opts
                        {
                            Needle = word,
                            FixLabel = $"Use {modern}",
                            FixText = modern,
                        });
                        continue;
                    }

                    if (OldChoices.Keeps(b.Type, p.Name, word)) continue;   // a form the renderer reads in every version (vibrato 50)
                    if (!OldChoices.Strict(AmpleVersions.OfBlock(b, songVersion), b.Type, p.Name) && OldChoices.ReadAs(b.Type, p.Name, word, b) is not null) continue;   // the migration writes it
                    string? close = Nearest(word, words);
                    string? split = OneSettingRule.FixText(word, t.Parameters.Keys.ToList(), Indent(p.Line));
                    string hint = (OneSettingRule.Split(word, t.Parameters.Keys.ToList()) is null ? string.Empty : OneSettingHintText) + (close is null ? string.Empty : DidYou(close));
                    Opts fix = split is not null
                        ? new() { Needle = word, Hint = hint, FixLabel = OneSettingFixLabel, FixText = split }
                        : new() { Needle = word, Hint = hint, FixLabel = close is null ? null : $"Use {close}", FixText = close };
                    Add(p.Line, "AMP2104", Severity.Error, $"{p.Name} {word}: {b.Type} {p.Name} takes {string.Join(", ", words)}.", fix);
                }

                // AMP2110: a value that goes on with the name of another setting of the block (direction in start 0s length 1.5s)
                foreach (Parameter p in b.Parameters.Select(NumberPart))
                {
                    if (!t.ParameterSpecs.TryGetValue(p.Name, out TemplateParameterSpec? one) || !OneSettingRule.Applies(b.Type, one)) continue;
                    // AMP2104 above says it, with the same fix
                    if (OldChoices.Strict(AmpleVersions.OfBlock(b, songVersion), b.Type, p.Name) && one.Kind == "choice" && one.Options is { Count: > 0 }) continue;
                    string value = p.Value.Trim();
                    if (value.IndexOfAny([' ', (char)9]) < 0) continue;
                    if (value.Contains('(', StringComparison.Ordinal)) continue;   // a curve: its shape words (hold) are not settings, as AMP2104 above
                    IReadOnlyCollection<string> names = t.Parameters.Keys.ToList();
                    if (OneSettingRule.Split(value, names) is not { } found) continue;
                    string raw = p.Line >= 0 && p.Line < lines.Length ? lines[p.Line] : string.Empty;
                    int from = Math.Max(0, raw.IndexOf(p.Name, StringComparison.Ordinal)) + p.Name.Length;
                    Add(p.Line, "AMP2110", OneSettingSeverity, $"{p.Name} {value}: a line holds one setting, and {found.Later[0].Name} is another setting of {b.Type}.", new Opts
                    {
                        Needle = value,
                        From = from,
                        Hint = OneSettingHintText,
                        FixLabel = OneSettingFixLabel,
                        FixText = OneSettingRule.FixText(value, names, Indent(p.Line)),
                    });
                }

                // NT9: drum-voice needs the sections feature (shipped since 2026-12-10), and every lane of its pattern is one of its voices (its sections, or those of its kit)
                if (b.Type == "drum-voice")
                {
                    if (!SyntaxGate.Supports(SyntaxFeatures.Sections))
                    {
                        Add(b.Line, "AMP6020", Severity.Error, "drum-voice is not supported yet in this AMPLE version.", new Opts { Needle = "drum-voice" });
                    }

                    if (b.Parameters.LastOrDefault(p => p.Name == "pattern") is { } lanes && SyntaxGate.Supports(SyntaxFeatures.Sections)
                        && DrumVoiceLanes.Of(b, blocks) is { } voices)
                    {
                        string[] parts = lanes.Value.Trim().Trim((char)34).Split([(char)32, (char)124, (char)59], StringSplitOptions.RemoveEmptyEntries);
                        foreach (string lane in parts.Where(l => l.Contains((char)58, StringComparison.Ordinal)))
                        {
                            string voice = lane[..lane.IndexOf((char)58, StringComparison.Ordinal)].ToLowerInvariant();
                            if (voices.Contains(voice)) continue;
                            string known = string.Join(", ", voices.Order(StringComparer.Ordinal));
                            Add(lanes.Line, "AMP2109", Severity.Error, $"The pattern plays {voice}, and this drum-voice has no voice {voice}.", new Opts
                            {
                                Needle = voice,
                                Hint = $"Add voice {voice} {{ preset ... }}, or use one of: {known}.",
                            });
                        }
                    }
                }

                // the filter 2.0 (ID03): a model picks the voice-engine filters; its words without a model, or a model the block cannot take, are errors
                if (FilterVersions.IsTwo(b) && SyntaxGate.Supports(SyntaxFeatures.Sections) && b.Parameters.FirstOrDefault(x => x.Name == "model") is { } modelLine)
                {
                    NoteExperimental(modelLine.Line, "model", "The filter model");
                }

                foreach ((Parameter p, string code, string message, string hint) in b.Type == "filter" ? FilterVersions.Problems(b, SyntaxGate.Supports(SyntaxFeatures.Sections)) : [])
                {
                    // an ample 1 song plays type peak or slope 6 of a filter without model as 0.1.32 read it (OldChoices, the migration writes it): no error
                    if (code == "AMP2106" && p.Name is "type" or "slope" && !OldChoices.Strict(AmpleVersions.OfBlock(b, AmpleVersions.Of(Project)), b.Type, p.Name)) continue;

                    if (code == "AMP2106") AddIgnored(p.Line, code, message, new Opts { Needle = p.Name, Hint = hint });
                    else Add(p.Line, code, Severity.Error, message, new Opts { Needle = p.Name, Hint = hint });
                }

                // the synth 2.0 (ID06) and sampler 2.0: the flat options of 1.x beside sections would be ignored; the pan model (mda-roundpan) reads its own options
                foreach ((Parameter p, string message, string hint) in SynthVersions.Problems(b).Concat(SamplerVersions.Problems(b)).Concat(ReverbVersions.Problems(b))
                    .Concat(DistortionVersions.Problems(b)).Concat(BitcrusherVersions.Problems(b)).Concat(PanVersions.Problems(b))
                    .Concat(ChorusVersions.Problems(b)))
                {
                    AddIgnored(p.Line, "AMP2106", message, new Opts { Needle = p.Name, Hint = hint });
                }

                if (b.Type == "width" && b.Sections.Count > 0 && b.Parameters.LastOrDefault(p => p.Name == "width") is { } flat)
                {
                    AddIgnored(flat.Line, "AMP2106", "width is an option of the 1.x block: this block has sections, so it is ignored here.",
                        new Opts { Needle = "width", Hint = "Write it as image { width 300 }." });
                }

                if (SamplerVersions.PlayBesideZones(b, b.AmpleVersion ?? AmpleVersions.Of(Project)) is { } playBesideZones)
                {
                    AddIgnored(playBesideZones.Line, "AMP2106", SamplerVersions.PlayBesideZonesMessage,
                        new Opts { Needle = "play", Hint = "Remove the play section, or use one file with play and slices." });
                }

                if (b.Type == "sampler" && b.Sections.Count == 0 && b.Froms.FirstOrDefault(f => f.Input == "choke" && !f.Disabled) is { } chokeLink)
                {
                    AddIgnored(chokeLink.Line, "AMP2106", "choke is an input of the sampler 2.0: this sampler has no sections, so the link is ignored here.",
                        new Opts { Needle = "choke", Hint = "Add a section, for example choke { }." });
                }

                foreach (Parameter p in b.Parameters.Select(NumberPart))
                {
                    if (!t.ParameterSpecs.TryGetValue(p.Name, out TemplateParameterSpec? numberSpec) || !CheckedRanges.Applies(b.Type, numberSpec)) continue;
                    string raw = UnitValues.Normalize(Curve(b, p.Name, p.Value).Trim().Trim('"'), numberSpec.Unit);   // 1 kHz is 1000 Hz before the range is looked at
                    IEnumerable<double> values;
                    if (raw.StartsWith("auto(", StringComparison.Ordinal))
                    {
                        values = System.Text.RegularExpressions.Regex.Matches(raw, @":\s*([+-]?\d+(?:\.\d+)?)", System.Text.RegularExpressions.RegexOptions.None, TimeSpan.FromSeconds(2)).Select(m => double.Parse(m.Groups[1].Value, CultureInfo.InvariantCulture));
                    }
                    // a number and its unit; the unit may hold a slash (density 40 /s), a note value (3/16) does not match: digits follow its slash
                    else if (System.Text.RegularExpressions.Regex.Match(
                        raw, @"^[+-]?\d+(?:\.\d+)?(?=\s*[A-Za-z%/]*$)", System.Text.RegularExpressions.RegexOptions.None, TimeSpan.FromSeconds(2)) is { Success: true } plain)
                    {
                        values = [double.Parse(plain.Value, CultureInfo.InvariantCulture)];
                    }
                    else
                    {
                        continue;
                    }

                    // an ample 1 song keeps the cut of the 1.x ranges of 0.1.32 (a block without sections; ample 2 refuses it at build, AMP5351): OldRanges
                    double? lowest = numberSpec.Min, highest = numberSpec.Max;
                    if (AmpleVersions.Of(Project) < 2 && OldRanges.Apply(b) && OldRanges.Of(b.Type).FirstOrDefault(x => x.Name == p.Name) is { Name: not null } old)
                    {
                        (lowest, highest) = (old.Min, old.Max);
                    }

                    string rangeHint = "Use a value inside the range, or chain two blocks when you need more.";
                    if (raw.StartsWith("auto(", StringComparison.Ordinal) && CheckedRanges.OfCurve(b, p.Name) is { } curve) (lowest, highest, rangeHint) = curve;

                    foreach (double v in values)
                    {
                        if ((highest is double max && v > max) || (lowest is double min && v < min))
                        {
                            System.Text.RegularExpressions.Match number = System.Text.RegularExpressions.Regex.Match(raw, @"^[+-]?\d+(?:\.\d+)?", System.Text.RegularExpressions.RegexOptions.None, TimeSpan.FromSeconds(2));
                            string unitText = number.Success ? raw[number.Length..].Trim() : string.Empty;
                            // a value in another unit than the limit (1 min against seconds) is not converted: no fix then
                            bool simple = !raw.StartsWith("auto(", StringComparison.Ordinal) && number.Success && (unitText.Length == 0 || string.Equals(unitText, numberSpec.Unit ?? string.Empty, StringComparison.OrdinalIgnoreCase));
                            string lineText = lines[p.Line];
                            int nameAt = NameEnd(lineText, p.Name);
                            string cut = Fmt(Math.Min(highest ?? double.MaxValue, Math.Max(lowest ?? double.MinValue, v)));
                            string lowText = lowest?.ToString(CultureInfo.InvariantCulture) ?? "...", highText = highest?.ToString(CultureInfo.InvariantCulture) ?? "...";
                            string range = $"{lowText} to {highText}{(numberSpec.Unit is { Length: > 0 } unit ? " " + unit : string.Empty)}";
                            string cutText = $"{p.Name} {raw}: {v.ToString(CultureInfo.InvariantCulture)} is outside the range of {b.Type} {p.Name} ({range}); "
                                + "it is cut to the nearest limit when the block is built.";
                            Add(p.Line, "AMP2021", Severity.Warning, cutText, new Opts
                            {
                                Needle = p.Name,
                                FixNeedle = simple ? number.Value : null,
                                FixFrom = nameAt,
                                Hint = rangeHint,
                                FixLabel = simple ? "Use " + cut : null,
                                FixText = simple ? cut : null,
                            });
                            break;
                        }
                    }
                }

                OldRangeRefusals(b);
                CurveUnitRefusals(b);

                if (b.Type == "speech") SpeechEngineSettings(b, t);

                foreach (Parameter p in b.Parameters)
                {
                    if (WholeParameters.Is(b.Type, p.Name)
                        && Fine.HasFraction(p.Value))   // one rule with the identity of a take: .5 and -.25 count too
                    {
                        Add(p.Line, "AMP2100", Severity.Warning, $"{b.Type} {p.Name} takes a whole number; the decimal part is not used.",
                            new Opts { Needle = p.Name, Hint = "Write a whole number." });
                    }

                    // a unit the parameter does not take (pan 60 %, threshold -20 Hz): the readers take the number and drop the unit;
                    // ample 1 warns (AMP2099), ample 2 refuses it (AMP2113) and the migration writes the number that was played
                    if (!t.ParameterSpecs.TryGetValue(p.Name, out TemplateParameterSpec? united)) continue;
                    Parameter n = NumberPart(p);
                    bool strictNumbers = (b.AmpleVersion ?? AmpleVersions.Of(Project)) >= 2;
                    UnitsUnstated(n, united.Units, b.Type == "rewind" && p.Name == "events");
                    if (UnitValues.NotTaken(n.Value, united) is { } other) UnitNotTaken(strictNumbers, n, united.Unit, united.Min, united.Max, other);
                    // text after the number (pan 20 30, cutoff 1 kHz 3): ample 1 warns (AMP2115), ample 2 refuses it (AMP2114); a second
                    // setting on the line is AMP2110
                    else if (UnitValues.Trailing(n.Value, united.Kind) is { } extra && OneSettingRule.Split(n.Value.Trim(), t.Parameters.Keys.ToList()) is null)
                    {
                        TextAfterNumber(strictNumbers, n, united.Unit, united.Min, united.Max, extra);
                    }
                }

                foreach (Parameter p in b.Parameters)
                {
                    // a list of levels (the gains of a mixer or a bus): say so when an entry is not a number of decibels
                    bool isLevelList = t.ParameterSpecs.TryGetValue(p.Name, out TemplateParameterSpec? listSpec)
                        && listSpec.Kind == "channels" && string.Equals(listSpec.Unit, "dB", StringComparison.Ordinal);
                    if (!isLevelList) continue;
                    foreach (string entry in NumberPart(p).Value.Trim().Trim('"').Split(' ', StringSplitOptions.RemoveEmptyEntries))
                    {
                        System.Text.RegularExpressions.Regex level = new(@"^[+-]?(?:\d+(?:\.\d*)?|\.\d+)(?:dB)?$",
                            System.Text.RegularExpressions.RegexOptions.IgnoreCase, TimeSpan.FromSeconds(2));
                        if (level.IsMatch(entry)) continue;
                        string message = $"{b.Type} {p.Name}: \"{entry}\" is not a number of decibels; it is read as 0 dB.";
                        Add(p.Line, "AMP2098", Severity.Warning, message, new Opts { Needle = entry, Hint = "Write a number of decibels, for example -6." });
                        break;
                    }
                }

                Parameter? structuredNotes = b.Type == "midi-clip" ? b.Parameters.FirstOrDefault(p => p.Name == "notes") : null;
                if (b.Type == "midi-clip" && b.Parameters.LastOrDefault(p => p.Name == ClipWindow.Parameter) is { } window && ClipWindow.Read(window.Value) is null)
                {
                    Add(window.Line, "AMP2269", Severity.Error, $"midi-clip {ClipWindow.Parameter} takes whole bars before the notes, "
                        + $"from 0 to -{ClipWindow.Most}bars (found {window.Value.Trim()}).",
                        new Opts { Needle = window.Value.Trim(), Hint = $"Write {ClipWindow.Text(2)} to begin with the third bar of the notes, or take the line away." });
                }

                Parameter? midiPpq = b.Type == "midi-clip" ? b.Parameters.FirstOrDefault(p => p.Name == "ppq") : null;
                int ppq = midiPpq is null || !int.TryParse(midiPpq.Value, NumberStyles.None, CultureInfo.InvariantCulture, out int parsedPpq) ? StructuredMidiNotes.MicrobeatsPerBeat : parsedPpq;
                if (structuredNotes is not null && t.Parameters.ContainsKey("notes") && !NotePipeline.IsExpression(structuredNotes.Value)
                    && !StructuredMidiNotes.TryParse(structuredNotes.Value, ppq, out _, ClipBars.Of(Project, b)))
                {
                    // which entry: a clip can hold a thousand notes, and the rule alone does not say where to look (external feedback B10)
                    ClipBars bars = ClipBars.Of(Project, b);
                    bool overBars = AmpleVersions.OfBlock(b, AmpleVersions.Of(Project)) >= OverBarNotes.From;
                    (string Entry, int Number, int Count)? bad = StructuredMidiNotes.FirstInvalid(structuredNotes.Value, ppq, bars, overBars);
                    string which = bad is null
                        ? string.Empty
                        : $" Entry {bad.Value.Number.ToString(CultureInfo.InvariantCulture)} is not such a note: {bad.Value.Entry}"
                            + (bad.Value.Count > 1 ? $" ({bad.Value.Count.ToString(CultureInfo.InvariantCulture)} entries in all)." : ".");
                    string rule = "Structured MIDI notes must be space-separated bar:beat:length:pitch:velocity entries "
                        + "(optionally followed by ;pan=..;fine=..;rel=..;cut=..;slide=..;port=.. within their own ranges) "
                        + (overBars ? "and each note must start within its bar" : "and each note must fit within one bar")
                        + " (4 beats, or the beats of the meter of the song).";
                    string notesHint = ppq == StructuredMidiNotes.MicrobeatsPerBeat
                        ? "Use decimal beats (up to six places), for example 1:0.5:1:60:96;pan=-40."
                        : $"Use integer ticks at {ppq} ticks per quarter note, for example 1:0:720:60:96.";
                    if (!overBars && bad is { } first && OverBarNotes.Is(first.Entry, ppq, bars))
                    {
                        notesHint = "From ample 4 a note may end after its bar. In this version, write it as tied pieces: " + OverBarNotes.Tied(first.Entry, ppq, bars);
                    }

                    Add(structuredNotes.Line, "AMP2012", Severity.Error, rule + which, new Opts { Needle = bad?.Entry ?? structuredNotes.Value, Hint = notesHint });
                }

                Parameter? midiTrack = b.Type == "midi" ? b.Parameters.FirstOrDefault(p => p.Name == "track") : null;
                if (midiTrack is not null && midiTrack.Value.Trim('"') != "all" && (!int.TryParse(midiTrack.Value.Trim('"'), NumberStyles.None, CultureInfo.InvariantCulture, out int parsedTrack) || parsedTrack < 0))
                {
                    Add(midiTrack!.Line, "AMP2015", Severity.Error, "A MIDI track selector must be 'all' or a nonnegative zero-based index.", new Opts { Needle = midiTrack.Value, Hint = "Use track all or a zero-based track index such as track 0." });
                }

                foreach (string seedName in new[] { "lm_seed", "seed" })
                {
                    Parameter? p = b.Parameters.FirstOrDefault(x => x.Name == seedName);
                    if (p is not null && t.Parameters.ContainsKey(seedName) && p.Value != "derived" && !(ulong.TryParse(p.Value, NumberStyles.None, CultureInfo.InvariantCulture, out ulong v) && v <= spec.MaxSeed))
                    {
                        Add(p.Line, "AMP2011", Severity.Error, $"A seed must be the word derived or a whole number from 0 to {spec.MaxSeed.ToString(CultureInfo.InvariantCulture)} (found {p.Value}).", new Opts { Needle = p.Value, Hint = "Use derived to follow the master seed." });
                    }
                }

                if (t.Plugin is not null && !options.InstalledPlugins.Contains(t.Plugin))
                {
                    Add(b.Line, "AMP5001", Severity.Warning, $"Block \"{b.Name}\" needs the plugin \"{t.Plugin}\", which is not installed.", new Opts { Needle = b.Type, Hint = "Plugins are opt-in. Install it from the plugin list, or remove the block." });
                }

                CheckExtended(b);

                for (int fi = 0; fi < b.Froms.Count; fi++)
                {
                    // a song may write the stream names (audio, notes, render, audio1, ...); the model carries the internal port names
                    FromLine written = b.Froms[fi];
                    BlockNode? origin = blocks.FirstOrDefault(x => x.Name == written.Block);
                    if (origin is null || ReferenceEquals(origin, b)) continue;
                    string outName = PortNames.Resolve(Ports(origin).Outputs, written.Output, true);
                    string inName = PortNames.Resolve(Ports(b).Inputs, written.Input, false);
                    if (outName != written.Output || inName != written.Input) b.Froms[fi] = written with { Output = outName, Input = inName };
                }

                HashSet<int> used = [];
                if (t.Inputs.Any(p => p.Name == "render_in" && p.Type == "render") && b.Froms.Any(f => !f.Disabled && f.Input == "in") && b.Froms.Any(f => !f.Disabled && f.Input is "render_in" or "region_in"))
                {
                    Add(b.Line, "AMP2020", Severity.Error, "An effect cannot use audio and a render recipe at the same time.", new Opts { Hint = "Disable one connection, or connect only in for existing audio or render_in for an isolated source variant." });
                }
                foreach (FromLine f in b.Froms)
                {
                    if (useNames.Contains(f.Block))
                    {
                        continue;
                    }

                    BlockNode? src = blocks.FirstOrDefault(x => x.Name == f.Block);
                    if (src is null)
                    {
                        string? near = Nearest(f.Block, titles);
                        Add(f.Line, "AMP2004", Severity.Error, $"There is no block named \"{f.Block}\".", new Opts { Needle = f.RawBlock, Hint = (near is null ? string.Empty : DidYou(near) + "  ") + "Blocks in this song: " + string.Join(", ", titles), FixLabel = near is null ? null : $"Replace with \"{near}\"", FixText = near });
                        continue;
                    }

                    if (ReferenceEquals(src, b))
                    {
                        Add(f.Line, "AMP2009", Severity.Error, "A block cannot read from itself.", new Opts { Needle = f.RawBlock });
                        continue;
                    }

                    IReadOnlyList<PortSpec> outs = Ports(src).Outputs;
                    IReadOnlyList<PortSpec> ins = Ports(b).Inputs;
                    int oi = IndexOf(outs, f.Output);
                    int ii = IndexOf(ins, f.Input);
                    if (oi < 0)
                    {
                        string? near = Nearest(f.Output, outs.Select(p => PortNames.Public(p, outs, true)));
                        Add(f.Line, "AMP2005", Severity.Error, $"Block \"{f.Block}\" has no output \"{f.Output}\".", new Opts { Needle = f.RawOutput, From = lines[f.Line].IndexOf('.', StringComparison.Ordinal), Hint = (near is null ? string.Empty : DidYou(near) + "  ") + $"Outputs of {f.Block}: " + (outs.Count == 0 ? "none" : string.Join(", ", outs.Select(p => p.Name))), FixLabel = near is null ? null : $"Replace with \"{near}\"", FixText = near });
                        continue;
                    }

                    if (ii < 0)
                    {
                        string? near = Nearest(f.Input, ins.Select(p => PortNames.Public(p, ins, false)));
                        Add(f.Line, "AMP2006", Severity.Error, $"Block \"{b.Name}\" has no input \"{f.Input}\".", new Opts { Needle = f.RawInput, From = lines[f.Line].IndexOf("->", StringComparison.Ordinal), Hint = (near is null ? string.Empty : DidYou(near) + "  ") + (b.Type is "mixer" or "bus" ? $"A {b.Type} has the inputs audio1 to audio{MixChannels.Most.ToString(CultureInfo.InvariantCulture)}." : $"Inputs of {b.Name}: " + (ins.Count == 0 ? "none" : string.Join(", ", ins.Select(p => p.Name)))), FixLabel = near is null ? null : $"Replace with \"{near}\"", FixText = near });
                        continue;
                    }

                    string ta = ControlTypes.ResolveOutput(src, outs[oi].Type);
                    string tb = ins[ii].Type;
                    if (ControlTypes.Is(ta) && ControlTypes.Is(tb))
                    {
                        if (!ControlTypes.Compatible(ta, tb)) Add(f.Line, "AMP2253", Severity.Error, $"Wrong unit: {f.Block}.{f.Output} is {ta} but {b.Name}.{f.Input} wants {tb}.", new Opts { Hint = "A control with a unit only steers a parameter in that unit. A control without a unit fits any parameter (it is scaled to the range of the parameter); convert with a map block." });
                    }
                    else if (ta != tb && (ta == "render" || tb == "render" || ta == "region" || tb == "region" || ta != "any" && tb != "any"))
                    {
                        Add(f.Line, "AMP2007", Severity.Error, $"Type mismatch: {f.Block}.{f.Output} is {ta} but {b.Name}.{f.Input} wants {tb}.", new Opts { Hint = "Only equal types connect (any matches everything)." });
                    }

                    if (!used.Add(ii))
                    {
                        Add(f.Line, "AMP2008", Severity.Error, $"Input \"{f.Input}\" of \"{b.Name}\" already has a source.", new Opts { Needle = f.RawInput, Hint = "An input takes one source. Use a mixer to combine several." });
                    }
                }
            }

            // after the loop above: the connections carry the names of the model and the control expressions are known
            foreach (BlockNode tracker in blocks.Where(x => !x.Skipped && x.Type == "tracker")) CheckTracker(tracker);
            foreach (BlockNode chip in blocks.Where(x => !x.Skipped && x.Type == "opl")) CheckOpl(chip);
            foreach (BlockNode voiced in blocks.Where(x => !x.Skipped && x.Type is "synth" or "sampler")) CheckVoiceRules(voiced);

            // the loops of the graph (AMP2010): a depth-first walk with an explicit stack and one path (#2557: a chain of thousands of blocks needs no deep stack);
            // the froms of a block come before its control references, and a source is the first block of its name, skipped or not
            Dictionary<string, int> state = [];
            Dictionary<string, BlockNode> firstOf = new(StringComparer.Ordinal);
            foreach (BlockNode x in blocks) firstOf.TryAdd(x.Name, x);
            List<string> path = [];
            foreach (BlockNode root in blocks.Where(x => !x.Skipped))
            {
                Stack<(BlockNode Block, List<BlockNode> Next, int At)> stack = new();
                if (!Enter(root)) continue;
                stack.Push((root, SourcesOf(root), 0));
                while (stack.Count > 0)
                {
                    (BlockNode block, List<BlockNode> next, int at) = stack.Pop();
                    if (at < next.Count)
                    {
                        stack.Push((block, next, at + 1));
                        BlockNode src = next[at];
                        if (Enter(src)) stack.Push((src, SourcesOf(src), 0));
                        continue;
                    }

                    state[block.Name] = 2;
                    path.RemoveAt(path.Count - 1);
                }
            }

            List<BlockNode> SourcesOf(BlockNode b)
            {
                List<BlockNode> next = [];
                foreach (string name in b.Froms.Where(f => !f.Disabled).Select(f => f.Block).Concat(b.ControlRefs.Select(c => c.Block)))
                {
                    if (firstOf.TryGetValue(name, out BlockNode? src) && !ReferenceEquals(src, b)) next.Add(src);
                }

                return next;
            }

            // a block is entered (true) the first time; one on the path is a loop, one already done is nothing
            bool Enter(BlockNode b)
            {
                state.TryGetValue(b.Name, out int s);
                if (s == 2) return false;
                if (s == 1)
                {
                    int start = path.IndexOf(b.Name);
                    Add(b.Line, "AMP2010", Severity.Error, "Cycle: " + string.Join(" → ", path.Skip(start).Append(b.Name)), new Opts { Hint = "Blocks cannot depend on each other in a loop." });
                    return false;
                }

                state[b.Name] = 1;
                path.Add(b.Name);
                return true;
            }
        }

        private void Lint()
        {
            Dictionary<string, string> eff = spec.LintRules.ToDictionary(r => r.Key, r => r.Value.DefaultLevel);
            foreach ((string code, string level) in lintOverrides)
            {
                eff[code] = level;
            }

            void L(string code, BlockNode b, string message, Opts o)
            {
                string level = eff[code];
                if (level == "off" || (ignoreFor.TryGetValue(b.Line, out List<string>? ignored) && ignored.Contains(code)))
                {
                    return;
                }

                Severity sev = level == "error" ? Severity.Error : level == "warning" ? Severity.Warning : Severity.Info;
                Add(b.Line, code, sev, message + "  [" + spec.LintRules[code].Name + "]", o);
            }

            List<BlockNode> ok = [.. blocks.Where(b => !b.Skipped && spec.Templates.ContainsKey(b.Type) && b.Class.Length > 0)];
            foreach (BlockNode b in ok)
            {
                if (preReleaseHeaders.TryGetValue(b.Line, out string? word))
                {
                    L("L011", b, $"\"{word}\" is the pre-release form of a block header: v1 leaves the class and the number out.", new Opts { Needle = word, Hint = "Run ample migrate on the song: it shows the changes first. Only pinned@<version> stays in a header." });
                }
            }


            // L002: offers the nearest earlier block that has an output of the right type, written as a from-line right after the opening brace
            Dictionary<string, List<BlockNode>> givers = new(StringComparer.Ordinal);   // the blocks with an output of a type
            Opts ConnectOpts(BlockNode target, string inputName, string inputType, string hint)
            {
                Opts plain = new() { Needle = target.RawName, Hint = hint };
                EvaluationAllowance.Read(1 + (ok.Count / 64));
                if (!givers.TryGetValue(inputType, out List<BlockNode>? giving)) givers[inputType] = giving = [.. ok.Where(c => Ports(c).Outputs.Any(p => p.Type == inputType))];
                BlockNode? source = giving.LastOrDefault(c => c.Line < target.Line && c.Name != target.Name);
                string header = target.Line >= 0 && target.Line < lines.Length ? lines[target.Line] : string.Empty;
                IReadOnlyList<PortSpec> targetIns = Ports(target).Inputs;
                if (source is null || !header.TrimEnd().EndsWith('{') || !targetIns.Any(p => p.Name == inputName))
                {
                    return plain;
                }

                IReadOnlyList<PortSpec> sourceOuts = Ports(source).Outputs;
                PortSpec outPort = sourceOuts.First(p => p.Type == inputType), inPort = targetIns.First(p => p.Name == inputName);
                string line = $"from {source.RawName}.{PortNames.Public(outPort, sourceOuts, true)} -> {PortNames.Public(inPort, targetIns, false)}";
                return new Opts { Needle = target.RawName, Hint = hint, FixLabel = $"Connect {source.Name}", FixNeedle = "{", FixFrom = header.LastIndexOf('{'), FixText = "{\n  " + line, Risky = true };
            }
            HashSet<string> consumed = [.. ok.SelectMany(b => b.Froms.Select(f => f.Block + "." + f.Output)), .. ok.SelectMany(b => b.ControlRefs.Select(c => c.Block + "." + c.Output)), .. uses.SelectMany(u => u.Froms.Select(f => f.Block + "." + f.Output)),
                .. notePipelineSources];   // a clip that another clip reads in its note pipeline (notes a.notes |> merge(b.notes)) is used
            // AMP2095: the steps of a drum grid fill whole bars (a bar is 16 steps in 4/4): a shorter grid must divide the bar, a longer one must be whole bars
            int usualBar = Math.Max(1, (int)Math.Round(4 * (Project?.BeatsPerBar ?? 4.0)));
            foreach (BlockNode drums in ok.Where(x => x.Type == "drums"))
            {
                int gridVersion = AmpleVersions.OfBlock(drums, AmpleVersions.Of(Project));   // a block with sections reads its grids as ample 2
                double drumBeats = SongPlaces.BeatsOf(Project, drums);
                int gridBar = DrumPatternBlock.StepsPerBar(drums, drumBeats);
                IReadOnlyList<(string Voice, string Expression, int Line)> voiceLines = DrumHelpers.LinesOf(drums);
                if (voiceLines.Count > 0)
                {
                    string writtenPattern = drums.Parameters.FirstOrDefault(p => p.Name == "pattern")?.Value ?? "beat-A";
                    DrumHelpers.Effective(
                        writtenPattern, voiceLines, gridBar, drumBeats, out List<(string Voice, int Line, string Error)> lineErrors, gridVersion);
                    foreach ((string voice, int line, string error) in lineErrors)
                    {
                        Add(line, "AMP2102", Severity.Error, $"The voice line \"{voice}\" cannot be made into steps: {error}.", new Opts { Needle = voice });
                    }
                }

                foreach (Parameter grids in drums.Parameters.Where(p => p.Name is "pattern" or "patterns"))
                {
                    // NonBacktracking: a start at every letter of one long word made this quadratic (80,000 letters took 4.5 seconds); the lanes found are the same
                    System.Text.RegularExpressions.MatchCollection lanes = System.Text.RegularExpressions.Regex.Matches(
                        grids.Value, @"([A-Za-z][\w-]*):([xXo0-9.fr<>?_%+-]+)", System.Text.RegularExpressions.RegexOptions.NonBacktracking);
                    foreach (System.Text.RegularExpressions.Match lane in lanes)
                    {
                        bool unread = DrumGrid.Parse(lane.Groups[2].Value, out string? gridError, gridVersion) is null;
                        if (unread && gridError is not null && gridError.StartsWith("a chance is", StringComparison.Ordinal))
                        {
                            Add(LaneLine(grids, lane.Groups[1].Value), "AMP2105", Severity.Error, $"The grid of \"{lane.Groups[1].Value}\": {gridError}.", new Opts { Needle = lane.Groups[1].Value });
                        }

                        int steps = DrumGrid.ParseLenient(lane.Groups[2].Value, gridVersion).Count;   // NT11: a step can be more than one character (x7, r3, x?30%; x7 from ample 2)
                        if (steps <= gridBar ? gridBar % steps == 0 : steps % gridBar == 0)
                        {
                            continue;
                        }

                        string voiceName = lane.Groups[1].Value, here = gridBar == usualBar ? string.Empty : " here";
                        string barText = $"The grid of \"{voiceName}\" has {steps} steps, which does not fill whole bars ({gridBar} steps make a bar{here}): "
                            + "it starts again in the middle of a bar.";
                        Add(LaneLine(grids, voiceName), "AMP2095", Severity.Warning, barText, new Opts { Needle = voiceName });
                    }
                }
            }

            // a block that is the voice of a drums block: it is heard without a cable, and the drums give it its notes
            ILookup<string, BlockNode> voiceOf = ok.SelectMany(b => BlockMentions.VoicesOf(b).Select(v => (Voice: v, By: b))).ToLookup(v => v.Voice, v => v.By, StringComparer.Ordinal);
            foreach (BlockNode b in ok)
            {
                TemplateSpec t = spec.Templates[b.Type];
                IReadOnlyList<PortSpec> outs = t.Outputs;
                if (b.Type is not ("master" or "variants") && outs.Count > 0 && !voiceOf.Contains(b.Name) && !outs.Any(o => consumed.Contains(b.Name + "." + o.Name)))
                {
                    L("L001", b, $"The output of \"{b.Name}\" is not used by any block.", new Opts { Needle = b.RawName });
                }

                foreach (PortSpec required in t.Inputs.Where(p => p.Required))
                {
                    if (!b.Froms.Any(f => f.Input == required.Name) && !(required.Type == "midi" && voiceOf.Contains(b.Name)))
                    {
                        L("L002", b, $"Required input \"{required.Name}\" of \"{b.Name}\" has no source.", ConnectOpts(b, required.Name, required.Type, "Add: from <block>.<output> -> " + required.Name));
                    }
                }

                if (t.Inputs.Any(p => p.Name == "render_in" && p.Type == "render") && !b.Froms.Any(f => f.Input is "in" or "render_in" or "region_in"))
                {
                    L("L002", b, $"Effect \"{b.Name}\" needs an audio or render input.", ConnectOpts(b, "in", "audio", "Connect in or render_in."));
                }

                if (b.Flags.Contains("lock") && b.Flags.Contains("refresh"))
                {
                    L("L003", b, $"\"{b.Name}\" is locked and also always-refetch.", new Opts { Needle = "refresh", Hint = "A locked block keeps its value; refresh asks for a new one. Keep one.", FixLabel = "Remove \"refresh\"", FixText = string.Empty });
                }

                List<Part> sorted = [.. b.Parts.OrderBy(p => p.At)];
                bool flows = ClipPlaces.Flows(b) && ClipPlaces.InTurn(b.Parts.Select(p => ((double)p.At, (double)p.At + p.Length)));   // a crossfade
                for (int q = 1; q < sorted.Count && !flows; q++)
                {
                    if (sorted[q].At < sorted[q - 1].At + sorted[q - 1].Length)
                    {
                        L("L004", b, $"Parts of \"{b.Name}\" overlap (bar {sorted[q].At.ToString(CultureInfo.InvariantCulture)}).", new Opts { Needle = " at ", Hint = "Move or shorten one of the parts." });
                        break;
                    }
                }

                if (t.Dynamic && !b.Flags.Contains("bake") && !b.Flags.Contains("lock") && b.Freeze is null)
                {
                    L("L005", b, $"\"{b.Name}\" is dynamic and neither baked nor locked.", new Opts { Needle = b.RawName, Hint = "Bake it (add the word bake) before a release." });
                }

                if (t.Dynamic && b.Parameters.Any(p => (p.Name is "lm_seed" or "seed") && p.Value != "derived"))
                {
                    L("L009", b, $"\"{b.Name}\" uses custom seeds.", new Opts { Needle = b.RawName, Hint = "Fine, and recorded. Changing a seed later means takes made with the old one cannot be reproduced from the new one." });
                }

                foreach (FromLine f in b.Froms)
                {
                    // the stream names are the ones to write; the internal names (in, out, mix, in3, render_in) still work
                    BlockNode? fromBlock = ok.FirstOrDefault(x => x.Name == f.Block);
                    if (fromBlock is null) continue;
                    IReadOnlyList<PortSpec> fromOuts = Ports(fromBlock).Outputs, toIns = Ports(b).Inputs;
                    PortSpec? po = fromOuts.FirstOrDefault(p => p.Name == f.Output), pi = toIns.FirstOrDefault(p => p.Name == f.Input);
                    string writtenOut = f.RawOutput.Trim('"'), writtenIn = f.RawInput.Trim('"');
                    string wantOut = po is null ? writtenOut : PortNames.Public(po, fromOuts, true), wantIn = pi is null ? writtenIn : PortNames.Public(pi, toIns, false);
                    if (writtenOut != wantOut || writtenIn != wantIn)
                    {
                        string fromRaw = lines[f.Line];
                        bool fixOut = writtenOut != wantOut;
                        int blockEnd = Math.Max(0, fromRaw.IndexOf(f.RawBlock, StringComparison.Ordinal)) + f.RawBlock.Length;
                        string wasRaw = fixOut ? f.RawOutput : f.RawInput, want = fixOut ? wantOut : wantIn;
                        L("L010", b, $"\"{b.Name}\" connects {f.Block}.{writtenOut} -> {writtenIn}; the stream names are {f.Block}.{wantOut} -> {wantIn}.", new Opts { Needle = writtenIn, Hint = "A port is named by the stream it carries: audio, notes, render, audio1, audio2... Both spellings work.", FixLabel = $"Write {want}", FixLine = f.Line, FixNeedle = wasRaw, FixFrom = fixOut ? blockEnd : Math.Max(0, fromRaw.LastIndexOf(wasRaw, StringComparison.Ordinal)), FixText = wasRaw.StartsWith('"') ? "\"" + want + "\"" : want });
                        break;
                    }
                }

                if (b.Class == "pinned" && TemplateNewer(b.Version, t.Version))
                {
                    L("L006", b, $"\"{b.Name}\" is pinned at {b.Version} but the template is at {t.Version}.", new Opts { Needle = "pinned@" + b.Version, Hint = "Pinned blocks are updated on purpose; updating changes the sound.", FixLabel = $"Update to {t.Version} (changes the sound)", FixText = "pinned@" + t.Version, Risky = true });
                }
            }

            if (ok.Any(b => b.Type == "master"))
            {
                Dictionary<string, List<string>> down = [];
                foreach (BlockNode b in ok)
                {
                    foreach (FromLine f in b.Froms)
                    {
                        if (!down.TryGetValue(f.Block, out List<string>? list))
                        {
                            down[f.Block] = list = [];
                        }

                        list.Add(b.Name);
                    }
                }

                foreach (IGrouping<string, BlockNode> voice in voiceOf)
                {
                    if (!down.TryGetValue(voice.Key, out List<string>? list)) down[voice.Key] = list = [];
                    list.AddRange(voice.Select(b => b.Name));
                }

                // whether a master is reached downstream of a block (L007): a walk with its own stack, so a long chain needs no deep stack (#2557)
                Dictionary<string, BlockNode> firstOk = new(StringComparer.Ordinal);
                foreach (BlockNode x in ok) firstOk.TryAdd(x.Name, x);
                bool Reach(string title)
                {
                    HashSet<string> seenReach = [];
                    Stack<string> todo = new([title]);
                    while (todo.Count > 0)
                    {
                        string at = todo.Pop();
                        if (!seenReach.Add(at)) continue;
                        if (firstOk.TryGetValue(at, out BlockNode? bb) && bb.Type == "master") return true;
                        if (down.TryGetValue(at, out List<string>? next))
                        {
                            foreach (string n in next) todo.Push(n);
                        }
                    }

                    return false;
                }

                foreach (BlockNode b in ok)
                {
                    if (b.Type != "master" && spec.Templates[b.Type].Outputs.Any(o => o.Type == "audio") && !Reach(b.Name))
                    {
                        L("L007", b, $"\"{b.Name}\" makes audio but never reaches the master.", new Opts { Needle = b.RawName, Hint = "Connect it to the mixer or another block that leads to the master." });
                    }
                }
            }

            Dictionary<string, BlockNode> lower = [];
            foreach (BlockNode b in ok)
            {
                string key = b.Name.ToLowerInvariant();
                if (lower.TryGetValue(key, out BlockNode? other) && other.Name != b.Name)
                {
                    L("L008", b, $"Block names \"{other.Name}\" and \"{b.Name}\" differ only by case.", new Opts { Needle = b.RawName, Related = new Related(other.Line + 1, "the other one") });
                }
                else
                {
                    lower[key] = b;
                }
            }

            // L014: a wire from the reduction output of a compressor without sections (only version 2.0, a compressor with sections, has that output)
            foreach (BlockNode compressor in ok.Where(x => x.Type is "compressor" or "limiter" or "gate" && x.Sections.Count == 0))
            {
                BlockNode? reader = ok.FirstOrDefault(x => x.Froms.Any(f => !f.Disabled && f.Block == compressor.Name && f.Output == "reduction"));
                if (reader is null) continue;
                string header = compressor.Line >= 0 && compressor.Line < lines.Length ? lines[compressor.Line] : string.Empty;
                string empty = compressor.Type == "limiter" ? "input" : "curve";
                string hint = $"A {compressor.Type} with sections is version 2.0: it has the output reduction. Add a section such as {empty} {{ }} to the {compressor.Type}.";
                Opts opts = header.TrimEnd().EndsWith('{')
                    ? new Opts
                    {
                        Needle = compressor.RawName,
                        Hint = hint,
                        FixLabel = $"Add an empty {empty} section",
                        FixNeedle = "{",
                        FixFrom = header.LastIndexOf('{'),
                        FixText = "{\n  " + empty + " { }",
                        Risky = true
                    }
                    : new Opts { Needle = compressor.RawName, Hint = hint };
                L("L014", compressor, $"\"{reader.Name}\" reads the reduction of \"{compressor.Name}\", which has no sections, so it has no value.", opts);
            }

            // L015: a clip of an instrument in which no note falls: the notes of its midi-clip are over there, so there is a clip to see and nothing to hear
            foreach (SilentClip silent in ClipSilence.Of(ok, Project, flowResults))
            {
                const string hint = "A second part goes on in the notes. Write placements restart in the midi-clip and give it the same placements to begin again there, "
                    + "or take the part away when the silence is wanted.";
                const string gap = "The midi-clip has a gap in those bars and gives no notes there. Give it a clip there, or take this one away when the silence is wanted.";
                L("L015", silent.Block, ClipSilence.Text(silent), new Opts { Needle = " at ", Hint = silent.InGap ? gap : hint });
            }

            // L016: a chord name of a midi-clip that is not a chord: the clip plays the triad of its root there, without a word before ample 4
            foreach (BlockNode clip in ok.Where(b => !b.Skipped && ClipChords.Types.Contains(b.Type)))
            {
                foreach (string symbol in ClipChords.Unknown(clip))
                {
                    L("L016", clip, $"\"{symbol}\" is not a chord symbol, so the clip plays the triad of its root there.",
                        new Opts
                        {
                            Needle = symbol,
                            Hint = (symbol.Contains(':', StringComparison.Ordinal) ? "A chord takes no length: it lasts one bar, and a dot lets chords share a bar (Em.C). " : string.Empty)
                                + "A chord is a root (C, C#, Db ... B), a quality and an optional /bass. The qualities: " + NoteTheory.QualityList + ".",
                        });
                }
            }

            // L013: a controller of a clip that is not a value it can play (the build would stop with AMP5506); L012: a clip with controllers that only the gm block
            // plays (modwheel, sustain, the sends, cc) whose notes reach another instrument, directly or through note blocks (it plays only volume, expression and pan)
            // whether the notes of a clip reach a block through notes lines (L012): a walk with its own stack (#2557); the blocks between are the first of their name that is not skipped
            Dictionary<string, BlockNode> firstPlaying = new(StringComparer.Ordinal);
            foreach (BlockNode x in blocks)
            {
                if (!x.Skipped) firstPlaying.TryAdd(x.Name, x);
            }

            bool NotesFrom(BlockNode b, string clip)
            {
                HashSet<string> seen = [];
                Stack<BlockNode> todo = new([b]);
                while (todo.Count > 0)
                {
                    foreach (FromLine f in todo.Pop().Froms.Where(f => !f.Disabled && f.Output == "notes"))
                    {
                        if (f.Block == clip) return true;
                        if (seen.Add(f.Block) && firstPlaying.TryGetValue(f.Block, out BlockNode? up)) todo.Push(up);
                    }
                }

                return false;
            }
            SongFacts levelFacts = SongFacts.Of(Project, blocks).With(Uses);
            foreach (BlockNode clip in ok.Where(x => x.Type == "midi-clip"))
            {
                // AMP1157: a level of the clip that a block plays at 0 dB (a note, so strict on does not stop a song that built)
                foreach ((Parameter level, string text, string hint) in ClipLevels.NotHeard(clip, levelFacts, AmpleVersions.Of(Project)))
                {
                    if (level.Line >= 0) Add(level.Line, "AMP1157", Severity.Info, text, new Opts { Needle = level.Name, Hint = hint });
                }

                List<string> gmOnly = [];
                foreach ((string name, _, string unit) in ClipControlSyntax.Named)
                {
                    string? value = clip.Parameters.FirstOrDefault(p => p.Name == name)?.Value;
                    if (value is null || ClipControlSyntax.Plain(value).Trim().Length == 0) continue;   // "" sends nothing, as a line that is not there
                    int at = clip.Parameters.First(p => p.Name == name).Line;
                    if (ClipLevels.CallProblem(clip, AmpleVersions.Of(Project), name) is { } noCurve)
                    {
                        Add(at, "AMP5506", Severity.Error, noCurve, new Opts { Needle = name });
                    }
                    else if (!ClipControlSyntax.Valid(value, unit))
                    {
                        string takes = $"{name} takes {ClipControlSyntax.UnitText(unit)}, or a curve such as auto(1:0, 2:100).";
                        L("L013", clip, $"The {name} of \"{clip.Name}\" is not a value it can play: {value.Trim()}.", new Opts { Needle = name, Hint = takes });
                    }
                    else if (!ClipControlSyntax.EveryInstrument.Contains(name)) gmOnly.Add(name);
                }

                string? cc = clip.Parameters.FirstOrDefault(p => p.Name == "cc")?.Value;
                if (cc is not null && ClipControlSyntax.Plain(cc).Trim().Length > 0)
                {
                    if (ClipLevels.CallProblem(clip, AmpleVersions.Of(Project), "cc") is { } noCurve)
                    {
                        Add(clip.Parameters.First(p => p.Name == "cc").Line, "AMP5506", Severity.Error, noCurve, new Opts { Needle = "cc" });
                    }
                    else if (ClipControlSyntax.ParseCc(cc) is null)
                    {
                        const string like = "Write it like \"74=auto(1:20, 4:100) 67=127\": controllers and values from 0 to 127.";
                        L("L013", clip, $"The cc of \"{clip.Name}\" is not a list of controller=value entries: {cc.Trim()}.", new Opts { Needle = "cc", Hint = like });
                    }
                    else gmOnly.Add("cc");
                }

                if (gmOnly.Count == 0) continue;
                foreach (BlockNode player in ok.Where(x => !ClipControlSyntax.PlaysAll.Contains(x.Type) && spec.Templates[x.Type].Outputs.Any(o => o.Type == "audio") && NotesFrom(x, clip.Name)))
                {
                    // a synth 2.0 or sampler 2.0 block (it has sections) follows the controllers of "cc" as the sources cc0 to cc127
                    List<string> left = player.Type is "synth" or "sampler" && player.Sections.Count > 0 ? [.. gmOnly.Where(n => n != "cc")] : gmOnly;
                    if (left.Count == 0) continue;
                    string message = $"\"{player.Name}\" plays only volume, expression and pan of the clip \"{clip.Name}\"; {string.Join(", ", left)} need a gm block.";
                    L("L012", player, message, new Opts { Needle = player.RawName, Hint = "Play the clip with a gm block (or midi-render), or leave these controllers out." });
                }
            }
        }

        private static bool TemplateNewer(string have, string template)
        {
            int[] a = [.. have.Split('.').Select(x => int.TryParse(x, NumberStyles.None, CultureInfo.InvariantCulture, out int n) ? n : 0)];
            int[] c = [.. template.Split('.').Select(x => int.TryParse(x, NumberStyles.None, CultureInfo.InvariantCulture, out int n) ? n : 0)];
            for (int ix = 0; ix < c.Length; ix++)
            {
                int ai = ix < a.Length ? a[ix] : 0;
                if (c[ix] > ai && Enumerable.Range(0, ix).All(jx => c[jx] == (jx < a.Length ? a[jx] : 0)))
                {
                    return true;
                }
            }

            return false;
        }

        private static (IReadOnlyList<PortSpec> Inputs, IReadOnlyList<PortSpec> Outputs) PortsOfTemplate(TemplateSpec t) =>
            (t.CableInputs(), t.Outputs);

        private (IReadOnlyList<PortSpec> Inputs, IReadOnlyList<PortSpec> Outputs) PortsOf(string type) =>
            spec.Templates.TryGetValue(type, out TemplateSpec? t) ? PortsOfTemplate(t) : ([], []);

        private (IReadOnlyList<PortSpec> Inputs, IReadOnlyList<PortSpec> Outputs) Ports(BlockNode b) =>
            spec.Templates.TryGetValue(b.Type, out TemplateSpec? t) ? PortsOfTemplate(BlockTemplates.Wider(t, b)!) : ([], []);

        private static int IndexOf(IReadOnlyList<PortSpec> ports, string name)
        {
            for (int i = 0; i < ports.Count; i++)
            {
                if (ports[i].Name == name)
                {
                    return i;
                }
            }

            return -1;
        }

        private const string OneSettingHintText = "A line holds one setting: write the first value here and put each other setting on a line of its own.  ";
        private const string OneSettingFixLabel = "Put each setting on its own line";
        private const Severity OneSettingSeverity = Severity.Error;

        private string Indent(int line) => line >= 0 && line < lines.Length ? lines[line][..(lines[line].Length - lines[line].TrimStart().Length)] : string.Empty;

        private static string DidYou(string? near) => near is null ? string.Empty : $"Did you mean \"{near}\"?";

        internal static int CodePointColumn(string raw, int utf16Index) => CodePoints(raw, 0, utf16Index);

        private static int CodePoints(string raw, int from, int utf16Index)
        {
            int cp = 0;
            for (int i = from; i < utf16Index && i < raw.Length; i++)
            {
                if (!char.IsLowSurrogate(raw[i]))
                {
                    cp++;
                }
            }

            return cp;
        }

        /// <summary>Lets a block type this build extends read the block: another template, or unknown lines left alone. Nothing in a build without one.</summary>
        partial void ExtendBlock(BlockNode b, ref TemplateSpec t, ref bool looseParameters);

        /// <summary>Gives a template the sections of this block (the settings of its plugin).</summary>
        /// <param name="b">The block.</param>
        /// <param name="t">The template.</param>
        partial void ExtendSections(BlockNode b, ref TemplateSpec t);

        /// <summary>Lets a build read a top-level line of its own. Nothing in a build without one.</summary>
        partial void ExtraLine(int i, string line, ref bool handled);

        // a statement that spans lines (a blob block): the hook reads its lines and moves i to the last one
        partial void ExtraBody(ref int i, string line, ref bool handled);

        // after the parse: what the blocks name in the song (their state) is put on them
        partial void AttachBlobs();

        public void AttachBlobsToBlocks() => AttachBlobs();

        /// <summary>Lets a block type this build extends check the block once its lines are read. Nothing in a build without one.</summary>
        partial void CheckExtended(BlockNode b);

        // the words of a midi-clip melody: from ample 4 a lone | is a bar line (AMP1159 when it is not on a bar line of the clip) and any other word that is no note, rest or
        // dynamic marker is the error AMP1158; in ample 3 and older both played a rest of one beat and give AMP1160 (the migration writes r). One reading: ClipShorthand.WordKind
        private void MelodyWordsCheck(BlockNode block)
        {
            if (block.Type != "midi-clip" || block.Skipped || block.Parameters.LastOrDefault(p => p.Name == "melody") is not { } melody) return;
            bool current = AmpleVersions.OfBlock(block, AmpleVersions.Of(Project)) >= AmpleVersions.BarLineFrom;
            bool legacyLengths = ClipShorthand.IsLegacyLengths(block.Parameters.LastOrDefault(p => p.Name == "melody-lengths")?.Value);
            ClipBars meter = ClipBars.Of(Project, block);
            double at = 0;
            int column = 0, oldWords = 0;
            string first = string.Empty;
            string lineText = melody.Line >= 0 && melody.Line < lines.Length ? lines[melody.Line] : string.Empty;
            foreach (string word in ClipShorthand.MelodyWords(melody.Value))
            {
                int found = lineText.IndexOf(word, column, StringComparison.Ordinal);
                if (found >= 0) column = found + word.Length;
                int from = Math.Max(found, 0);
                ClipShorthand.MelodyWordKind kind = ClipShorthand.WordKind(word);
                if (kind is ClipShorthand.MelodyWordKind.Dynamic or ClipShorthand.MelodyWordKind.Hairpin) continue;
                if (kind == ClipShorthand.MelodyWordKind.BarLine && current)
                {
                    (int bar, long inBar) = meter.Place((long)Math.Round(at * NotePipeline.Beat));
                    if (inBar != 0)
                    {
                        double beatsIn = inBar / (double)NotePipeline.Beat;
                        Add(melody.Line, "AMP1159", Severity.Warning, $"A | in the melody is not on a bar line: it is {beatsIn:0.##} beats into bar {bar} of the clip. It takes no time.",
                            new Opts { Needle = "|", From = from, Hint = "Fill the bar with notes or rests before the |, or leave the | out." });
                    }

                    continue;
                }

                if (kind == ClipShorthand.MelodyWordKind.BarLine || kind == ClipShorthand.MelodyWordKind.Unknown)
                {
                    string shown = word.Length > 20 ? word[..20] + "..." : word;
                    if (current)
                    {
                        Add(melody.Line, "AMP1158", Severity.Error, $"\"{shown}\" in the melody is not a note, a rest or a dynamics marker.",
                            new Opts { Needle = word, From = from, Hint = "A note has an octave (c4, f#3). Write r for a rest. A | is only a bar line, with spaces around it." });
                    }
                    else if (oldWords++ == 0) first = word;
                }

                string[] parts = word.Split(':');
                at += parts.Length > 1 ? ClipShorthand.LengthBeats(parts[1], legacyLengths) : 1;
            }

            if (!LongNotes.Word.IsNew(block, AmpleVersions.Of(Project)) && LongNotes.FirstOver(block, meter) is var (note, noteBar))
            {
                string shownNote = note.Length > 20 ? note[..20] + "..." : note;
                Add(melody.Line, "AMP2296", Severity.Warning, $"{shownNote} in the melody is longer than what is left of bar {noteBar}: it stops at the bar line.",
                    new Opts { Needle = note, Hint = $"Write the note again in the next bar, or let it sound on: {LongNotes.Parameter} {LongNotes.Full}, the reading of ample 4." });
            }

            if (oldWords > 0)
            {
                string shownFirst = first.Length > 20 ? first[..20] + "..." : first;
                string more = oldWords > 1 ? $" and {oldWords - 1} more word{(oldWords > 2 ? "s" : string.Empty)}" : string.Empty;
                string are = oldWords > 1 ? "are" : "is";
                int version = AmpleVersions.OfBlock(block, AmpleVersions.Of(Project));
                Add(melody.Line, "AMP1160", Severity.Warning,
                    $"\"{shownFirst}\"{more} in the melody {are} not a note, a rest or a dynamics marker. This song is ample {version}: each plays as a rest of one beat.",
                    new Opts { Needle = first, Hint = "Write r for that rest, or migrate to ample 4: there a | takes no time and any other such word is an error." });
            }
        }

        // from ample 4 the old spellings of the 0.1.32 kit (builtin, kit/tape) warn: that sound is for old songs only; the explicit ample-legacy-v0.1.32 stays quiet
        private void LegacyKitSpelling(BlockNode block)
        {
            if (block.Type != "drums" || block.Skipped) return;
            if (AmpleVersions.OfBlock(block, AmpleVersions.Of(Project)) < AmpleVersions.LegacyKitSpellingWarnsFrom) return;
            if (block.Parameters.LastOrDefault(p => p.Name == "kit") is not { } kit) return;
            string value = kit.Value.Trim().Trim('"').Trim();
            if (!DrumKitCatalog.LegacySpellings.Contains(value, StringComparer.Ordinal)) return;
            string text = lines[kit.Line];
            string indent = text[..(text.Length - text.TrimStart().Length)];
            Fix circuit = new("Write kit ample-circuit", "replace", $"{indent}kit ample-circuit\n", kit.Line + 1, 1, 1, false);
            Add(kit.Line, "AMP1156", Severity.Warning, $"kit {value} is the old drum kit of AMPLE 0.1.32 and before. Use ample-circuit, another kit or a sample kit.",
                new Opts { Needle = kit.Value.Trim(), Explicit = circuit });
        }

        // a drums block without kit plays ample-circuit in ample 2; ample 1 plays the sound of 0.1.32 (an upgrade step writes that kit): a suggestion with two fixes
        private void DefaultKit(BlockNode block)
        {
            if (block.Type != "drums" || block.Skipped || block.CloseLine <= block.Line + 1 || block.Parameters.Any(p => p.Name is "kit" or "set")) return;
            if (AmpleVersions.OfBlock(block, AmpleVersions.Of(Project)) < 2) return;   // ample 1: the old sound, and the migration writes it (AMP1133)
            string first = lines[block.Line + 1];
            string indent = first[..(first.Length - first.TrimStart().Length)];
            Fix Write(string kit) => new($"Write kit {kit}", "replace", $"{indent}kit {kit}\n", block.Line + 2, 1, 1, false);
            Fix circuit = Write("ample-circuit"), legacy = Write("ample-legacy-v0.1.32");
            Add(block.Line, "AMP1127", Severity.Info, "Default kit: ample-circuit. AMPLE 0.1.32 and ample 1 songs play kit ample-legacy-v0.1.32 when they name no kit.",
                new Opts { Needle = "drums", Explicit = circuit, Alternatives = [legacy] });
        }

        // pattern { ... } of a drums block: the lines up to the } become the pattern parameter (DrumPatternBlock); a } that is less indented than the opener
        // belongs to the block, so the pattern is not closed. Returns the last line it read.
        private int ExpandedPattern(BlockNode block, int opener)
        {
            int indent = lines[opener].Length - lines[opener].TrimStart().Length, stop = lines.Length;
            bool closed = false;
            for (int k = opener + 1; k < lines.Length; k++)
            {
                if (Comments.WithoutTrailing(lines[k]).Trim() != "}") continue;
                closed = lines[k].Length - lines[k].TrimStart().Length >= indent;
                stop = k;
                break;
            }

            string compact = DrumPatternBlock.Read(lines[(opener + 1)..stop], out List<DrumPatternBlock.Problem> problems);
            if ((block.AmpleVersion ?? SongVersion) < DrumPatternBlock.Since)
            {
                const string hint = "Write the pattern on one line (pattern kick:x... snare:....x...), or change the song to ample 2.";
                Add(opener, DrumPatternBlock.NeedsAmple2, Severity.Error, "pattern { } needs ample 2 or later.", new Opts { Needle = "pattern", Hint = hint });
            }

            if (!closed)
            {
                Add(opener, DrumPatternBlock.Unreadable, Severity.Error, "pattern { is not closed.", new Opts { Needle = "pattern", Hint = "End the pattern with } on its own line." });
            }

            foreach (DrumPatternBlock.Problem p in problems)
            {
                bool bars = p.Code == DrumPatternBlock.DoubleBar;
                const string barsHint = "Spaces and one | between the groups of steps have no meaning; two | are not read.";
                Opts at = new() { ColStart = p.Start, ColEnd = p.End, FixLabel = bars ? "Write one |" : null, FixText = p.Fix, Hint = bars ? barsHint : null };
                Add(opener + 1 + p.Line, p.Code, Severity.Error, p.Message, at);
            }

            if (closed && compact.Length == 0 && problems.Count == 0)
            {
                Add(opener, DrumPatternBlock.Unreadable, Severity.Error, "The pattern has no voices.", new Opts { Needle = "pattern", Hint = "Write a voice per line, like kick x... .... x... ...." });
            }

            Parameter? first = block.Parameters.FirstOrDefault(p => p.Name == "pattern");
            if (first is not null)
            {
                Add(opener, "AMP1109", Severity.Error, "Parameter \"pattern\" is given twice.", new Opts { Needle = "pattern", Related = new Related(first.Line + 1, "first given here") });
            }

            int last = closed ? stop : stop - 1;
            block.Parameters.RemoveAll(p => p.Name == "pattern");
            block.Parameters.Add(new Parameter("pattern", compact, opener) { EndLine = Math.Max(opener, last) });
            return Math.Max(opener, last);
        }

        // the line of a voice of a pattern written over several lines (pattern { }), else the line of the parameter
        private int LaneLine(Parameter p, string voice)
        {
            for (int k = p.Line + 1; k < p.EndLine && k < lines.Length; k++)
            {
                string text = Comments.WithoutTrailing(lines[k]);
                if (text.Split(';').Any(s => s.Split((char[]?)null, 2, StringSplitOptions.RemoveEmptyEntries).FirstOrDefault() == voice)) return k;
            }

            return p.Line;
        }

        // AMP1003 for a composition line that only lacks tempo or master-seed (or both): what is missing, a fix that adds the start-line values
        // (tempo 92, master-seed 424242, as AMP1001 writes them); returns the line with them added, so the rest of the song is read as written
        private string MissingSettings(int i, string line, IReadOnlyList<string> missing)
        {
            string added = string.Concat(missing.Select(key => "  " + key + " " + CompositionLine.StartValue(key)));
            string raw = i >= 0 && i < lines.Length ? lines[i] : line;
            int close = raw.LastIndexOf('}');
            string fixText = (close > 0 && raw[close - 1] == ' ' ? added[1..] : added) + " }";
            string message = "The composition line has no " + string.Join(" and no ", missing) + ".";
            string hint = string.Join(" ", missing.Select(key => key == "tempo"
                ? "tempo is the beats per minute, for example tempo 92."
                : "master-seed is the whole number the random choices of the song start from, for example master-seed 424242."));
            string label = "Add" + added.Replace("  ", " ", StringComparison.Ordinal);
            Add(i, "AMP1003", Severity.Error, message, new Opts { Hint = hint, FixLabel = label, FixNeedle = "}", FixFrom = Math.Max(0, close), FixText = fixText });
            int at = line.LastIndexOf('}');
            return line[..at].TrimEnd() + added + " }" + line[(at + 1)..];
        }

        // An option that exists in its block but does nothing in this configuration (owner decision, 2026-12-10): the song builds and the option is ignored, so it is a
        // warning. Under strict, CheckDirectives.Apply makes every warning that is left an error: that is the one switch point. An option the template does not have at all
        // stays an error (the unknown-property check) and never goes through here.
        private void AddIgnored(int i, string code, string message, Opts o) => Add(i, code, Severity.Warning, message, o);

        private (string? Raw, int Index, int Column) counted;
        private (int Index, int Column) countedEnd;

        private void Add(int i, string code, Severity severity, string message, Opts o)
        {
            string raw = i >= 0 && i < lines.Length ? lines[i] : string.Empty;
            EvaluationAllowance.Read(1 + (raw.Length / 256));
            int colIndex = raw.Length - raw.AsSpan().TrimStart().Length;
            int endIndex = raw.AsSpan().TrimEnd().Length;
            bool inStatement = i == stmtLine && stmtEnd <= raw.Length;   // a line with more than one statement: point into the one being read
            if (inStatement)
            {
                colIndex = stmtStart;
                endIndex = stmtEnd;
            }

            if (o.Needle is not null)
            {
                int ix = raw.IndexOf(o.Needle, Math.Clamp(inStatement ? Math.Max(o.From, stmtStart) : o.From, 0, raw.Length), StringComparison.Ordinal);
                if (ix >= 0)
                {
                    colIndex = ix;
                    endIndex = ix + o.Needle.Length;
                }
            }

            if (o.ColStart is int explicitStart && explicitStart >= 0)
            {
                colIndex = Math.Min(explicitStart, raw.Length);
                endIndex = Math.Clamp(o.ColEnd ?? raw.TrimEnd().Length, colIndex, raw.Length);
            }

            // the next message of a long line counts on from the last one: twenty thousand messages of one line would else each count from its start
            if (!ReferenceEquals(raw, counted.Raw) || colIndex < counted.Index) (counted, countedEnd) = ((raw, 0, 0), (-1, 0));
            int from = counted.Column + CodePoints(raw, counted.Index, colIndex);
            counted = (raw, colIndex, from);
            int col = from + 1;
            if (endIndex != countedEnd.Index) countedEnd = (endIndex, endIndex < colIndex ? col : col + CodePoints(raw, colIndex, endIndex));
            int endCol = countedEnd.Column;
            if (endCol <= col)
            {
                endCol = col + 1;
            }

            // a fix may live on another line than the diagnostic (L010 points at the block, the fix edits its from-line)
            int fixLine = o.FixLine is int other && other >= 0 && other < lines.Length ? other : i;
            string fixRaw = fixLine == i ? raw : lines[fixLine];
            int fixCol = col, fixEnd = endCol;
            if (o.FixNeedle is not null && fixRaw.IndexOf(o.FixNeedle, Math.Clamp(o.FixFrom, 0, fixRaw.Length), StringComparison.Ordinal) is int at and >= 0)
            {
                fixCol = CodePointColumn(fixRaw, at) + 1;
                fixEnd = CodePointColumn(fixRaw, at + o.FixNeedle.Length) + 1;
            }

            Fix? fix = o.Explicit ?? (o.FixText is null && o.FixLabel is null ? null : new Fix(o.FixLabel ?? string.Empty, "replace", o.FixText ?? string.Empty, fixLine + 1, fixCol, fixEnd, o.Risky));
            diagnostics.Add(new Diagnostic(code, severity, i + 1, col, endCol, message, o.Hint ?? string.Empty, fix, o.Related, o.Alternatives));
        }

        // the flat compressor option detector is gone: rms in the 1.x compressor is mode nectar, any other detector is the detector section of compressor 2.0 (AMP2266)
        private void AddRemovedDetector(BlockNode b, Parameter p)
        {
            string value = p.Value.Trim().Trim('"');
            bool Has(string name, Func<string, bool> test) => b.Parameters.Any(q => q.Name == name && test(q.Value.Trim().Trim('"')));
            bool kneeIsThree = Has(
                "knee",
                v => double.TryParse(v.Replace("dB", string.Empty, StringComparison.OrdinalIgnoreCase).Trim(), NumberStyles.Float, CultureInfo.InvariantCulture, out double k) && k == 3);
            string? replacement = value == "peak" ? "mode standard" : value == "rms" && Has("reduction", v => v == "db") && kneeIsThree ? "mode nectar" : null;
            string line = p.Line < lines.Length ? lines[p.Line] : string.Empty;
            int nameAt = line.IndexOf(p.Name, StringComparison.Ordinal), valueAt = nameAt < 0 ? -1 : line.IndexOf(p.Value.Trim(), nameAt + p.Name.Length, StringComparison.Ordinal);
            Fix? fix = replacement is null || valueAt < 0
                ? null
                : new Fix($"Write {replacement}", "replace", replacement, p.Line + 1, CodePointColumn(line, nameAt) + 1, CodePointColumn(line, valueAt + p.Value.Trim().Length) + 1, replacement == "mode nectar");
            string hint = replacement is not null
                ? (replacement == "mode nectar"
                    ? "mode nectar is the measured law (a power detector, the threshold read 1.25 dB lower, a 5.5 dB knee, its own attack and release): "
                        + "the sound changes."
                    : "peak is what the compressor does without the option.")
                : "rms in this compressor is mode nectar (a power detector, reduction in dB, a 5.5 dB knee). For another rms detector use compressor 2.0: detector { mode rms  window 10 ms }.";
            Add(p.Line, "AMP2266", Severity.Error, $"The detector option of {b.Type} {b.Name} is gone.", new Opts { Needle = p.Name, Hint = hint, Explicit = fix });
        }

        // an eq 2.0 band section holds the gain and the corner of its band: the same value also written as a flat option is two places for one value (AMP2267)
        private void CheckEqFlatAndSection(BlockNode b)
        {
            (string Flat, string Kind, string Option)[] pairs =
                [("low", "low", "gain"), ("low_hz", "low", "hz"), ("mid", "mid", "gain"), ("high", "high", "gain"), ("high_hz", "high", "hz")];
            foreach ((string flat, string kind, string option) in pairs)
            {
                Parameter? p = b.Parameters.FirstOrDefault(q => q.Name == flat);
                SectionNode? section = b.Sections.FirstOrDefault(s => s.Kind == kind);
                if (p is null || section is null || section.Parameters.All(o => o.Name != option)) continue;
                Fix fix = new($"Remove {flat} (the section {kind} has the value)", "replace", string.Empty, p.Line + 1, 1, 1, false, p.EndLine + 2);
                Add(
                    p.Line,
                    "AMP2267",
                    Severity.Error,
                    $"{flat} of {b.Type} {b.Name} is also written as {option} in the section {kind}.",
                    new Opts { Needle = p.Name, Hint = "Write the value once: in the section, or as the flat option, not both.", Explicit = fix });
            }
        }

        private sealed class Opts
        {
            public string? Needle { get; init; }

            public int? ColStart { get; init; }

            public int? ColEnd { get; init; }

            public int From { get; init; }

            public string? Hint { get; init; }

            public Fix? Explicit { get; init; }

            public string? FixLabel { get; init; }

            public string? FixNeedle { get; init; }

            public int? FixLine { get; init; }

            public int FixFrom { get; init; }

            public string? FixText { get; init; }

            public bool Risky { get; init; }

            public Related? Related { get; init; }

            public IReadOnlyList<Fix>? Alternatives { get; init; }
        }
    }
}
