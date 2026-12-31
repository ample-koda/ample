using System.Buffers.Binary;
using System.Diagnostics;
using System.Globalization;
using System.Text;
using Ample.Audio.Engine;
using Ample.Audio.Streaming;
using Ample.Engine.Engine;
using Ample.Language;

namespace Ample.Engine.Segments;

internal enum PlannerStart
{
    /// <summary>Strategy 3: play from the take's first frame (and keep the prefix; several chains share it).</summary>
    Sequential,

    /// <summary>Strategy 2: rebuild the voices from the notes and their age (<see cref="ISeekableInstrument.SkipTo"/>); where that is not exact,
    /// start the warm-up earlier (approximate).</summary>
    Reconstruct,

    /// <summary>Strategy 1 and 2: rebuild the voices, and restore the shared state from the nearest checkpoint at or before the range.</summary>
    Checkpoint,
}

/// <summary>
/// The checkpoints of the instruments, by instrument identity: a frame and the state that the notes do not give. One per worker (<see cref="SegmentPlanner.Fork"/>), so the
/// restore points of one worker are never evicted by another's; the planner reads and writes them only through <see cref="At"/> and <see cref="Add"/>, which take the object's
/// lock, so a front that two threads happen to share still never reads a list while it is changed.
/// </summary>
internal sealed class PlannerCheckpoints
{
    public Dictionary<string, List<(long Frame, long[] State)>> ByIdentity { get; } = new(StringComparer.Ordinal);

    /// <summary>Gets the last checkpoint of an identity at or before a frame.</summary>
    /// <param name="identity">What the state is valid for.</param>
    /// <param name="frame">The frame.</param>
    /// <returns>The checkpoint, or null.</returns>
    public (long Frame, long[] State)? At(string identity, long frame)
    {
        lock (ByIdentity)
        {
            if (!ByIdentity.TryGetValue(identity, out List<(long Frame, long[] State)>? list)) return null;
            return list.LastOrDefault(c => c.Frame <= frame) is { State: not null } c ? c : null;
        }
    }

    /// <summary>Gets a value indicating whether a state at exactly this frame is held (asked before the state is fetched: fetching takes other locks, never held under this one).</summary>
    /// <param name="identity">What the state is valid for.</param>
    /// <param name="frame">The bar line.</param>
    /// <returns>True when held.</returns>
    public bool Has(string identity, long frame)
    {
        lock (ByIdentity) return ByIdentity.TryGetValue(identity, out List<(long Frame, long[] State)>? list) && list.Exists(c => c.Frame == frame);
    }

    /// <summary>Keeps a state at a bar line; only the few nearest to it stay (the ledger bounds the memory of the payloads, this list must not keep every state alive).</summary>
    /// <param name="identity">What the state is valid for.</param>
    /// <param name="frame">The bar line.</param>
    /// <param name="state">The state.</param>
    /// <param name="keep">How many states one identity keeps.</param>
    public void Add(string identity, long frame, long[] state, int keep)
    {
        lock (ByIdentity)
        {
            if (!ByIdentity.TryGetValue(identity, out List<(long Frame, long[] State)>? list)) ByIdentity[identity] = list = [];
            if (list.Exists(c => c.Frame == frame)) return;
            list.Add((frame, state));
            list.Sort((x, y) => x.Frame.CompareTo(y.Frame));
            while (list.Count > keep)
            {
                int far = -1;
                for (int i = 0; i < list.Count; i++)
                {
                    if (list[i].Frame != frame && (far < 0 || Math.Abs(list[i].Frame - frame) > Math.Abs(list[far].Frame - frame))) far = i;
                }

                list.RemoveAt(far);
            }
        }
    }

    public long Bytes => ByIdentity.Values.Sum(l => l.Sum(c => 8L + (8L * c.State.Length)));

    public int Count => ByIdentity.Values.Sum(l => l.Count);
}

/// <summary>
/// The range planner of the PoC: one per song and warm-up; an instrument plays once from its start and is kept (several chains share it).
/// It is a FRONT of a <see cref="PlannerShared"/> (plan/pulse/parallel-planner.md S1): the tables that are pure functions of the song, the chains of hashes and the statistics are
/// shared by every front made with <see cref="Fork"/>; what depends on who asks (the token, obsolete, the depth and the fan-out memo, the exactness and the cost of a request)
/// is in the <see cref="PlanContext"/> that is handed down from the entry point, and the restore points are the front's own (<see cref="PlannerCheckpoints"/>, one worker's).
/// Several threads may use fronts of one planner at the same time; one front is used by one thread at a time.
/// </summary>
internal sealed partial class SegmentPlanner : ISegmentPlanner
{
    private readonly SpecData spec;
    private readonly AmpleDocument doc;
    private readonly Dictionary<string, byte[]> notes;
    private readonly int songBars;
    private readonly long warm;
    private readonly PlannerStart instrumentStart;
    private readonly PlannerCheckpoints? checkpoints;   // per worker: the side channel from Provide to the next range of this front
    private readonly SegmentStore? segments;
    private readonly StateLedger? ledger;
    private readonly PlannerShared shared;

    /// <summary>Initializes a new instance of the <see cref="SegmentPlanner"/> class (a new planner: its own shared tables and one front).</summary>
    /// <param name="spec">The templates.</param>
    /// <param name="doc">The song.</param>
    /// <param name="notes">The notes of the clips, by block.</param>
    /// <param name="songBars">The bars of the song.</param>
    /// <param name="warm">The warm-up in frames.</param>
    /// <param name="instrumentStart">How an instrument starts inside its take.</param>
    /// <param name="checkpoints">The restore points of this front.</param>
    /// <param name="segments">The store the segments go through.</param>
    /// <param name="ledger">The state ledger.</param>
    public SegmentPlanner(SpecData spec, AmpleDocument doc, Dictionary<string, byte[]> notes, int songBars, long warm, PlannerStart instrumentStart = PlannerStart.Sequential,
        PlannerCheckpoints? checkpoints = null, SegmentStore? segments = null, StateLedger? ledger = null)
        : this(spec, doc, notes, songBars, warm, instrumentStart, checkpoints, segments, ledger, null)
    {
    }

    private SegmentPlanner(SpecData spec, AmpleDocument doc, Dictionary<string, byte[]> notes, int songBars, long warm, PlannerStart instrumentStart,
        PlannerCheckpoints? checkpoints, SegmentStore? segments, StateLedger? ledger, PlannerShared? shared)
    {
        this.spec = spec;
        // the blocks of an older song as the build reads them, so the keys and the sound are the build's; a send with two outputs read is two blocks
        this.doc = SplitSends(AmpleVersions.ForBuild(doc));
        this.notes = notes;
        this.songBars = songBars;
        this.warm = warm;
        this.instrumentStart = instrumentStart;
        this.checkpoints = checkpoints;
        this.segments = segments;
        this.ledger = ledger;
        Bar = BuildEngine.Clock(doc).SamplesPerBar;
        fanOut = FanOutOf(doc);
        if (shared is null)
        {
            shared = new PlannerShared();
            // the walk's progress lives on the ledger, under a name of this planner (two planners over one ledger have two song states)
            if (ledger is not null) shared.Walk = ledger.WalkOf(Guid.NewGuid().ToString("N"));
        }

        this.shared = shared;
    }

