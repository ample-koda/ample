using System.Collections.Concurrent;
using System.Globalization;

namespace Ample.Language;

/// <summary>What a host that knows the project says about the rows of a sequencer: true or false, or null when they cannot be read.</summary>
/// <param name="Bends">Whether they hold a bent note over a bar line.</param>
/// <param name="Ties">Whether the notes of a gm channel that go on over a bar line sound different in the two readings of <see cref="TiedNotes"/>.</param>
public sealed record SequenceAnswers(Func<BlockNode, SongFacts, bool?> Bends, Func<BlockNode, SongFacts, bool?> Ties);

/// <summary>
/// What an upgrade step may know about the whole song, so that a migration writes a legacy word only where the migrated song would otherwise sound different
/// (owner, 2026-12-07): the meter, and which samplers can get a note tied over a bar line. Without facts (a single block) a step writes its word, which is
/// always the old sound.
/// </summary>
/// <param name="BeatsPerBar">The beats of a bar in quarter notes (4 in 4/4).</param>
/// <param name="Blocks">The blocks of the song.</param>
public sealed record SongFacts(double BeatsPerBar, IReadOnlyList<BlockNode> Blocks)
{
    /// <summary>The facts of a parsed song.</summary>
    /// <param name="project">The composition line, or null.</param>
    /// <param name="blocks">The blocks.</param>
    /// <returns>The facts.</returns>
    public static SongFacts Of(ProjectInfo? project, IReadOnlyList<BlockNode> blocks) => new(project?.BeatsPerBar ?? 4.0, blocks)   // song-clock-ok: as above, of the composition line
    {
        Version = AmpleVersions.Of(project),
        Bars = clip => ClipBars.Of(project, clip),
        Tempo = project?.Tempo ?? 120,   // song-clock-ok: the facts are those of the composition line
        Clock = SongClock.Of(project, 44100),
    };

    /// <summary>The facts of a parsed song with its helpers.</summary>
    /// <param name="project">The composition line, or null.</param>
    /// <param name="blocks">The blocks.</param>
    /// <param name="helpers">The helpers and constants of the song.</param>
    /// <returns>The facts.</returns>
    public static SongFacts Of(ProjectInfo? project, IReadOnlyList<BlockNode> blocks, IEnumerable<HelperInfo> helpers) =>
        WithHelpers(project, blocks, [.. helpers]);

    private static SongFacts WithHelpers(ProjectInfo? project, IReadOnlyList<BlockNode> blocks, HelperInfo[] helpers) => Of(project, blocks) with
    {
        Helpers = new HashSet<string>(helpers.Where(h => h.Kind == "helper").Select(h => h.Name), StringComparer.OrdinalIgnoreCase),
        DeclarationsMayBend = helpers.Any(h => h.MayBend),
        DeclarationsMayTie = helpers.Any(h => h.MayTie),
    };

    /// <summary>
    /// Gets what a host that knows the project says about a <c>set</c> value: the semitones the set sounds from its note names in the table of a version
    /// (set, version; <see cref="SetTuning.ShiftOf"/>). With it the migration writes the legacy tuning word only where the shift is not 0 (from ample 2) or
    /// changes (from ample 3); without it (a browser, a plain parse) it writes the word for every project folder.
    /// </summary>
    public Func<string, int, int>? SetShift { get; init; }

    /// <summary>Gets the bars of a clip in the meters of the song; null when only the first meter is known (<see cref="BeatsPerBar"/>).</summary>
    public Func<BlockNode, ClipBars>? Bars { get; init; }

    /// <summary>Gets the version the song is written for: that of a block without one of its own (<see cref="AmpleVersions.OfBlock"/>); 0, an old one, when it is not known.</summary>
    public int Version { get; init; }

    /// <summary>Gets the tempo of the song.</summary>
    public double Tempo { get; init; } = 120;

    /// <summary>
    /// Gets what a host that knows the project says about a sequencer, also when its rows are in a file: whether they hold a bent note over a bar line (<see cref="TiedBends"/>) and
    /// whether the ties of a gm channel sound different (<see cref="TiedNotes"/>). Without it a sequencer with a file may do both.
    /// </summary>
    public SequenceAnswers? SequenceBends { get; init; }

    /// <summary>
    /// Gets what a host that knows the project says about a block that names SFZ files: whether a <c>&lt;control&gt;</c> of one of them moves its keys (<see cref="SfzKeys"/>); null when
    /// one cannot be read. Without it every such block may have one.
    /// </summary>
    public Func<BlockNode, bool?>? SfzOffsets { get; init; }

