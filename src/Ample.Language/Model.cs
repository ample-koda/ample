namespace Ample.Language;

/// <summary>How serious a diagnostic is.</summary>
public enum Severity
{
    /// <summary>Blocks apply.</summary>
    Error,

    /// <summary>Does not block.</summary>
    Warning,

    /// <summary>Informational.</summary>
    Info,
}

/// <summary>A suggested text change tied to a diagnostic.</summary>
/// <param name="Label">What the fix does.</param>
/// <param name="Kind"><c>replace</c>, <c>append</c> or <c>insert-top</c>.</param>
/// <param name="Text">Replacement or inserted text.</param>
/// <param name="Line">1-based line of a replacement.</param>
/// <param name="Col">1-based start column of a replacement.</param>
/// <param name="EndCol">1-based exclusive end column of a replacement.</param>
/// <param name="Risky">True when the fix changes what the song sounds like.</param>
/// <param name="EndLine">1-based line where the replacement ends (<c>EndCol</c> counts on that line); 0 means the same line as <c>Line</c>.</param>
public sealed record Fix(string Label, string Kind, string Text, int Line, int Col, int EndCol, bool Risky, int EndLine = 0)
{
    /// <summary>
    /// Gets whether the fix was made without its check: a migration of a parse that leaves the check out (<see cref="ParseOptions.MigrationCheck"/>). The host
    /// checks it when it is chosen (<see cref="AmpleMigration.CheckFix"/>).
    /// </summary>
    [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingDefault)]
    public bool Unchecked { get; init; }
}

/// <summary>Another place that matters for a diagnostic.</summary>
/// <param name="Line">1-based line.</param>
/// <param name="Message">Why it matters.</param>
public sealed record Related(int Line, string Message);

/// <summary>One diagnostic: stable code, exact range, message, optional hint, related place and quick fix.</summary>
/// <param name="Code">Stable code such as <c>AMP2003</c> or <c>L001</c>.</param>
/// <param name="Severity">Severity.</param>
/// <param name="Line">1-based line.</param>
/// <param name="Col">1-based start column (code points).</param>
/// <param name="EndCol">1-based exclusive end column (code points).</param>
/// <param name="Message">One plain sentence.</param>
/// <param name="Hint">What to do, may be empty.</param>
/// <param name="Fix">Quick fix, if any.</param>
/// <param name="Related">Related place, if any.</param>
/// <param name="Alternatives">Other quick fixes for the same problem (the editor lists them after <c>Fix</c>), if any.</param>
public sealed record Diagnostic(string Code, Severity Severity, int Line, int Col, int EndCol, string Message, string Hint, Fix? Fix, Related? Related, IReadOnlyList<Fix>? Alternatives = null);

/// <summary>A placed part of a block on the timeline.</summary>
/// <param name="At">First bar (1-based).</param>
/// <param name="Length">Length in bars.</param>
/// <param name="Name">Optional part name.</param>
public sealed record Part(int At, int Length, string Name)
{
    /// <summary>Gets whether the length was written as <c>auto</c> (the length of the notes of the clip, in whole bars).</summary>
    public bool Auto { get; init; }
}

/// <summary>A <c>name value</c> line inside a block.</summary>
/// <param name="Name">Parameter name.</param>
/// <param name="Value">Raw value text.</param>
/// <param name="Line">0-based line index.</param>
public sealed record Parameter(string Name, string Value, int Line)
{
    private readonly string value = Value;

    /// <summary>Gets the raw value text. A copy with another value forgets <see cref="Before"/>, which belongs to the value it stood for.</summary>
    public string Value
    {
        get => value;
        init
        {
            if (value != this.value) Before = null;
            this.value = value;
        }
    }

    /// <summary>Gets the last source line of a parameter that spans several lines.</summary>
    public int EndLine { get; init; } = Line;