    /// <summary>Gets or sets a test seam: called with the name of a point (gate, step, preclaim, claimed, bar) where a thread may be made to wait, to widen a race.</summary>
    internal Action<string>? Probe
    {
        get => shared.Probe;
        set => shared.Probe = value;
    }

    /// <summary>
    /// Makes another front of the same planner: it shares the tables, the chains and the statistics, and has restore points of its own. For one worker thread.
    /// Every setting is copied; a setting changed on one front afterwards is not seen by the other.
    /// </summary>
    /// <returns>The new front.</returns>
    /// <summary>Gets or sets whether a bar rendered exactly also writes down the state at its end, so no state pass renders it again.</summary>
    public bool LearnStates { get; init; }

    internal SegmentPlanner Fork() => new(spec, doc, notes, songBars, warm, instrumentStart, checkpoints is null ? null : new PlannerCheckpoints(), segments, ledger, shared)
    {
        Made = Made,
        Song = Song,
        LearnStates = LearnStates,
        AheadThreads = AheadThreads,
        MeasureMissingFollows = MeasureMissingFollows,
        Fingerprints = Fingerprints,
        ProjectRoot = ProjectRoot,
        PortableKeys = PortableKeys,
        Takes = Takes,
        FloatPlays = FloatPlays,   // ample 3: a fork without them made every float block again from the blocks under it (the tail search, the fronts side by side)
        FloatMixes = FloatMixes,
        FloatInstruments = FloatInstruments,
        FloatDisk = FloatDisk,
        FloatDiskBytes = FloatDiskBytes,
        Disk = Disk,
        DiskSalt = DiskSalt,
        WarmByType = WarmByType,
        Controls = Controls,
        AmpleRoot = AmpleRoot,
        VocoderStore = VocoderStore,
        SumMode = SumMode,
        Mutation = Mutation,
        CoarseBars = CoarseBars,
        Coarsen = Coarsen,
        CoarseMinHits = CoarseMinHits,
        StreamFollowInputs = StreamFollowInputs,
        StreamLog = StreamLog,
    };

    /// <inheritdoc/>
    public SegmentResult Range(SegmentRequest request, CancellationToken token)
    {
        PlanContext ctx = new(request.Obsolete, token: token);
        if (AheadThreads > 1 && ledger is not null && segments is not null) MakeAhead(request.Block, request.From, request.To, request.Obsolete, token);
        short[][] frames = Range(ctx, request.Block, request.From, request.To);
        bool exact = ctx.Approximations == 0;   // this request's own warm-ups, whatever else the planner is doing for others
        if (!exact && request.RequireExact) throw new NotSupportedException($"{request.Block}: only an approximate range is possible here (a warm-up stands in for a saved state)");
        return new SegmentResult(frames, exact);
    }

    /// <summary>
    /// The content key of a range, stopping between bars of a state pass when <paramref name="isObsolete"/> turns true
    /// (throws <see cref="OperationCanceledException"/>). Safe from several threads (each call has its own context).
    /// </summary>
    /// <param name="name">The block.</param>
    /// <param name="a">The first frame.</param>
    /// <param name="b">The frame after the last one.</param>
    /// <param name="isObsolete">Asked between bars; true when the key is not wanted any more.</param>
    /// <returns>The key.</returns>
    public string SegKey(string name, long a, long b, Func<bool>? isObsolete) => SegKey(new PlanContext(isObsolete), name, a, b);

    internal int SongBars => songBars;

    /// <summary>
    /// Gets the clock and the bars of a song whose tempo or meter changes later, or null (every other song). Its segments are cells of <see cref="Bar"/> frames that are not the
    /// bars of the song: the effects it plays read their bars from this clock, and the sounds they hear are takes that already lie at their place (PulseSession.Mapped.cs).
    /// </summary>
    internal (SongClock Clock, int Bars)? Song { get; init; }

    internal const int Rate = 44100;
    // the frames of a bar: Build's own rule for the song's tempo and meter (BuildEngine.Clock, a whole number of frames; 72,993 at 145 BPM), never a constant
    internal int Bar { get; }
    internal const long FromStart = long.MaxValue / 4;

    // the totals of every request of every front (statistics only: what a request decides by is in its PlanContext)
    public int Restored => shared.Stats.Restored;

    public int Approximate => shared.Stats.Approximate;

    /// <summary>Gets how many effect ranges started from a warm-up (not from the start and not from a checkpoint): their sound is not exactly Build's.</summary>
    public int EffectsApproximate => shared.Stats.EffectsApproximate;

    public int EffectsRestored => shared.Stats.EffectsRestored;

    /// <summary>A warm-up per effect type (frames) for an effect that has no checkpoint; a type that is not in it uses the planner's warm-up.</summary>
    public Dictionary<string, long>? WarmByType { get; init; }

    /// <summary>What a block's state is valid for: an instrument's own identity, or an effect's type and values with the identity of its input.</summary>
    public string ChainIdentity(string name) => shared.ChainIdentities.GetOrCompute(name, () => ChainIdentityOf(name));