    /// <summary>
    /// Gets the blocks whose author takes the new sound in a migration (the dialog's "new sound" per block, <c>ample migrate --new-sound</c>): a step that is a
    /// sound choice (<see cref="UpgradeStep.Choice"/>) writes no old word into them. Null: every block keeps its sound. Never set for a build.
    /// </summary>
    public Func<BlockNode, bool>? NewSound { get; init; }

    /// <summary>
    /// Gets a value indicating whether a project folder is left out of the tuning step, and a sequence file, an import or an SFZ file that is not read out of its step (used to see whether a
    /// song has any other change that is audible).
    /// </summary>
    public bool QuietFolders { get; init; }

    /// <summary>Gets the names of the helpers of the song (compared ignoring case): a call of one of them is the helper's, not the built-in step with its name.</summary>
    public IReadOnlySet<string> Helpers { get; init; } = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

    /// <summary>
    /// Whether a note pipeline of the song can read the piece of a tied note (<see cref="TiedNotes.MayTie"/>): a clip that writes one, or notes from a file (a notes file or
    /// a MIDI file) that the song text does not show.
    /// </summary>
    public bool MayHaveTiedPieces => HasTiedPieces(TiedNotes.MayTie);

    /// <summary>
    /// The same for a step from ample 1, which wrote its word up to 0.3.2 only where it saw the mark <c>;tie=</c>. A build keeps to that: another word would give the block another take, and
    /// in a module of ample 1 another sound. A text that is migrated gets the word for a tie in the ninth field too.
    /// </summary>
    internal bool HadTiedPieces => HasTiedPieces(HadTie);

    private bool HadTie(string notes) => WritesText ? TiedNotes.MayTie(notes) : notes.Contains(";tie=", StringComparison.Ordinal);

    private bool HasTiedPieces(Func<string, bool> tied) => Blocks.Any(b => b.Type == "midi" || (b.Type == "midi-clip" && b.Parameters.Any(p => p.Name is "file" or "notes-file"
        || (p.Name == "notes" && tied(p.Value)))));

    /// <summary>
    /// The facts of a parsed song with everything its blocks can read: its helpers and constants, its components, the files it imports and its module instances. Every question about a
    /// whole song starts here, so none can forget a part.
    /// </summary>
    /// <param name="doc">The song.</param>
    /// <returns>The facts.</returns>
    public static SongFacts Of(AmpleDocument doc)
    {
        ArgumentNullException.ThrowIfNull(doc);
        SongFacts facts = Of(doc.Project, doc.Blocks, doc.Helpers).With(doc.Uses);
        IEnumerable<ComponentDefinition> components = doc.Components.Concat(doc.ComponentImports.Count > 0 ? doc.ImportedComponents : []);
        return facts with
        {
            DeclarationsMayBend = facts.DeclarationsMayBend || components.Any(c => c.Text.Contains("bend", StringComparison.OrdinalIgnoreCase)),
            DeclarationsMayTie = facts.DeclarationsMayTie || components.Any(c => TiedNotes.MayTie(c.Text)),
            UnseenMayTie = doc.Uses.Count > 0 || (doc.ComponentImports.Count > 0 && doc.ImportedComponents.Count == 0),
            Declarations = doc.HelperTable,
            PlayedNotes = PlayedNotesOf(doc),
            ReadsElsewhere = doc.ComponentImports.Count > 0 || doc.Uses.Count > 0,
        };
    }

    /// <summary>
    /// Gets the notes a pipeline of a midi-clip makes, as compact text, or null where they are not known here: it reads a file, the clock or a module, or it has a problem. The
    /// pipelines are worked out at the first question, so a song without one that is asked about costs nothing.
    /// </summary>
    internal Func<BlockNode, string?>? PlayedNotes { get; init; }

    private static Func<BlockNode, string?> PlayedNotesOf(AmpleDocument doc)
    {
        Lazy<IReadOnlyDictionary<string, FlowEntry>> flow = new(() => NoteFlow.Analyze(
            doc.Blocks,
            (doc.Project?.Tempo ?? 120).ToString(CultureInfo.InvariantCulture),   // song-clock-ok: a pipeline counts seconds in the tempo of the composition line, as the parser does
            NotePipeline.HardCap,   // the parse of the song has refused more than its own limit already
            readFile: null,
            midiSource: _ => null,   // a MIDI file is not read here: what reads it has a problem, so it is not known
            masterSeed: doc.Project?.MasterSeed ?? 0,
            helpers: doc.HelperTable,
            beatsPerBar: doc.Project?.BeatsPerBar ?? 4.0,   // song-clock-ok: as in the parser, the bars of each clip follow
            version: AmpleVersions.Of(doc),
            bars: b => ClipBars.Of(doc.Project, b)));
        return clip => flow.Value.GetValueOrDefault(clip.Name) is { Result: { Errors.Count: 0, Dynamic: false, Tainted: false } made, StageIssues.Count: 0 } ? made.Notes : null;
    }