    /// <summary>
    /// Gets how many spaces a raw body (<c>sequence { }</c>, <c>source { }</c>) lost at the start of each line, at most: a line with fewer lost all it had. With it
    /// a place in the value is a place in the song: line <see cref="Line"/> + 1 + the line of the body, column + what that line lost (<see cref="RawBodies"/>).
    /// </summary>
    public int BodyIndent { get; init; }

    /// <summary>Gets the other lines of a parameter written on several lines of its own (the choke rules of a drums block, DrumChoke): the value joins them.</summary>
    public IReadOnlyList<int> MoreLines { get; init; } = [];

    /// <summary>Gets the column (0-based) where the value starts on its first line; only set for a note expression, whose text can span several lines.</summary>
    public int ValueColumn { get; init; }

    /// <summary>Gets the value as the song writes it when the parser took its quotes off (ample 2: quotes around a value are not part of it), or null.</summary>
    public string? Written { get; init; }

    /// <summary>Gets the notes before a note over a bar line became tied pieces (<see cref="OverBarNotes"/>), one text on one line; null when there is none.</summary>
    public string? Untied { get; init; }

    /// <summary>
    /// Gets the value as the song wrote it, when a step for an older song wrote out what it plays (<see cref="KitDefaults"/>), or null. The value changes and the sound does not, so the
    /// identity of a take keeps this text. In a copy it is set after the value.
    /// </summary>
    public string? Before { get; init; }

    /// <summary>Gets the value as the identity of a take has it: <see cref="Before"/> when set, else <see cref="Value"/>.</summary>
    public string Identity => Before ?? Value;

    /// <summary>Gets the text of the value in the song: <see cref="Written"/> when set, else <see cref="Value"/>.</summary>
    public string Source => Written ?? Value;

    /// <summary>Gets the value as a number when it is one.</summary>
    public double? Number => double.TryParse(Plain, System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out double d) && NumberLike(Plain) ? d : null;

    // "4 bars" is the number 4 for the length of a clip
    private string Plain => Name == "bars" ? UnitValues.Bare(Value, "bars") : Value;

    private static bool NumberLike(string s) => System.Text.RegularExpressions.Regex.IsMatch(s, "^-?\\d+(\\.\\d+)?$", System.Text.RegularExpressions.RegexOptions.None, TimeSpan.FromSeconds(1));
}

/// <summary>A <c>from block.output -&gt; input</c> line.</summary>
/// <param name="Block">Source block name (unquoted).</param>
/// <param name="Output">Source output name.</param>
/// <param name="Input">Own input name.</param>
/// <param name="Line">0-based line index.</param>
/// <param name="RawBlock">Source block as written.</param>
/// <param name="RawOutput">Output as written.</param>
/// <param name="RawInput">Input as written.</param>
public sealed record FromLine(string Block, string Output, string Input, int Line, string RawBlock, string RawOutput, string RawInput)
{
    /// <summary>Gets whether the connection is retained but temporarily inactive.</summary>
    public bool Disabled { get; init; }
}

/// <summary>A block: header, parameters and connections.</summary>
/// <summary>
/// A <c>logging.*</c> or <c>diagnostics.*</c> line inside a component instance: an option of observation, not a property of the music. It is kept apart
/// from the parameters of the block, so it can never enter a fingerprint, a plan or a recipe.
/// </summary>
/// <param name="Name">The option (<c>logging.level</c>).</param>
/// <param name="Value">The value as written.</param>
/// <param name="Line">The 1-based line.</param>
public sealed record BlockDirective(string Name, string Value, int Line);

/// <summary>A block of a song.</summary>
public sealed class BlockNode
{
    /// <summary>Gets or sets the length a block without a placement and without <c>bars</c> takes from the longer music that feeds it; null: the usual rule.</summary>
    public int? AutoBars { get; set; }

    /// <summary>Gets or sets the bars of what a midi-clip or a drums block without a length holds, when that is more than 8 (<see cref="OpenLength"/>); null otherwise.</summary>
    public int? ContentBars { get; set; }