    // worked out once per planner: it walks everything that feeds the block and hashes the notes of every instrument there, and it is asked for in every bar
    private string ChainIdentityOf(string name)
    {
        BlockNode block = Block(name);
        if (InstrumentLike(block)) return Identity(block);
        Func<string, string> text = Text(block);
        StringBuilder key = new(block.Type);
        // its state is of its input from another bar
        if (EffectShift(block) is long moved and not 0) key.Append(CultureInfo.InvariantCulture, $"\nshift={moved}");
        if (Window(block) is { } window) key.Append(CultureInfo.InvariantCulture, $"{(char)10}window={window.At}+{window.Bars}");
        if (spec.Templates.TryGetValue(block.Type, out TemplateSpec? template))
        {
            foreach (string p in template.Parameters.Keys.Order(StringComparer.Ordinal)) key.Append('\n').Append(p).Append('=').Append(text(p));
        }

        if (Song is { } song) key.Append(CultureInfo.InvariantCulture, $"\nclock={song.Clock.Identity}/{song.Bars}");
        key.Append(InputsIdentity(block)).Append(ModulatorIdentity(block)).Append(ControlIdentity(block));
        return Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(Encoding.UTF8.GetBytes(key.ToString())));
    }

    /// <summary>One pass over an effect's whole input that saves its whole state at every bar line of its input (phase 3, effect checkpoints).</summary>
    public void MakeEffectCheckpoints(string name, PlannerCheckpoints store, long? every = null)
    {
        PlanContext ctx = new();
        long interval = every ?? Bar;
        BlockNode block = Block(name);
        FromLine? keyFrom = KeyOf(block);
        if (Twin(block, keyFrom is not null) is not IStatefulEffect twin) return;
        long shift = Shift(block);   // a shifted effect runs over its own frames, a key is refused for it (EffectShift)
        long length = block.Type != "master" && (shift != 0 || EchoFrames(block) > 0) ? Length(name) : Length(Input(block).Block);
        long from = block.Type == "master" ? 0 : -shift;   // the input frame of own frame 0
        short[][] heard = CutAtEnd(block, Range(ctx, Input(block).Block, from, length + from), 0);
        short[][]? keyHeard = keyFrom is null ? null : Range(ctx, keyFrom.Block, 0, length);
        List<(long, long[])> list = [];
        int[] buffer = new int[2 * 512], keyBuffer = new int[2 * 512];
        long t0 = Stopwatch.GetTimestamp();
        for (long at = 0; at < length;)
        {
            if (at % interval == 0) list.Add((at, twin.SaveState()));
            int n = (int)Math.Min(512, Math.Min(length - at, interval - (at % interval)));
            for (int f = 0; f < n; f++)
            {
                buffer[2 * f] = heard[0][at + f];
                buffer[(2 * f) + 1] = heard[1][at + f];
                if (keyHeard is null) continue;
                keyBuffer[2 * f] = keyHeard[0][at + f];
                keyBuffer[(2 * f) + 1] = keyHeard[1][at + f];
            }

            if (keyHeard is null) twin.Process(buffer.AsSpan(0, 2 * n), n, at);
            else ((IKeyedStreamingEffect)twin).Process(buffer.AsSpan(0, 2 * n), keyBuffer.AsSpan(0, 2 * n), n, at);
            at += n;
        }

        AddEffectCost(ctx, length, Stopwatch.GetElapsedTime(t0));
        store.ByIdentity[ChainIdentity(name)] = list;
    }

    /// <summary>What an instrument's state is valid for: its type, every value its template reads, its notes, rate, bars and seed.</summary>
    public string Identity(BlockNode block) => shared.Identities.GetOrCompute(block.Name, () => IdentityOf(block));

    private string IdentityOf(BlockNode block)
    {
        Func<string, string> text = Text(block);
        StringBuilder key = new(block.Type);
        string? music = MusicIdentity(block);
        foreach (string name in spec.Templates[block.Type].Parameters.Keys.Order(StringComparer.Ordinal))
        {
            if (music is not null && name is "file" or "source" or "samples") continue;   // where the music is, not what it is
            key.Append('\n').Append(name).Append('=').Append(text(name));
        }

        key.Append(music).Append(CultureInfo.InvariantCulture, $"\nrate={Rate};bars={BuiltBars(block)}");
        key.Append(CultureInfo.InvariantCulture, $";seed={BuildEngine.RenderSeed(doc, block)};notes=");
        key.Append(NotesBytes(block) is { } own ? Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(own)) : "none");
        if (music is null && SampleFiles(block) is { Length: > 0 } files) key.Append(";files=").Append(files);
        if (FontFile(block) is { Length: > 0 } font) key.Append(';').Append(font);
        key.Append(SourceIdentity(block));
        return Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(Encoding.UTF8.GetBytes(key.ToString())));
    }

    // the music of a tracker by its content (also what stands in its source) and the output that is read; null for any other block, and for a tracker whose music cannot be read
    // (its lines and files are then in the key as they are, and its take says what is wrong)
    private string? MusicIdentity(BlockNode block)
    {
        if (block.Type != "tracker") return null;
        string music = shared.SampleFiles.GetOrCompute("music|" + block.Name, () =>
            Ample.Audio.Tracker.TrackerBuildInputs.Of(BuildFiles.Of(ProjectRoot, AmpleRoot), block, new HashSet<string>(), CancellationToken.None) is { } inputs
                ? string.Join('\n', inputs.Select(i => i.Value))
                : string.Empty);
        return music.Length == 0 ? null : "\n" + music + "\ntempo=" + Timing(1, songBars).TempoMilli.ToString(CultureInfo.InvariantCulture);
    }

    // the notes an instrument gets, or the clip whose levels are on a drums block (its hits are its own pattern)
    private byte[]? NotesBytes(BlockNode block) =>
        block.Froms.SingleOrDefault(f => !f.Disabled && f.Input == StreamingInstruments.NotesInput(block.Type)) is { } from
            ? Ample.Audio.Engine.PlayedNotes.WithStops(block, Ample.Audio.Engine.PlayedNotes.Of(block, notes[from.Block]), doc) : null;

    // the files the block's sample set reads, looked at once per planner (a planner is made per song state; a file that changes later is a new planner)
    private string SampleFiles(BlockNode block) =>
        shared.SampleFiles.GetOrCompute(block.Name, () => Portable(StreamingInstruments.SampleFilesIdentity(block, ProjectRoot, Content)));

    /// <summary>Gets the open project's memory of what its sample files hold; null: each file's hash, remembered by size and time.</summary>
    public Ample.Audio.Engine.SampleFingerprints? Fingerprints { get; init; }

    private string Content(string path) => Fingerprints?.Identity(path) ?? Ample.Audio.Engine.SampleFingerprints.Plain(path);

    // the SoundFont of a block is part of what the block is, as its sample files are
    private string FontFile(BlockNode block) => spec.Templates.TryGetValue(block.Type, out TemplateSpec? template)
        ? shared.SampleFiles.GetOrCompute("font|" + block.Name, () => Portable(StreamingInstruments.SoundFontIdentity(block, template, ProjectRoot, Content)))
        : string.Empty;

    // what the dry passes of this planner's SoundFont twins learned: a gm twin measures its whole take (about a second) unless the same take was measured before.
    // Kept by the take's key (block, notes, timing, seed, and the font's path, size, time and content), on this planner only (never a static), and bounded by TwinMeasures;
    // one instance for every front (it is made to be asked by several threads at once)
    private TwinMeasures measures => PersistedMeasures();

    // with a store, the dry pass of a gm take is written down (a record under the take's key) and a later planner takes it: the level is a function of the take (a record of the
    // store, in the scope of the engine's assemblies; the key has the font's path, size, time and content), and one is not a measure unless it reads back as one
    private TwinMeasures PersistedMeasures()
    {
        TwinMeasures kept = shared.Measures;
        kept.Content = Content;
        if (PortableKeys) kept.Portable = Portable;   // a player's stage is new at every open: the key of a measure must not name it
        if (Disk is { } disk && Interlocked.CompareExchange(ref shared.MeasuresPersisted, 1, 0) == 0)
        {
            string scope = DiskScope;
            kept.Persist(
                key =>
                {
                    string id = MeasureId(key);
                    shared.MeasureIds[id] = 0;
                    return disk.TryTransition(scope, id, "measure") is { } written ? DecodeMeasure(written) : null;
                },
                (key, measure) =>
                {
                    string id = MeasureId(key);
                    shared.MeasureIds[id] = 0;
                    disk.RecordTransition(scope, id, "measure", EncodeMeasure(measure));
                    disk.Flush(scope, id);
                });
        }

        return kept;
    }

    /// <summary>
    /// Gets the frames after its first note from which a gm twin that was never measured guesses its level (0: it measures the whole take before it plays). Only for a
    /// mode that is an approximation all the way (Quick); <see cref="MeasureTwinsLater"/> measures the whole takes after the start.
    /// </summary>
    public int TwinGuessFrames
    {
        get => shared.Measures.EstimateFrames;
        init => shared.Measures.EstimateFrames = value;   // on what every fork of this planner shares
    }

    /// <summary>
    /// Gets the same window for the approximate path only (Dynamic; 0: none): an Adaptive Live run plays a gm take that was never measured at a guessed level, while everything
    /// exact (keys, segments, follows, the store) measures the whole take, as with no window.
    /// </summary>
    public int ApproximateGuessFrames
    {
        get => shared.Guesses?.EstimateFrames ?? 0;
        init => shared.Guesses = value > 0 ? shared.Measures.Guessing(value) : null;
    }

    /// <summary>Gets or sets a value indicating whether a gm level is measured on one thread (<see cref="TwinMeasures.OneThread"/>), for every fork of this planner.</summary>
    internal bool MeasureOnOneThread
    {
        get => shared.Measures.OneThread;
        set => shared.Measures.OneThread = value;
    }

    /// <summary>Sets what stops such a measure halfway (<see cref="TwinMeasures.Stop"/>), for every fork of this planner.</summary>
    internal CancellationToken MeasureStop
    {
        set => shared.Measures.Stop = value;
    }

    /// <summary>Gets how many gm takes the approximate path played at a guessed level (a test).</summary>
    internal long TwinGuesses => shared.Guesses?.Guesses ?? 0;

    // the measures a twin made now takes: an Adaptive Live run may take a guess, the exact side never sees one
    private TwinMeasures MeasuresNow()
    {
        TwinMeasures exact = measures;
        if (estimating is null || shared.Guesses is not { } guesses) return exact;
        guesses.Content = exact.Content;
        guesses.Portable = exact.Portable;
        return guesses;
    }

    /// <summary>Measures the whole of every gm take that played a guessed level, and stores it for the next session.</summary>
    /// <param name="cancel">Stops between takes.</param>
    /// <param name="compared">Told the guessed and the whole level of each part; may be null.</param>
    /// <returns>How many were measured.</returns>
    public int MeasureTwinsLater(CancellationToken cancel, Action<long, long>? compared = null) =>
        measures.MeasureLater(cancel, compared) + (shared.Guesses?.MeasureLater(cancel, compared) ?? 0);

    private static string MeasureId(string key) => Hash("twin-measure|" + key);

    private static string EncodeMeasure(TwinMeasure measure)
    {
        byte[] bytes = new byte[16];
        bytes[0] = 1;
        bytes[1] = (byte)((measure.FadeLeft ? 1 : 0) | (measure.FadeRight ? 2 : 0));
        BinaryPrimitives.WriteInt64LittleEndian(bytes.AsSpan(2), measure.Unity);
        return Convert.ToHexString(bytes);
    }

    private static TwinMeasure? DecodeMeasure(string hex)
    {
        if (hex.Length != 32) return null;
        byte[] bytes = Convert.FromHexString(hex);
        long unity = BinaryPrimitives.ReadInt64LittleEndian(bytes.AsSpan(2));
        if (bytes[0] != 1 || bytes[1] > 3 || unity < 0 || bytes.AsSpan(10).ContainsAnyExcept((byte)0)) return null;
        return new TwinMeasure(unity, (bytes[1] & 1) != 0, (bytes[1] & 2) != 0);
    }

    /// <summary>Gets how many measures this planner took from the store instead of running a dry pass (a test).</summary>
    internal long TwinMeasuresLoaded => measures.Loaded;

    /// <summary>Gets the record ids of the measures this planner asked for or wrote, and the scope they are in (a test).</summary>
    internal IReadOnlyCollection<string> TwinMeasureIds => [.. shared.MeasureIds.Keys];

    /// <summary>Gets how many dry passes this planner's SoundFont twins ran (a test: it is one per distinct take, not one per twin made).</summary>
    internal long TwinMeasured => measures.Measured;

    /// <summary>
    /// Makes every SoundFont instrument of the song once, the longest first, several at a time: a take with <c>level auto</c> is measured over its whole length before
    /// its first frame can be played. Call it when the song opens, so that play does not wait for it; what is measured is kept by the planner.
    /// </summary>
    /// <param name="skip">Blocks not to make (they play from a take), or null.</param>
    /// <param name="threads">At most this many at once, or -1 for as many as there are cores.</param>
    /// <param name="cancel">Stops between instruments (a closed session).</param>
    /// <returns>How many instruments were made.</returns>
    public int PrepareInstruments(IReadOnlySet<string>? skip = null, int threads = -1, CancellationToken cancel = default)
    {
        List<BlockNode> soundFonts = [.. doc.Blocks.Where(b => !b.Skipped && b.Type is "gm" or "midi" or "midi-render" && skip?.Contains(b.Name) != true)
            .OrderByDescending(b => b.Parts.Count == 1 ? b.Parts[0].Length : 0)];
        int made = 0;
        ParallelOptions options = new() { CancellationToken = cancel, MaxDegreeOfParallelism = threads };
        Parallel.ForEach(System.Collections.Concurrent.Partitioner.Create(soundFonts, loadBalance: true), options, block =>
        {
            try
            {
                _ = Fork().Make(block);
                Interlocked.Increment(ref made);
            }
            catch (Exception e) when (e is NotSupportedException or InvalidOperationException)
            {
                // a block the planner does not play: the request that needs it says so
            }
        });
        return made;
    }

    // what cuts a sampler 2.0 or a drum block: what Build reads under its choke inputs (a clip written to choke, the notes of the samplers of its group, the hits of the drum
    // blocks that cut it); null when nothing cuts it or when one of them is missing
    private Dictionary<string, byte[]>? ChokeInputs(BlockNode block)
    {
        IReadOnlyList<FromLine> feeds = StreamingInstruments.ChokeFeeds(block, doc.Blocks);
        if (feeds.Count == 0) return null;
        Dictionary<string, byte[]> cuts = new(StringComparer.Ordinal);
        foreach (FromLine feed in feeds)
        {
            if (CutBytes(feed) is not { } bytes) return null;
            cuts[feed.Input] = bytes;
        }

        return cuts;
    }

    // the notes of a clip, or the hits of a drum block that cut a group (worked out once from its pattern)
    private byte[]? CutBytes(FromLine feed)
    {
        if (feed.Output == "notes") return notes.TryGetValue(feed.Block, out byte[]? clip) ? Ample.Audio.Engine.PlayedNotes.Cutting(feed.Input, clip, doc.Blocks) : null;
        return shared.Cuts.GetOrCompute(feed.Block + "." + feed.Output, () => doc.Blocks.FirstOrDefault(b => b.Name == feed.Block) is not { } drum ? null
            : StreamingInstruments.CutsOf(drum, spec.Templates[drum.Type], feed.Output, Timing(1, songBars) with { ClockStart = BuildEngine.ClockStartOf(doc, drum, Rate) },
                BuiltBars(drum), BuildEngine.RenderSeed(doc, drum), ProjectRoot, Ample.Audio.Engine.DrumKitSources.VoiceBlocks(doc.Blocks)));
    }

    internal IStreamingInstrument Make(BlockNode block)
    {
        // a gm twin that may play a guessed level is the approximate run's own: it is not kept, and it does not wait for an exact one being measured
        if (estimating is not null && shared.Guesses is not null && block.Type == "gm") return ChannelFold.Wrap(MakeTwin(block), Ample.Audio.Engine.ChannelMode.Of(block, doc));
        // only the hit adders can be played again from the first one: the others are made new each time, as before
        IStreamingInstrument? made = null;
        IStreamingInstrument first = shared.FirstTwins.GetOrCompute(block.Name, () => made = MakeTwin(block));
        IStreamingInstrument twin = StreamingInstruments.Again(first) ?? made ?? MakeTwin(block);
        return ChannelFold.Wrap(twin, Ample.Audio.Engine.ChannelMode.Of(block, doc));   // T16: Build sums a stereo take to mono at the end of a block with channels mono
    }

    private IStreamingInstrument MakeTwin(BlockNode block)
    {
        RefusePlay(block);
        // bar 1 as the live chain (FusePlan.TimingOf), not the placement
        // a block whose cuts the planner cannot give has no twin: Create would leave the cuts of its group out
        // and a plugin that has its take plays it: its live form is the one of Jam, a plugin of its own that runs in real time
        if ((StreamingInstruments.RendersOnOpen(block.Type) || IsPluginBlock(block.Type)) && Takes is not null && Takes.TryGetValue(block.Name, out short[][]? rendered))
        {
            return StreamingInstruments.FromTake(block.Type, rendered);
        }

        Dictionary<string, byte[]>? cuts = ChokeInputs(block);
        bool cutsMissing = cuts is null && StreamingInstruments.ChokeFeeds(block, doc.Blocks).Count > 0;
        // a sequencer or a tracker read on two outputs is two blocks first (SplitSends: seq~lane1): its twin gives that output and makes its sound (its seed) as the block of the song does
        string? laneOutput = LaneOutputOf(block);
        BlockNode seedBlock = block;
        if (laneOutput is not null)
        {
            int mark = block.Name.IndexOf(OutputMark, StringComparison.Ordinal);
            if (mark >= 0) seedBlock = doc.Blocks.FirstOrDefault(b => b.Name == block.Name[..mark]) ?? block;
        }

        IStreamingInstrument? twin = cutsMissing ? null : StreamingInstruments.Create(block, spec.Templates[block.Type], NotesBytes(block),
            Timing(1, songBars) with { ClockStart = BuildEngine.ClockStartOf(doc, block, Rate) }, BuiltBars(block), BuildEngine.RenderSeed(doc, seedBlock), ProjectRoot, measures: MeasuresNow(),
            voiceBlocks: Ample.Audio.Engine.DrumKitSources.VoiceBlocks(doc.Blocks), chokeInputs: cuts, output: laneOutput, trackers: shared.TrackersOf(Bar));
        if (twin is not null) return twin;
        // a block with no live twin plays the take Build made of it (PulseSession builds it when the song opens)
        if (Takes is not null && Takes.TryGetValue(block.Name, out short[][]? take)) return StreamingInstruments.FromTake(block.Type, take);
        throw new InvalidOperationException($"{block.Name}: no live twin for {block.Type} and no take");
    }

    /// <summary>
    /// Gets whether a plugin plays live in the song: one of a tracker, or a block whose twin another program runs (<see cref="PlaysThroughPlugin"/>) and that has no take here.
    /// </summary>
    internal bool HasLivePlugins => shared.LiveTrackers.Count + shared.PluginNames.Count > 0
        || doc.Blocks.Any(b => !b.Skipped && PlaysThroughPlugin(b.Type) && (Takes is null || !Takes.ContainsKey(b.Name)));

    /// <summary>
    /// Whether the live form of a block type is a running plugin (plugin-instrument, plugin-effect: the Studio adds them). It runs in real time on a thread of its own, behind its
    /// input, and its window can be turned while it plays: not a twin that can be worked out ahead, and what it gave once is not what it gives the next time.
    /// </summary>
    /// <param name="type">The block type.</param>
    /// <returns>True for such a type.</returns>
    internal static bool PlaysThroughPlugin(string type) => StreamingInstruments.ExtendedLabels.ContainsKey(type) || StreamingEffects.ExtendedLabels.ContainsKey(type);

    /// <summary>
    /// Gets the trackers whose plugins play live, with the plugins (dynamic and quick). Every exact range, key, state and segment of them is refused, so the exact sound of a song
    /// with one never comes and its approximation plays on; nothing of it is kept.
    /// </summary>
    internal (IReadOnlySet<string> Trackers, Ample.Audio.Tracker.TrackerLiveRacks Racks)? LivePlugins
    {
        init
        {
            if (value is not { } live) return;
            shared.LiveTrackers = live.Trackers;
            shared.LiveRacks = live.Racks;
        }
    }

    // the same for everything a block hears: refused before a length is asked, which would start the plugins
    private void RefuseHeardPlugins(string name)
    {
        if (shared.LiveTrackers.Count + shared.PluginNames.Count == 0) return;
        HashSet<string> seen = new(StringComparer.Ordinal) { name };
        Queue<string> open = new(seen);
        while (open.TryDequeue(out string? next))
        {
            if (doc.Blocks.FirstOrDefault(b => b.Name == next) is not { } block) continue;
            RefuseLivePlugins(block);
            foreach (FromLine heard in block.Dependencies())
            {
                if (seen.Add(heard.Block)) open.Enqueue(heard.Block);
            }
        }
    }

    private void RefuseLivePlugins(BlockNode block)
    {
        if (shared.PlaysPluginsLive(block.Name)) throw new NotSupportedException($"{block.Name}: its plugins play live, which is never exact; pulse.mode exact and Build use its take");
    }

    // frames [a, b) of an instrument that starts at a (or earlier) instead of at the take's first frame
    private short[][] Jump(PlanContext ctx, BlockNode block, long a, long b) => Jump(ctx, block, a, b, null);

    // the same; with floats given (a quick start of a song that is float everywhere) the frames go there as the float take has them, not cut at full scale
    private short[][] Jump(PlanContext ctx, BlockNode block, long a, long b, float[][]? floats)
    {
        long length = TakeFrames(block);
        short[][] y = floats is null ? [new short[b - a], new short[b - a]] : [];
        long from = Math.Max(0, a), to = Math.Min(b, length);
        if (from >= to) return y;
        // an instrument that cannot start inside its take (its voices, its random stream and its echo lines build up from frame 0): a quick start plays it from its own
        // start, once, and takes the asked frames from that, which are Build's
        if (ctx.Adaptive is not null && (block.Type is "delay-llama" or "miauw" || StreamingInstruments.Mda.Contains(block.Type))) return FromStartOfTake(ctx, block, a, b, to, floats);
        long first = from;
        bool adaptive = ctx.Adaptive is not null;   // Adaptive Live: no restore point (an exact one is never mixed in), the state starts fresh where the range starts
        // playing goes forward a segment at a time: the instrument that was left standing exactly here goes on, with no new twin, no skip and no state to restore
        ISeekableInstrument? going = adaptive ? null : shared.Running.Take(block.Name, from);
        ISeekableInstrument live = going ?? Make(block) as ISeekableInstrument ?? throw new NotSupportedException(block.Type + " cannot start inside its take");
        bool exact = true;
        long[]? entry = null;   // the saved state this render started from, when it did
        long approximateBefore = ctx.Approximations;
        if (going is null && !live.SkipTo(from))
        {
            (long Frame, long[] State)? found = null;
            if (!adaptive && instrumentStart == PlannerStart.Checkpoint && checkpoints is not null) found = checkpoints.At(Identity(block), from);

            if (found is { } f)
            {
                first = f.Frame;
                live.SkipTo(first);
                live.RestoreState(f.State);
                if (f.Frame == from) entry = f.State;
                shared.Stats.AddRestored();
            }
            else
            {
                first = adaptive ? from : Math.Max(0, from - warm);
                // a block whose sound depends on all of it before the place (a tracker) begins near it without that past, else a far jump of a quick start waits for the whole walk
                if (!adaptive || !live.StartNear(first)) live.SkipTo(first);
                if (first > 0)
                {
                    exact = false;
                    NoteApproximate(ctx);
                }
            }
        }

        int[] buffer = new int[2 * 512];
        Span<float> wide = FloatLane.As(buffer.AsSpan());
        long t0 = Stopwatch.GetTimestamp();
        for (long at = first; at < to; at += 512)
        {
            ctx.Check();
            int n = (int)Math.Min(512, to - at);
            if (floats is not null)
            {
                RenderWide(live, buffer, n);
                for (int k = (int)Math.Max(0, a - at); k < n; k++)
                {
                    floats[0][at + k - a] = wide[2 * k];
                    floats[1][at + k - a] = wide[(2 * k) + 1];
                }

                continue;
            }

            live.Render(buffer, n, 2);
            for (int k = 0; k < n; k++)
            {
                long i = at + k - a;
                if (i < 0) continue;
                y[0][i] = (short)buffer[2 * k];
                y[1][i] = (short)buffer[(2 * k) + 1];
            }
        }

        AddInstrumentCost(ctx, to - first, Stopwatch.GetElapsedTime(t0));
        // a whole bar was just played exactly: its end state is what a state pass would render the bar again for
        bool wholeBarUnchanged = !adaptive && ctx.Approximations == approximateBefore && first == from && from == a && to == a + Bar;
        if (wholeBarUnchanged && block.Type != "sampler" && IsStateful(block.Name)) Learn(ctx, block.Name, a, entry, live.SaveState());
        // only an exact one is kept: it stands at `to`, and what it plays from there is Build's
        if (!adaptive && exact && to < length) shared.Running.Leave(block.Name, to, live);
        return y;
    }

    // a warm-up that stands in for a saved state: this request's result is not Build's (and is not stored); the total is a statistic
    private void NoteApproximate(PlanContext ctx)
    {
        if (ctx.Adaptive is { } run)
        {
            run.NoteApproximate();   // Adaptive Live counts on its own run, never on the exact statistics
            return;
        }

        ctx.Approximate++;
        shared.Stats.AddApproximate();
    }

    private void NoteEffectsApproximate(PlanContext ctx)
    {
        if (ctx.Adaptive is { } run)
        {
            run.NoteApproximate();
            return;
        }

        ctx.EffectsApproximate++;
        shared.Stats.AddEffectsApproximate();
    }

    // what a request computed: its own counter (the eviction cost of the segment it makes) and the total
    private void AddInstrumentCost(PlanContext ctx, long frames, TimeSpan time)
    {
        if (ctx.Adaptive is { } run)
        {
            run.AddFrames(frames);
            return;
        }

        ctx.InstrumentFrames += frames;
        shared.Stats.AddInstrument(frames, time);
    }

    private void AddEffectCost(PlanContext ctx, long frames, TimeSpan time)
    {
        if (ctx.Adaptive is { } run)
        {
            run.AddFrames(frames);
            return;
        }

        ctx.EffectFrames += frames;
        shared.Stats.AddEffect(frames, time);
    }

    // the totals over every request of every front
    public long Frames => InstrumentFrames + EffectFrames;

    public long InstrumentFrames
    {
        get => shared.Stats.InstrumentFrames;
        internal set => shared.Stats.SetInstrumentFrames(value);
    }

    public long EffectFrames
    {
        get => shared.Stats.EffectFrames;
        internal set => shared.Stats.SetEffectFrames(value);
    }

    /// <summary>Gets the time spent making instrument sound and running effect twins (the rest of a range is planning and copying).</summary>
    public TimeSpan InstrumentTime
    {
        get => shared.Stats.InstrumentTime;
        internal set => shared.Stats.SetInstrumentTime(value);
    }

    public TimeSpan EffectTime
    {
        get => shared.Stats.EffectTime;
        internal set => shared.Stats.SetEffectTime(value);
    }

    internal BlockNode Block(string name) => Controlled(doc.Blocks.Single(b => b.Name == name));

    // the block's own value, else the template's default (as FuseParameters reads it for the live chain)
    internal Func<string, string> Text(BlockNode block)
    {
        spec.Templates.TryGetValue(block.Type, out TemplateSpec? template);
        return name =>
        {
            if (name == "envelope" && block.Type is "compressor" or "gate" or "deesser") return Envelopes.Of(block);
            if (name == "rounding" && block.Type is "eq" or "filter" or "reverb") return Rounding.Of(block);
            if (name == "model" && block.Type == "filter") return FilterVersions.ModelOf(block);
            if (CompressorKnee.NotWritten(block, name)) return string.Empty;   // mode nectar has a knee of its own
            // a distortion's oversample: the block's word, else its block's version (a component file's own), never the template's word
            if (name == "oversample" && block.Type == "distortion") return DistortionVersions.OversampleOf(block, AmpleVersions.Of(doc));
            if (name == "curves" && RoomCurves.Types.Contains(block.Type)) return RoomCurves.WordOf(block, AmpleVersions.Of(doc));   // as math: never the template's
            if (name == "math") return MathReading.WordOf(block, AmpleVersions.Of(doc));   // the block's word, else its version's: never the template's
            string? own = block.Parameters.FirstOrDefault(p => p.Name == name)?.Value.Trim().Trim('"');
            return own is { Length: > 0 } ? own : StreamingEffects.PresetText(block, name) ?? template?.Parameters.GetValueOrDefault(name) ?? string.Empty;
        };
    }

    // the one audio input of an effect (a compressor's key is its second input, see KeyOf); any other shape is refused, not guessed
    internal static FromLine Input(BlockNode block)
    {
        // a placement is no refusal: an effect that starts where its input starts plays its input from the input's first frame; one
        // placed at another bar reads it from its own first bar and over its own bars (EffectShift, as Build's InputShift); where it
        // sits matters to what reads it (PlacedShift) and to its key (Fingerprint). A control is resolved by Block()
        // (SegmentPlanner.Controls.cs)

        string? second = StreamingEffects.SecondInput(block.Type);
        if (second is not null && second is not ("key" or "modulator") && block.Froms.Any(f => !f.Disabled && f.Input == second))
        {
            throw new NotSupportedException(
                $"{block.Name}: the second input '{second}' of a {block.Type} is not in the planner; "
                + "only the key of a compressor, a gate or a limiter and the modulator of a vocoder or a talkbox are");
        }

        FromLine[] audio = [.. block.Froms.Where(f => !f.Disabled && f.Input != second)];
        if (audio.Length != 1) throw new NotSupportedException($"{block.Name}: {audio.Length} audio inputs; the planner sums several only in a mixer");
        return audio[0];
    }

    /// <summary>The length of the block's take in frames (H2: an instrument's part; an effect its input's; the master the song's).</summary>
    public long Length(string name)
    {
        BlockNode block = Block(name);
        if (InstrumentLike(block)) return TakeFrames(block);
        if (Cropped(block)) return (long)BlockTiming.Bars(block, doc, []) * Bar;   // Build cuts its input to its own bars
        if (block.Type == "vocoder") return VocoderLength(block);
        if (block.Type == "crossfade")
        {
            // not a timeline block: the longest input, or its own bars (8 without a bars value)
            long inputs = Math.Max(CrossfadeInputLength(block, "a"), CrossfadeInputLength(block, "b"));
            return Math.Max(inputs, CrossfadeBars(block) * (long)Bar);
        }

        if (block.Type == "send") return SendBars(block) * (long)Bar;   // the longest of its inputs (Build's BlockTiming, Z79)
        if (block.Type == "join") return JoinLength(block);   // every part and the gaps between them
        return block.Type is "master" or "mixer" or "bus" ? (long)songBars * Bar : Length(InputOf(block).Block) + EchoFrames(block);
    }

    // an echo that rings on after its input (EchoRing): Build gives it silence after the input, and so does a range past the end of an input here
    private long EchoFrames(BlockNode block) => !EchoRing.Types.Contains(block.Type) ? 0 : (long)shared.Rings.GetOrCompute(
        block.Name, () => BuildEngine.RingBars(block, doc, Ample.Audio.Engine.BuildFiles.Of(ProjectRoot, AmpleRoot), spec)) * Bar;

    /// <summary>Frames [a, b) of the block's take in its own frames (silence outside the take), per channel (two).</summary>
    public short[][] Range(string name, long a, long b) => Range(new PlanContext(), name, a, b);

    /// <summary>Frames [a, b) of the block's take, as <see cref="Range(string, long, long)"/>, stopped by the token while it is made (between bars and render blocks).</summary>
    /// <param name="name">The block.</param>
    /// <param name="a">The first frame.</param>
    /// <param name="b">The frame after the last.</param>
    /// <param name="token">Stops the work: an <see cref="OperationCanceledException"/> is thrown.</param>
    /// <returns>The frames, per channel (two).</returns>
    public short[][] Range(string name, long a, long b, CancellationToken token) => Range(new PlanContext(token: token), name, a, b);

    // measurement of a live start only: what was made for a block and a range is kept, so a block that several others read is made once. Meant for a planner without ledger and store
    internal System.Collections.Concurrent.ConcurrentDictionary<(string Block, long From, long To), Lazy<short[][]>>? Made { get; init; }

    private short[][] Range(PlanContext ctx, string name, long a, long b)
    {
        if (ctx.Adaptive is { } run) return AdaptiveRange(ctx, run, name, a, b);   // Adaptive Live: no segment store, no ledger, no restore point (SegmentPlanner.Adaptive.cs)
        RefuseHeardPlugins(name);   // before a state is made or a sound is read from the store
        if (Made is null) return RangeFresh(ctx, name, a, b);
        short[][] one = Made.GetOrAdd((name, a, b), _ => new Lazy<short[][]>(() => RangeFresh(ctx, name, a, b))).Value;
        return [(short[])one[0].Clone(), (short[])one[1].Clone()];
    }

    private short[][] RangeFresh(PlanContext ctx, string name, long a, long b)
    {
        BlockNode block = Block(name);
        if (ledger is not null && InstrumentLike(block) && a >= 0 && b <= Length(name)) Provide(ctx, name, a);   // step 2: the state at the bar line before a
        if (segments is null || (ledger is null && InstrumentLike(block)) || a < 0 || b > Length(name)) return Compute(ctx, name, a, b);
        return Cached(ctx, name, a, b);
    }

    private short[][] ComputeCore(PlanContext ctx, string name, long a, long b)
    {
        BlockNode block = Block(name);
        if (PlayOf(ctx, block) is { } play) return PluginSteps(ctx, block, play, a, b);
        if (InstrumentLike(block) && a >= 0 && b > 0)
        {
            // the plugins of a tracker play live: close to the take, for this start only. It is counted as an approximation and never made for an exact range
            if (ctx.Adaptive is null) RefuseLivePlugins(block);
            else if (shared.PlaysPluginsLive(block.Name)) NoteApproximate(ctx);
            return instrumentStart == PlannerStart.Sequential && ctx.Adaptive is null ? Slice(Play(ctx, block, b), a, b) : Jump(ctx, block, a, b);
        }

        bool plays = FloatPlays?.Contains(name) == true || block.Type == "plugin-effect";
        if (plays && Takes is not null && Takes.TryGetValue(name, out short[][]? played))
        {
            // a block that keeps a float take plays it, and so does a plugin that does not play live (PulseSession built it); frames outside are silence
            short[][] taken = [new short[b - a], new short[b - a]];
            for (int c = 0; c < 2; c++)
            {
                short[] side = played[Math.Min(c, played.Length - 1)];
                for (long i = Math.Max(0, a); i < Math.Min(b, side.Length); i++) taken[c][i - a] = side[i];
            }

            return taken;
        }

        long length = Length(name);
        if (a < 0 || b > length)
        {
            // outside the take is silence (a reverse asks before it, the look-ahead after it)
            short[][] y = [new short[b - a], new short[b - a]];
            long from = Math.Max(0, a), to = Math.Min(b, length);
            if (from < to)
            {
                short[][] inside = Range(ctx, name, from, to);
                for (int c = 0; c < 2; c++) Array.Copy(inside[c], 0, y[c], from - a, to - from);
            }

            return y;
        }

        // ample 3 (FloatMode All): a block that has a float form runs as floats end to end (SegmentPlanner.Float.cs) and gives 16-bit steps only to a reader of steps
        if (b > a && UsesFloat(ctx, block, KeyOf(block) is not null)) return RoundSteps(FloatRange(ctx, name, a, b));

        if (block.Type is "mixer" or "bus") return Mix(ctx, block, a, b);
        if (block.Type == "crossfade") return Crossfade(ctx, block, a, b);
        if (block.Type == "send") return Send(ctx, block, a, b);
        if (block.Type == "join") return Join(ctx, block, a, b);
        if (block.Type == "vocoder")
        {
            // the vocoder's scale is the whole song's (its pre-scale segments are exact state of the planner): no pre-roll can stand in for it
            if (ctx.Adaptive is not null) throw new NotSupportedException($"{block.Name}: a vocoder is scaled by the whole song; Adaptive Live leaves it silent");
            return Vocode(ctx, block, a, b);
        }

        FromLine input = Input(block);
        FromLine? keyFrom = KeyOf(block);

        if (block.Type == "reverse")
        {
            // a time mapping, not a dependency on the past: frame t of the output is frame N-1-t of the input (N: the input's own take)
            long n = Length(input.Block);
            if (ctx.Adaptive is { } adaptive) return Mirror(Tail(Range(ctx, input.Block, n - b - adaptive.Pre, n - a), b - a));   // the pre-roll comes before what is read
            return Mirror(Range(ctx, input.Block, n - b, n - a));
        }

        if (block.Type == "convolution") return ConvolutionRange(ctx, block, a, b, input);   // T6: from the block boundary before the range (SegmentPlanner.Convolution.cs)

        // the master's input sits at its placement on the song's time (BuildEngine.PlacedAt), a placed effect reads it from its own bar
        // (EffectShift), every other effect is in its input's frames: 0 when the input is padded to the song (a mixer, an arranged
        // block) or starts where the effect starts
        long shift = Shift(block);

        IStreamingEffect twin = Twin(block, keyFrom is not null, ctx)
            ?? throw new InvalidOperationException("no twin for " + block.Type);
        if (keyFrom is not null) ((IKeyedStreamingEffect)twin).KeyFrames = Length(keyFrom.Block);   // Build: the key is 0 after its own end
        int latency = twin.LatencyFrames;
        // Adaptive Live: the pre-roll is the request's own start (the caller asked for the frames a pre-roll earlier), so every block of the chain starts at one frame
        long start = ctx.Adaptive is { } quick ? QuickStartOf(quick, block, a) : Math.Max(0, a - (WarmByType is { } byType && byType.TryGetValue(block.Type, out long own) ? own : warm));
        long[]? entry = null;
        long approximate = ctx.Approximations;
        if (ctx.Adaptive is null && instrumentStart == PlannerStart.Checkpoint && checkpoints is not null && twin is IStatefulEffect stateful
            && checkpoints.At(ChainIdentity(name), a) is { } found)
        {
            // the twin's whole state after its first found.Frame input frames: it goes on from there exactly
            stateful.RestoreState(found.State);
            if (found.Frame == a) entry = found.State;
            start = found.Frame;
            shared.Stats.AddEffectsRestored();
        }
        else if (start > 0)
        {
            NoteEffectsApproximate(ctx);
        }

        short[][] heard = CutAtEnd(block, Range(ctx, input.Block, start - shift, b + latency - shift), start);
        int count = (int)(b + latency - start);
        int[] buffer = new int[2 * count];
        for (int f = 0; f < count; f++)
        {
            buffer[2 * f] = heard[0][f];
            buffer[(2 * f) + 1] = heard[1][f];
        }

        // the master of a float song reads the float take of its input, as Build does (FloatMaster), not the 16-bit steps of it
        bool floatFeed = FloatMixes is not null && FloatMixes.ContainsKey(input.Block) && twin is IFloatStreamingEffect floatMaster && floatMaster.TakesFloat(true);
        if (floatFeed) FloatLane.Fill(FloatMixes![input.Block], start - shift, buffer);
        int[]? keyBuffer = KeyFrames(ctx, keyFrom, start - shift, b + latency - shift, count, length);   // the key at the same take frames as the sound that reaches the twin

        // one exact bar from its own saved state: stop at the bar line (as a state pass does), keep the state, then go on for the latency
        bool learn = entry is not null && b - a == Bar && ctx.Approximations == approximate && twin is IStatefulEffect && IsStateful(name);
        long t0 = Stopwatch.GetTimestamp();
        for (int at = 0, n; at < count; at += n)
        {
            ctx.Check();
            n = Math.Min(377, (learn && at < Bar ? Bar : count) - at);
            if (floatFeed)
            {
                ((IFloatStreamingEffect)twin).ProcessFloat(FloatLane.As(buffer.AsSpan(2 * at, 2 * n)), n, start + at);
                FloatLane.Round(buffer.AsSpan(2 * at, 2 * n));   // a master gives 16-bit steps
            }
            else if (keyBuffer is null) twin.Process(buffer.AsSpan(2 * at, 2 * n), n, start + at);
            else ((IKeyedStreamingEffect)twin).Process(buffer.AsSpan(2 * at, 2 * n), keyBuffer.AsSpan(2 * at, 2 * n), n, start + at);
            if (learn && at + n == Bar) Learn(ctx, name, a, entry, ((IStatefulEffect)twin).SaveState());
        }

        AddEffectCost(ctx, count, Stopwatch.GetElapsedTime(t0));
        int skip = (int)(a - start) + latency;
        return [[.. Enumerable.Range(0, (int)(b - a)).Select(f => (short)buffer[2 * (skip + f)])],
            [.. Enumerable.Range(0, (int)(b - a)).Select(f => (short)buffer[(2 * (skip + f)) + 1])]];
    }

    // the bars Build gives a block (BuildEngine.EffectiveBars, the one definition), with the files of the project: a block that reads one, or is fed by one that does,
    // was measured without them and got the default of 8 bars. Worked out once per block: it reads a file
    private int BuiltBars(BlockNode block) =>
        shared.Bars.GetOrCompute(block.Name, () => BuildEngine.EffectiveBars(block, doc, Ample.Audio.Engine.BuildFiles.Of(ProjectRoot, AmpleRoot), spec));

    // an instrument's take is as long as Build makes it: its placement, else its bars, its playlist or what feeds it
    private long TakeFrames(BlockNode block) => (long)BuiltBars(block) * Bar;

    // the song's stated version, as Build hands it to a renderer (BuildEngine: AmpleVersions.Of(doc.Project)); a twin reads its defaults by it (the llama's limit)
    // a block's own takes word replaces the song's take mode for its twin (as Build's renderer sees it)
    internal StreamTiming Timing(int firstBar, int bars, BlockNode? block = null)
    {
        bool takes = doc.Project?.FloatTakes == true, all = doc.Project?.FloatAll == true;
        if (block is not null && block.Parameters.Any(p => p.Name == "takes"))
        {
            FloatMode mode = BlockModeOf(block);
            (takes, all) = (mode != FloatMode.None, mode == FloatMode.All);
        }

        return new(firstBar, Bar, Rate, Rate, doc.Project?.BeatsPerBar ?? 4.0, AmpleVersions.Of(doc.Project), FloatTakes: takes, FloatAll: all)
        {
            TempoMilli = (long)(((doc.Project?.Tempo ?? 92) * 1000) + 0.5),   // as BuildEngine.Clock
            Song = Song?.Clock,
            Bars = Song?.Bars ?? 0,
        };
    }

    // the instrument from its first frame to at least `to` (an instrument has no checkpoint yet: it plays from its start, once)
    private short[][] Play(PlanContext ctx, BlockNode block, long to)
    {
        long length = TakeFrames(block);
        to = Math.Min(to, length);
        long upTo = to;
        // one thread plays a block at a time, and the others find what it played (a result that is too short is played again, longer)
        return shared.Played.GetOrCompute(block.Name, () => PlayFresh(ctx, block, upTo), () => ctx.Check(), x => x[0].Length >= upTo);
    }

    private short[][] PlayFresh(PlanContext ctx, BlockNode block, long to)
    {
        IStreamingInstrument live = Make(block);
        short[][] x = [new short[to], new short[to]];
        int[] buffer = new int[2 * 512];
        long t0 = Stopwatch.GetTimestamp();
        for (long at = 0; at < to; at += 512)
        {
            ctx.Check();
            int n = (int)Math.Min(512, to - at);
            buffer.AsSpan().Clear();
            live.Render(buffer, n, 2);
            for (int f = 0; f < n; f++)
            {
                x[0][at + f] = (short)buffer[2 * f];
                x[1][at + f] = (short)buffer[(2 * f) + 1];
            }
        }

        AddInstrumentCost(ctx, to, Stopwatch.GetElapsedTime(t0));
        return x;
    }

    private static short[][] Slice(short[][] x, long a, long b)
    {
        short[][] y = [new short[b - a], new short[b - a]];
        for (long i = Math.Max(0, a); i < Math.Min(b, x[0].Length); i++)
        {
            y[0][i - a] = x[0][i];
            y[1][i - a] = x[1][i];
        }

        return y;
    }

    internal static short[][] Mirror(short[][] x) => [.. x.Select(c => c.Reverse().ToArray())];
}