    /// <summary>
    /// Gets a value indicating whether tied notes can come from outside the blocks: a helper, a constant or a component with the word tie in it, an import that is not read, or a module
    /// instance (its notes are not in the text of the song). What is not seen counts, but that alone is nothing to tell about (<see cref="QuietFolders"/>).
    /// </summary>
    public bool ElsewhereMayTie => DeclarationsMayTie || (UnseenMayTie && !QuietFolders);

    /// <summary>Gets a value indicating whether a declaration the song shows (a helper, a constant, a component, also one that is imported) has the word tie in it.</summary>
    public bool DeclarationsMayTie { get; init; }

    /// <summary>Gets a value indicating whether the song has a module instance or an import that was not read: its notes may be tied.</summary>
    public bool UnseenMayTie { get; init; }

    /// <summary>Gets a value indicating whether a declaration the song shows (a helper, a constant, a component, also one that is imported) has the word bend in it.</summary>
    public bool DeclarationsMayBend { get; init; }

    /// <summary>Gets the helpers and constants the notes of the song are worked out with, or null when they are not known.</summary>
    internal NotePipeline.HelperTable? Declarations { get; init; }

    /// <summary>Gets a value indicating whether the song reads something its text does not show: an import, a module instance. What that does with notes is not known.</summary>
    public bool ReadsElsewhere { get; init; }

    /// <summary>
    /// Whether a note pipeline of the song can read or make a note with a bend: the word stands in a block or a declaration of the song, or its notes come from a file. In doubt it may
    /// (something is read from elsewhere), but that alone is nothing to tell about (<see cref="QuietFolders"/>). The file of a gm or a sampler is a sound and says nothing about notes.
    /// </summary>
    public bool MayBendNotes => ShowsBend || (ReadsElsewhere && !QuietFolders);

    /// <summary>Whether the word bend stands in a block or a declaration of the song, or notes come from a file.</summary>
    internal bool ShowsBend => DeclarationsMayBend || Blocks.Any(b => b.Type is "midi" or "tracker"
        || b.Parameters.Any(p => p.Name == "notes-file" || (p.Name == "file" && b.Type is "midi-clip" or "sequencer") || p.Value.Contains("bend", StringComparison.OrdinalIgnoreCase)));

    /// <summary>
    /// Gets a value indicating whether the steps write a text (a migration), not the blocks of a build: a step may then write the value that sounded in place of the
    /// word of an old reading (<see cref="ClipLevels"/>). A build never sets it, so the blocks of an older song and their takes stay as they are.
    /// </summary>
    public bool WritesText { get; init; }

    /// <summary>Gets a value indicating whether the song has one tempo and one meter from start to end.</summary>
    public bool OneTempo => Clock.IsConstant;

    /// <summary>Gets the clock of the song, with its later tempos and meters, at 44,100 frames a second.</summary>
    public SongClock Clock { get; init; } = SongClock.Of(null, 44100);

    /// <summary>Gets the blocks that a module instance of the song reads, with the name of the (first) instance: what it does with the notes is not known here.</summary>
    public IReadOnlyDictionary<string, string> ReadByUses { get; init; } = new Dictionary<string, string>(StringComparer.Ordinal);

    /// <summary>The facts with what the module instances of the song read (<see cref="ReadByUses"/>).</summary>
    /// <param name="uses">The module instances.</param>
    /// <returns>The facts.</returns>
    public SongFacts With(IEnumerable<UseNode> uses) => this with
    {
        ReadByUses = uses.SelectMany(u => u.Froms.Where(f => !f.Disabled).Select(f => (f.Block, u.Instance)))
            .GroupBy(x => x.Block, StringComparer.Ordinal).ToDictionary(g => g.Key, g => g.First().Instance, StringComparer.Ordinal),
    };

    /// <summary>Whether the song's bar is four beats (4/4, 2/2, 8/8): a note held below four beats is then held inside the bar.</summary>
    public bool FourBeats => Math.Abs(BeatsPerBar - 4.0) < 1e-9;

    /// <summary>
    /// Whether a block can receive a note that goes over a bar line (the build cuts it and marks the second piece tied). It answers no only when every note that
    /// reaches the block comes, through transpose or chord, from a midi-clip whose notes are all written inside one bar; anything it cannot read is a yes.
    /// </summary>
    /// <param name="block">The block that takes the notes.</param>
    /// <param name="legacyLengths">Whether a melody fraction is one beat (an ample 1 song).</param>
    /// <returns>True when a tie can reach the block.</returns>
    public bool MayTie(BlockNode block, bool legacyLengths = true) => MayTie(block, legacyLengths, false, new HashSet<string>(StringComparer.Ordinal));