    /// <summary>
    /// Gets or sets the formula of <c>notes</c> as it was written, when a build put the notes it makes in its place (<see cref="ParseOptions.ApplyNoteFlow"/>); null otherwise. It says which
    /// clips the notes come from (<see cref="NoteGaps"/>).
    /// </summary>
    public string? NotesFormula { get; set; }

    /// <summary>Gets or sets the ample version of the module or component file the block was written in (its own <c>ample N</c> line; none: 1); null: the song's version.</summary>
    public int? AmpleVersion { get; set; }

    /// <summary>
    /// Gets or sets the block as its text has it, when it was carried to the current version and that changed it (<see cref="AmpleVersions.ForBuild"/>);
    /// null: this is the block of the text. A value that comes later is read with it (<see cref="SoundWords.With"/>).
    /// </summary>
    public BlockNode? AsWritten { get; set; }

    /// <summary>Gets or sets the block type (first header word).</summary>
    public string Type { get; set; } = string.Empty;

    /// <summary>Gets or sets the unquoted block name.</summary>
    public string Name { get; set; } = string.Empty;

    /// <summary>Gets or sets the block name as written.</summary>
    public string RawName { get; set; } = string.Empty;

    /// <summary>Gets or sets the class (<c>stable</c>, <c>pinned</c>, <c>live</c>) or empty when the header was malformed.</summary>
    public string Class { get; set; } = string.Empty;

    /// <summary>Gets or sets the version text.</summary>
    public string Version { get; set; } = string.Empty;

    /// <summary>Gets the placed parts.</summary>
    public List<Part> Parts { get; } = [];

    /// <summary>Gets the flags (<c>bake</c>, <c>lock</c>, <c>refresh</c>).</summary>
    public List<string> Flags { get; } = [];

    /// <summary>Gets or sets the freeze level (<c>seeds</c> or <c>plan</c>) or null.</summary>
    public string? Freeze { get; set; }

    /// <summary>Gets the parameters in source order.</summary>
    public List<Parameter> Parameters { get; } = [];

    /// <summary>Gets the sections of the block (plan instrument-depth D1), next to the flat parameters, which stay as they were; empty for every block whose template takes none.
    /// A header copy shares them (they are read-only after the parse).</summary>
    public List<SectionNode> Sections { get; init; } = [];

    /// <summary>Gets or sets the bytes a <c>state</c> line of this block names, as the base64url characters of the blob in the song, or null.</summary>
    public string? Blob { get; set; }

    /// <summary>Gets the observation options of a component instance (<c>logging.level trace</c>), apart from the parameters.</summary>
    public List<BlockDirective> Directives { get; } = [];

    /// <summary>Gets the connections in source order.</summary>
    public List<FromLine> Froms { get; } = [];

    /// <summary>Gets the controls the parameters of this block read in a control expression (<c>cutoff 600 + 3000 * traffic.level</c>): dependencies like connections.</summary>
    public List<ControlRef> ControlRefs { get; } = [];

    /// <summary>
    /// Gets or sets what gives the evaluator of a note expression its song (the helpers, tempo, meter, seed and limits), for a tracker block: a module file is
    /// read after the parse, and its fill lines may call the helpers of the song that plays it. Null for every other block.
    /// </summary>
    public Func<NotePipeline.Context>? NoteContext { get; set; }

    /// <summary>The connections of the block and, as connections too, the controls its parameters read (the input is then <c>~block.output</c>): everything this block needs before it can be built.</summary>
    public IEnumerable<FromLine> Dependencies() => Froms.Concat(ControlRefs.Select(c => new FromLine(c.Block, c.Output, "~" + c.Block + "." + c.Output, c.Line, c.Block, c.Output, c.Output)));

    /// <summary>Gets or sets the 0-based header line.</summary>
    public int Line { get; set; }

    /// <summary>Gets or sets the 0-based line of the closing brace, or -1 when the block is not closed.</summary>
    public int CloseLine { get; set; } = -1;

    /// <summary>Gets or sets a value indicating whether the header was too broken to keep the block in semantic checks.</summary>
    public bool Skipped { get; set; }

    /// <summary>
    /// A new block with the same header: every property that is not a list (type, names, class and version, freeze, the follow-on length, lines). The caller adds
    /// the lists it needs. One copy for every place that makes a changed block, so a new property is never lost on the way (a test compares every property).
    /// </summary>
    /// <returns>The copy, with empty lists.</returns>
    public BlockNode CopyHeader() => CopyHeader(Sections);

    /// <summary>The same copy of the header, with other sections (a block whose section options were normalized).</summary>
    /// <param name="sections">The sections of the copy.</param>
    /// <returns>The copy.</returns>
    public BlockNode CopyHeader(List<SectionNode> sections) => new()
    {
        AutoBars = AutoBars,
        ContentBars = ContentBars,
        AmpleVersion = AmpleVersion,
        NotesFormula = NotesFormula,
        AsWritten = AsWritten,
        Type = Type,
        Name = Name,
        RawName = RawName,
        Class = Class,
        Version = Version,
        Freeze = Freeze,
        Blob = Blob,
        NoteContext = NoteContext,
        Line = Line,
        CloseLine = CloseLine,
        Skipped = Skipped,
        Sections = sections,
    };
}

/// <summary>A <c>use &lt;module&gt;[@version] as &lt;name&gt; { ... }</c> statement: an instance of a reusable module. Its body gives the module's parameters (<c>name value</c>) and binds its inputs (<c>from block.output -&gt; input</c>).</summary>
public sealed class UseNode
{
    /// <summary>Gets or sets the unquoted module name.</summary>
    public string Module { get; set; } = string.Empty;

    /// <summary>Gets or sets the pinned version (the text after <c>@</c>), or empty.</summary>
    public string Version { get; set; } = string.Empty;

    /// <summary>Gets or sets the unquoted instance name.</summary>
    public string Instance { get; set; } = string.Empty;

    /// <summary>Gets or sets the instance name as written.</summary>
    public string RawInstance { get; set; } = string.Empty;

    /// <summary>Gets the parameter values in source order.</summary>
    public List<Parameter> Parameters { get; } = [];

    /// <summary>Gets the input bindings in source order (<c>Input</c> is the module's input name).</summary>
    public List<FromLine> Froms { get; } = [];

    /// <summary>Gets or sets the 0-based header line.</summary>
    public int Line { get; set; }

    /// <summary>Gets or sets the 0-based line of the closing brace, or -1.</summary>
    public int CloseLine { get; set; } = -1;
}

/// <summary>A block property whose value is an expression (a helper call, a bake, a property of another block): what it resolves to and in which state it is.</summary>
/// <param name="Block">The block.</param>
/// <param name="Name">The property.</param>
/// <param name="Expression">The expression as written.</param>
/// <param name="Value">What it resolves to as the block takes it (a number in the unit of the template), or null on errors.</param>
/// <param name="State">expression, baked, override, stale or dirty.</param>
/// <param name="Dynamic">Whether a volatile value took part.</param>
/// <param name="BakedText">The baked value as written (baked, override, stale, dirty), or null.</param>
/// <param name="SourceText">What the expression resolves to now (baked states), or null.</param>
/// <param name="Line">The 0-based line of the property.</param>
public sealed record PropertyBinding(string Block, string Name, string Expression, string? Value, string State, bool Dynamic, string? BakedText, string? SourceText, int Line)
{
    /// <summary>Gets the recipe hash of the expression, the signature of a value bake.</summary>
    public string Hash { get; init; } = string.Empty;

    /// <summary>Gets the expression without the bake around it.</summary>
    public string ExpressionText { get; init; } = string.Empty;
}