    /// <summary>
    /// Like <see cref="MayTie(BlockNode, bool)"/>, for a tie whose first piece starts after the first beat of its bar: only such a piece can end a frame or two
    /// before the bar line (a piece from beat 1 lasts the whole bar, so it ends exactly there at any tempo and sample rate).
    /// </summary>
    /// <param name="block">The block that takes the notes.</param>
    /// <param name="legacyLengths">Whether a melody fraction is one beat (an ample 1 song).</param>
    /// <returns>True when such a tie can reach the block.</returns>
    public bool MayTieOffBeat(BlockNode block, bool legacyLengths = true) => MayTie(block, legacyLengths, true, new HashSet<string>(StringComparer.Ordinal));

    private bool MayTie(BlockNode block, bool legacyLengths, bool offBeat, HashSet<string> seen)
    {
        // every block on the way has to say no, so the order does not matter and the ones still to ask can wait in a list
        Stack<BlockNode> pending = new([block]);
        while (pending.Count > 0)
        {
            BlockNode at = pending.Pop();
            EvaluationAllowance.Read();
            if (!seen.Add(at.Name)) return true;
            foreach (FromLine from in at.Froms.Where(f => f.Input == "notes"))
            {
                BlockNode? source = Blocks.FirstOrDefault(b => b.Name == from.Block);
                if (source is null) return true;
                if (source.Type == "midi-clip")
                {
                    if (ClipMayTie(source, legacyLengths, offBeat)) return true;
                }
                else if (source.Type is "transpose" or "chord")
                {
                    pending.Push(source);
                }
                else
                {
                    return true;
                }
            }
        }

        return false;
    }

    // the answer per clip (and beats of the bar, which a copy of these facts can change): a song of thousands of blocks asks it once per block, mostly of the same clip
    private readonly ConcurrentDictionary<(BlockNode Clip, bool LegacyLengths, bool OffBeat, double Beats, bool WritesText), bool> clipTies = new();

    private bool ClipMayTie(BlockNode clip, bool legacyLengths, bool offBeat) =>
        clipTies.GetOrAdd((clip, legacyLengths, offBeat, BeatsPerBar, WritesText), static (key, facts) => facts.ReadClipTies(key.Clip, key.LegacyLengths, key.OffBeat), this);

    // the notes of a clip as compact text (bar:beat:beats:...): a note that ends after the bar it starts in is cut at the bar line
    // offBeat: only a note (or a saved tied piece) that starts after the first beat of its bar counts
    private bool ReadClipTies(BlockNode clip, bool legacyLengths, bool offBeat)
    {
        string? Value(string name) => clip.Parameters.LastOrDefault(p => p.Name == name)?.Value;
        if (clip.Parameters.Any(p => p.Name is "loop" or "file" or "notes-file")) return true;
        string? notes = Value("notes");
        if (notes is null)
        {
            int? bars = int.TryParse(Value("bars")?.Trim(), NumberStyles.Integer, CultureInfo.InvariantCulture, out int b) ? b : null;
            bool legacy = Value("melody-lengths") is { } written ? ClipShorthand.IsLegacyLengths(written) : legacyLengths;
            // the steps ask it of songs whose melodies stop at the bar line (LongNotes): no note of one is tied
            notes = ClipShorthand.ClipNotes(Value("melody"), Value("chords"), bars, ClipBars.Of(BeatsPerBar), null, legacy, longNotes: false,
                legacyChords: ClipChords.IsLegacy(Value(ClipChords.Parameter)));
            if (notes is null) return Value("melody") is not null || Value("chords") is not null;
        }

        string text = notes.Trim().Trim('"');
        if (text.Contains('(', StringComparison.Ordinal)) return true;   // an expression: read only by the note pipeline
        foreach (string token in text.Split((char[])[' ', '\t', '\n', '\r'], StringSplitOptions.RemoveEmptyEntries))
        {
            string[] parts = token.Split(':');
            if (parts.Length < 3
                || !double.TryParse(parts[1], NumberStyles.Float, CultureInfo.InvariantCulture, out double beat)
                || !double.TryParse(parts[2], NumberStyles.Float, CultureInfo.InvariantCulture, out double beats))
            {
                return true;
            }

            if (offBeat && beat == 0) continue;
            if (beat + beats > BeatsPerBar + 1e-9) return true;
            if (HadTie(token)) return true;   // a piece written with its tie id (the form a cut note is saved in)
        }

        return false;
    }
}