/// <summary>The project line.</summary>
/// <param name="Name">Project name.</param>
/// <param name="Tempo">Tempo.</param>
/// <param name="MasterSeed">Master seed.</param>
/// <param name="Line">0-based line.</param>
/// <param name="Ample">The AMPLE version the song says it was written for (<c>ample N</c>), or null when it says nothing (read as <see cref="AmpleVersions.Unstated"/>).</param>
/// <param name="MeterNumerator">The top number of the meter (beats per bar), 1 to 16; 4 without a meter.</param>
/// <param name="MeterDenominator">The bottom number of the meter (the note that gets a beat): 2, 4, 8 or 16; 4 without a meter.</param>
/// <param name="FloatTakes">The song asks for float takes (<c>takes float</c>, ample 2 on): a mixer, bus, volume and a synth with sections keep float.</param>
public sealed record ProjectInfo(string Name, double Tempo, ulong MasterSeed, int Line, int? Ample = null, int MeterNumerator = 4, int MeterDenominator = 4, bool FloatTakes = false)
{
    /// <summary>Gets the length of a bar in quarter notes: 4 for 4/4, 3 for 3/4 or 6/8, 5 for 5/4, 3.5 for 7/8.</summary>
    public double BeatsPerBar => 4.0 * MeterNumerator / MeterDenominator;

    /// <summary>
    /// Gets a value indicating whether every block with a float path keeps float takes (ample 3 without <c>takes 16</c> and without the legacy word).
    /// <see cref="FloatTakes"/> is true then too, so the four blocks of ample 2 stay float.
    /// </summary>
    public bool FloatAll { get; init; }

    /// <summary>Gets what the song says about strict (<c>strict on</c> or <c>strict off</c>), or null when it says nothing (the project decides).</summary>
    public bool? Strict { get; init; }

    /// <summary>Gets the later tempos and meters of the song (ample 4 on), or null for one tempo and one meter. <see cref="SongClock"/> reads them.</summary>
    public SongTimeline? Timeline { get; init; }
}

/// <summary>A parsed and analysed song file. The text is kept verbatim, so the tree is lossless.</summary>
public sealed class AmpleDocument
{
    /// <summary>Gets the original text.</summary>
    public string Text { get; init; } = string.Empty;

    /// <summary>Gets the lines of the text without line endings.</summary>
    public IReadOnlyList<string> Lines { get; init; } = [];

    /// <summary>Gets what reads another text with the options of this one (a text with the blocks over several lines, <see cref="SpreadText"/>), or null.</summary>
    public Func<string, AmpleDocument>? Again { get; init; }

    /// <summary>Gets what reads the music of a tracker block that plays a file (<see cref="ParseOptions.TrackerMusic"/>), or null.</summary>
    public Func<BlockNode, TrackerScore?>? TrackerMusic { get; init; }

    /// <summary>Gets the project line, or null.</summary>
    public ProjectInfo? Project { get => project; init => project = value; }

    private ProjectInfo? project;

    /// <summary>A copy of this document with another project line (the text stays as it is): an import-amplet block plays a song at this song's tempo.</summary>
    /// <param name="line">The project line of the copy.</param>
    /// <returns>The copy.</returns>
    public AmpleDocument WithProject(ProjectInfo line)
    {
        AmpleDocument copy = (AmpleDocument)MemberwiseClone();
        copy.project = line;
        return copy;
    }

    /// <summary>Gets the module switches from the features line.</summary>
    public IReadOnlyDictionary<string, bool> Features { get; init; } = new Dictionary<string, bool>();

    /// <summary>Gets the assist level, or null.</summary>
    public string? Assist { get; init; }

    /// <summary>Gets the lint level overrides from the lint line.</summary>
    public IReadOnlyDictionary<string, string> Lint { get; init; } = new Dictionary<string, string>();

    /// <summary>Gets the display lines of the song (<c>ui "id" { parameter words; ... }</c>): per block type, per parameter, the words.</summary>
    public IReadOnlyDictionary<string, IReadOnlyDictionary<string, string>> ParameterUi { get; init; }
        = new Dictionary<string, IReadOnlyDictionary<string, string>>();

    /// <summary>Gets the blobs of the song (<c>blob "sha256:..." { ... }</c>): id (64 hex) to the base64url characters. The ids are not checked against the bytes here.</summary>
    public IReadOnlyDictionary<string, string> Blobs { get; init; } = new Dictionary<string, string>();

    private IReadOnlyList<BlockNode> blocks = [];

    /// <summary>Gets the blocks that were recognised (including blocks with semantic errors).</summary>
    public IReadOnlyList<BlockNode> Blocks { get => blocks; init => blocks = value; }

    /// <summary>Gets the AMPLE version the blocks were carried to by <see cref="AmpleVersions.ForBuild"/>, or null when they are as the song writes them.</summary>
    public int? BlocksVersion { get; private set; }

    /// <summary>A copy of this document in which one block has other settings; the text, the lines, the diagnostics and the version of the blocks stay.</summary>
    /// <param name="changed">The block; it takes the place of the block with its name.</param>
    /// <returns>The copy.</returns>
    public AmpleDocument WithBlock(BlockNode changed)
    {
        ArgumentNullException.ThrowIfNull(changed);
        AmpleDocument copy = (AmpleDocument)MemberwiseClone();
        copy.blocks = [.. blocks.Select(b => b.Name == changed.Name ? changed : b)];
        return copy;
    }

    /// <summary>A copy of this document with other blocks (the text, the lines and the diagnostics stay); only <see cref="AmpleVersions.ForBuild"/> makes one.</summary>
    internal AmpleDocument WithBlocks(IReadOnlyList<BlockNode> upgraded, int version)
    {
        AmpleDocument copy = (AmpleDocument)MemberwiseClone();
        copy.blocks = upgraded;
        copy.BlocksVersion = version;
        return copy;
    }

    /// <summary>
    /// A copy of this document with other blocks that were made from <see cref="Blocks"/> (same version, text, lines and diagnostics): the segment planner reads a send as two.
    /// </summary>
    /// <param name="other">The blocks of the copy.</param>
    /// <returns>The copy.</returns>
    public AmpleDocument WithBlocksOf(IReadOnlyList<BlockNode> other)
    {
        ArgumentNullException.ThrowIfNull(other);
        AmpleDocument copy = (AmpleDocument)MemberwiseClone();
        copy.blocks = other;
        return copy;
    }

    /// <summary>Gets the module instances (<c>use</c> statements).</summary>
    public IReadOnlyList<UseNode> Uses { get; init; } = [];

    /// <summary>Gets the layout positions by block name.</summary>
    public IReadOnlyDictionary<string, (int X, int Y)> Layout { get; init; } = new Dictionary<string, (int, int)>();

    /// <summary>Gets the plugin settings of this song from the settings line, by <c>plugin.name</c> (the text as written).</summary>
    public IReadOnlyDictionary<string, string> Settings { get; init; } = new Dictionary<string, string>();

    /// <summary>Gets the 1-based line of every key of <see cref="Settings"/>.</summary>
    public IReadOnlyDictionary<string, int> SettingLines { get; init; } = new Dictionary<string, int>();

    /// <summary>Gets the bounded observations made during Notes evaluation.</summary>
    public IReadOnlyList<LogEvent> Observations { get; init; } = [];

    /// <summary>Gets the helpers of the song as the evaluator uses them (for tools that evaluate pipelines: bake, provenance).</summary>
    public NotePipeline.HelperTable HelperTable { get; init; } = NotePipeline.HelperTable.Empty;

    /// <summary>Gets the instant currentTime() read for this parse (one instant for the whole song).</summary>
    public DateTime ParsedAt { get; init; } = DateTime.Now;

    /// <summary>Gets the effective capability policy of the song.</summary>
    public CapabilityPolicy CapabilityPolicy { get; init; } = CapabilityPolicy.AllowAll;

    /// <summary>Gets the project layers this text was read with (null: a text without a project). A song this one imports is read with the same ones.</summary>
    public ProjectLayers? ProjectLayers { get; init; }

    /// <summary>Gets the capability settings of the song in source order: name, value, 0-based line.</summary>
    public IReadOnlyList<(string Name, string Value, int Line)> CapabilitySettings { get; init; } = [];

    /// <summary>Gets the effective state of every capability and the scope that decided it (docs/language/16).</summary>
    public IReadOnlyList<CapabilityState> Capabilities { get; init; } = [];

    /// <summary>Gets the effective limits of helper code and where each comes from (default, song, server-cap).</summary>
    public IReadOnlyList<(string Key, long Effective, string Source, long Cap)> Limits { get; init; } = [];

    /// <summary>Gets the block properties that are expressions, with what they resolve to.</summary>
    public IReadOnlyList<PropertyBinding> Properties { get; init; } = [];

    /// <summary>Gets whether the song is reproducible: stable, dynamic (an unbaked volatile value takes part), baked-dynamic (every volatile value is baked and fresh) or stale (a bake no longer matches).</summary>
    public string Stability { get; init; } = "stable";

    /// <summary>Gets why the song is not stable: the volatile values that were read, one line each.</summary>
    public IReadOnlyList<string> StabilityNotes { get; init; } = [];

    /// <summary>Gets the helpers, type aliases and constants declared in the file (any order).</summary>
    public IReadOnlyList<HelperInfo> Helpers { get; init; } = [];

    /// <summary>Gets the components declared in this text (not the imported ones).</summary>
    public IReadOnlyList<ComponentDefinition> Components { get; init; } = [];

    /// <summary>Gets the <c>import</c> lines of this text.</summary>
    public IReadOnlyList<ComponentImport> ComponentImports { get; init; } = [];

    /// <summary>Gets the <c>reexport</c> lines of this text.</summary>
    public IReadOnlyList<ComponentReexport> ComponentReexports { get; init; } = [];

    /// <summary>Gets the components that came from imported files (the editors know them as block types); their <c>Origin</c> is the file.</summary>
    public IReadOnlyList<ComponentDefinition> ImportedComponents { get; init; } = [];

    /// <summary>Gets the modules embedded in the song (<c>embedded module name { ... }</c>).</summary>
    public IReadOnlyList<EmbeddedModule> EmbeddedModules { get; init; } = [];

    /// <summary>Gets the language data this text was read with: the spec plus the templates of the components it uses (null: the plain spec).</summary>
    public SpecData? Spec { get; init; }

    /// <summary>Gets the doc comments (<c>/** */</c> or <c>##</c> lines) by the 0-based line of the declaration or block header under them.</summary>
    public IReadOnlyDictionary<int, DocComment> Docs { get; init; } = new Dictionary<int, DocComment>();

    /// <summary>Gets the 0-based line of the settings line, or -1 when the song has none.</summary>
    public int SettingsLine { get; init; } = -1;

    /// <summary>Gets all diagnostics sorted by line and column.</summary>
    public IReadOnlyList<Diagnostic> Diagnostics { get; init; } = [];

    /// <summary>Returns the text of the tree; always equal to <see cref="Text"/> (the tree is lossless).</summary>
    public string ToText() => Text;
}

/// <summary>What a project says about every song in it: the layer between the server and the song.</summary>
/// <param name="Capabilities">The capabilities it switches off or on, by name.</param>
/// <param name="Limits">The limits it sets, by name.</param>
/// <param name="Experimental">The experimental features it switches on.</param>
/// <param name="Strict">Whether every warning counts as an error.</param>
/// <param name="Observation">Its defaults of the logging and assertion options, under those of the song.</param>
/// <param name="Session">The logging and assertion options of the session (the editor, the command line), over those of the song; null for none.</param>
public sealed record ProjectLayers(
    IReadOnlyDictionary<string, string>? Capabilities, IReadOnlyDictionary<string, string>? Limits, IReadOnlyList<string>? Experimental, bool Strict,
    IReadOnlyList<ConfigLayerInput> Observation, ConfigLayerInput? Session);
