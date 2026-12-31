using System.IO;
using Ample.Audio.Streaming;
using Ample.Language;
using Ample.Serendipity.Playback;
using Modes = Ample.Audio.Engine.ChannelMode;

namespace Ample.Serendipity;

/// <summary>How a block takes part in Fuse playback (W64, the web's block states): computed while it plays, or played from its take.</summary>
public enum FuseKind
{
    /// <summary>Runs live (a twin, a live sum).</summary>
    Realtime,

    /// <summary>Plays from its take (built, or reused from the cache).</summary>
    Cached,

    /// <summary>Runs live as an approximation (W11): close to the build, not equal to it (an approximate twin, a stale analysis; not another device rate, W62).</summary>
    Approximation,

    /// <summary>Its take is being built (or read from the cache) while Fuse prepares the chain (W64): it plays when the chain is ready.</summary>
    Rendering,

    /// <summary>Its take is older than the text: a change under the chain is waiting for the tree to be made again (W35, W64).</summary>
    Stale,
}

/// <summary>
/// The live chain of the Studio (J2, plan/native-studio-fuse.md 6.4): listen to a block with the blocks before it running live; a changed value of a live block is heard at
/// the next buffer (no build), a value that is being dragged can be heard before it is written (<see cref="Preview"/>), and every live block has a meter. The chain plays
/// the take of its source (built from the cache when needed) in a loop. One chain at a time; it plays on the one output. Called on the UI thread.
/// </summary>
public sealed partial class FuseChainHost
{
    private readonly Func<IFuseProject?> session;
    private readonly Action stopOthers;
    // the meters of the live blocks of the tree that plays, the branches included (filled while a branch is made, also off the UI thread)
    // one set per tree, swapped as a whole (a new tree, a stop): a branch of an older tree made again later writes into its own set, never into this one
    private System.Collections.Concurrent.ConcurrentDictionary<string, BlockMeter> meters = new(StringComparer.Ordinal);
    private readonly Dictionary<string, string> values = new(StringComparer.Ordinal);   // the parameters each live effect was made from
    private StreamTiming? timing;   // where the source take sits in the song, for automated values (W59)
    private readonly Dictionary<string, bool> monoIn = new(StringComparer.Ordinal);   // whether the engine sees a mono input at each live block (W48)
    private Dictionary<string, NormalizeAnalysis> analyses = new(StringComparer.Ordinal);   // the measured input of each live normalize (W30)
    private readonly HashSet<string> stale = new(StringComparer.Ordinal);   // live normalizes whose input changed live: their gain is the take's (W30)
    private FuseChainVoice? voice;
    private IReadOnlyList<FuseBranch> rings = [];   // the rings of the tree that plays (W10)
    private IReadOnlyDictionary<string, FuseKind>? steady;   // the states of the tree that plays, without the filling rings (Z106)
    private IReadOnlyDictionary<string, FuseKind>? filled;   // the states PublishFilling made last
    private SongDocument? doc;
    private FusePlan? plan;
    private string text = string.Empty;
    private List<Stream> keyStreams = [];
    private string upstream = string.Empty;
    private IAudioVoice? outputVoice;   // what the output plays: the chain, or the chain coming in on a bar line (W14)   // UpstreamPrint of the chain that plays (W35)
    private System.Windows.Threading.DispatcherTimer? relisten;
    private string relistenWhy = string.Empty;
    private IReadOnlyDictionary<string, string> fellBack = new Dictionary<string, string>();   // the planned live instruments that play their take (Z50)
    private FuseRecording? recording;   // the live notes being kept (W38)
    private SongDocument? recordSong;   // the song the recording belongs to (Z45)
    private StreamTiming? recordTiming;   // its timing (Z71)
    private long recordLoop;
    private long recordClock;
    private long recordStart;
    private bool handingOver;
    private readonly List<Retiring> retiring = [];
    private readonly List<string> hotOrder = [];   // the blocks changed while Fuse plays the song, the newest last (W63)
    private Dictionary<string, string> printsAtListen = new(StringComparer.Ordinal);
    private bool hotOnly;   // Fuse plays the song: only the path to the changes runs live
    private int overSeconds;   // Z92: how long the chain has been slower than real time   // the chains handed over that still play up to their frame (Z66)
    private readonly HashSet<int> held = [];   // the live notes that sound (W70)
    private System.Windows.Threading.DispatcherTimer? loadTimer;
    private long version;
    private Played played;   // R3: what the plan that plays was made with, so an edit is compared with that same plan

    /// <summary>Initializes a new instance of the <see cref="FuseChainHost"/> class.</summary>
    /// <param name="session">The open project.</param>
    /// <param name="stopOthers">Stops the other playback before the chain plays.</param>
    public FuseChainHost(Func<IFuseProject?> session, Action stopOthers)
    {
        this.session = session;
        this.stopOthers = stopOthers;
    }

    /// <summary>Gets or sets the chain of the main window (the panels call it through the static calls below).</summary>
    public static FuseChainHost? Shared { get; set; }

    /// <summary>Gets whether a chain plays.</summary>
    public bool Playing => voice is not null || segmentVoice is not null;

    /// <summary>Gets whether a tree is being made (Play, a jump, a remake): a jump now goes to that tree.</summary>
    public bool Making => listening > 0;

    /// <summary>Gets whether something sounds or is being opened that Stop must end: a live chain, or the segment engine (which has no plan).</summary>
    public bool Sounding => plan is not null || SegmentMode;

    /// <summary>Gets the song that sounds, through a live chain or the segment engine.</summary>
    public SongDocument? PlayingSong => doc ?? segmentSong;

    /// <summary>Gets the look-ahead of the chain that plays, in milliseconds (0 when none plays).</summary>
    /// <remarks>The whole tree counts (W6): a look-ahead inside a mixer input or a key is heard as late as one on the main chain.</remarks>
    /// The tree runs at the song's rate (W62), so its frames are counted at that rate.
    public double LookAheadMs => voice is { } v && v.Input.SampleRate > 0 ? v.TreeLatencyFrames * 1000.0 / v.Input.SampleRate : 0;

    /// <summary>Gets the plan that plays, or null.</summary>
    public FusePlan? Plan => plan;

    /// <summary>Says what the chain does (for the status line).</summary>
    public event Action<string>? StatusChanged;

    /// <summary>Says a line in the status (the thread of the window).</summary>
    /// <param name="line">The line.</param>
    internal void Say(string line) => StatusChanged?.Invoke(line);

    /// <summary>Starts the live chain of a block (static entry for panels).</summary>
    /// <param name="doc">The song.</param>
    /// <param name="block">The block.</param>
    /// <returns>The task.</returns>
    public static void ListenTo(SongDocument doc, string block) => Shared?.Listen(doc, block);

    /// <summary>Starts the live chain of a block without a caller that awaits it: a failure is said on the status line and logged (E4).</summary>
    /// <param name="song">The song.</param>
    /// <param name="block">The block.</param>
    public void Listen(SongDocument song, string block)
    {
        Asked++;
        Launch(() => ListenAsync(song, block), $"The live chain of {block} cannot start: ");
    }

    /// <summary>Hears a value of a live block before it is written (static entry for panels; Z6).</summary>
    /// <param name="block">The block.</param>
    /// <param name="parameter">The parameter.</param>
    /// <param name="value">The value as it would be written.</param>
    /// <returns>False when the block does not run live in the chain that plays (the panel says it is heard after the build).</returns>
    public static bool Preview(string block, string parameter, string value)
    {
        CurveTurns.Heard(block, parameter, value);
        KnobTape.Heard(block, parameter, value);   // a recording keeps the movement (plan/nectar/handover/knob-curves.md)
        return Shared?.PreviewValue(block, parameter, value) ?? false;
    }

    /// <summary>The meter of a live block of the chain that plays (static entry for panels; Z6), or null.</summary>
    /// <param name="block">The block.</param>
    /// <returns>The meter.</returns>
    public static BlockMeter? Meter(string block)
    {
        if (Shared is not { } s) return null;
        System.Collections.Concurrent.ConcurrentDictionary<string, BlockMeter> now = Volatile.Read(ref s.meters);
        // the parts of the plan that plays, one cache per plan made whole and swapped whole: a newer plan never reads the answers of an older one
        PlanParts? parts = s.plan is not { } p ? null : Volatile.Read(ref s.planParts) is { } known && ReferenceEquals(known.Plan, p) ? known : s.NewPlanParts(p);
        return MeterIn(now, parts, block);
    }

    /// <summary>The meter of a strip of a mixer or bus in the chain that plays (its level after the fader), or null when that mixer does not run live.</summary>
    /// <param name="mixer">The mixer or bus.</param>
    /// <param name="lane">The strip, 0 for audio1.</param>
    /// <returns>The meter.</returns>
    public static BlockMeter? LaneMeter(string mixer, int lane) => Shared is { } s ? Volatile.Read(ref s.meters).GetValueOrDefault(MixSource.LaneKey(mixer, lane)) : null;

    private PlanParts? planParts;

    private PlanParts NewPlanParts(FusePlan p)
    {
        PlanParts made = new(p);
        Volatile.Write(ref planParts, made);
        return made;
    }

    /// <summary>Which part of each instance is heard last in one plan (null: none of it runs live), filled as the cards and panels ask (F5.1).</summary>
    /// <param name="plan">The plan.</param>
    internal sealed class PlanParts(FusePlan plan)
    {
        /// <summary>Gets the plan.</summary>
        public FusePlan Plan => plan;

        /// <summary>Gets the part heard last of each instance asked so far.</summary>
        public System.Collections.Concurrent.ConcurrentDictionary<string, string?> Output { get; } = new(StringComparer.Ordinal);
    }

    /// <summary>
    /// The meter of a block in a set of meters (the one lookup of <see cref="Meter"/>): its own, or for a component instance the one of its part that is heard last in the
    /// plan and its branches, asked once per plan (F5.1).
    /// </summary>
    /// <param name="meters">The meters of the tree that plays.</param>
    /// <param name="parts">The parts of the plan that plays, or null when none plays.</param>
    /// <param name="block">The block or instance as written.</param>
    /// <returns>The meter, or null.</returns>
    internal static BlockMeter? MeterIn(IReadOnlyDictionary<string, BlockMeter> meters, PlanParts? parts, string block)
    {
        if (meters.TryGetValue(block, out BlockMeter? m)) return m;
        if (parts is null) return null;
        if (!parts.Output.TryGetValue(block, out string? part)) parts.Output.TryAdd(block, part = ComponentParts.Output(parts.Plan, block));   // an instance
        return part is not null && meters.TryGetValue(part, out BlockMeter? partMeter) ? partMeter : null;
    }

    // the preview of a component instance's control: the instance line with the drafts is expanded once, and every live part whose values changed gets a
    // new twin; false when no part of it runs live, or a part would appear or go (the edit then remakes the tree)
    // A drag moves the control many times a second and expanding a big song takes a large part of a second: the expansion runs off the UI thread, one at a
    // time and at most 24 times a second, always with the newest values; the parts are replaced on the UI thread, for the chain and the text it was made from.
    private bool PreviewInstance(IFuseProject current, FuseChainVoice v, string instance, IReadOnlyList<(string Name, string Value)> values)
    {
        if (plan is not { } p || timing is null) return false;
        string[] parts = [.. p.Live.Where(name => ComponentParts.InstanceOf(name) == instance)];
        if (parts.Length == 0) return false;
        if (values.Count == 0) return false;
        AmpleDocument written = Written(current);
        EditResult first = Edits.SetParameter(written, instance, values[0].Name, values[0].Value);
        if (!first.Ok) return false;
        // perf review item 8: a second value needs the text read again; that runs off the UI thread with the expansion (Draft)
        instanceWanted = new InstanceDraft(current, v, p, instance, parts, text, Edits.Apply(text, first.Edits), version, [.. values.Skip(1)]);
        if (!instanceBusy) ExpandInstance();
        return true;
    }

    private sealed record InstanceDraft(
        IFuseProject Current, FuseChainVoice Voice, FusePlan Plan, string Instance, string[] Parts, string From, string Draft, long Version,
        (string Name, string Value)[] More)
    {
        // the text with every value of the drag; null when one cannot be set (not heard, as before)
        public string? Text()
        {
            string draft = Draft;
            foreach ((string name, string value) in More)
            {
                EditResult set = Edits.SetParameter(Current.Parse(draft), Instance, name, value);
                if (!set.Ok) return null;
                draft = Edits.Apply(draft, set.Edits);
            }

            return draft;
        }
    }

    private InstanceDraft? instanceWanted;   // the newest values of a dragged instance control that were not expanded yet
    private bool instanceBusy;
    private long instanceStarted;

    /// <summary>Gets or sets the shortest time between two expansions of a dragged instance control (24 a second).</summary>
    internal static TimeSpan InstanceInterval { get; set; } = TimeSpan.FromMilliseconds(42);

    // UI thread: expands the newest draft off the UI thread, then applies it and starts the next one
    private void ExpandInstance()
    {
        if (instanceWanted is not { } want) return;
        instanceWanted = null;
        instanceBusy = true;
        System.Windows.Threading.Dispatcher ui = System.Windows.Threading.Dispatcher.CurrentDispatcher;
        TimeSpan wait = InstanceInterval - System.Diagnostics.Stopwatch.GetElapsedTime(instanceStarted);
        _ = Task.Run(async () =>
        {
            if (wait > TimeSpan.Zero) await Task.Delay(wait).ConfigureAwait(false);
            return want.Text() is { } draft ? want.Current.ParseForPlay(draft) : null;
        }).ContinueWith(
            t =>
            {
                AmpleDocument? now = t.Status == TaskStatus.RanToCompletion ? t.Result : null;   // null: a value could not be set
                _ = t.Exception;   // a draft that cannot be read is not heard, as before
                ui.BeginInvoke(() =>
                {
                    instanceBusy = false;
                    if (now is not null && DraftCurrent(want.Version, version, want.From, text)) ReplaceParts(want, now);
                    ExpandInstance();
                });
            },
            TaskScheduler.Default);
        instanceStarted = System.Diagnostics.Stopwatch.GetTimestamp();
    }

    // UI thread: every live part of the instance whose values changed gets a new twin
    private bool ReplaceParts(InstanceDraft want, AmpleDocument now)
    {
        (IFuseProject current, FuseChainVoice v, FusePlan p, string[] parts) = (want.Current, want.Voice, want.Plan, want.Parts);
        if (timing is null || !ReferenceEquals(voice, v) || !ReferenceEquals(plan, p)) return false;
        AmpleDocument was = Heard(current);
        bool any = false;
        foreach (string part in parts)
        {
            if (now.Blocks.FirstOrDefault(b => b.Name == part) is not { } node || was.Blocks.FirstOrDefault(b => b.Name == part) is not { } old) return any;
            if (Fingerprint(node) == Fingerprint(old)) continue;
            IStreamingEffect? effect = MakeEffect(current.Spec, node, FuseParameters.Of(node, current.Spec, songVersion: AmpleVersions.Of(now)), v.Input.SampleRate, v.Channels,
                monoIn.GetValueOrDefault(part), FusePlan.From(timing, node, now, current.Spec, current.ProjectRoot),
                p.Keys?.ContainsKey(part) == true, p, analyses, Modes.Of(node, now), current.ProjectRoot);
            any |= effect is not null && v.Retune(part, effect);   // P1b: a twin that can take the values keeps what rings, else it fades in
        }

        return any;
    }

    /// <summary>Hears several values of a live block at once (static entry for panels, F4).</summary>
    /// <param name="block">The block.</param>
    /// <param name="values">The parameters and their values.</param>
    /// <returns>False when the block does not run live.</returns>
    public static bool PreviewMany(string block, IReadOnlyList<(string Name, string Value)> values)
    {
        foreach ((string name, string value) in values ?? [])
        {
            CurveTurns.Heard(block, name, value);
            KnobTape.Heard(block, name, value);
        }

        return Shared?.PreviewValues(block, values!) ?? false;
    }

    /// <summary>The true reduction of a live compressor or duck, in dB (static entry for panels, F4), or null.</summary>
    /// <param name="block">The block.</param>
    /// <returns>The reduction.</returns>
    public static double? Reduction(string block) => Meter(block)?.ReductionDb;

    /// <summary>The live spectrum of a live block (static entry for panels, F4): bands in dB from 20 Hz to 20 kHz, or null.</summary>
    /// <param name="block">The block.</param>
    /// <returns>The bands.</returns>
    public static IReadOnlyList<double>? Spectrum(string block) => Meter(block) is { Rate: > 0 } m ? LiveSpectrum.Bands(m.Recent(), m.Rate) : null;

    /// <summary>Stops the chain (static entry).</summary>
    public static void StopShared() => Shared?.Stop();

    /// <summary>Starts the live chain of a block: builds its source when needed, then plays it through the live blocks.</summary>
    /// <param name="song">The song.</param>
    /// <param name="block">The block.</param>
    /// <returns>The task.</returns>
    public Task ListenAsync(SongDocument song, string block)
    {
        diagnostics.Clear();   // W12: a new start says everything again
        FuseSettings.Current.SlowTakes.Clear();   // a new start tries every block live again
        hotOnly = false;   // listening to one block: its chain runs live as far as it can
        EndPulse();
        return ListenAsync(song, block, null);
    }

    /// <summary>Starts the live chain of a block at a take frame (W13 seek, W35 the tree changed while it played).</summary>
    /// <param name="song">The song.</param>
    /// <param name="block">The block.</param>
    /// <param name="startFrame">The take frame to start at.</param>
    /// <returns>The task.</returns>
    public Task ListenAsync(SongDocument song, string block, long startFrame) => ListenAsync(song, block, null, startFrame, seek: true);

    // knobs turned while a chain is being made (after a jump it takes seconds): the last value of each is kept and given to the new chain
    private readonly Dictionary<(string Block, string Parameter), string> turnedMeanwhile = [];
    private int listening;


    private void GiveTurnedMeanwhile()
    {
        if (turnedMeanwhile.Count == 0) return;
        var kept = turnedMeanwhile.GroupBy(k => k.Key.Block, k => (k.Key.Parameter, k.Value)).Select(g => (Block: g.Key, Values: g.ToList())).ToList();
        turnedMeanwhile.Clear();
        foreach ((string name, List<(string, string)> turned) in kept) PreviewValues(name, turned);
    }

    /// <summary>The block a key take comes from and every block before it (through the links of the song), for <see cref="InstrumentInput.KeyReads"/>.</summary>
    /// <param name="doc">The song.</param>
    /// <param name="block">The key's block.</param>
    /// <returns>The names.</returns>
    internal static HashSet<string> KeyReadsOf(AmpleDocument doc, string block)
    {
        HashSet<string> seen = new(StringComparer.Ordinal);
        Stack<string> next = new([block]);
        while (next.Count > 0)
        {
            string name = next.Pop();
            if (!seen.Add(name) || doc.Blocks.FirstOrDefault(b => b.Name == name) is not { } node) continue;
            foreach (FromLine from in node.Froms) next.Push(from.Block);
        }

        return seen;
    }

    /// <summary>Gets whether a new chain is made beside the one that plays and takes over (Z44): a remake from the start or one that is due soon. A seek never does: it jumps at once, also to 0 (the seek flag of the pause rule stands for it too).</summary>
    /// <param name="startFrame">The take frame to start at.</param>
    /// <param name="seek">Whether the listener asked for a place (the position slider, a key).</param>
    /// <param name="soon">Whether the new chain takes over as soon as it is ready.</param>
    /// <returns>True when the old chain plays on until the new one is ready.</returns>
    internal static bool HandsOver(long startFrame, bool seek, bool soon) => !seek && (startFrame == 0 || soon);

    private async Task ListenCoreAsync(SongDocument song, string block, string? limitReason, long startFrame = 0, int cut = 0, bool soon = false, bool seek = false)
    {
        if (Project() is not { } current) return;   // Pulse: the project that never renders in the caller's time (FuseChainHost.Pulse.cs)
        // Z44: while a chain plays on a grid, the new one is made beside it and takes over on one frame (the next bar line for another block, as soon as it is
        // ready for the same one made again); the old one plays until then and keeps playing when the new one cannot be made
        if (recording is not null && !ReferenceEquals(song, recordSong)) FinishRecording(songClosed: false);   // Z71: another song ends the recording first
        // a pause stays a pause until the person resumes: the same chain made again (an edit, a remake) while paused is made at the place and waits there, like a seek
        if (voice is { Playing: false } && ReferenceEquals(song, doc) && plan is { } paused && paused.Target == block) seek = true;
        // the voice goes (StopChain) while the new tree is made: the pause it had, or the one of a seek still on its way, is held here until the tree plays
        bool wasPaused = voice is { } pausedVoice ? !pausedVoice.Playing : pausedWhileMade == true;
        pausedWhileMade = seek ? wasPaused : null;
        bool overlap = voice is not null && outputVoice is QuantizedStart && StudioTransport.Running && HandsOver(startFrame, seek, soon) && ReferenceEquals(song, doc);
        bool switching = overlap && !soon;
        FuseChainVoice? oldVoice = overlap ? voice : null;
        QuantizedStart? oldOut = overlap ? outputVoice as QuantizedStart : null;
        List<Stream> oldStreams = overlap ? keyStreams : [];
        SongDocument? oldSong = overlap ? doc : null;
        AmpleDocument? was0 = lastRead?.Doc;   // the song as it plays now: the frames of its place count at its tempo
        long lap0 = voice?.LoopFrames ?? 0;
        bool onGrid = !overlap && StartOnGrid?.Invoke() == true && StudioTransport.Running;   // H3: a set plays: the song starts on its grid
        if (!overlap) StopChain(keepGrid: startFrame > 0 || onGrid);
        long mine = ++version;
        BuildsOfThisTree(current);   // beside the version, before the first wait
        string now = song.Text;
        string? came = soundWait is { Asked: true } landed ? landed.Of : null;   // what this tree is made again for
        long files = current.FilesRevision;
        Trace?.Invoke("core: start");
        AmpleDocument parsed = TakePreparsed(now) ?? await Task.Run(() => current.ParseForPlay(now));   // Z115: off the UI thread (0.3 to 0.5 s on a song of 324 blocks)
        if (mine != version) return;   // a newer listen or a stop came meanwhile
        (int deviceRate, int channels) = StudioAudioOutput.Shared.ProbeFormat();
        // W62: the tree runs at the song's rate (takes, twins, instruments and sources give Build's samples); one resampler turns it into the device's
        // rate before the output, and the device clock (the bar grid, the hand-over) stays in device frames
        int rate = ChainRate(parsed);
        if (pendingSeek is { } jumped)
        {
            pendingSeek = null;   // a jump that came while this tree was on its way: the tree starts there
            startFrame = FrameOf(jumped, rate);
            seek = true;
        }
        else if (soon && was0 is not null) startFrame = SamePlace(startFrame, was0, parsed, block, current.Spec, rate);   // the bar it was at, at another tempo too
        int device = deviceRate > 0 ? deviceRate : rate;
        // W6, W8: the plan with the budget over the whole tree, made before anything is built; a cut asked for (Z70, the guard below) on top of it
        Played asked = new(
            rate,
            StudioAudioOutput.Shared.OutputLatency.TotalMilliseconds,
            limitReason is null ? null : (cut, limitReason),
            OutFrames(rate, device),
            hotOnly ? [.. hotOrder] : null,
            pulse,
            FuseWorkers.ForStudio is not null)   // Z84: the tree renders its heavy branches on the workers
        {
            Song = true,
            Imports = pulse ? ImportsOf(current) : null,   // P8: Pulse plays an imported song live through its own plan
            ProjectRoot = WatchPlugins(current.ProjectRoot),
        };
        FuseSettings settingsNow = FuseSettings.Current;
        Trace?.Invoke("core: parsed");
        if (await Task.Run(() => PlayedPlan(parsed, current.Spec, block, asked, settingsNow)) is not { } fit)
        {
            StatusChanged?.Invoke(block + " is not in the song.");
            return;
        }

        if (mine != version) return;   // a newer listen or a stop came while the plan was made
        FusePlan made = fit.Plan;
        if (made.Why.Length == 0 && parsed.Blocks.FirstOrDefault(b => b.Name == made.Source) is { } sourceBlock
            && FuseReasons.Of(current.Spec, sourceBlock, AmpleVersions.Of(parsed)) is { Length: > 0 } reason)
        {
            made = made with { Why = reason };   // W39/W40/W68: a plugin, a generated or a speech block plays from its take on purpose
        }
        StatusChanged?.Invoke(seek ? $"Jump to {TransportLcd.FormatTime((double)startFrame / rate)}…" : $"Building {made.Source} to feed the live chain of {block}…");
        if (channels != 2 && (made.Live.Count > 0 || made.Inputs is { Count: > 0 }))
        {
            StatusChanged?.Invoke("The live chain needs a stereo output device.");
            return;
        }

        // the tree under the chain: the source's take, or a live mix of the inputs' chains (W60); the keys of keyed blocks (W52); all built before anything stops
        List<Stream> opened = [];
        IReadOnlyDictionary<string, FuseKind> before = States;
        int preparing = renderBadge.Begin();
        // W64: the sources whose take is being made say RENDER until the chain plays, but only when it takes a moment (Z80: a take from the cache is no render)
        _ = PublishPreparingLaterAsync(made, overlap, preparing);
        Dictionary<string, string> toTake = new(StringComparer.Ordinal);   // Z50: instruments planned live that play from their take after all
        TreeShare.Value = current is PulseProject ? Shares.Of(made) : null;   // PULSE2: a branch used in several places is made once
        TreeTrackers.Value = TrackersOf(song.Path);
        CutTakes cuts = CutsFor(now);
        TreeCuts.Value = cuts;
        TreeTurns turns = new();
        TurnsOfTree.Value = turns;
        BranchMeterSink branchMeters = new(this);
        BranchMeters.Value = branchMeters.Add;   // the meters of the blocks in branches (mixer and send inputs, keys), also of a branch made again later
        HeldMeters.Value = null;
        Trace?.Invoke("core: planned");
        HashSet<string>? asks = current is PulseProject ? PulseProject.BeginWaits() : null;
        CancellationToken stop = StopOf(current);
        (IFuseInput? bottom, bool mono, string message) = await BottomAsync(current, song.Path, now, parsed, made, rate, channels, opened, toTake);
        // of the sound itself: a branch has a list of its own
        string[] sought;
        lock (asks ?? (object)this) sought = asks is null ? [] : [.. asks.Order(StringComparer.Ordinal)];   // the lock of PulseProject.Wait: work that was not awaited may still add
        SoundWait? waits = sought.Length > 0 ? new(sought.ToHashSet(StringComparer.Ordinal), $"{files}|{string.Join(',', sought)}|{now}") : null;
        Trace?.Invoke("core: bottom made");
        long placedAt = 0;
        if (bottom is not null)
        {
            if (made.PlacedBar < 1 || bottom is MixSource) bottom = await WithTailAsync(current, song.Path, now, parsed, made, rate, bottom);
            placedAt = Placed(current, parsed, made, rate, ref bottom);
        }

        if (bottom is not null && stop.IsCancellationRequested)
        {
            bottom.RetireAll();   // without the length of its tail
            (bottom, message) = (null, Ended);
        }

        if (bottom is not null) bottom = PlayedAhead(bottom, mono, made.Source);

        Dictionary<string, FuseChainVoice> keyVoices = new(StringComparer.Ordinal);
        foreach ((string keyed, FusePlan keyPlan) in bottom is null ? new Dictionary<string, FusePlan>() : made.Keys ?? new Dictionary<string, FusePlan>())
        {
            if (await SubVoiceAsync(current, song.Path, now, parsed, keyPlan, rate, channels, opened, toTake) is not { } keyVoice)
            {
                message = $"The key of {keyed} could not be built: Listen again or build it.";
                bottom = null;
                break;
            }

            keyVoices[keyed] = keyVoice;
        }

        // W30: a live normalize gets its one gain from the take of its input, measured once here (off the audio thread)
        Dictionary<string, NormalizeAnalysis>? measured = bottom is null ? null : await AnalysesAsync(current, song.Path, now, parsed, made);
        Trace?.Invoke("core: analyses");
        if (bottom is not null && measured is null)
        {
            message = "The input of a normalize or a denoise could not be measured: Listen again or build it.";
            bottom.RetireAll();
            bottom = null;
        }

        renderBadge.End();   // prepared: a RENDER that was waiting to show is not shown any more
        if (bottom is null || mine != version || !ReferenceEquals(Project(), current))
        {
            bottom?.RetireAll();
            foreach (FuseChainVoice k in keyVoices.Values) k.RetireAll();
            foreach (Stream o in opened) o.Dispose();
            if (mine == version)
            {
                Publish(overlap ? before : new Dictionary<string, FuseKind>());   // the chain that plays on keeps its states; nothing plays: no states
                StatusChanged?.Invoke("Not live: " + message);
            }

            return;
        }

        handingOver = overlap;   // the other playback stops, the chain that is handed over does not
        try
        {
            stopOthers();
        }
        finally
        {
            handingOver = false;
        }

        branchMeters.Open();   // the meters of the old tree go, the branches of this one come in
        monoIn.Clear();
        timing = FusePlan.TimingOf(parsed, rate);
        List<(string, IStreamingEffect, BlockMeter)> stages = [];
        Dictionary<string, FuseChainVoice.Maker> makers = new(StringComparer.Ordinal);
        foreach (string live in made.Live)
        {
            BlockNode node = parsed.Blocks.First(b => b.Name == live);
            monoIn[live] = mono;
            StreamTiming own = FusePlan.From(timing, node, parsed, current.Spec, current.ProjectRoot);
            Func<string, string> blockValues = FuseParameters.Of(node, current.Spec, songVersion: AmpleVersions.Of(parsed));   // a distortion's oversample by its block's version
            if (MakeEffect(current.Spec, node, blockValues, rate, channels, mono, own, keyVoices.ContainsKey(live), made, measured!, Modes.Of(node, parsed), current.ProjectRoot) is not { } effect)
            {
                // Z70: no twin for a block the plan wanted live: it and the blocks before it play from their take, never a stage without an effect
                bottom.RetireAll();
                foreach (FuseChainVoice k in keyVoices.Values) k.RetireAll();
                foreach (Stream o in opened) o.Dispose();
                // counted on the plan before any cut, as the cut is made again on that plan
                int index = (asked.Cut?.Count ?? 0) + made.Live.ToList().IndexOf(live) + 1;
                await ListenAsync(song, block, $"{live} has no live twin with these values: it and the blocks before it play from their take.", startFrame, index, soon, seek);
                return;
            }

            makers[live] = MakerOf(current.Spec, rate, channels, mono, own, keyVoices.ContainsKey(live), made, measured!, current.ProjectRoot);
            // Z87: a splitter narrows; Z94: the channel mode; a delay 2.0 widens
            mono = StreamingEffects.MonoAfter(node.Type, blockValues, made.OutputOf(live), mono, Modes.Of(node, parsed), made.SectionsOf(live));
            BlockMeter meter = new();
            branchMeters.Add(live, meter);
            values[live] = Fingerprint(node);
            stages.Add((live, effect, meter));
        }

        foreach ((string lane, BlockMeter meter) in LanesOf(bottom)) branchMeters.Add(lane, meter);

        int[] latencies = [.. stages.Select(s => s.Item2.LatencyFrames)];
        long branches = 0;   // W6: the slowest branch under the chain (a mixer or send input, a key) as it was built
        IReadOnlyList<FuseChainVoice> under = (bottom as IBranched)?.Voices ?? [];
        foreach (FuseChainVoice b in under.Concat(keyVoices.Values))
        {
            if (FuseWorkers.ForStudio is not null && FuseBranch.Heavy(b)) continue;   // Z84: a ring on a worker; its look-ahead is warm-up time only
            branches = Math.Max(branches, b.TreeLatencyFrames);
        }

        if (limitReason is null
            && OverBudget(made, latencies, rate, MaxMsLeft(asked), StudioAudioOutput.Shared.OutputLatency, branches) is { } restart)
        {
            // a guard: the plan was fitted before building, so this is only reached when a built twin has more look-ahead than planned;
            // W8: the blocks nearest the source play from their take until the look-ahead of the rest fits the limit (made again with that cut)
            bottom.RetireAll();
            foreach (FuseChainVoice k in keyVoices.Values) k.RetireAll();
            foreach (Stream o in opened) o.Dispose();
            await ListenAsync(song, block, restart.Reason, startFrame, restart.Cut, soon, seek);   // a rebuild that restarts over the budget still hands over (Z44)
            return;
        }

        FuseChainVoice made2 = new(bottom, stages, keys: keyVoices, workers: FuseWorkers.ForStudio)
        {
            Turns = turns,
            WarmUpFrames = WarmUpOf(current, parsed, made, rate),
            SourceBlock = made.Source,   // as every branch has: a knob and new notes find the instrument at the bottom by it
            PlacedAt = placedAt,
            Echoes = TimeLength.Echoes(current.Spec, current.ProjectRoot, parsed, made, rate, last: made.PlacedBar > 0),
        };
        foreach ((string name, FuseChainVoice.Maker make) in makers) made2.Makers[name] = make;
        foreach (string below in made.AllLive())
        {
            if (parsed.Blocks.FirstOrDefault(b => b.Name == below) is { } node) values[below] = Fingerprint(node);
        }

        IReadOnlyList<FuseBranch> madeRings = made2.Branches();
        FuseBranch.MarkHot(madeRings, hotOnly ? hotOrder : null);   // Z106: the branch of what is being edited gets the short ring
        if (madeRings.Count > 0) Publish(FillingStates(States, madeRings));   // Z106: the short delay while the rings fill says RENDER
        made2.SetOutputRate(device);   // W62: the one resampler, after the last block
        SongClock? bars = parsed.Blocks.FirstOrDefault(b => b.Name == block) is { } played1 ? FusePlan.From(timing!, played1, parsed, current.Spec).Song : null;
        long barFrames = ToDevice(bars?.BarFrames(1) ?? timing!.SamplesPerBar, rate, device);
        QuantizedStart heard = new(made2, QuantizedStart.Now, channels) { IsSong = true };
        long handover = 0, comesInAt = 0;
        int joinFrames = 0;
        bool newGrid = overlap && (pausedFrames > 0 || (was0 is not null && TempoChanged(was0, parsed)));   // the bar lines lie elsewhere from the hand-over on
        if (overlap)
        {
            // the place it comes in at: the next bar line (another block) or a moment from now (the same one made again); warmed up there off the audio thread
            // (Z59), and a later place when the warm-up took longer than the margin
            long line = 0;
            for (int tries = 0; tries < 3; tries++)
            {
                long now2 = StudioAudioOutput.Shared.FramesPlayed + (device / 10);
                line = switching ? StudioTransport.NextBarLine(now2) : now2;
                long place = ToChain(Math.Max(0, StudioTransport.TakeFrameAt(line) - pausedFrames), rate, device);   // the grid counts device frames, the chain song frames
                if (newGrid && was0 is not null) place = SamePlace(lap0 > 0 ? place % lap0 : place, was0, parsed, block, current.Spec, rate);
                comesInAt = place;
                // the takes get less than the margin, and on a next try nothing more: a hand-over in time goes before a first buffer that is not silent, and a late take catches up
                int takes = tries == 0 ? 40 : 0;
                if (!await Task.Run(() => made2.Prime(place, takesMs: takes))) Log("warning", "Fuse: the warm-up did not get its frames in time.", null);
                if (StudioAudioOutput.Shared.FramesPlayed < line - (device / 100)) break;
            }

            if (mine != version || !ReferenceEquals(Project(), current))
            {
                made2.RetireAll();
                foreach (Stream o in opened) o.Dispose();
                return;   // a newer request: the old chain plays on until that one takes over
            }

            // the same chain made again goes over in 10 ms (it may differ: a value, an echo that did not warm up as far back); another block begins full on its bar line
            joinFrames = switching ? 0 : device / 100;
            heard = new QuantizedStart(made2, line, channels) { IsSong = true, FadeInFrames = joinFrames };
            handover = line;
        }
        else
        {
            // before it plays (the audio thread has not seen it yet): to the place, warmed up there off the audio thread (W66)
            // Z106: also at the start of the song when the tree has rings: the seek drops what they rendered while the tree was made (a hot ring is short
            // from here on) and they are full before the first buffer. And when it reads ahead, else the first buffer makes all of that
            Trace?.Invoke("core: prime");
            if ((startFrame > 0 || madeRings.Count > 0 || made2.TreeLatencyFrames > made2.OutputLatencyFrames) && !await Task.Run(() => made2.Prime(startFrame)))
            {
                Log("warning", "Fuse: the warm-up did not get its frames in time; the rest is made while it starts.", null);
            }
            if (mine != version || !ReferenceEquals(Project(), current))
            {
                made2.RetireAll();
                foreach (Stream o in opened) o.Dispose();
                return;
            }

            long at = OnGridStart(onGrid, StudioTransport.NextBarLine, StudioAudioOutput.Shared.FramesPlayed, device);
            if (at != QuantizedStart.Now) heard = new QuantizedStart(made2, at, channels) { IsSong = true };   // H3: from the set's next bar line
            long origin = at == QuantizedStart.Now ? StudioAudioOutput.Shared.FramesPlayed : at;
            // bar 1 of the take on the mix clock, and where the next bar line lies in a song whose bars differ
            StudioTransport.Start(origin - ToDevice(startFrame, rate, device), barFrames, bars is null ? null : at2 => NextLine(bars, at2, rate, device));
            pausedFrames = 0;
            pausedAt = -1;
            if (seek && pausedWhileMade == true)
            {
                made2.Playing = false;   // a seek while paused stays paused: the tree is made and warmed up at the place, and waits there
                pausedAt = origin;
            }
            seekTarget = null;   // the clock runs from the new place now
        }

        Trace?.Invoke("core: add to device");
        bool added = await StudioAudioOutput.Shared.AddAsync(heard);   // a closed device opens off the UI thread
        Trace?.Invoke("core: added");
        if (added && mine != version)
        {
            StudioAudioOutput.Shared.Remove(heard);   // stopped or another chain asked while the device opened
            made2.RetireAll();
            foreach (Stream o in opened) o.Dispose();
            return;
        }

        if (!added)
        {
            made2.RetireAll();
            foreach (Stream o in opened) o.Dispose();
            Publish(overlap ? before : new Dictionary<string, FuseKind>());
            StatusChanged?.Invoke(overlap ? "The new chain could not be added; the old one plays on." : "No sound device could be opened.");
            return;
        }

        if (overlap && oldOut is not null && oldVoice is not null)
        {
            oldOut.StopAt(handover, joinFrames);   // the old chain ends on the very frame the new one begins, or goes down while that one rises
            if (newGrid)
            {
                StudioTransport.Start(handover - ToDevice(comesInAt, rate, device), barFrames, bars is null ? null : at2 => NextLine(bars, at2, rate, device));
                pausedFrames = 0;
            }

            if (oldSong is not null) oldSong.TextChanged -= TextChanged;
            Retiring old = new(oldOut, oldVoice, oldStreams);
            lock (retiring) retiring.Add(old);   // Z66: still the host's until it ended: a Stop before the frame ends it at once
            long waitMs = Math.Max(0, (handover - StudioAudioOutput.Shared.FramesPlayed) * 1000 / Math.Max(1, device)) + 300;
            _ = Task.Delay((int)Math.Min(waitMs, 60_000)).ContinueWith(_ => RetireOld(old), TaskScheduler.Default);
        }

        if (recording is not null && recordTiming is { } was
            && (!was.SameBars(timing) || made2.LoopFrames != recordLoop))
        {
            FinishRecording(songClosed: false);   // Z71: another tempo, meter or loop length ends the recording first (its notes keep their beats)
        }

        if (seek && pausedWhileMade is { } wanted && made2.Playing == wanted) SetPlaying(made2, !wanted);   // a pause or a play on that came while it was made wins
        pausedWhileMade = null;
        voice = made2;
        made2.AskLap();   // Play: the places at the start of a loop that starts late are asked before the first lap gets there
        outputVoice = heard;
        soundWait = waits;
        soundCame = came ?? (overlap ? soundCame : null);
        SoundLanded();   // it may have come while the tree was made
        if (loadTimer is null)
        {
            loadTimer = new System.Windows.Threading.DispatcherTimer { Interval = TimeSpan.FromSeconds(1) };
            loadTimer.Tick += (_, _) => WatchLoad();
        }

        loadTimer.Start();
        doc = song;
        plan = made;
        CutsLand(cuts);
        played = asked;
        analyses = measured!;
        stale.Clear();
        KnowInstruments(made2, parsed);   // plan/pulse-live P2: the instruments that play live take their knobs while they play
        upstream = UpstreamPrint(parsed, made, liveInstruments);
        printsAtListen = Prints(parsed);
        fellBack = toTake;
        rings = madeRings;
        PublishStates(made, parsed);
        double deviceMs = StudioAudioOutput.Shared.OutputLatency.TotalMilliseconds;
        string lookAhead = FuseDiagnostics.LookAheadLine(made2.TreeLatencyFrames * 1000.0 / rate, FuseSettings.Current.LimitMs(asked.Song), deviceMs);
        Log("info", $"Fuse: {block} - {made2.TreeLatencyFrames} frames of look-ahead over the whole tree. {lookAhead}", null);
        if (fit.DeviceOver is { } alone) Log("warning", $"Fuse: {alone}; every block with a look-ahead plays from its take.", null, "device", alone);
        foreach (string stepped in fit.Reasons) Log("warning", stepped, null);   // W8: what the budget changed, once per change
        HashSet<string> near = [.. made.AllApproximate()];
        foreach (string live in made.Live)
        {
            if (near.Contains(live)) Log("warning", $"{live}: an approximation (W11): close to the build, not equal to it", live);
            else if (analyses.ContainsKey(live)) Log("info", $"{live}: realtime, with what it needs measured on the take of its input", live);
            else Log("info", $"{live}: realtime", live);
        }

        if (made2.OutputLatencyFrames > 0)
        {
            // W62: the twins stay exact; only the last step (the resampler) is not the build's arithmetic
            string rates = $"The device plays at {device} Hz and the song renders at {rate} Hz";
            Log("info", $"{rates}: the tree runs at the song's rate and one resampler before the output converts it ({made2.OutputLatencyFrames} frames).", null);
        }

        if (made2.WarmUpFrames > 0) Log("info", $"A seek warms the chain up from {made2.WarmUpFrames * 1000L / rate} ms before the place (W66).", null);
        if (made.Why.Length > 0) Log("warning", made.Why, null);
        // Z50: a twin that could not be made; a block whose notes the pass still makes is no warning (it was 36 warnings at every cold start)
        foreach ((string taken, string why) in toTake) Log(why.EndsWith(UntilThePass, StringComparison.Ordinal) ? "info" : "warning", why, taken);
        foreach (string old in current.StaleBlocks) Log("warning", $"{old}: the project cannot be reached, so it plays the take made before (W41).", old);
        text = now;
        lastRead = (now, parsed);
        keyStreams = opened;
        song.TextChanged += TextChanged;
        if (song.Text != now) TextChanged();   // changed while the tree was made: it is read again
        string liveText = made.Live.Count == 0 ? "nothing runs live" : string.Join(", ", made.Live) + " live";
        string from = made.Cut is not null ? $"its own bars of {made.Source}"
            : made.Timed is not null ? $"{made.Source}, which plays the sound under it in another order"
            : made.Inputs is { Count: > 0 } mixed ? $"a live mix of {made.Source} ({mixed.Count} inputs)"
            : liveInstruments.Contains(made.Source) ? $"{made.Source} itself, live" : "the take of " + made.Source;
        string withKey = made.Keys is { Count: > 0 } keyPlans ? $" ({string.Join(", ", keyPlans.Keys)} with a live key)" : string.Empty;
        string fell = string.Join(' ', toTake.Values);
        StatusChanged?.Invoke($"Fuse: {block} plays from {from}, {liveText}{withKey}. {lookAhead} {made.Why} {fell}".Trim());
        if (pendingSeek is { } later)
        {
            pendingSeek = null;   // a jump that came after this tree passed its start: it plays now, so the jump goes on from here
            SeekSeconds(later);
        }
    }

    /// <summary>
    /// The restart of a chain whose look-ahead is over the limit (W8, Z38): how many live blocks from the bottom play from their take, and why; null when it
    /// fits. The device's own buffer is part of what is heard late, so it comes off the limit before the effects' look-ahead is counted (Z37). The chain is
    /// then made again with <see cref="FuseSettings.Cut(FusePlan, int, string)"/>.
    /// </summary>
    /// <param name="made">The plan.</param>
    /// <param name="latencies">The look-ahead of each live block of the plan, from the source towards the target, in frames.</param>
    /// <param name="rate">The device rate.</param>
    /// <param name="maxMs">The limit of the Fuse settings.</param>
    /// <param name="outputLatency">The device's own buffer.</param>
    /// <param name="branchFrames">
    /// The look-ahead of the slowest branch under the chain (W6: a mixer or send input, a key), in frames; it counts with the chain's own, and cutting every
    /// block of the chain also drops the branches (the target's take plays).
    /// </param>
    /// <returns>The cut and the reason, or null.</returns>
    /// <remarks>
    /// Since R3 the budget is planned before building (<see cref="PlayedPlan"/>, <see cref="FuseBudget.Fit"/>); this stays as the guard for a built twin
    /// with more look-ahead than planned.
    /// </remarks>
    internal static (int Cut, string Reason)? OverBudget(
        FusePlan made, IReadOnlyList<int> latencies, int rate, double maxMs, TimeSpan outputLatency, long branchFrames = 0)
    {
        double budgetMs = Math.Max(0, maxMs - outputLatency.TotalMilliseconds);
        long branch = Math.Max(0, branchFrames);
        int total = (int)Math.Min(int.MaxValue, latencies.Sum(l => (long)l) + branch);
        if (FuseSettings.LimitReason(total, rate, budgetMs) is not { } slow) return null;
        double left = rate > 0 ? budgetMs - (branch * 1000.0 / rate) : budgetMs;
        int over = left < 0 ? latencies.Count : FuseSettings.Cut(latencies, rate, left);
        if (over == 0) return null;
        string lowest = over >= made.Live.Count ? made.Target : made.Live[over - 1];
        return (over, $"{lowest} and the blocks before it play from their take: {slow}.");
    }

    /// <summary>
    /// The plan of a target as Fuse plays it (W4, W6, W8, R3): <see cref="FusePlan.For"/>, then the look-ahead budget over the whole tree, with the device's
    /// own buffer off the limit first (Z37), then a cut that was asked for (Z70, the guard). ListenAsync and an edit both use it, so the plan that plays
    /// and the plan an edit is compared with are the same plan.
    /// </summary>
    /// <param name="parsed">The song.</param>
    /// <param name="spec">The templates.</param>
    /// <param name="block">The target.</param>
    /// <param name="how">The rate, the device latency and the cut.</param>
    /// <param name="settings">The Fuse settings (the limit and the policy).</param>
    /// <returns>The fit; null when the block is not in the song.</returns>
    internal static FuseFit? PlayedPlan(AmpleDocument parsed, SpecData spec, string block, Played how, FuseSettings settings)
    {
        ArgumentNullException.ThrowIfNull(settings);
        FusePolicy policy = how.Hot is null ? settings.Policy : settings.Policy with { Hot = how.Hot };
        if (how.Pulse) policy = policy with { Pulse = true, Imports = how.Imports };   // Pulse: the windowed approximations too, and imported songs live (P8)
        if (how.ProjectRoot is { } root) policy = policy with { ProjectRoot = root };   // a plugin effect is a program of the project's machine: its twin needs the folder
        if (FusePlan.For(parsed, spec, block, rate: how.Rate, policy: policy) is not { } made) return null;
        (long limit, string? deviceOver) = FuseBudget.Limit(settings.LimitMs(how.Song), how.DeviceMs, how.Rate);
        limit = Math.Max(0, limit - how.OutFrames);   // W62: the resampler before the output reads ahead too
        // Z84: branches rendered ahead on the workers do not count against the limit
        FuseFit fit = FuseBudget.Fit(made, (p, b) => FuseBudget.Strategies(parsed, spec, p, b, how.Rate, policy), limit, how.Rate, deviceOver, how.Workers);
        FusePlan plan = how.Cut is { } c ? FuseSettings.Cut(fit.Plan, c.Count, c.Reason) : fit.Plan;
        // what goes to the master without a mixer is placed there as an input of a mixer is (BuildEngine.PlacedAt). Not when the master plays
        // its own take (Fuse with nothing changed): that take is the whole song, and placing it moved the block a second time (bar 3 became bar 5)
        if (plan.Source != block && parsed.Blocks.FirstOrDefault(b => b.Name == block) is { Type: "master" } master
            && master.Froms.FirstOrDefault(f => !f.Disabled) is { } into)
        {
            plan = plan.At(Ample.Engine.Engine.BuildEngine.PlacedAt(parsed, spec, master, into));
        }

        return fit with { Plan = plan };
    }

    /// <summary>
    /// What an edit of the text does to the chain that plays (W35, R3): null when the live blocks take their new values at once, else why the tree is made
    /// again. The new plan is made the way the playing one was (<see cref="PlayedPlan"/>, with its rate, device latency and cut).
    /// </summary>
    /// <param name="parsed">The edited song.</param>
    /// <param name="spec">The templates.</param>
    /// <param name="was">The plan that plays.</param>
    /// <param name="upstream">The print of what feeds the chain that plays.</param>
    /// <param name="how">How the plan that plays was made.</param>
    /// <param name="settings">The Fuse settings.</param>
    /// <param name="liveInstruments">The instruments that play live in the tree (their values are taken while they play, plan/pulse-live P2), or null for none.</param>
    /// <returns>The new plan and the reason to make the tree again (null: a live change).</returns>
    internal static (FusePlan? Next, string? Remake) EditOf(
        AmpleDocument parsed, SpecData spec, FusePlan was, string upstream, Played how, FuseSettings settings, IReadOnlySet<string>? liveInstruments = null)
    {
        ArgumentNullException.ThrowIfNull(was);
        FusePlan? next = PlayedPlan(parsed, spec, was.Target, how, settings)?.Plan;
        if (next is null || !FuseBudget.SameShape(next, was)) return (next, "the chain changed shape");
        return UpstreamPrint(parsed, next, liveInstruments) != upstream ? (next, "a block under the chain changed") : (next, null);
    }

    /// <summary>The print of what feeds a chain and does not run live in it (W35), for a test of <see cref="EditOf"/>.</summary>
    /// <param name="parsed">The song.</param>
    /// <param name="made">The plan.</param>
    /// <param name="liveInstruments">The instruments that play live (only their links are in the print), or null.</param>
    /// <returns>The print.</returns>
    internal static string UpstreamOf(AmpleDocument parsed, FusePlan made, IReadOnlySet<string>? liveInstruments = null) => UpstreamPrint(parsed, made, liveInstruments);

    /// <summary>How the plan that plays was made (R3): the rate of the tree, the device's own latency, a cut that was asked for, the resampler's look-ahead.</summary>
    /// <param name="Rate">The rate the tree runs at: the song's (W62).</param>
    /// <param name="DeviceMs">The device's own latency.</param>
    /// <param name="Cut">How many live blocks from the bottom play from their take, and why (Z70, the guard), or null.</param>
    /// <param name="OutFrames">The look-ahead of the resampler before the output (W62), in frames of <paramref name="Rate"/>; 0 at the song's rate.</param>
    /// <param name="Hot">The hot set when Fuse plays the song (W63): only the path to these runs live; null when everything may.</param>
    /// <param name="Pulse">Whether the tree is played in Pulse (its approximations of whole-input blocks, its takes from the cache or the background).</param>
    /// <param name="Workers">Whether the tree renders its heavy branches on the workers: their look-ahead is then off the limit (Z84).</param>
    internal readonly record struct Played(
        int Rate, double DeviceMs, (int Count, string Reason)? Cut = null, int OutFrames = 0, IReadOnlyCollection<string>? Hot = null, bool Pulse = false,
        bool Workers = false)
    {
        /// <summary>Gets how an import-amplet block finds the song it plays live (P8, Pulse); null: its take plays.</summary>
        public FusePolicy.ImportResolver? Imports { get; init; }

        /// <summary>Gets a value indicating whether the tree plays a written song: its look-ahead has a wider limit than what is played live (<see cref="FuseSettings.LimitMs"/>).</summary>
        public bool Song { get; init; }

        /// <summary>Gets the project folder; null makes the plan without one (a plugin effect then plays its take).</summary>
        public string? ProjectRoot { get; init; }
    }

    /// <summary>How an import-amplet block of a song finds the song it plays live (P8): read and parsed for play as the build reads it, no build.</summary>
    /// <param name="current">The project.</param>
    /// <returns>The resolver.</returns>
    internal static FusePolicy.ImportResolver ImportsOf(IFuseProject current) =>
        (BlockNode node, AmpleDocument importing, out string why) => Ample.Engine.Engine.ImportAmpletRecipes.ForPlay(
            current.ProjectRoot, current.Spec, node, importing.Project?.Tempo, current.ParseForPlay, out why, importing.Project?.Timeline);

    /// <summary>
    /// The input of a chain with the tail of its target (Z99): the take as it is when the target's take is not longer, else the take with silence after it
    /// up to the target's length, so the live blocks ring out as the build does.
    /// </summary>
    /// <param name="take">The source's take.</param>
    /// <param name="targetFrames">The length of the target's take, in frames of the tree.</param>
    /// <returns>The input.</returns>
    internal static IFuseInput Tailed(TakeInput take, long targetFrames)
    {
        ArgumentNullException.ThrowIfNull(take);
        long own = take.FirstTake?.LengthFrames ?? 0;
        return own > 0 && targetFrames > own ? new TailedInput(take, own, targetFrames) : take;
    }

    // Z99: the bottom of a chain whose target rings on past its input (a reverb or a delay, the master with its tail) gets silence after it up to the length of the target's take
    private static async Task<IFuseInput> WithTailAsync(IFuseProject current, string path, string text, AmpleDocument parsed, FusePlan plan, int rate, IFuseInput bottom)
    {
        if (bottom is not (TakeInput or InstrumentInput or MixSource or TimeSource) || (plan.Live.Count == 0 && !(bottom is MixSource && plan.Source == plan.Target))) return bottom;
        // Pulse goes round with the song: an echo rings on into the next lap
        int version = AmpleVersions.Of(parsed);
        if (current is PulseProject && parsed.Blocks.Any(b => plan.Live.Contains(b.Name) && EchoRing.Rings(b, parsed.Blocks, version))) return bottom;
        if (await TargetFramesAsync(current, path, text, parsed, plan.Target, rate) is not { } frames) return bottom;
        if (bottom is TakeInput take) return Tailed(take, frames);
        if (bottom is InstrumentInput played) return played.Instrument.LengthFrames is var own and > 0 && frames > own ? new PlacedInput(played, 0, own, frames) { RingsTo = frames } : played;
        if (bottom is TimeSource turned) return frames > turned.TotalFrames ? new PlacedInput(turned, 0, turned.TotalFrames, frames) { RingsTo = frames } : turned;
        ((MixSource)bottom).RingOn(frames);
        return bottom;
    }

    // Z99: the length of the target's own take when it is built already (the cache), in frames of the tree; null when it is not there. The master with
    // its tail (tail on): where the build cuts its take (TailCut), not the block's own take, which runs over every tail bar
    private static async Task<long?> TargetFramesAsync(IFuseProject current, string path, string text, AmpleDocument parsed, string block, int rate)
    {
        if (await LookAsync(current, path, text, block) is not { } sound) return null;
        try
        {
            await using Stream stream = await Task.Run(() => current.OpenBlockSound(sound, CancellationToken.None));
            using NAudio.Wave.WaveFileReader reader = new(new StreamView(stream));
            long frames = reader.SampleCount;
            int fileRate = reader.WaveFormat.SampleRate;
            if (fileRate <= 0) return null;
            if (Ample.Engine.Segments.PulseSession.TailMaster(AmpleVersions.ForBuild(parsed)) == block)
            {
                StreamTiming timing = FusePlan.TimingOf(parsed, fileRate);
                // in a song whose bars differ the tail bars have the length of the last ones
                long tail = timing.Song is { } song ? frames - (song.BarStart(SongBars(parsed) + 1) * fileRate / timing.SongRate) : TailFrames(fileRate, timing.SamplesPerBar);
                frames = await Task.Run(() => TailCutAt(reader, frames, tail));
            }

            return frames * rate / fileRate;
        }
        catch (Exception ex) when (ex is IOException or InvalidDataException or FormatException or UnauthorizedAccessException)
        {
            return null;   // no length to go by: the chain plays without the tail, as before
        }
    }

    /// <summary>
    /// Where the build cuts the take of the master with its tail (BuildEngine.TailCutAsync): the take is made over the song and
    /// <see cref="Ample.Audio.Engine.MasterTail.Bars"/> more bars, and cut where it stays quiet after the song (<see cref="Ample.Audio.Engine.MasterTail.End"/>).
    /// </summary>
    /// <param name="reader">The master's own take (16-bit).</param>
    /// <param name="frames">Its frames.</param>
    /// <param name="samplesPerBar">The samples of one bar at its rate.</param>
    /// <returns>The frames of the cut take; the take's own length when it has no tail bars or is not 16-bit.</returns>
    internal static long TailCut(NAudio.Wave.WaveFileReader reader, long frames, int samplesPerBar)
    {
        ArgumentNullException.ThrowIfNull(reader);
        return TailCutAt(reader, frames, TailFrames(reader.WaveFormat.SampleRate, samplesPerBar));
    }

    // the frames of the tail bars of a take whose bars have one length
    private static long TailFrames(int rate, int samplesPerBar) => (long)Ample.Audio.Engine.MasterTail.Bars(rate, samplesPerBar) * samplesPerBar;

    // the first bar line at or after a frame of the output, in a take whose bars differ (device frames in and out)
    private static long NextLine(SongClock bars, long at, int rate, int device)
    {
        long line = bars.BarStart(bars.BarAt(ToChain(at, rate, device)));
        for (int bar = bars.BarAt(ToChain(at, rate, device)); ToDevice(line, rate, device) < at; line = bars.BarStart(bar)) bar++;
        return ToDevice(line, rate, device);
    }

    private static long TailCutAt(NAudio.Wave.WaveFileReader reader, long frames, long tail)
    {
        NAudio.Wave.WaveFormat format = reader.WaveFormat;
        long songEnd = frames - tail;
        if (songEnd > 0 && format.Encoding == NAudio.Wave.WaveFormatEncoding.IeeeFloat && format.BitsPerSample == 32 && format.Channels is 1 or 2)
        {
            // a float master (ample 3): the part after the song is read as floats and cut where it stays quiet (MasterTail.EndFloat)
            int floatChannels = format.Channels;
            byte[] floatBytes = new byte[(int)(frames - songEnd) * floatChannels * 4];
            reader.Position = songEnd * floatChannels * 4;
            int floatRead = 0, floatGot;
            while (floatRead < floatBytes.Length && (floatGot = reader.Read(floatBytes, floatRead, floatBytes.Length - floatRead)) > 0) floatRead += floatGot;
            float[][] floatAfter = [.. Enumerable.Range(0, floatChannels).Select(_ => new float[floatRead / (floatChannels * 4)])];
            for (int f = 0; f < floatAfter[0].Length; f++)
            {
                for (int c = 0; c < floatChannels; c++) floatAfter[c][f] = BitConverter.ToSingle(floatBytes, ((f * floatChannels) + c) * 4);
            }

            return songEnd + Ample.Audio.Engine.MasterTail.EndFloat(floatAfter, 0, format.SampleRate);
        }

        if (songEnd <= 0 || format.Encoding != NAudio.Wave.WaveFormatEncoding.Pcm || format.BitsPerSample != 16 || format.Channels is < 1 or > 2) return frames;
        int channels = format.Channels;
        int count = (int)(frames - songEnd);
        byte[] bytes = new byte[count * channels * 2];
        reader.Position = songEnd * channels * 2;
        int read = 0, got;
        while (read < bytes.Length && (got = reader.Read(bytes, read, bytes.Length - read)) > 0) read += got;
        short[][] after = [.. Enumerable.Range(0, channels).Select(_ => new short[read / (channels * 2)])];
        for (int f = 0; f < after[0].Length; f++)
        {
            for (int c = 0; c < channels; c++) after[c][f] = BitConverter.ToInt16(bytes, ((f * channels) + c) * 2);
        }

        return songEnd + Ample.Audio.Engine.MasterTail.End(after, 0, format.SampleRate);   // the part after the song, from its first frame
    }

    /// <summary>The rate a Fuse tree runs at (W62): the song's, so every twin, instrument and source gives Build's samples.</summary>
    /// <param name="parsed">The song.</param>
    /// <returns>The rate.</returns>
    internal static int ChainRate(AmpleDocument parsed) => FusePlan.TimingOf(parsed, 1).SongRate;

    // the Fuse limit less the look-ahead of the resampler before the output (W62), for the guard after building
    private static double MaxMsLeft(Played how) => FuseSettings.Current.LimitMs(how.Song) - (how.Rate > 0 ? how.OutFrames * 1000.0 / how.Rate : 0);

    /// <summary>The look-ahead of the resampler a tree at a rate needs for a device (W62): none at the same rate.</summary>
    /// <param name="chainRate">The rate of the tree.</param>
    /// <param name="deviceRate">The device's rate.</param>
    /// <returns>The frames at the tree's rate.</returns>
    internal static int OutFrames(int chainRate, int deviceRate) => deviceRate > 0 && deviceRate != chainRate ? SongRateResampler.HalfTaps : 0;

    /// <summary>Frames of the tree (the song's rate) as frames of the device clock (W62).</summary>
    /// <param name="frames">The frames of the tree.</param>
    /// <param name="chainRate">The rate of the tree.</param>
    /// <param name="deviceRate">The device's rate.</param>
    /// <returns>The device frames.</returns>
    internal static long ToDevice(long frames, int chainRate, int deviceRate) =>
        chainRate <= 0 || deviceRate <= 0 || chainRate == deviceRate ? frames : frames * deviceRate / chainRate;

    /// <summary>Frames of the device clock as frames of the tree (W62).</summary>
    /// <param name="frames">The device frames.</param>
    /// <param name="chainRate">The rate of the tree.</param>
    /// <param name="deviceRate">The device's rate.</param>
    /// <returns>The frames of the tree.</returns>
    internal static long ToChain(long frames, int chainRate, int deviceRate) =>
        chainRate <= 0 || deviceRate <= 0 || chainRate == deviceRate ? frames : frames * chainRate / deviceRate;

    /// <summary>Raised when the Fuse state of the blocks changes (W64): which run live and which play from their take.</summary>
    public event Action<IReadOnlyDictionary<string, FuseKind>>? StatesChanged;

    /// <summary>Raised for a line of the Fuse runtime log (W65): its level (info, warning), the text and the block it is about.</summary>
    public event Action<string, string, string?>? Logged;

    /// <summary>Gets whether what plays or is paused is the song as it is now. An edit that could not be taken in, or is on its way, leaves the sound before it.</summary>
    public bool PlaysTheSongAsItIs => segmentVoice is not null
        ? segmentSong is { } open && string.Equals(segmentText, open.Text, StringComparison.Ordinal)
        : doc is { } song && string.Equals(text, song.Text, StringComparison.Ordinal);

    /// <summary>Gets the song of the chain that plays, or null.</summary>
    public SongDocument? Song => doc;

    /// <summary>Gets the Fuse state of every block of the chain that plays (W64).</summary>
    public IReadOnlyDictionary<string, FuseKind> States { get; private set; } = new Dictionary<string, FuseKind>();

    /// <summary>Gets how many times a playback was asked for (Play, Listen, Hear); a jump and a tree made again after an edit are the same one.</summary>
    public int Asked { get; private set; }

    /// <summary>Plays the whole song through Fuse (W63): the master's chain live, its sources from their takes (built when they changed).</summary>
    /// <param name="song">The song.</param>
    /// <returns>False when the song has no master block.</returns>
    public bool PlaySong(SongDocument song)
    {
        Asked++;
        return PlaySongAt(song, 0);
    }

    /// <summary>Pauses or plays on the Fuse playback (W13).</summary>
    /// <returns>True when it is paused now.</returns>
    public bool TogglePause()
    {
        if (segmentVoice is { } segments) return segments.Paused = !segments.Paused;
        if (voice is not { } v)
        {
            if (pausedWhileMade is not { } wanted) return false;
            pausedWhileMade = !wanted;   // a tree is being made for a seek or a remake: the newest pause or play on is the one it starts with
            return !wanted;
        }

        SetPlaying(v, !v.Playing);
        return !v.Playing;
    }

    // the pause and the play on of a voice, with the position bookkeeping of the song clock (it runs on while paused: the position holds and resumes from there)
    private void SetPlaying(FuseChainVoice v, bool playing)
    {
        v.Playing = playing;
        if (!playing) pausedAt = StudioAudioOutput.Shared.FramesPlayed;
        else if (pausedAt >= 0)
        {
            pausedFrames += Math.Max(0, StudioAudioOutput.Shared.FramesPlayed - pausedAt);
            pausedAt = -1;
        }
    }

    /// <summary>Plays on from a place in the take (W13): the tree is made again there (from the cache), a live instrument plays up to it silently.</summary>
    /// <param name="seconds">Seconds from the take's start.</param>
    public void SeekSeconds(double seconds)
    {
        if (segmentVoice is { } sound && segmentSession is { } open)
        {
            BeginExactJump();   // before the seek: it reads the place that sounds now
            segmentHandOver?.Jump();   // an edit taking over: the new sound plays from the jump at once
            sound.Seek((long)(seconds * open.SampleRate));
            return;
        }

        if (voice is not { } v || doc is not { } song || plan is not { } p)
        {
            // a jump while a tree is made (the start of Play, or another jump) is where that tree starts, or the next jump once it plays (it was lost)
            if (listening > 0)
            {
                pendingSeek = seconds;
                if (pulse) seekTarget = seconds;
            }

            return;
        }

        if (pulse) seekTarget = seconds;   // the place holds until the new tree plays (PositionSeconds): the old voice is gone and the new one has no place yet
        // a seek keeps the pause: only the place moves
        Launch(() => ListenAsync(song, p.Target, null, FrameOf(seconds, v.Input.SampleRate), seek: true), "The seek cannot make the live chain: ");
    }

    /// <summary>Lets the playback that was just asked for (<see cref="PlaySong"/>, <see cref="PlayPulse"/>) begin at a place of the song and not at its start.</summary>
    /// <param name="seconds">The place.</param>
    public void StartAt(double seconds)
    {
        if (seconds <= 0) return;
        pendingSeek = seconds;   // the tree that is on its way starts there
        if (pulse) seekTarget = seconds;
    }

    private double? TakePendingStart()
    {
        double? start = pendingSeek;
        pendingSeek = null;
        seekTarget = null;
        return start;
    }

    /// <summary>W41: the remote project's server went away (its takes show STALE on the board now) or answers again (the tree is made again where it
    /// plays, which builds the blocks fresh). Called on the UI thread.</summary>
    /// <param name="reachable">Whether the server answers.</param>
    public void ServerReachable(bool reachable)
    {
        if (!reachable)
        {
            if (plan is not null) Publish(OfflineStates(new Dictionary<string, FuseKind>(States, StringComparer.Ordinal), session()?.StaleBlocks));
            return;
        }

        if (voice is not null) SeekSeconds(PositionSeconds);
    }

    /// <summary>Plays a block from its take from here on (the PC is too slow for it live, and the setting says take): the tree is made again where it plays.</summary>
    /// <param name="block">The block.</param>
    /// <returns>False when it plays its take already.</returns>
    public bool TakeSlow(string block)
    {
        if (string.IsNullOrEmpty(block) || !FuseSettings.Current.SlowTakes.Add(block)) return false;
        if (FuseBranch.SlowOnPurpose?.Block == block) FuseBranch.SlowOnPurpose = null;   // its take does not do the work that was made slow
        SeekSeconds(PositionSeconds);
        return true;
    }

    /// <summary>Gets the place that is heard in the take of the chain that plays, in seconds (W13: the transport's slider), or 0.</summary>
    public double PositionSeconds => HeldPosition(seekTarget, listening, LivePositionSeconds);

    // what a voice has read is ahead of what leaves the mix while the song plays at another speed; the clock of the grid is not
    private double LivePositionSeconds => segmentSession is { } open ? MidiLive.SongSpeed.Shared.PlaceOf((double)SegmentPlace / open.SampleRate)
        : voice is not { } v ? 0
        : pulse && PulseClockSeconds() is { } clock ? clock
        : MidiLive.SongSpeed.Shared.PlaceOf(SecondsOf(v.Position, v.Input.SampleRate), v.LoopFrames > 0 ? (0, SecondsOf(v.LoopFrames, v.Input.SampleRate)) : null);

    // after a Pulse seek (a key, a click, a drag release) the tree is made again; until it plays the position is the place that was asked for, never 0
    private double? seekTarget;
    private double? pendingSeek;
    private const string UntilThePass = " plays from its take until the notes pass of the song is done; then it comes in on a bar line.";   // a jump that came while no tree played yet (Making)

    /// <summary>Gets the position to show: the place of a seek while its new tree is being made, else the live one.</summary>
    /// <param name="seekTarget">The place of the last seek in Pulse, or null.</param>
    /// <param name="listening">How many trees are being made.</param>
    /// <param name="live">The position the playing voice reports.</param>
    /// <returns>The seconds.</returns>
    internal static double HeldPosition(double? seekTarget, int listening, double live) => seekTarget is { } target && listening > 0 ? target : live;

    // a live Pulse tree has no take frame (its voice stands near the start), so its place is the time on the mix clock since bar 1, less the time it was paused
    private long pausedFrames;
    private long pausedAt = -1;

    // while a tree is made for a seek or a remake there is no voice: the pause it starts with (null when no such tree is on its way)
    private bool? pausedWhileMade;

    private double? PulseClockSeconds()
    {
        int rate = StudioAudioOutput.Shared.SampleRate;
        if (rate <= 0 || !StudioTransport.Running) return null;
        long now = pausedAt >= 0 ? pausedAt : StudioAudioOutput.Shared.FramesPlayed;
        long frames = Math.Max(0, StudioTransport.TakeFrameAt(now) - pausedFrames);
        double seconds = frames / (double)rate;
        double length = LengthSeconds;
        return length > 0 ? seconds % length : seconds;
    }

    private const double EndSoon = 1.0;       // seconds before the end from which the voice is told: more than the window ever waits between two looks
    private const double EndEarly = 0.012;    // a buffer: the place moves on by whole buffers, and nothing of bar 1 may be heard

    /// <summary>Lets the song that plays live end at its end, or go round again. The window says it at every look at the position.</summary>
    /// <param name="round">Whether the song goes round (Loop, or a recording).</param>
    /// <returns>True when the song came to its end.</returns>
    public bool EndsOnce(bool round)
    {
        if (voice is not { } v || segmentVoice is not null) return false;   // a segment mode ends by itself
        if (v.Ended) return true;
        double length = LengthSeconds, left = length - PositionSeconds;
        v.EndIn(!round && seekTarget is null && length > EndSoon && left <= EndSoon ? (long)(Math.Max(0, left - EndEarly) * v.OutputRate) : -1);
        return false;
    }

    /// <summary>Gets the length of the loop the chain plays, in seconds (W13), or 0.</summary>
    public double LengthSeconds => segmentSession is { } open ? (double)open.Length / open.SampleRate
        : voice is { } v ? PulseLength(SecondsOf(v.LoopFrames, v.Input.SampleRate), pulse && pulseProject is { } project ? project.SilentFrames : 0, pulse && pulseProject is { } rated ? rated.SilentRate : 0) : 0;

    /// <summary>Gets the length to show: the tree's own loop, or in Pulse, while the tree has none (its takes are still built), the length of the song in bars.</summary>
    /// <param name="loopSeconds">The loop length the tree reports (0 when it has none yet).</param>
    /// <param name="songFrames">The song's length in frames of <paramref name="songRate"/> (Pulse).</param>
    /// <param name="songRate">The rate of those frames.</param>
    /// <returns>The seconds.</returns>
    internal static double PulseLength(double loopSeconds, long songFrames, int songRate) =>
        loopSeconds > 0 || songFrames <= 0 || songRate <= 0 ? loopSeconds : (double)songFrames / songRate;

    /// <summary>Frames of the device as seconds (W13).</summary>
    /// <param name="frames">The frames.</param>
    /// <param name="rate">The device rate.</param>
    /// <returns>The seconds; 0 at an unknown rate.</returns>
    public static double SecondsOf(long frames, int rate) => rate > 0 ? Math.Max(0, frames) / (double)rate : 0;

    /// <summary>Seconds as the frame of the device they start in (W13: a seek); a negative or unreadable time is the start.</summary>
    /// <param name="seconds">The seconds.</param>
    /// <param name="rate">The device rate.</param>
    /// <returns>The frame.</returns>
    public static long FrameOf(double seconds, int rate) =>
        double.IsFinite(seconds) && seconds > 0 && rate > 0 ? (long)Math.Floor(Math.Min(seconds, 86_400) * rate) : 0;

    /// <summary>A note played live (W36; any thread): it goes to every live instrument under the chain, and into the recording when one runs.</summary>
    /// <param name="pitch">The pitch.</param>
    /// <param name="velocity">The velocity; 0 lets go.</param>
    /// <returns>False when nothing under the chain can be played live.</returns>
    public bool PlayNote(int pitch, int velocity)
    {
        if (voice is not { } v) return false;
        lock (held)
        {
            if (velocity > 0 && !held.Contains(pitch) && held.Count >= LiveNoteLimit)
            {
                Log("warning", $"Fuse: a note was left out, {held.Count} notes are held and the limit is {LiveNoteLimit} (the CPU budget, W70)", null);
                return false;
            }

            if (velocity > 0) held.Add(pitch);
            else held.Remove(pitch);
        }

        bool any = false;
        foreach (IStreamingInstrument i in v.Instruments())
        {
            if (velocity > 0) any |= i.NoteOn(pitch, velocity);
            else
            {
                i.NoteOff(pitch);
                any = true;
            }
        }

        recording?.Add(SessionFrame(), pitch, velocity);
        return any;
    }

    /// <summary>Keeps a note that is played live somewhere else (the chosen block, any thread) in the recording of the chain, when one runs. It makes no sound.</summary>
    /// <param name="pitch">The pitch.</param>
    /// <param name="velocity">The velocity; 0 lets go.</param>
    public void KeepNote(int pitch, int velocity) => recording?.Add(SessionFrame(), pitch, velocity);

    /// <summary>Gets the most live notes held at once: 32, lowered while the chain takes too much of the audio time (W70) and raised again when it is light.</summary>
    public int LiveNoteLimit { get; private set; } = 32;

    // W42/W70: once a second while it plays, the load of the chain: a warning in the log over 85 %, and fewer live notes until it is light again
    private void WatchLoad()
    {
        if (voice is not { } v) return;
        if (session() is { } open) KnowLate(open, v);   // what came in is told without a knob or an edit
        PublishFilling();
        double load = v.Load;
        // Z92: slower than real time for two seconds: give up live blocks (the oldest change first, then everything) and play from takes
        overSeconds = load > 1.0 ? overSeconds + 1 : 0;
        if (overSeconds >= 2 && doc is not null && plan is not null && !pulse)   // Pulse has no takes to fall back to: it logs below
        {
            overSeconds = 0;
            if (!hotOnly || hotOrder.Count > 0)
            {
                if (!hotOnly) hotOrder.Clear();
                else hotOrder.RemoveAt(0);
                hotOnly = true;
                Log("warning", $"Fuse could not keep up ({load:P0} of the audio time): {(hotOrder.Count == 0 ? "everything plays from its take" : "fewer blocks run live")}", null);
                StatusChanged?.Invoke($"Fuse was too heavy ({load:P0}): it plays more from takes now; a change you make runs live again when it fits.");
                Relisten("the chain could not keep up");
                return;
            }
        }

        if (load > 0.85)
        {
            LiveNoteLimit = Math.Max(4, LiveNoteLimit * 3 / 4);
            string limit = LiveNoteLimit.ToString(System.Globalization.CultureInfo.InvariantCulture);
            Log("warning", $"Fuse uses {load:P0} of the audio time; live notes are limited to {LiveNoteLimit}", null, "load", limit);
            StatusChanged?.Invoke($"Fuse is heavy ({load:P0} of the audio time): fewer live notes ({LiveNoteLimit}); a block played from its take is lighter.");
        }
        else if (load < 0.5 && LiveNoteLimit < 32)
        {
            LiveNoteLimit = Math.Min(32, LiveNoteLimit + 4);
        }
    }

    /// <summary>
    /// Raised when a recording ends (Z45): the song it belongs to (the song of the chain when Rec was pressed, whatever tab is in front), its notes, and whether
    /// that song is being closed (then the notes cannot go into it). A recording ends when Rec is let go, and when the chain stops for any reason (Stop, a build,
    /// another chain, the song closing, a project switch); a rebuild of the same chain (W35) and a switch on the bar line keep it going.
    /// </summary>
    public event Action<SongDocument?, IReadOnlyList<ToolNote>, bool>? RecordingFinished;

    /// <summary>Starts keeping the notes played live (W38), for the song of the chain that plays.</summary>
    public void StartRecording()
    {
        recording = new FuseRecording();
        recordSong = doc;
        // Z71: the session of the recording: its timing and loop as when Rec was pressed, and its own clock (the mix clock from the place that played)
        recordTiming = timing;
        recordLoop = voice?.LoopFrames ?? 0;
        recordClock = SongFrames();
        recordStart = voice?.Position ?? 0;
        recordRates = voice is { } v ? (v.Input.SampleRate, v.OutputRate) : (0, 0);
    }

    // the frame of the recording session now: where it began plus the mix clock since, so a rebuild or a switch does not move what was played; in frames of
    // the tree (the song's rate, W62), as its position, its loop and its bars are
    private long SessionFrame() =>
        recordStart + ToChain(Math.Max(0, SongFrames() - recordClock), recordRates.Chain, recordRates.Device);

    // the frames the song has played on the clock of the device: more or fewer than the device while a clock is followed
    private static long SongFrames() => StudioAudioOutput.Shared.FramesPlayed + MidiLive.SongSpeed.Shared.ExtraFrames;

    private (int Chain, int Device) recordRates;

    /// <summary>Ends the recording (Rec let go); <see cref="RecordingFinished"/> gives the notes.</summary>
    public void StopRecording() => FinishRecording(songClosed: false);

    // the end of a recording, while the chain still knows where it is: the notes in beats, a held note split at the loop's end (Z46)
    private void FinishRecording(bool songClosed)
    {
        if (recording is not { } kept) return;
        recording = null;
        SongDocument? song = recordSong;
        recordSong = null;
        IReadOnlyList<ToolNote> notes = [];
        if (recordTiming is { } t)
        {
            // mapped with the session's own timing and loop (Z71): a note held over several laps is split at every loop end
            if (t.Song is { } song1)
            {
                // the frames are placed on the clock of the song: beats are its quarter notes from the start
                notes = [.. kept.Notes(1, SessionFrame(), recordLoop).Select(n => n with
                {
                    Start = Math.Round(song1.QuartersAt(n.Start * t.SongRate / t.DeviceRate), 3),
                    Length = Math.Max(0.001, Math.Round(
                        song1.QuartersAt((n.Start + n.Length) * t.SongRate / t.DeviceRate) - song1.QuartersAt(n.Start * t.SongRate / t.DeviceRate), 3)),
                })];
            }
            else
            {
                double framesPerBar = (double)t.SamplesPerBar * t.DeviceRate / t.SongRate;
                notes = kept.Notes(framesPerBar / t.BeatsPerBar, SessionFrame(), recordLoop);
            }
        }

        recordTiming = null;

        RecordingFinished?.Invoke(song, notes, songClosed);
    }

    /// <summary>Gets whether notes are being kept.</summary>
    public bool Recording => recording is not null;

    private bool PlaySongAt(SongDocument song, long frame)
    {
        ArgumentNullException.ThrowIfNull(song);
        if (session() is not { } current || MasterOf(current, song) is not { } master) return false;
        Logged?.Invoke("start", "Fuse play: " + Path.GetFileName(song.Path), null);
        hotOnly = true;   // W63/Z76: the song plays from its takes, and only the path to what is changed runs live
        EndPulse();
        if (frame == 0) hotOrder.Clear();
        diagnostics.Clear();   // W12: a new start says everything again
        Launch(() => ListenAsync(song, master.Name, null, frame), "Fuse cannot play: ");
        return true;
    }

    // W12: a line is written when what it says about its subject is new (a remade tree with the same states says nothing again)
    private void Log(string level, string text, string? block, string? kind = null, string? state = null)
    {
        if (diagnostics.Changed(block, kind, state ?? text)) Logged?.Invoke(level, text, block);
    }

    private readonly FuseDiagnostics diagnostics = new();

    /// <summary>Gets or sets a listener for the steps of a start (a diagnostic for the benchmarks).</summary>
    internal static Action<string>? Trace { get; set; }

    // the state of every block of the tree: live blocks and live sums are realtime, the takes under them cached (W64)
    private void PublishStates(FusePlan made, AmpleDocument? parsed = null)
    {
        HashSet<string> near = [.. made.AllApproximate(), .. stale];
        _ = parsed;   // UI-LAG: not read, so a caller on the UI thread passes none (a parse of a big song is hundreds of ms)
        // W62, Z88: at any device rate the tree runs at the song's rate, so live is live
        steady = OfflineStates(PulseStates(NearInstruments(StatesOf(made, near, fellBack), nearInstruments)), session()?.StaleBlocks);
        Publish(FillingStates(steady, rings));
        filled = States;
    }

    // Z106: once a second, the blocks of a ring that is filling again (a seek, an underrun) say RENDER, and their state comes back when it is full; only
    // while the states are the ones this made (a Stale or a new tree is left alone)
    private void PublishFilling()
    {
        if (steady is null || !ReferenceEquals(States, filled)) return;
        Dictionary<string, FuseKind> now = FillingStates(steady, rings);
        if (now.Count == States.Count && now.All(p => States.TryGetValue(p.Key, out FuseKind k) && k == p.Value)) return;
        Publish(now);
        filled = States;
    }

    /// <summary>
    /// The states while rings fill (Z106): the live blocks under a ring that is filling (<see cref="FuseBranch.Filling"/>: before Play, after a seek or an
    /// underrun) are Rendering, since they are not heard as they should be yet; the others keep their state. The short delay after Play or an edit is
    /// shown, not hidden.
    /// </summary>
    /// <param name="states">The states now.</param>
    /// <param name="branches">The rings of the tree.</param>
    /// <returns>The states with Rendering for the blocks of the filling rings.</returns>
    internal static Dictionary<string, FuseKind> FillingStates(IReadOnlyDictionary<string, FuseKind> states, IReadOnlyList<FuseBranch> branches)
    {
        ArgumentNullException.ThrowIfNull(states);
        ArgumentNullException.ThrowIfNull(branches);
        Dictionary<string, FuseKind> marked = new(states, StringComparer.Ordinal);
        foreach (FuseBranch ring in branches)
        {
            if (!ring.Filling) continue;
            foreach (string block in ring.Blocks) marked[block] = FuseKind.Rendering;
        }

        return marked;
    }

    /// <summary>W41: a take that could not be made again because the project could not be reached (a remote server that went away) is Stale.</summary>
    /// <param name="states">The states of the tree.</param>
    /// <param name="offline">The blocks that play a take made before (<see cref="IFuseProject.StaleBlocks"/>), or null.</param>
    /// <returns>The same states, with those takes Stale.</returns>
    internal static Dictionary<string, FuseKind> OfflineStates(Dictionary<string, FuseKind> states, IReadOnlySet<string>? offline)
    {
        ArgumentNullException.ThrowIfNull(states);
        foreach (string block in offline ?? new HashSet<string>())
        {
            if (states.TryGetValue(block, out FuseKind kind) && kind == FuseKind.Cached) states[block] = FuseKind.Stale;
        }

        return states;
    }

    // W64: while a chain is prepared, the sources whose take is made say Rendering; a chain that plays on (Z44) keeps its other states meanwhile
    private void PublishPreparing(FusePlan made, bool overlap) => Publish(PreparingStates(made, overlap ? States : null));

    private readonly RenderBadgeGate renderBadge = new();

    /// <summary>How long a chain may take to be prepared before its takes say RENDER (milliseconds): a take that comes from the cache is ready sooner and never flashes the badge.</summary>
    public const int RenderBadgeDelayMs = 300;

    // the badge waits a moment: a chain that is prepared before that (its takes were in the cache) never says RENDER; one that is still being made says it
    private async Task PublishPreparingLaterAsync(FusePlan made, bool overlap, int stamp)
    {
        await Task.Delay(RenderBadgeDelayMs);   // on the context of the caller, which Publish needs
        if (renderBadge.Wanted(stamp)) PublishPreparing(made, overlap);
    }

    // W64/W35: a change under the chain waits for the tree to be made again: the takes that play are older than the text
    private void PublishStale()
    {
        if (StaleStates(States) is { } marked) Publish(marked);
    }

    private void Publish(IReadOnlyDictionary<string, FuseKind> states)
    {
        states = ComponentParts.WithInstances(states);   // the board shows the instance: the most urgent state of its parts (H6)
        States = states;
        StatesChanged?.Invoke(states);
    }

    /// <summary>
    /// The Fuse state of every block of a plan's tree (W64): its live blocks run live (or as an approximation), a live sum or a live instrument is
    /// realtime, a take is cached; an instrument that was planned live but had to play from its take is cached too (Z50).
    /// </summary>
    /// <param name="made">The plan.</param>
    /// <param name="near">The live blocks that are approximations.</param>
    /// <param name="toTake">The planned live instruments that play from their take, with the reason.</param>
    /// <returns>The states.</returns>
    internal static Dictionary<string, FuseKind> StatesOf(
        FusePlan made, IReadOnlySet<string> near, IReadOnlyDictionary<string, string> toTake)
    {
        Dictionary<string, FuseKind> states = new(StringComparer.Ordinal);
        void Walk(FusePlan p)
        {
            foreach (string live in p.Live) states[live] = near.Contains(live) ? FuseKind.Approximation : FuseKind.Realtime;
            bool runs = (p.Inputs is { Count: > 0 } && !toTake.ContainsKey(p.Source)) || ((p.NotesFrom is not null || p.PlaysOwn) && !toTake.ContainsKey(p.Source));
            states[p.Source] = runs ? FuseKind.Realtime : FuseKind.Cached;
            foreach (FusePlan sub in (p.Inputs?.Values ?? []).Concat(p.Keys?.Values ?? [])) Walk(sub);
        }

        Walk(made);
        return states;
    }

    /// <summary>The states while a chain is prepared (W64): every take of the new tree is Rendering; the states of a chain that plays on stay.</summary>
    /// <param name="made">The plan being prepared.</param>
    /// <param name="playing">The states of the chain that plays on until the new one takes over (Z44), or null.</param>
    /// <returns>The states.</returns>
    internal static Dictionary<string, FuseKind> PreparingStates(FusePlan made, IReadOnlyDictionary<string, FuseKind>? playing)
    {
        Dictionary<string, FuseKind> states = playing is null ? new(StringComparer.Ordinal) : new(playing, StringComparer.Ordinal);
        foreach ((string block, FuseKind kind) in StatesOf(made, new HashSet<string>(), new Dictionary<string, string>()))
        {
            if (kind == FuseKind.Cached) states[block] = FuseKind.Rendering;
        }

        return states;
    }

    /// <summary>The states once the text changed under the chain (W35, W64): every take that plays is Stale until the tree is made again.</summary>
    /// <param name="states">The states now.</param>
    /// <returns>The states with Stale takes, or null when no take plays.</returns>
    internal static Dictionary<string, FuseKind>? StaleStates(IReadOnlyDictionary<string, FuseKind> states)
    {
        ArgumentNullException.ThrowIfNull(states);
        if (!states.Values.Contains(FuseKind.Cached)) return null;
        return states.ToDictionary(s => s.Key, s => s.Value == FuseKind.Cached ? FuseKind.Stale : s.Value, StringComparer.Ordinal);
    }

    /// <summary>Stops the chain; a recording ends first (Z45).</summary>
    /// <param name="songClosed">Whether it stops because its song closes (a recording's notes then cannot go into that song).</param>
    public void Stop(bool songClosed = false)
    {
        if (handingOver) return;   // the chain is being handed over to the next one (Z44)
        stops++;
        turnedMeanwhile.Clear();
        ForgetTurns();
        CancelBuilds();
        trackerTable = null;   // the saved states of a song that stopped take memory; the next start begins at the start or walks once
        using Ample.Audio.Tracker.TrackerLiveRacks? racks = TakeLiveRacks();   // disposed when everything that plays with them has stopped, below
        long t0 = System.Diagnostics.Stopwatch.GetTimestamp();
        EndPulse();
        long t1 = System.Diagnostics.Stopwatch.GetTimestamp();
        FinishRecording(songClosed);
        StopChain(keepGrid: false);
        pendingSeek = null;
        pausedWhileMade = null;
        if (RenderTrace.On)
        {
            RenderTrace.Line($"fuse stop: pulse {System.Diagnostics.Stopwatch.GetElapsedTime(t0, t1).TotalMilliseconds:0} ms, "
                + $"chain {System.Diagnostics.Stopwatch.GetElapsedTime(t1).TotalMilliseconds:0} ms ({stopParts})");
        }
    }

    // a chain that was handed over: out of the mix, its takes retired, its streams closed after the feeder let go; once, whoever comes first (Z66)
    private void RetireOld(Retiring old)
    {
        lock (retiring)
        {
            if (!retiring.Remove(old)) return;
        }

        StudioAudioOutput.Shared.Remove(old.Out);
        old.Voice.RetireAll();
        _ = Task.Delay(500).ContinueWith(_ => old.Streams.ForEach(k => k.Dispose()), TaskScheduler.Default);
    }

    private sealed record Retiring(QuantizedStart Out, FuseChainVoice Voice, List<Stream> Streams);

    private string stopParts = string.Empty;   // the parts of the last stop, for the trace

    private void StopChain(bool keepGrid)
    {
        long begin = System.Diagnostics.Stopwatch.GetTimestamp();
        if (!keepGrid) FinishRecording(songClosed: false);
        Retiring[] pending;
        lock (retiring) pending = [.. retiring];
        foreach (Retiring old in pending) RetireOld(old);   // Z66: a Stop also ends the chains that were being handed over
        loadTimer?.Stop();
        lock (held) held.Clear();
        if (!keepGrid) StudioTransport.Stop();
        version++;
        editWait?.Stop();   // an edit read for this chain is not applied any more
        soundWait = null;   // what the tree that stops waited for is not waited for any more
        soundCame = null;
        instanceWanted = null;
        if (States.Count > 0)
        {
            States = new Dictionary<string, FuseKind>();
            StatesChanged?.Invoke(States);
        }

        if (doc is { } d) d.TextChanged -= TextChanged;
        long output = System.Diagnostics.Stopwatch.GetTimestamp(), retire = output;
        if (voice is { } v)
        {
            StudioAudioOutput.Shared.Remove(outputVoice ?? v);
            outputVoice = null;
            retire = System.Diagnostics.Stopwatch.GetTimestamp();
            v.RetireAll();
        }

        stopParts = $"rings and states {System.Diagnostics.Stopwatch.GetElapsedTime(begin, output).TotalMilliseconds:0} ms, output "
            + $"{System.Diagnostics.Stopwatch.GetElapsedTime(output, retire).TotalMilliseconds:0} ms, retire {System.Diagnostics.Stopwatch.GetElapsedTime(retire).TotalMilliseconds:0} ms";

        List<Stream> oldKeys = keyStreams;   // the feeder lets go of a retired take first
        keyStreams = [];
        if (oldKeys.Count > 0) _ = Task.Delay(500).ContinueWith(_ => oldKeys.ForEach(k => k.Dispose()), TaskScheduler.Default);
        voice = null;
        rings = [];
        steady = null;
        filled = null;
        doc = null;
        plan = null;
        Volatile.Write(ref meters, new System.Collections.Concurrent.ConcurrentDictionary<string, BlockMeter>(StringComparer.Ordinal));
        values.Clear();
        ForgetInstruments();
        lastRead = null;
    }

    /// <summary>Hears a value of a live block before it is written.</summary>
    /// <param name="block">The block.</param>
    /// <param name="parameter">The parameter.</param>
    /// <param name="value">The value.</param>
    /// <returns>False when the block does not run live now.</returns>
    public bool PreviewValue(string block, string parameter, string value) => PreviewValues(block, [(parameter, value)]);

    /// <summary>Hears several values of one live block at once (a handle that moves two parameters, F4); the text is not changed.</summary>
    /// <param name="block">The block.</param>
    /// <param name="values">The parameters and their values.</param>
    /// <returns>False when the block does not run live.</returns>
    public bool PreviewValues(string block, IReadOnlyList<(string Name, string Value)> values)
    {
        ArgumentNullException.ThrowIfNull(values);
        if (listening > 0)
        {
            foreach ((string name, string value) in values) turnedMeanwhile[(block, name)] = value;
            if (voice is null || plan is null) return true;   // heard as soon as the chain is there
        }

        if (voice is not { } v || plan is null || session() is not { } current) return false;
        if (TurnUnderCut(current, block, values)) return true;
        if (!liveInstruments.Contains(block)) KnowLate(current, v);
        if (liveInstruments.Contains(block)) return PreviewInstrument(current, v, block, values);   // plan/pulse-live P2: an instrument that plays live
        if (hotOnly && HotOnDrag(hotOrder, plan.AllLive().ToList(), Heard(current).Blocks.Select(b => b.Name).ToList(), block) is { } hot)
        {
            // Fuse plays the song from its takes: a block that is not live yet becomes hot at the first move and the tree is made again with its path
            // live; what is turned meanwhile is kept and given to the new tree (GiveTurnedMeanwhile)
            foreach ((string name, string value) in values) turnedMeanwhile[(block, name)] = value;
            if (hot.Count == 0) return true;   // asked already: the new tree is on its way
            hotOrder.AddRange(hot);
            while (hotOrder.Count > 0 && FusePolicy.LiveCount(Heard(current), plan.Target, hotOrder) > MaxLiveBlocks) hotOrder.RemoveAt(0);
            RelistenForDrag(block);
            return true;
        }

        if (!plan.AllLive().Contains(block) && !IsMixer(current, block)) return PreviewInstance(current, v, block, values);   // a component instance: its parts
        AmpleDocument songNow = Heard(current);
        BlockNode? node = songNow.Blocks.FirstOrDefault(b => b.Name == block);
        if (node is null) return false;
        // the turn gives up on a thread of the pool, and who listens to the status writes in the window: said on the thread of the window. A call from
        // a thread that has no dispatcher sets nothing (CurrentDispatcher would make one that nobody runs, and every line would be lost)
        if (v.TurnNotHeard is null && WindowThread() is { } ui)
        {
            v.TurnNotHeard = OnThread(
                ui, (name, why) => StatusChanged?.Invoke($"The turn of {name} is not heard: {why}. It plays on as it was; Stop and Play makes it again."));
        }

        if (values.Any(x => SectionDrafts.IsSection(x.Name)))
        {
            // an option inside a section: the twin is made again from a copy of the block with that option in place (MakeTwin reads the node's sections)
            if (!current.Spec.Templates.TryGetValue(node.Type, out TemplateSpec? template) || Drafted(songNow, node, template, values) is not { } drafted) return false;
            return v.Turn(drafted, FuseParameters.Of(drafted, current.Spec, songVersion: AmpleVersions.Of(songNow)), Modes.Of(node, songNow));
        }

        return v.Turn(node, TriedValues(songNow, node, current.Spec, values), Modes.Of(node, songNow));
    }

    /// <summary>
    /// The sections a live 2.0 effect is made with: the node's own (a section option that is turned, or written since the tree was made), read with the specs
    /// of the plan; null when the plan made the block without sections.
    /// </summary>
    /// <param name="plan">The plan of the tree.</param>
    /// <param name="node">The block as it is made now.</param>
    /// <returns>The sections, or null.</returns>
    internal static EffectSections? SectionsFor(FusePlan plan, BlockNode node) =>
        plan.SectionsOf(node.Name) is { } planned && node.Sections.Count > 0 ? new EffectSections(node.Sections, planned.Specs) : null;

    /// <summary>
    /// What a drag in Fuse makes hot (fix 3 of the live knobs): null when the block runs live already or is not in the song (the drag is heard or not, as before),
    /// an empty list when it was made hot already and its tree is on its way, else the names to add to the hot set: the block, or the parts of a component instance.
    /// </summary>
    /// <param name="hot">The hot set now.</param>
    /// <param name="live">The blocks that run live now, the branches included.</param>
    /// <param name="heard">The blocks of the song that plays (instances expanded into their parts).</param>
    /// <param name="block">The block or instance that is dragged.</param>
    /// <returns>The names to make hot, or null.</returns>
    internal static IReadOnlyList<string>? HotOnDrag(IReadOnlyList<string> hot, IReadOnlyList<string> live, IReadOnlyList<string> heard, string block)
    {
        if (live.Contains(block) || live.Any(n => ComponentParts.InstanceOf(n) == block)) return null;
        string[] names = heard.Contains(block) ? [block] : [.. heard.Where(n => ComponentParts.InstanceOf(n) == block)];
        if (names.Length == 0) return null;
        return names.All(hot.Contains) ? [] : [.. names.Where(n => !hot.Contains(n))];
    }

    private bool IsMixer(IFuseProject current, string block) => Heard(current).Blocks.Any(b => b.Name == block && b.Type is "mixer" or "bus" or "send");

    // the levels of a mixer or bus are taken while it plays; its other settings make the tree again
    private static bool IsLevel(string type, string parameter) =>
        (type is "mixer" or "bus" && (parameter is "gains" or "mutes" or "solos" or "fader" || Ample.Language.MixChannels.Of(parameter) is { Kind: "gain" }))
        || (type == "bus" && parameter is "gain" or "mute")
        || (type == "send" && (parameter == "levels" || Ample.Language.MixChannels.Of(parameter) is { Kind: "level" }));

    // the song of the text that is heard, read once: a knob that is dragged does not change the text, and reading a big song takes most of a second
    private AmpleDocument Heard(IFuseProject current)
    {
        if (lastRead is not { } have || !ReferenceEquals(have.Text, text)) lastRead = have = (text, current.ParseForPlay(text));
        return have.Doc;
    }

    private (string Text, AmpleDocument Doc)? lastRead;

    // the song of the text that is heard as written (the drafts of an instance control are made on it), read once per text
    private AmpleDocument Written(IFuseProject current)
    {
        if (lastWritten is not { } have || !ReferenceEquals(have.Text, text)) lastWritten = have = (text, current.Parse(text));
        return have.Doc;
    }

    private (string Text, AmpleDocument Doc)? lastWritten;

    private System.Windows.Threading.DispatcherTimer? editWait;
    private int editTicket;

    /// <summary>Gets or sets how long the text has to rest before an edit is read for the chain that plays.</summary>
    internal static TimeSpan EditDelay { get; set; } = TimeSpan.FromMilliseconds(200);

    /// <summary>Whether a draft read off the UI thread still belongs to the chain that plays and to its text.</summary>
    /// <param name="madeFor">The chain's version when the draft was made.</param>
    /// <param name="versionNow">The chain's version now.</param>
    /// <param name="madeFrom">The text the draft was made from.</param>
    /// <param name="textNow">The text now.</param>
    /// <returns>True when it may be applied.</returns>
    internal static bool DraftCurrent(long madeFor, long versionNow, string madeFrom, string textNow) =>
        madeFor == versionNow && string.Equals(madeFrom, textNow, StringComparison.Ordinal);

    /// <summary>Whether an edit read off the UI thread may be applied: the same chain, the newest edit asked, and the text it was read from is the text.</summary>
    /// <param name="madeFor">The chain's version when the read began.</param>
    /// <param name="versionNow">The chain's version now.</param>
    /// <param name="ticket">The edit's ticket.</param>
    /// <param name="newest">The newest ticket.</param>
    /// <param name="readFrom">The text that was read.</param>
    /// <param name="textNow">The song's text now.</param>
    /// <returns>True when it may be applied.</returns>
    internal static bool EditCurrent(long madeFor, long versionNow, int ticket, int newest, string readFrom, string textNow) =>
        ticket == newest && DraftCurrent(madeFor, versionNow, readFrom, textNow);

    // a change of the text: once it rests (a burst of keys is read once), it is read off the UI thread and then applied to the chain that plays
    private void TextChanged()
    {
        if (voice is null || doc is null || plan is null) return;
        if (editWait is null)
        {
            editWait = new System.Windows.Threading.DispatcherTimer { Interval = EditDelay };
            editWait.Tick += (_, _) => ReadEdit();
        }

        editWait.Interval = TrackerPlays ? TrackerEditDelay : EditDelay;   // a note typed into a pattern is heard soon; the newest text wins either way
        editWait.Stop();
        editWait.Start();
    }

    // UI thread: reads the text as it is now off the UI thread
    private void ReadEdit()
    {
        editWait?.Stop();
        if (voice is null || doc is not { } song || plan is null || session() is not { } current) return;
        string now = song.Text;
        int ticket = ++editTicket;
        long mine = version;
        System.Windows.Threading.Dispatcher ui = System.Windows.Threading.Dispatcher.CurrentDispatcher;
        // fire-and-forget-ok: the continuation reads the failure; a text that cannot be read changes nothing
        _ = Task.Run(() => current.ParseForEdit(now)).ContinueWith(
            t =>
            {
                _ = t.Exception;   // a text that cannot be read changes nothing, as before
                if (t.Status == TaskStatus.RanToCompletion) ui.BeginInvoke(() => EditRead(song, now, ticket, mine, t.Result));
            },
            TaskScheduler.Default);
    }

    // UI thread: an edit that was read is applied when nothing newer came (another key, another chain, a stop)
    private void EditRead(SongDocument song, string now, int ticket, long mine, AmpleDocument parsed)
    {
        if (!ReferenceEquals(doc, song) || !EditCurrent(mine, version, ticket, editTicket, now, song.Text)) return;
        Edited(now, parsed);
    }

    // a change of the text: the live blocks take their new values at once; a change the chain cannot follow (another source, a value over time) plays on until Listen again
    private void Edited(string now, AmpleDocument parsed)
    {
        if (voice is not { } v || doc is not { } song || plan is not { } was || session() is not { } current) return;
        if (parsed.Diagnostics.FirstOrDefault(d => d.Severity == Severity.Error) is { } wrong)
        {
            SayUnreadable(wrong);
            return;
        }

        KnowLate(current, v);
        // a sound under a placed block that plays from its take takes no edit where it plays
        if (cutTakes.Changed(lastRead?.Doc, parsed) is { } cutSound)
        {
            Relisten($"the sound of {cutSound} changed, and a placed block reads its take");
            return;
        }

        // W-9: an edit of notes alone goes to the instruments that read them, where they play; the tree stays
        if (!hotOnly && lastRead is { } before && ClipsOnly(before.Doc, parsed) is { } clips)
        {
            text = now;
            lastRead = (now, parsed);
            upstream = UpstreamPrint(parsed, was, liveInstruments);
            _ = RenoteOrRelisten(current, song, now, parsed, was, v, clips);
            return;
        }

        if (hotOnly && HotChanged(parsed, was.Target) is { } hotWhy)
        {
            Relisten(hotWhy);   // W63: the changed blocks run live now (or are rebuilt beside the playing tree when the path is too big)
            return;
        }

        // no twin takes other bar lines while it plays: the tree is made again, at the bar that is heard
        if (lastRead is { } heardAt && TempoChanged(heardAt.Doc, parsed))
        {
            Relisten("the tempo or the meter changed", DragRelistenDelay);
            return;
        }

        // R3: the plan as it plays (after the budget and any cut), so a cut or a stepped block is not a change of shape at every edit
        (FusePlan? next, string? remake) = EditOf(parsed, current.Spec, was, upstream, played, FuseSettings.Current, liveInstruments);
        if (next is null || remake is not null)
        {
            // W35: the tree is made again, from the place it plays (a block under the chain: its take or notes from the cache when they are the same)
            Relisten(remake ?? "the chain changed shape");
            return;
        }

        AmpleDocument? had = lastRead?.Doc;
        text = now;
        lastRead = (now, parsed);
        foreach (BlockNode node in parsed.Blocks.Where(b => b.Type is "mixer" or "bus" or "send" && !b.Skipped))
        {
            v.Turn(node, FuseParameters.Of(node, current.Spec, songVersion: AmpleVersions.Of(parsed)), Modes.Of(node, parsed));   // a mixer that is not in the tree is left alone
        }

        TurnInstruments(current, v, parsed);   // plan/pulse-live P2: the values of a live instrument are taken while it plays

        SayMeasuredBefore(next, was, parsed, current.Spec);
        SayMeasuredAfter([.. liveInstruments.Where(name => PrintOf(had, name) != PrintOf(parsed, name))], next, was, parsed);
        bool changedBelow = false;
        foreach (string live in next.AllLive().Distinct(StringComparer.Ordinal).ToList())
        {
            BlockNode node = parsed.Blocks.First(b => b.Name == live);
            string print = Fingerprint(node);
            bool measuredLive = StreamingEffects.Measured(node.Type);
            if (changedBelow && measuredLive && stale.Add(live))
            {
                // W30, Z63: the gain or the noise floor was measured on the take of its input, which no longer sounds like that
                Log("warning", $"{live}: its input changed live; it keeps what was measured on the take until Listen again (the build measures it again)", live);
                PublishStates(was, parsed);
            }

            if (values.GetValueOrDefault(live) == print) continue;   // unchanged: its effect keeps its state (a delay keeps ringing)
            if (node.Type == "vocoder" && v.Turn(node, FuseParameters.Of(node, current.Spec, songVersion: AmpleVersions.Of(parsed)), Modes.Of(node, parsed)))
            {
                values[live] = print;   // it plays on with the new values; its own scales are measured next to the sound and move in on a bar line
                continue;
            }

            if (node.Type is "vocoder" or "convolution")
            {
                // W28, W29: the scales or the impulse response belong to the values they were measured with: the tree is made again
                Relisten($"{live} changed: what it needs is measured again");
                return;
            }

            changedBelow |= !measuredLive;
            values[live] = print;
            if (!v.Turn(node, FuseParameters.Of(node, current.Spec, songVersion: AmpleVersions.Of(parsed)), Modes.Of(node, parsed)) && !next.Live.Contains(live))
            {
                Relisten($"{live} changed: its branch is made again");
                return;
            }
        }
    }

    // the bottom of a chain: the take of its source (looping over its length), or a live mix of the inputs' chains; whether the engine sees it as mono
    // Z50: an instrument that was planned live but has to play from its take is added to toTake with the reason
    /// <summary>Why an instrument whose notes were made has no live twin: an extra output (out2 to out5) is named, as the plugin does not give it live here.</summary>
    /// <param name="source">The instrument block.</param>
    /// <param name="output">The output the chain reads from it, or null for its main output.</param>
    /// <returns>The reason the take plays.</returns>
    internal static string NoTwinReason(string source, string? output, string? refused = null) => StreamingInstruments.IsAuxOutput(output)
        ? $"{source} reads {output}, which its plugin does not give live here: it plays from its take."
        : refused is null ? $"{source} has no live twin here: it plays from its take." : $"{source} has no live twin here ({refused}): it plays from its take.";

    private static async Task<(IFuseInput? Input, bool Mono, string Message)> BottomAsync(
        IFuseProject current, string path, string text, AmpleDocument parsed, FusePlan plan, int rate, int channels, List<Stream> opened,
        IDictionary<string, string>? toTake)
    {
        CancellationToken stop = StopOf(current);   // of now: after Stop the next Play has another
        // M25: the block a keyboard plays (and the silence of a key): its live sound is the source
        if (LiveSource.Value is { } played && plan.Inputs is not { Count: > 0 } && played(plan.Source, plan.SourceOutput) is { } hand) return (hand.Input, hand.Mono, string.Empty);

        // an effect placed at another bar than its sound, or with at/for after a mixer: its own bars of that sound, which is a chain of its own
        if (plan.Cut is not null)
        {
            return await CutBottomAsync(current, path, text, parsed, plan, rate, channels, opened, toTake) is { } cut
                ? (cut, cut.Voices[0].MonoOut, string.Empty) : (null, false, $"The sound under {plan.Target} could not be built.");
        }

        // P8: an import-amplet plays its song live: the song's own tree from the bar the block starts at, for the block's bars (as its take)
        if (plan.Imported is { } imported && parsed.Blocks.FirstOrDefault(b => b.Name == plan.Source) is { Parts.Count: <= 1 } importer)
        {
            Ample.Engine.Engine.ImportedSong song = imported.Song;
            StreamTiming outer = FusePlan.TimingOf(parsed, rate);
            StreamTiming innerTime = FusePlan.TimingOf(song.Doc, rate);   // both songs may change tempo: their bars are counted on their own clocks
            long skip = FramesOf(innerTime, 1, song.FirstBar - 1);
            long length = importer.Parts is [var part] ? FramesOf(outer, part.At, part.Length) : long.MaxValue;
            if (song.EndBar is int end) length = Math.Min(length, FramesOf(innerTime, song.FirstBar, end - song.FirstBar));   // bars or section: no further
            long offset = (importer.Parts is [var at] ? FramesOf(outer, 1, at.At - 1) : 0) - skip;   // a frame of this song minus that frame of the imported song
            // Pulse: the imported song's takes and background builds live in a child of its own (the takes are keyed by block name, per song)
            IFuseProject inner = current is PulseProject pulse ? pulse.ChildFor(song.Path, offset) : current;
            if (await SubVoiceAsync(inner, song.Path, song.Text, song.Doc, imported.Plan, rate, channels, opened, toTake, unplaced: true) is { } branch)
            {
                return (new ImportedInput(branch, length, skip), branch.MonoOut, string.Empty);
            }

            toTake?.TryAdd(plan.Source, $"The song {plan.Source} imports could not be played live: it plays from its take.");
        }

        // a block that plays its input in another order (FuseChainHost.Time.cs); when that cannot be, its take plays, with the reason
        if (plan.Timed is not null)
        {
            (TimeSource? turned, string noTurn) = await TimeBottomAsync(current, path, text, parsed, plan, rate, channels, opened, toTake);
            if (turned is not null) return (turned, ExpectedMono(parsed, current.Spec, plan with { Live = [] }), string.Empty);
            toTake?.TryAdd(plan.Source, $"{plan.Source} plays from its take: {noTurn}");
            plan = plan with { Timed = null, Inputs = null };
        }

        // the controls that steer a mixer, a bus, a send or an instrument; when one of them has no content the take of the block plays, with the reason
        (SteeredValues? steered, bool worked) = (null, true);
        if (plan.Cut is null && (plan.Inputs is { Count: > 0 } || plan.PlaysOwn || plan.NotesFrom is not null) && parsed.Blocks.FirstOrDefault(b => b.Name == plan.Source) is { } source
            && ControlLines.Of(source, current.Spec).Count > 0)
        {
            steered = await SteeredAsync(current, path, text, parsed, source);
            worked = steered is not null;
            if (!worked) toTake?.TryAdd(plan.Source, $"A control of {plan.Source} could not be worked out: it plays from its take.");
        }

        if (worked && plan.Inputs is { Count: > 0 } sendInputs && parsed.Blocks.FirstOrDefault(b => b.Name == plan.Source) is { Type: "send" } sendBlock)
        {
            // the inputs are made side by side (a song of 300 blocks waited for each in turn)
            if (await SubVoicesAsync(current, path, text, parsed, sendInputs, rate, channels, opened, toTake) is not { } sent)
            {
                return (null, false, $"An input of {plan.Source} could not be built.");
            }

            bool sentMono = sent.Values.All(v => v.MonoOut);
            // the send is as long as the build makes it (a control that is connected counts too), or as its longest input: a shorter one is silent after its end and does not
            // begin again under it
            if (current is not PulseProject)
            {
                long longest = Math.Max(FuseChainVoice.LongestLap([.. sent.Values]), SendFrames(current, parsed, sendBlock, FusePlan.TimingOf(parsed, rate)));
                foreach (FuseChainVoice v in sent.Values) v.LastUntil(longest);
            }

            Ample.Audio.Engine.FloatMode mode = Ample.Audio.Engine.TakePrecision.ModeOf(parsed.Project?.FloatTakes == true, parsed.Project?.FloatAll == true);
            bool sentFloat = Ample.Audio.Engine.TakePrecision.MakesFloat(sendBlock, mode);   // ample 3: Build sums a send in float, from 16-bit inputs too
            // W10: heavy inputs on workers
            SendSource sum = new(sendBlock, sent, plan.SourceOutput == "send", workers: FuseWorkers.ForStudio, floats: sentFloat,
                timing: FusePlan.From(FusePlan.TimingOf(parsed, rate), sendBlock, parsed, current.Spec, current.ProjectRoot),   // its curves count from the bar where it begins
                silent: SilentLines.Shared.At(path, plan.Source), steered: steered);
            return (sum, sentMono, string.Empty);
        }

        // the join: its inputs one after the other, each a live chain on its own time; when their lengths are not known its take plays, with the reason
        if (plan.Inputs is { Count: > 0 } joinInputs && parsed.Blocks.FirstOrDefault(b => b.Name == plan.Source) is { Type: "join" } joinBlock)
        {
            if (await SubVoicesAsync(current, path, text, parsed, joinInputs, rate, channels, opened, toTake) is not { } parts)
            {
                return (null, false, $"An input of {plan.Source} could not be built.");
            }

            Ample.Audio.Engine.FloatMode joinMode = Ample.Audio.Engine.TakePrecision.ModeOf(parsed.Project?.FloatTakes == true, parsed.Project?.FloatAll == true);
            bool monoJoin = Ample.Audio.Engine.ChannelMode.Of(joinBlock, parsed) == "mono";
            (JoinSource? joined, string reason) = JoinSource.Create(
                joinBlock, FuseParameters.Of(joinBlock, current.Spec, songVersion: AmpleVersions.Of(parsed)), parts, FusePlan.TimingOf(parsed, rate),
                Ample.Audio.Engine.TakePrecision.MakesFloat(joinBlock, joinMode), monoJoin, FuseWorkers.ForStudio);
            if (joined is not null) return (joined, monoJoin, string.Empty);   // Build writes a stereo file for a join; only its channel mode makes it mono
            foreach (FuseChainVoice part in parts.Values) part.RetireAll();
            toTake?.TryAdd(plan.Source, $"{plan.Source} {reason}");
        }
        else if (worked && plan.Inputs is { Count: > 0 } inputs && parsed.Blocks.FirstOrDefault(b => b.Name == plan.Source) is { } mixer)
        {
            if (await SubVoicesAsync(current, path, text, parsed, inputs, rate, channels, opened, toTake) is not { } voices)
            {
                return (null, false, $"An input of {plan.Source} could not be built.");
            }

            bool allMono = voices.Values.All(v => v.MonoOut);

            // one lap for all inputs, as at the send above: beside a mix whose take has a tail, the other inputs would begin again before it and leave their bars
            if (current is not PulseProject)
            {
                long longest = FuseChainVoice.LongestLap([.. voices.Values]);
                foreach (FuseChainVoice v in voices.Values) v.LastUntil(longest);
            }

            string? sides = mixer.Parameters.FirstOrDefault(p => p.Name == "channels")?.Value.Trim().Trim('"');
            bool oneSide = sides == "mono" || (allMono && sides != "stereo" && !LiveTwins.Places(mixer));
            MixSource sum = new(
                // takes float: a float sum
                mixer, voices, workers: FuseWorkers.ForStudio, floatTakes: parsed.Project?.FloatTakes == true, timing: FusePlan.TimingOf(parsed, rate), turnsPans: !oneSide,
                silent: SilentLines.Shared.At(path, plan.Source), steered: steered);
            return (sum, oneSide, string.Empty);
        }

        // W19: a SoundFont twin learns the level of its take when it is made (a pass over its voices), so it is made off this thread
        if (worked && plan.PlaysOwn && parsed.Blocks.FirstOrDefault(b => b.Name == plan.Source) is { } own)
        {
            // W20: drums play live from their own text, nothing is built; Z50: without a twin the take plays, and the board says TAKE with the reason
            (IReadOnlyDictionary<string, byte[]>? ownCuts, string ownWhy) = await ChokeNotesAsync(current, path, text, parsed, own, rate);   // a drum block in a choke group
            string? refused = null;
            if (ownWhy.Length == 0 && await Task.Run(() => TwinRefusal.Of(
                () => FuseInstruments.Create(
                    current.Spec, current.ProjectRoot, parsed, own, null, rate, current.Measures, chokeInputs: ownCuts, output: plan.SourceOutput, trackers: TreeTrackers.Value,
                    steered: steered),
                why => refused = why)) is { } self
                && await StreamingInstruments.WhenReady(self))
            {
                InstrumentInput input = new(self, rate, channels) { Output = plan.SourceOutput, Cuts = ownCuts, Steered = steered };
                return (input, input.Mono, string.Empty);
            }

            toTake?.TryAdd(plan.Source, WhyTrackerTake(own, current.ProjectRoot, TreeTrackers.Value?.Racks) is { } held
                ? $"{plan.Source} plays from its take: {held}."
                : ownWhy.Length > 0 ? $"{plan.Source} plays from its take: {ownWhy}"
                : NoTwinReason(plan.Source, null, refused));
        }

        if (worked && plan.NotesFrom is { } notes && parsed.Blocks.FirstOrDefault(b => b.Name == plan.Source) is { } instrument)
        {
            // W18: the instrument plays live from the notes of the block that makes them (a small build); when that fails its take plays (Z50: with the reason)
            (byte[]? data, _, string why) = await DataAsync(current, path, text, notes.Block, notes.Output);
            // a synth 2.0 that follows its key gets the key's take, the bytes the build hands it (the plan keeps it live only when that take is not placed or shifted)
            byte[]? key = null;
            if (data is not null && plan.KeyFrom is { } keyFrom)
            {
                (key, _, string keyWhy) = await DataAsync(current, path, text, keyFrom.Block, keyFrom.Output);
                if (key is null) (data, why) = (null, keyWhy);
            }

            // a sampler 2.0 that notes cut (a clip under its choke input, its choke group): those clips are built too, so its twin cuts where Build cuts
            (IReadOnlyDictionary<string, byte[]>? cuts, string cutWhy) = data is null ? (null, string.Empty) : await ChokeNotesAsync(current, path, text, parsed, instrument, rate);
            string? refused = null;
            if (data is not null && cutWhy.Length == 0
                && await Task.Run(() => TwinRefusal.Of(
                    () => FuseInstruments.Create(
                        current.Spec, current.ProjectRoot, parsed, instrument, data, rate, current.Measures, key, cuts, plan.SourceOutput, TreeTrackers.Value, steered),
                    said => refused = said)) is { } live
                && await StreamingInstruments.WhenReady(live))
            {
                // P2: a knob makes its twin again from these notes and key; a live block the key is made from does not change on its own (KeyReads)
                InstrumentInput input = new(live, rate, channels, data)
                {
                    Output = plan.SourceOutput,
                    Cuts = cuts,
                    Steered = steered,
                    Key = key,
                    KeyReads = key is null ? null : KeyReadsOf(parsed, plan.KeyFrom!.Value.Block),
                };
                return (input, input.Mono, string.Empty);
            }

            toTake?.TryAdd(plan.Source, data is null
                ? why == PulseProject.NotesPending ? plan.Source + UntilThePass : $"The notes of {plan.Source} could not be made ({why.TrimEnd('.')}): it plays from its take."
                : cutWhy.Length > 0 ? $"{plan.Source} plays from its take: {cutWhy}"
                : NoTwinReason(plan.Source, plan.SourceOutput, refused));
        }

        if (stop.IsCancellationRequested) return (null, false, Ended);   // notes that were ended are no reason to build the take
        // Z62: the output the chain reads (a send's send), not only the block's main sound
        string? reads = PortRead(current.Spec, parsed, plan);
        (WaveSource? sound, string message) = await BuildLogged(current, path, text, plan.Source, reads);
        if (sound is null) return (null, false, message);
        Stream stream = await Task.Run(() => current.OpenBlockSound(sound, CancellationToken.None));
        opened.Add(stream);
        NAudio.Wave.WaveFileReader reader = new(new StreamView(stream));
        TakeStream take = new(reader, rate, channels, "fuse " + plan.Source);
        take.SetLoop(0, take.LengthFrames);
        bool standIn = IsStandIn(sound) && plan.Inputs is not { Count: > 0 };
        bool monoTake = standIn ? ExpectedMono(parsed, current.Spec, plan with { Live = [] }) : reader.WaveFormat.Channels == 1;   // item 4: as it will be
        return (new TakeInput(take), monoTake, string.Empty);
    }

    // the bars of a sound that a placed effect reads (FusePlan.Cut). The chain of the sound stands at another place than the rest of the tree, so it shares no branch with it
    private static async Task<CutSource?> CutBottomAsync(
        IFuseProject current, string path, string text, AmpleDocument parsed, FusePlan plan, int rate, int channels, List<Stream> opened, IDictionary<string, string>? toTake)
    {
        FusePlan under = await UnderCutAsync(current, path, text, parsed, plan.Inputs![FusePlan.CutPort], rate, TreeCuts.Value);
        (int start, int first, int bars) = plan.Cut!.Value;
        // set for this chain only: what an async method sets here does not flow back to its caller
        TreeShare.Value = current is PulseProject ? Shares.Of(under) : null;
        // a sound that is also read elsewhere has its meters there, over the whole song
        if (parsed.Blocks.Count(b => !b.Skipped && b.Froms.Any(f => !f.Disabled && f.Block == under.Target)) > 1) (BranchMeters.Value, HeldMeters.Value) = (null, null);
        if (await MakeSubVoiceAsync(current, path, text, parsed, under, rate, channels, opened, toTake, unplaced: true) is not { } sound) return null;
        StreamTiming timing = FusePlan.TimingOf(parsed, rate);
        long skip = first >= start ? FramesOf(timing, start, first - start) : -FramesOf(timing, first, start - first);
        bool arranged = parsed.Blocks.FirstOrDefault(b => b.Name == under.Target) is { } block && EffectWindow.IsArranged(block, parsed.Blocks, []);
        // a sound on the time of the song lasts as long as the song; another one its own length, after which it would begin again
        long lasts = arranged ? FramesOf(timing, 1, BuildSongBars(parsed, current)) : sound.LoopFrames is var own and > 0 ? own : long.MaxValue;
        return new CutSource(sound, skip, FramesOf(timing, first, bars), lasts, WarmUpOf(current, parsed, under, rate), FuseWorkers.ForStudio);
    }

    // the voice of a branch (a key or a mixer input): its bottom, its live blocks as twins, its own keys; null when something cannot be built; the
    // instruments that play from their take after all go into toTake (Z50)
    internal static async Task<FuseChainVoice?> SubVoiceAsync(
        IFuseProject current, string path, string text, AmpleDocument parsed, FusePlan keyPlan, int rate, int channels, List<Stream> opened,
        IDictionary<string, string>? toTake = null, bool unplaced = false)
    {
        if (!unplaced && TreeShare.Value is { } shares && shares.Wanted(keyPlan) is { } signature)
        {
            // PULSE2: the same branch in several places of the tree is made once; every place reads it through a tap
            TaskCompletionSource<SharedBranch?> mine = new(TaskCreationOptions.RunContinuationsAsynchronously);
            Task<SharedBranch?> made = shares.Made.GetOrAdd(signature, mine.Task);
            if (ReferenceEquals(made, mine.Task))
            {
                FuseChainVoice? once = null;
                try
                {
                    once = await MakeSubVoiceAsync(current, path, text, parsed, keyPlan, rate, channels, opened, toTake);
                }
                finally
                {
                    mine.SetResult(once is null ? null : new SharedBranch(once));
                }
            }

            return await made is { } hub ? hub.Tap(keyPlan.Target) : null;
        }

        return await MakeSubVoiceAsync(current, path, text, parsed, keyPlan, rate, channels, opened, toTake, unplaced);
    }

    // the meters of the strips of a mixer or bus at the bottom of a chain
    private static IReadOnlyList<(string Key, BlockMeter Meter)> LanesOf(IFuseInput bottom) => (bottom is PlacedInput placed ? placed.Inner : bottom) is MixSource mix ? mix.Lanes : [];

    // tests: called when a branch's meter is about to be put in a set of meters
    internal static Action<string>? MeterAdding;

    // set while a tree is made by the host: where a branch puts the meters of its live blocks (null: nowhere, as in the tests and the clip launcher)
    private static readonly AsyncLocal<Action<string, BlockMeter>?> BranchMeters = new();

    // set while a Pulse branch is made again: its meters (and those of the branches under it) wait here until it is heard (FuseChainVoice.Heard)
    private static readonly AsyncLocal<List<(string Block, BlockMeter Meter)>?> HeldMeters = new();

    /// <summary>Starts a new set of meters for a tree that is made now (tests: what ListenCoreAsync does before and after it makes the tree).</summary>
    /// <returns>Where a branch puts its meters.</returns>
    internal Action<string, BlockMeter> StartBranchMeters()
    {
        BranchMeterSink sink = new(this);
        sink.Open();
        BranchMeters.Value = sink.Add;
        HeldMeters.Value = null;
        return sink.Add;
    }

    // the meters of one tree: a set of its own, filled while the tree is made (the old tree still plays with the host's set) and made the host's set when
    // the tree takes over; a branch made again later (Pulse) writes into the set of its own tree, which a newer tree or a stop has already replaced
    private sealed class BranchMeterSink(FuseChainHost host)
    {
        private readonly System.Collections.Concurrent.ConcurrentDictionary<string, BlockMeter> set = new(StringComparer.Ordinal);

        public void Add(string block, BlockMeter meter)
        {
            MeterAdding?.Invoke(block);
            set[block] = meter;
        }

        public void Open() => Volatile.Write(ref host.meters, set);
    }

    // set while a Pulse tree is made: the branches it makes once (PULSE2)
    private static readonly AsyncLocal<Shares?> TreeShare = new();

    // set while a tree is made: the players its trackers share (the lanes of one block play once); null: each has its own
    private static readonly AsyncLocal<Ample.Audio.Tracker.TrackerTileTable?> TreeTrackers = new();

    /// <summary>Lets the chains that are made from here on in this flow share the players of their trackers (a set of clips; listening to a block does it itself).</summary>
    /// <param name="table">The players.</param>
    internal static void ShareTrackers(Ample.Audio.Tracker.TrackerTileTable? table) => TreeTrackers.Value = table;

    // the branches of one tree that are used in more than one place (by signature) and the ones made so far
    internal sealed class Shares
    {
        private readonly HashSet<string> twice;

        private Shares(HashSet<string> twice) => this.twice = twice;

        public System.Collections.Concurrent.ConcurrentDictionary<string, Task<SharedBranch?>> Made { get; } = new(StringComparer.Ordinal);

        public static Shares? Of(FusePlan root)
        {
            Dictionary<string, int> seen = new(StringComparer.Ordinal);
            void Walk(FusePlan p)
            {
                foreach (FusePlan sub in (p.Inputs?.Values ?? []).Concat(p.Keys?.Values ?? []))
                {
                    string sig = sub.Signature();
                    seen[sig] = seen.GetValueOrDefault(sig) + 1;
                    Walk(sub);
                }
            }

            Walk(root);
            HashSet<string> twice = [.. seen.Where(s => s.Value > 1).Select(s => s.Key)];
            return twice.Count > 0 ? new Shares(twice) : null;
        }

        public string? Wanted(FusePlan plan)
        {
            string sig = plan.Signature();
            return twice.Contains(sig) ? sig : null;
        }
    }

    private static async Task<FuseChainVoice?> MakeSubVoiceAsync(
        IFuseProject current, string path, string text, AmpleDocument parsed, FusePlan keyPlan, int rate, int channels, List<Stream> opened,
        IDictionary<string, string>? toTake, bool unplaced = false)
    {
        HashSet<string>? waits = current is PulseProject ? PulseProject.BeginWaits() : null;   // PULSE2: what this branch waits for
        Ample.Audio.Tracker.TrackerTileTable? trackers = TreeTrackers.Value;
        (CancellationToken? clips, CancellationToken? ofSong) = (ClipStop.Value, SongStop.Value);
        Action<string, BlockMeter>? meterSink = BranchMeters.Value;   // read once here: the branch made again later gets it in its closure
        CutTakes? cuts = TreeCuts.Value;
        TreeTurns? turns = TurnsOfTree.Value;
        List<(string Block, BlockMeter Meter)>? held = HeldMeters.Value;   // in a branch made again: its meters wait until it is heard
        using IDisposable? making = (current as PulseProject)?.Unmark(keyPlan.Source);   // Pulse: whether its source is there is asked again below (until it is made)
        CancellationToken stop = StopOf(current);
        (IFuseInput? bottom, bool mono, _) = await BottomAsync(current, path, text, parsed, keyPlan, rate, channels, opened, toTake);
        if (bottom is null) return null;
        // an input that is placed gets its silence from its place (Placed), up to the lap of the song
        if (unplaced || keyPlan.PlacedBar < 1 || bottom is MixSource) bottom = await WithTailAsync(current, path, text, parsed, keyPlan, rate, bottom);
        if (stop.IsCancellationRequested)
        {
            bottom.RetireAll();   // without the length of its tail, and nobody waits for it
            return null;
        }

        long placedAt = unplaced ? 0 : Placed(current, parsed, keyPlan, rate, ref bottom);   // placed as the build places it (FuseChainHost.Pulse.cs); H2: a clip plays on its own time
        Dictionary<string, FuseChainVoice> keys = new(StringComparer.Ordinal);
        foreach ((string keyed, FusePlan inner) in keyPlan.Keys ?? new Dictionary<string, FusePlan>())
        {
            if (await SubVoiceAsync(current, path, text, parsed, inner, rate, channels, opened, toTake) is not { } v) return null;
            keys[keyed] = v;
        }

        StreamTiming timing = FusePlan.TimingOf(parsed, rate);
        if (await AnalysesAsync(current, path, text, parsed, keyPlan) is not { } measured) return null;
        List<(string, IStreamingEffect, BlockMeter)> stages = [];
        List<(string Block, BlockMeter Meter)> mine = [.. LanesOf(bottom)];
        Dictionary<string, FuseChainVoice.Maker> makers = new(StringComparer.Ordinal);
        foreach (string live in keyPlan.Live)
        {
            BlockNode node = parsed.Blocks.First(b => b.Name == live);
            Func<string, string> blockValues = FuseParameters.Of(node, current.Spec, songVersion: AmpleVersions.Of(parsed));   // a distortion's oversample by its block's version
            if (MakeEffect(current.Spec, node, blockValues, rate, channels, mono, FusePlan.From(timing, node, parsed, current.Spec, current.ProjectRoot), keys.ContainsKey(live), keyPlan, measured,
                Modes.Of(node, parsed), current.ProjectRoot) is not { } effect)
            {
                bottom.RetireAll();   // Z70: a branch without a twin is not built (the caller says so) rather than a stage without an effect
                return null;
            }

            BlockMeter meter = new();   // made with the branch, not per buffer: the audio thread only writes its peaks
            mine.Add((live, meter));
            stages.Add((live, effect, meter));
            makers[live] = MakerOf(
                current.Spec, rate, channels, mono, FusePlan.From(timing, node, parsed, current.Spec, current.ProjectRoot), keys.ContainsKey(live), keyPlan, measured, current.ProjectRoot);
            mono = StreamingEffects.MonoAfter(node.Type, blockValues, keyPlan.OutputOf(live), mono, Modes.Of(node, parsed), keyPlan.SectionsOf(live));
        }

        FuseChainVoice branch = new(bottom, stages, keys: keys, workers: FuseWorkers.ForStudio)
        {
            MonoOut = mono,
            PlacedAt = placedAt,
            SourceBlock = keyPlan.Source,
            Echoes = TimeLength.Echoes(current.Spec, current.ProjectRoot, parsed, keyPlan, rate, last: !unplaced && keyPlan.PlacedBar > 0),
        };
        foreach ((string name, FuseChainVoice.Maker make) in makers) branch.Makers[name] = make;
        // only a branch that was made puts its meters in: in the set of its tree, or held until the branch made again is heard
        if (held is not null)
        {
            lock (held) held.AddRange(mine);
        }
        else if (meterSink is not null)
        {
            foreach ((string block, BlockMeter meter) in mine) meterSink(block, meter);
        }

        // Pulse: a branch whose notes or take are not there yet comes in on its own when they are (SwapInput); the rest of the tree is not made again
        return current is PulseProject pulse
            ? pulse.Later(keyPlan.Source, branch, async () =>
            {
                TreeShare.Value = null;   // made again on its own: never a tap of the tree it was in
                (ClipStop.Value, SongStop.Value) = (clips, ofSong);
                TreeCuts.Value = cuts;
                TurnsOfTree.Value = turns;
                TreeTrackers.Value = trackers;   // but its tracker goes on with the player of the tree
                BranchMeters.Value = meterSink;   // its meters go where the first ones went (the closure runs where no tree is being made)
                List<(string Block, BlockMeter Meter)> again = [];
                HeldMeters.Value = again;   // and only once it is heard: the old branch plays (and is metered) until the bar line
                FuseChainVoice? remade = await MakeSubVoiceAsync(current, path, text, parsed, keyPlan, rate, channels, pulse.Streams, null, unplaced);
                if (remade is not null && meterSink is { } sink)
                {
                    remade.Heard = () =>
                    {
                        lock (again)
                        {
                            foreach ((string block, BlockMeter meter) in again) sink(block, meter);
                        }
                    };
                }

                if (remade is not null) turns?.Follow(remade);
                return remade;
            }, waits)
            : branch;
    }

    /// <summary>Gets the dispatcher of the calling thread when it has one (the thread of the window), without making one.</summary>
    /// <returns>The dispatcher, or null on a thread that has none.</returns>
    internal static System.Windows.Threading.Dispatcher? WindowThread() => System.Windows.Threading.Dispatcher.FromThread(Thread.CurrentThread);

    /// <summary>Makes a call that runs on the thread of a dispatcher, whatever thread calls it.</summary>
    /// <param name="ui">The dispatcher.</param>
    /// <param name="say">What is called there.</param>
    /// <returns>The call.</returns>
    internal static Action<string, string> OnThread(System.Windows.Threading.Dispatcher ui, Action<string, string> say) => (first, second) =>
    {
        if (ui.CheckAccess()) say(first, second);
        else ui.BeginInvoke(() => say(first, second));
    };

    /// <summary>W66: after a seek the chain plays its state warm again from up to two seconds before the place, as long as the longest memory of its live blocks.</summary>
    /// <param name="current">The project.</param>
    /// <param name="parsed">The song.</param>
    /// <param name="made">The plan.</param>
    /// <param name="rate">The rate of the tree.</param>
    /// <returns>The frames.</returns>
    internal static int WarmUpOf(IFuseProject current, AmpleDocument parsed, FusePlan made, int rate)
    {
        ArgumentNullException.ThrowIfNull(current);
        ArgumentNullException.ThrowIfNull(parsed);
        ArgumentNullException.ThrowIfNull(made);
        return Math.Min(2 * rate, Longest(made));

        // each branch is asked itself: a plan knows the sections of its own live blocks only
        int Longest(FusePlan plan) => plan.Live.Select(b => MemoryOf(current, parsed, plan, b, rate))
            .Concat((plan.Inputs?.Values ?? []).Concat(plan.Keys?.Values ?? []).Select(Longest)).DefaultIfEmpty(0).Max();
    }

    private static int MemoryOf(IFuseProject current, AmpleDocument parsed, FusePlan made, string block, int rate) =>
        parsed.Blocks.FirstOrDefault(n => n.Name == block) is { } n
            ? StreamingEffects.MemoryOf(n.Type, FuseParameters.Of(n, current.Spec, AmpleVersions.Of(parsed)), rate, made.SectionsOf(n.Name)) : 0;

    private static FuseChainVoice.Maker MakerOf(
        SpecData spec, int rate, int channels, bool mono, StreamTiming timing, bool keyed, FusePlan plan, IReadOnlyDictionary<string, NormalizeAnalysis> measured,
        string? projectRoot) =>
        (node, values, mode) => MakeEffect(spec, node, values, rate, channels, mono, timing, keyed, plan, measured, mode, projectRoot);

    // the twin of a live block: a normalize from its measured input (W30), an approximation where the plan chose one (W11), else the exact twin
    // (projectRoot: the folder of the project; null makes no twin for a block that runs a program of the machine, its take plays)
    internal static IStreamingEffect? MakeEffect(
        SpecData spec, BlockNode node, Func<string, string> values, int rate, int channels, bool mono, StreamTiming timing, bool keyed, FusePlan plan,
        IReadOnlyDictionary<string, NormalizeAnalysis> measured, string channelMode = "auto", string? projectRoot = null) =>
        // no project folder: not the live sound of a project (a take through a twin, a test), so nothing is said and the effect is exact
        MakeTwin(spec, node, ValuesFor(values, projectRoot), rate, channels, mono, timing, keyed, plan, measured, projectRoot) is { } twin
            ? ChannelFold.Wrap(twin, channelMode, channels) : null;   // Z94: the channel mode of the block

    // What Live does when a part is not ready in time: the setting of the project of this chain, read when an effect asks for it. No project: as a project
    // without the setting.
    // the values of a block as a live effect of a project gets them: with what its own project says about a part that is not ready
    internal static Func<string, string> ValuesFor(Func<string, string> values, string? projectRoot) =>
        string.IsNullOrEmpty(projectRoot) ? values : LiveNotReady.With(values, () => NotReadyOf(projectRoot));

    // The file is read at most once a second per project: a knob that is dragged makes an effect many times a second.
    internal static string? NotReadyOf(string? projectRoot)
    {
        if (string.IsNullOrEmpty(projectRoot)) return null;
        long now = Environment.TickCount64;
        if (NotReadyRead.TryGetValue(projectRoot, out (long At, string? Value) had) && now - had.At < NotReadyKeptMs) return had.Value;
        string? read = Ample.Engine.Modules.ModuleService.ProjectSettingsAt(projectRoot)?.LiveNotReady;
        NotReadyRead[projectRoot] = (now, read);
        return read;
    }

    internal const int NotReadyKeptMs = 1000;

    private static readonly System.Collections.Concurrent.ConcurrentDictionary<string, (long At, string? Value)> NotReadyRead = new(StringComparer.OrdinalIgnoreCase);

    private static IStreamingEffect? MakeTwin(
        SpecData spec, BlockNode node, Func<string, string> values, int rate, int channels, bool mono, StreamTiming timing, bool keyed, FusePlan plan,
        IReadOnlyDictionary<string, NormalizeAnalysis> measured, string? projectRoot)
    {
        timing = LiveTwins.TimingOf(node, timing);
        if (node.Type == "normalize")
        {
            return measured.TryGetValue(node.Name, out NormalizeAnalysis? analysis) ? StreamingEffects.Normalize(values, analysis, channels, timing) : null;
        }

        if (node.Type == "denoise")
        {
            // Z63: the noise floor was learnt once on the take of its input
            if (!measured.TryGetValue(node.Name, out NormalizeAnalysis? input)) return null;
            return input.Denoise is { } taken ? StreamingEffects.Denoise(values, taken, channels, timing)
                : input.Later is { } later ? StreamingEffects.DenoiseLater(values, later, rate, channels, timing) : null;
        }

        if (node.Type is "vocoder" or "convolution")
        {
            // W29: the scales measured on the takes of its voice and carrier; W28: the impulse response read from its file
            if (!measured.TryGetValue(node.Name, out NormalizeAnalysis? read)) return null;
            return read.Vocoder is { } voiced ? StreamingEffects.Vocoder(values, voiced, channels, timing, read.Later)
                : read.Impulse is { } impulse ? StreamingEffects.Convolution(Pieces(FuseBudget.ReaderOf(plan, node.Name, values), impulse), impulse, channels, timing) : null;   // Z98
        }

        // the controls and the notes were worked out by AnalysesAsync; W4: a block the budget stepped down gets the value of its cheaper strategy (a limiter's shorter look-ahead).
        // Whether it reads a control is asked of the block itself, in both forms a song writes one: a caller that has no analysis of this block gets no twin for it
        NormalizeAnalysis? found = measured.GetValueOrDefault(node.Name);
        return LiveTwins.Effect(
            node, values, rate, channels, mono, timing, keyed, plan, SectionsFor(plan, node), ControlLines.Of(node, spec).Count > 0 || found?.ControlLost == true, found?.Steered,
            found?.RingNotes, projectRoot is null ? null : new EffectHost(projectRoot, node), now => FuseBudget.ReaderOf(plan, node.Name, now));
    }

    // a response longer than the engine's block has no exact twin; the planner lets it through in Pulse alone, where it plays cut in pieces (an approximation)
    private static Func<string, string> Pieces(Func<string, string> values, Ample.Audio.Engine.ConvolutionImpulse impulse) =>
        impulse.Block <= StreamingEffects.MaxConvolutionBlock
            ? values
            : name => name == StreamingEffects.ConvolutionPartition && string.IsNullOrWhiteSpace(values(name))
                ? StreamingEffects.DefaultPartition.ToString(System.Globalization.CultureInfo.InvariantCulture)
                : values(name);

    // the input take of every live normalize (W30) and denoise (Z63) of a plan, measured: the block below it (the one before it in the chain, or the source); null when one
    // cannot be built
    internal static async Task<Dictionary<string, NormalizeAnalysis>?> AnalysesAsync(IFuseProject current, string path, string text, AmpleDocument parsed, FusePlan plan)
    {
        Dictionary<string, NormalizeAnalysis> found = new(StringComparer.Ordinal);
        for (int i = 0; i < plan.Live.Count; i++)
        {
            if (parsed.Blocks.FirstOrDefault(b => b.Name == plan.Live[i] && StreamingEffects.Measured(b.Type)) is not { } measuredBlock) continue;
            if (MeasuresNow.Value.Waits?.Contains(measuredBlock.Name) == true)
            {
                found[plan.Live[i]] = new NormalizeAnalysis(0, null) { Waits = true };
                continue;
            }

            if (MeasuresNow.Value.Borrowed?.Of(measuredBlock.Name) is { } before)
            {
                found[plan.Live[i]] = before;
                continue;
            }

            // a volume (a fade) right under a normalize plays live and gets no take of its own: the normalize measures the take under it, with it applied
            List<BlockNode> through = measuredBlock.Type == "normalize" ? Through(parsed, plan, i) : [];
            int under = i - 1 - through.Count;
            string below = under < 0 ? plan.Source : plan.Live[under];
            string? port = under < 0 ? PortRead(current.Spec, parsed, plan) : null;   // Z62: a normalize on a send's send measures that output, not the main take
            if (measuredBlock.Type == "convolution")
            {
                // W28: the impulse response is read as Build reads it (the Studio builds without an AMPLE folder, so a pack response resolves as there)
                if (await Task.Run(() => ImpulseOf(current, parsed, measuredBlock)) is not { } impulse) return null;
                found[plan.Live[i]] = new NormalizeAnalysis(0, null) { Impulse = impulse };
                continue;
            }

            if (measuredBlock.Type == "vocoder")
            {
                // W29: the voice's take and the carrier's take through the bank once, for the scales Build gets from the whole of them
                if (await VocoderOfAsync(current, path, text, parsed, measuredBlock, below, port) is not { } voiced) return null;
                found[plan.Live[i]] = voiced;
                continue;
            }

            if (current is PulseProject measuring) measuring.MeasuredBy(below, plan.Live[i]);   // its RENDER is the measuring block's, never the fade's
            (WaveSource? sound, _) = await BuildLogged(current, path, text, below, port);
            if (sound is null) return null;
            if (IsStandIn(sound))
            {
                // Pulse has no take under it yet: silence is never measured; 0 dB (a denoise: the sound as it is) until the take lands
                if (current is not PulseProject pulse || measuredBlock.Type is not ("normalize" or "denoise")) return null;
                NormalizeLater later = new();
                found[plan.Live[i]] = NormalizeAnalysis.Provisional(later) with { Guard = MeasuresNow.Value.Learnt?.Guard };
                MeasureWhenLanded(pulse, path, text, parsed, plan, below, port, through, later, measuredBlock);
                continue;
            }

            found[plan.Live[i]] = await Task.Run(() => Measure(current, sound, measuredBlock, parsed, plan, through));
            if (MeasuresNow.Value.Learnt is not { } learnt) continue;
            learnt.Learn(measuredBlock.Name, measuredBlock.Type, found[plan.Live[i]]);
            found[plan.Live[i]] = found[plan.Live[i]] with { Guard = learnt.Guard };
        }

        // the controls the live blocks read, worked out from their takes at once (a block whose controls cannot be had gets no twin: it plays from its take)
        BlockNode[] controlled = [.. plan.Live.Select(n => parsed.Blocks.FirstOrDefault(b => b.Name == n)).OfType<BlockNode>().Where(b => ControlLines.Of(b, current.Spec).Count > 0)];
        SteeredValues?[] bound = await Task.WhenAll(controlled.Select(b => SteeredAsync(current, path, text, parsed, b)));
        for (int i = 0; i < controlled.Length; i++)
        {
            string name = controlled[i].Name;
            found[name] = (found.GetValueOrDefault(name) ?? new NormalizeAnalysis(0, null)) with { Steered = bound[i], ControlLost = bound[i] is null };
        }

        // the notes a ring mod follows; one whose notes cannot be made gets no twin: it plays from its take
        foreach (BlockNode ring in plan.Live.Select(n => parsed.Blocks.FirstOrDefault(b => b.Name == n)).OfType<BlockNode>().Where(b => b.Type == "ringmod"))
        {
            if (await RingNotesOfAsync(current, path, text, parsed, ring) is not { } held) continue;
            found[ring.Name] = (found.GetValueOrDefault(ring.Name) ?? new NormalizeAnalysis(0, null)) with { RingNotes = held };
        }

        return found;
    }

    /// <summary>
    /// The controls a live block reads, worked out as the build does: the data of each control's output (a curve, a follow, a map), then
    /// <see cref="Ample.Audio.Engine.ControlBinding.Resolve"/> over the span the build uses (<see cref="Ample.Engine.Engine.ControlSpan"/>, from bar 1).
    /// </summary>
    /// <param name="current">The project.</param>
    /// <param name="path">The song.</param>
    /// <param name="text">Its text.</param>
    /// <param name="parsed">The parsed song.</param>
    /// <param name="block">The block.</param>
    /// <returns>The points and the bound parameters, or null when a control has no data.</returns>
    internal static async Task<SteeredValues?> SteeredAsync(IFuseProject current, string path, string text, AmpleDocument parsed, BlockNode block)
    {
        ArgumentNullException.ThrowIfNull(current);
        ArgumentNullException.ThrowIfNull(parsed);
        ArgumentNullException.ThrowIfNull(block);
        (string Block, string Output)[] refs = [.. ControlLines.Of(block, current.Spec).Select(r => (r.Block, r.Output)).Distinct()];
        byte[]?[] data = await Task.WhenAll(refs.Select(r => ControlDataAsync(current, path, text, r.Block, r.Output)));
        if (data.Any(d => d is null)) return null;
        Dictionary<(string Block, string Output), byte[]?> content = Enumerable.Range(0, refs.Length).ToDictionary(i => refs[i], i => data[i]);
        return await Task.Run(() => LiveTwins.Steered(current.Spec, parsed, block, content));
    }

    // the data of a control's output: Pulse builds it beside its pass (a control is not a note block of the pass), another project as any block
    private static async Task<byte[]?> ControlDataAsync(IFuseProject current, string path, string text, string block, string output)
    {
        if (current is PulseProject pulse) return await pulse.ControlDataAsync(path, text, block, output).ConfigureAwait(false);
        return (await DataAsync(current, path, text, block, output).ConfigureAwait(false)).Data;
    }

    /// <summary>Whether a take is Pulse's silent stand-in for a take that is not built yet.</summary>
    /// <param name="sound">The take.</param>
    /// <returns>True for a stand-in.</returns>
    internal static bool IsStandIn(WaveSource sound) => sound.DataId.StartsWith(PulseProject.SilentPrefix, StringComparison.Ordinal);

    /// <summary>The volumes right under a normalize in a chain (a fade before the loudness step), from the bottom up: they play live and are measured through.</summary>
    /// <param name="parsed">The song.</param>
    /// <param name="plan">The chain.</param>
    /// <param name="at">The place of the normalize in <see cref="FusePlan.Live"/>.</param>
    /// <returns>The volumes.</returns>
    internal static List<BlockNode> Through(AmpleDocument parsed, FusePlan plan, int at)
    {
        ArgumentNullException.ThrowIfNull(parsed);
        ArgumentNullException.ThrowIfNull(plan);
        List<BlockNode> through = [];
        for (int j = at - 1; j >= (plan.Cut is null ? 0 : 1); j--)   // a volume that reads its own bars of the sound is not the sound with a gain: its own take is measured
        {
            if (parsed.Blocks.FirstOrDefault(b => b.Name == plan.Live[j]) is not { Type: "volume" } volume) break;
            through.Insert(0, volume);
        }

        return through;
    }

    // UI or pool thread: once Pulse built the take under a provisional normalize, it is measured off the audio thread and the gain moves to it
    private static void MeasureWhenLanded(
        PulseProject pulse, string path, string text, AmpleDocument parsed, FusePlan plan, string below, string? port, List<BlockNode> through, NormalizeLater later,
        BlockNode measuredBlock)
    {
        // the take may land between the first ask and the subscription, so it is asked once more after subscribing (Pulse answers from what is ready)
        void Try() => pulse.RunAside(
            async () =>
            {
                (WaveSource? sound, _) = await pulse.BuildBlockAsync(path, text, below, port, CancellationToken.None).ConfigureAwait(false);
                if (sound is null || IsStandIn(sound) || later.Measured is not null) return;
                pulse.Landed -= Landed;
                later.Land(Measure(pulse, sound, measuredBlock, parsed, plan, through));
            },
            "measure " + below);

        void Landed(string block)
        {
            if (block == below) Try();
        }

        pulse.Landed += Landed;
        Try();
    }

    // the analysis of a take for a measured block; a normalize hears it through the live volumes under it first (as the build gives it the faded sound)
    internal static NormalizeAnalysis Measure(
        IFuseProject current, WaveSource sound, BlockNode measuredBlock, AmpleDocument parsed, FusePlan plan, IReadOnlyList<BlockNode> through)
    {
        ArgumentNullException.ThrowIfNull(current);
        ArgumentNullException.ThrowIfNull(measuredBlock);
        using MeasuringLine line = new(measuredBlock.Name, measuredBlock.Type);
        Ample.Audio.Engine.SampleMath math = Ample.Audio.Engine.SampleMath.Of(measuredBlock, AmpleVersions.Of(parsed));
        Func<string, string> values = FuseParameters.Of(measuredBlock, current.Spec, AmpleVersions.Of(parsed));
        using Stream wav = current.OpenBlockSound(sound, CancellationToken.None);
        using NAudio.Wave.WaveFileReader reader = new(wav);
        int ch = reader.WaveFormat.Channels;
        byte[] bytes = new byte[reader.Length];
        int got = reader.Read(bytes, 0, bytes.Length);
        int takeRate = reader.WaveFormat.SampleRate;
        bool floatTake = reader.WaveFormat.Encoding == NAudio.Wave.WaveFormatEncoding.IeeeFloat;
        if (measuredBlock.Type == "denoise")
        {
            // a float take (ample 3) teaches the floor as the floats the build reads
            DenoiseInput learnt = floatTake
                ? new DenoiseInput(FloatChannels(bytes.AsSpan(0, got), ch), takeRate)
                : new DenoiseInput(Ample.Audio.Engine.FloatTake.Channels16(bytes.AsSpan(0, got), ch, false), takeRate);
            learnt.Learn(values, FusePlan.TimingOf(parsed, takeRate).FloatMode);   // here, off the window: the twin finds it made
            return new NormalizeAnalysis(0, null) { Denoise = learnt };
        }

        if (floatTake && through.Count == 0)
        {
            // a float take (ample 3) with no volume under it is analysed as the floats the float blocks read
            return StreamingEffects.Analyse(FloatChannels(bytes.AsSpan(0, got), ch), takeRate, math, values);
        }

        // else a float take is read as the 16-bit step the build's blocks read (the live volumes under it run on 16-bit steps)
        short[][] take = Ample.Audio.Engine.FloatTake.Channels16(bytes.AsSpan(0, got), ch, floatTake);
        foreach (BlockNode volume in through) take = Applied(current, volume, take, takeRate, parsed, plan);
        return StreamingEffects.Analyse(take, takeRate, math, values);
    }

    // a take through the live twin of a volume, as the chain plays it (the same gain per song sample, the same rounding)
    private static short[][] Applied(IFuseProject current, BlockNode volume, short[][] take, int rate, AmpleDocument parsed, FusePlan plan)
    {
        int ch = take.Length;
        StreamTiming timing = FusePlan.TimingOf(parsed, rate);
        Dictionary<string, NormalizeAnalysis> none = [];
        if (MakeEffect(current.Spec, volume, FuseParameters.Of(volume, current.Spec, AmpleVersions.Of(parsed)), rate, ch, ch == 1, timing, false, plan, none) is not { } twin)
        {
            return ch == 1 ? [take[0], take[0]] : take;   // no live form: the chain plays it from its take, which is not asked for here (the gain of the take under it is close)
        }

        const int Chunk = 4096;
        int[] buffer = new int[Chunk * ch];
        short[][] output = [.. take.Select(c => new short[c.Length])];
        int length = take[0].Length;
        for (int at = 0; at < length; at += Chunk)
        {
            int n = Math.Min(Chunk, length - at);
            for (int f = 0; f < n; f++) for (int c = 0; c < ch; c++) buffer[(f * ch) + c] = take[c][at + f];
            twin.Process(buffer.AsSpan(0, n * ch), n);
            for (int f = 0; f < n; f++) for (int c = 0; c < ch; c++) output[c][at + f] = (short)Math.Clamp(buffer[(f * ch) + c], short.MinValue, short.MaxValue);
        }

        // the build's volume always writes a stereo take (VolumeRenderer): a mono sound is measured as both sides, as the build's normalize reads it
        return ch == 1 ? [output[0], output[0]] : output;
    }

    // W28: the impulse response of a live convolution, or null when it cannot be read (the build says why)
    private static Ample.Audio.Engine.ConvolutionImpulse? ImpulseOf(IFuseProject current, AmpleDocument parsed, BlockNode node)
    {
        try
        {
            (int songRate, _) = Ample.Engine.Engine.BuildEngine.Clock(parsed);
            Func<string, string> text = FuseParameters.Of(node, current.Spec, songVersion: AmpleVersions.Of(parsed));   // the math word of an old song is its version's
            return Ample.Audio.Engine.ConvolutionImpulse.Load(current.ProjectRoot, node, null, text, songRate, Ample.Audio.Engine.SampleMath.Of(text));
        }
        catch (Ample.Core.Abstractions.AmpleException)
        {
            return null;
        }
    }

    // W29: the takes of a vocoder's carrier (the block below it) and of its voice (the modulator), measured through its bank once. In Pulse a take that is
    // still a stand-in is never measured (#2564): the vocoder plays the dry part of its mix and takes the measured scales on the next bar line once both landed
    private static async Task<NormalizeAnalysis?> VocoderOfAsync(
        IFuseProject current, string path, string text, AmpleDocument parsed, BlockNode node, string below, string? port)
    {
        if (node.Froms.FirstOrDefault(f => !f.Disabled && f.Input == "modulator") is not { } voice) return null;
        string? voicePort = parsed.Blocks.FirstOrDefault(b => b.Name == voice.Block) is { } from
            && current.Spec.Templates.TryGetValue(from.Type, out TemplateSpec? template) && template.Outputs.Count(o => o.Type == "audio") > 1 ? voice.Output : null;
        // the math word of an old song is its version: the scales are measured in the maths the twin plays (#2732)
        Func<string, string> values = FuseParameters.Of(node, current.Spec, songVersion: AmpleVersions.Of(parsed));
        ulong seed = Ample.Engine.Engine.BuildEngine.IsSeedFree(node.Type) ? 0 : Ample.Engine.Engine.BuildEngine.SongSeed(parsed, node);   // as Build: an effect has seed 0
        // where its take sits, at the rate of the takes: a value that moves changes the scales
        StreamTiming place = FusePlan.From(FusePlan.TimingOf(parsed, Ample.Engine.Engine.BuildEngine.Clock(parsed).Rate), node, parsed, current.Spec, current.ProjectRoot);
        (WaveSource? carrier, _) = await BuildLogged(current, path, text, below, port);
        (WaveSource? spoken, _) = carrier is null ? (null, string.Empty) : await BuildLogged(current, path, text, voice.Block, voicePort);
        if (carrier is null || spoken is null) return null;
        if (IsStandIn(carrier) || IsStandIn(spoken))
        {
            if (current is not PulseProject pulse) return null;
            NormalizeLater later = new();
            (int songRate, _) = Ample.Engine.Engine.BuildEngine.Clock(parsed);
            VocoderWhenLanded(pulse, (path, text), (below, port), (voice.Block, voicePort), values, seed, place, later);
            return NormalizeAnalysis.Provisional(later) with { Vocoder = VocoderInput.Provisional(values, seed, songRate) };
        }

        return new NormalizeAnalysis(0, null) { Vocoder = await VocoderMeasured(current, carrier, spoken, values, seed, place) };
    }

    // the scales of a vocoder from the real takes of its carrier and voice (off the UI thread)
    private static Task<VocoderInput> VocoderMeasured(
        IFuseProject current, WaveSource carrier, WaveSource spoken, Func<string, string> values, ulong seed, StreamTiming place)
    {
        // a knob turned later: measured again on the same takes, next to the sound (the takes are read again, not held in memory)
        VocoderAgain again = new(other => VocoderMeasure(current, carrier, spoken, other, seed, place, null));
        return Task.Run(() => VocoderMeasure(current, carrier, spoken, values, seed, place, again));
    }

    private static VocoderInput VocoderMeasure(
        IFuseProject current, WaveSource carrier, WaveSource spoken, Func<string, string> values, ulong seed, StreamTiming place, VocoderAgain? again)
    {
        if (FloatChannelsOf(current, carrier) is { Channels: { } carrierFloats } carrierRead
            && FloatChannelsOf(current, spoken) is { Channels: { } voiceFloats })
        {
            return VocoderInput.Measure(voiceFloats, carrierFloats, carrierRead.Rate, values, seed, place, again);   // float takes (ample 3): measured as floats
        }

        (short[][] carried, int rate) = ChannelsOf(current, carrier);
        return VocoderInput.Measure(ChannelsOf(current, spoken).Channels, carried, rate, values, seed, place, again);
    }

    // UI or pool thread: once Pulse built both takes of a provisional vocoder, they are measured and the scales land (asked again after subscribing, as a normalize)
    private static void VocoderWhenLanded(
        PulseProject pulse, (string Path, string Text) song, (string Block, string? Port) carrier, (string Block, string? Port) voice, Func<string, string> values,
        ulong seed, StreamTiming place, NormalizeLater later)
    {
        void Try() => pulse.RunAside(
            async () =>
            {
                (WaveSource? carried, _) = await pulse.BuildBlockAsync(song.Path, song.Text, carrier.Block, carrier.Port, CancellationToken.None).ConfigureAwait(false);
                (WaveSource? spoken, _) = await pulse.BuildBlockAsync(song.Path, song.Text, voice.Block, voice.Port, CancellationToken.None).ConfigureAwait(false);
                if (carried is null || spoken is null || IsStandIn(carried) || IsStandIn(spoken) || later.Measured is not null) return;
                pulse.Landed -= Landed;
                later.Land(new NormalizeAnalysis(0, null) { Vocoder = await VocoderMeasured(pulse, carried, spoken, values, seed, place).ConfigureAwait(false) });
            },
            "measure vocoder " + carrier.Block + " and " + voice.Block);

        void Landed(string block)
        {
            if (block == carrier.Block || block == voice.Block) Try();
        }

        pulse.Landed += Landed;
        Try();
    }

    // the float channels of the data bytes of a 32-bit float take
    private static float[][] FloatChannels(ReadOnlySpan<byte> data, int channels)
    {
        int frames = data.Length / (4 * channels);
        float[][] result = [.. Enumerable.Range(0, channels).Select(_ => new float[frames])];
        for (int f = 0; f < frames; f++)
        {
            for (int c = 0; c < channels; c++) result[c][f] = BitConverter.ToSingle(data.Slice(((f * channels) + c) * 4, 4));
        }

        return result;
    }

    // the float channels of a take when it is a float take (ample 3), else null
    private static (float[][]? Channels, int Rate) FloatChannelsOf(IFuseProject current, WaveSource sound)
    {
        using Stream wav = current.OpenBlockSound(sound, CancellationToken.None);
        using NAudio.Wave.WaveFileReader reader = new(wav);
        if (reader.WaveFormat.Encoding != NAudio.Wave.WaveFormatEncoding.IeeeFloat) return (null, reader.WaveFormat.SampleRate);
        byte[] bytes = new byte[reader.Length];
        int got = reader.Read(bytes, 0, bytes.Length);
        return (FloatChannels(bytes.AsSpan(0, got), reader.WaveFormat.Channels), reader.WaveFormat.SampleRate);
    }

    // the channels of a take (one for a mono take) and its rate
    private static (short[][] Channels, int Rate) ChannelsOf(IFuseProject current, WaveSource sound)
    {
        using Stream wav = current.OpenBlockSound(sound, CancellationToken.None);
        using NAudio.Wave.WaveFileReader reader = new(wav);
        int ch = reader.WaveFormat.Channels;
        byte[] bytes = new byte[reader.Length];
        int got = reader.Read(bytes, 0, bytes.Length);
        short[][] take = Ample.Audio.Engine.FloatTake.Channels16(bytes.AsSpan(0, got), ch, reader.WaveFormat.Encoding == NAudio.Wave.WaveFormatEncoding.IeeeFloat);
        return (take, reader.WaveFormat.SampleRate);
    }

    /// <summary>
    /// Lets the Build Log of the window say when a plugin of the project stops ("plugin stopped: reason") and when it runs again, one line each, whichever twin plays it.
    /// Asked on every play; the project's set of running plugins is subscribed once.
    /// </summary>
    /// <param name="root">The project folder, or null (nothing to watch).</param>
    /// <returns>The same folder.</returns>
    internal static string? WatchPlugins(string? root)
    {
        if (string.IsNullOrEmpty(root)) return root;
        Ample.Plugins.Standard.PluginLiveSessions set = Ample.Plugins.Standard.PluginLiveSessions.For(root);
        if (!set.TryWatch()) return root;
        set.Said += (block, line) =>
        {
            BuildRun? run = OpenLog?.Invoke(block, "Fuse");
            if (run is null) return;
            run.Note("warn", line, block);
            run.Close();
        };
        return root;
    }

    /// <summary>Opens a run in the window's Build Log for a take the chain builds (block, kind), or null; set by the window.</summary>
    internal static Func<string, string, BuildRun?>? OpenLog { get; set; }

    // a take the tree needs, built with a run in the Build Log so the person sees what Fuse is building (it said nothing while it built)
    private static async Task<(WaveSource? Sound, string Message)> BuildLogged(IFuseProject current, string path, string text, string block, string? port)
    {
        BuildRun? run = OpenLog?.Invoke(block, "Fuse");
        CancellationToken stop = StopOf(current);   // Stop ends it: the person pressed Stop and the build kept rendering for minutes (2026-12-17)
        try
        {
            return await Task.Run(() => current.BuildBlockAsync(path, text, block, port, stop, run), stop).ConfigureAwait(true);
        }
        catch (Exception ex) when (IsEnd(ex, stop))
        {
            run?.Fail("Build stopped.", stopped: true);
            return (null, Ended);
        }
        catch (Exception ex)
        {
            run?.Fail("Build failed: " + ex.Message);   // the panel shows it with UserFolderText
            throw;
        }
        finally
        {
            run?.Close();   // one that is left open would stay in the status bar
        }
    }

    // the builds of takes the chain waits for, per project (a test has its own); Stop cancels them, the next Play gets a new source
    private static readonly System.Runtime.CompilerServices.ConditionalWeakTable<IFuseProject, Box> fuseBuilds = [];

    private sealed class Box(CancellationTokenSource value)
    {
        public CancellationTokenSource Value { get; set; } = value;
    }

    private static CancellationTokenSource BuildsOf(IFuseProject current)
    {
        Box box = fuseBuilds.GetValue(current, _ => new Box(new CancellationTokenSource()));
        lock (box) return box.Value!;
    }

    private void CancelBuilds()
    {
        if (session() is { } current) CancelBuilds(current);
    }

    /// <summary>Ends the builds the song that plays waits for (Stop).</summary>
    /// <param name="current">The project.</param>
    internal static void CancelBuilds(IFuseProject current)
    {
        Box box = fuseBuilds.GetValue(current, _ => new Box(new CancellationTokenSource()));
        CancellationTokenSource old;
        lock (box)
        {
            old = box.Value!;
            box.Value = new CancellationTokenSource();
        }

        old.Cancel();   // not disposed: a build that started on it may still read its token
    }

    // Z62: the output of the source the chain reads, when the source has more than one sound output (a send's through and send); null for its main sound
    internal static string? PortRead(SpecData spec, AmpleDocument parsed, FusePlan plan)
    {
        if (plan.SourceOutput is not { } output || parsed.Blocks.FirstOrDefault(b => b.Name == plan.Source) is not { } node) return null;
        return spec.Templates.TryGetValue(node.Type, out TemplateSpec? template) && template.Outputs.Count(o => o.Type == "audio") > 1 ? output : null;
    }

    // what cuts a live instrument (a choke group is no cable: it is in the values of the blocks that cut). A drum block that plays live says itself when its
    // hits move (MovesCuts); one that does not is in the print with its values
    private static string CutsPrint(AmpleDocument parsed, BlockNode node, IReadOnlySet<string> liveInstruments) => string.Concat(
        FuseInstruments.ChokeFeedsOf(parsed, node).Select(f => ";" + f.Block + "." + f.Output + ">" + f.Input
            + (f.Output != "notes" && !liveInstruments.Contains(f.Block) && parsed.Blocks.FirstOrDefault(b => b.Name == f.Block) is { } cutter
                ? "=" + Fingerprint(cutter) : string.Empty)));

    // the text of every block the chain is fed by that does not run live in the main chain (sources, mixes, keys, notes): a change there needs the tree made again;
    // an instrument that plays live takes its values while it plays (plan/pulse-live P2): only its links are in the print
    private static string UpstreamPrint(AmpleDocument parsed, FusePlan made, IReadOnlySet<string>? liveInstruments = null)
    {
        HashSet<string> seen = new(StringComparer.Ordinal), live = [.. made.AllLive()];   // a live block under a mixer takes its values while it plays
        List<string> parts = [];
        void Walk(string name)
        {
            if (!seen.Add(name) || parsed.Blocks.FirstOrDefault(b => b.Name == name) is not { } node) return;
            // what a control steers in a block that plays live: other words for it need other points
            foreach (ControlRef r in node.ControlRefs) parts.Add($"{name}~{r.Parameter}={node.Parameters.LastOrDefault(p => p.Name == r.Parameter)?.Value}");

            string links = string.Join(';', node.Froms.Select(f => f.Block + "." + f.Output + ">" + f.Input + (f.Disabled ? "-" : string.Empty)));
            if (liveInstruments?.Contains(name) == true) parts.Add(name + "{live|" + links + CutsPrint(parsed, node, liveInstruments) + "}");
            else if (!live.Contains(name)) parts.Add(name + "{" + string.Join(';', node.Parameters.Where(p => !IsLevel(node.Type, p.Name)
                || Ample.Audio.Engine.ChannelCurves.IsCurve(p.Value)).Select(p => p.Name + "=" + p.Value).Concat(node.Sections.Select(SectionPrint))) + "|" + links + "}");
            // where its clips lie: no twin takes other places while it plays
            if (node.Parts.Count > 0) parts.Add(name + "@" + string.Join(',', node.Parts.Select(p => string.Create(System.Globalization.CultureInfo.InvariantCulture, $"{p.At}+{p.Length}"))));
            foreach (FromLine f in node.Froms) Walk(f.Block);
            foreach (ControlRef r in node.ControlRefs) Walk(r.Block);   // a live block follows the points of its controls: another curve makes the tree again
        }

        Walk(made.Target);
        return string.Join('\n', parts);
    }

    // a change the live chain cannot follow: the tree is made again after a pause in typing, at the place that is heard now
    /// <summary>The wait before the tree is made again for a knob that is turned (the first drag of a block that is not live): nothing is typed, so no pause for more keys.</summary>
    internal static readonly TimeSpan DragRelistenDelay = TimeSpan.FromMilliseconds(30);

    /// <summary>Whether the bar lines of a song lie elsewhere after an edit: another tempo or meter, at the start or later.</summary>
    /// <param name="was">The song before.</param>
    /// <param name="now">The song after.</param>
    /// <returns>True when what plays has to be made again.</returns>
    internal static bool TempoChanged(AmpleDocument was, AmpleDocument now) => !FusePlan.TimingOf(was, 1).SameBars(FusePlan.TimingOf(now, 1));

    /// <summary>The frame of the same bar after a change of the tempo or the meter.</summary>
    /// <param name="frame">The frame in the take of the block before.</param>
    /// <param name="was">The song before.</param>
    /// <param name="now">The song after.</param>
    /// <param name="block">The block that plays.</param>
    /// <param name="spec">The templates.</param>
    /// <param name="rate">The rate of the tree.</param>
    /// <returns>The frame; the same one when the bar lines did not move.</returns>
    internal static long SamePlace(long frame, AmpleDocument was, AmpleDocument now, string block, SpecData spec, int rate)
    {
        if (!TempoChanged(was, now)) return frame;
        return Math.Max(0, (long)Math.Round(ClockOf(now).FrameAt(ClockOf(was).BarsAt(frame))));

        SongClock ClockOf(AmpleDocument song) =>
            (song.Blocks.FirstOrDefault(b => b.Name == block) is { } node ? FusePlan.From(FusePlan.TimingOf(song, rate), node, song, spec).Song : null) ?? SongClock.Of(song.Project, rate);
    }

    /// <summary>The wait before the tree is made again after an edit of the text (a burst of changes is made again once).</summary>
    internal static readonly TimeSpan EditRelistenDelay = TimeSpan.FromMilliseconds(400);

    private bool relistenTicking;

    /// <summary>Gets how long the last request to make the tree again waits (the test seam).</summary>
    internal TimeSpan? LastRelistenWait { get; private set; }

    // the first drag of a block that is not live: the tree is made again with its path live
    internal void RelistenForDragForTest(string block) => RelistenForDrag(block);

    internal void RelistenForEditForTest() => Relisten("edit");

    private void RelistenForDrag(string block) => Relisten($"{block} is turned: the path to it runs live now", DragRelistenDelay);

    private async Task MadeAgainAsync(SongDocument song, string target, long position)
    {
        SoundWait? wait = soundWait;
        try
        {
            await ListenAsync(song, target, null, position, soon: true);
        }
        finally
        {
            SoundTried(wait);
        }
    }

    private void Relisten(string why, TimeSpan? wait = null)
    {
        relisten ??= new System.Windows.Threading.DispatcherTimer();
        LastRelistenWait = wait ?? EditRelistenDelay;
        relisten.Interval = LastRelistenWait.Value;
        if (!relistenTicking)
        {
            relistenTicking = true;
            relisten.Tick += (_, _) =>
            {
                relisten.Stop();
                if (voice is { } v && doc is { } song && plan is { } p)
                {
                    Log("info", "Fuse: " + relistenWhy + "; made again at frame " + v.Position.ToString(System.Globalization.CultureInfo.InvariantCulture), null);
                    Launch(() => MadeAgainAsync(song, p.Target, v.Position), "The live chain cannot be made again: ");
                }
                else if (soundWait is { } gone)
                {
                    gone.Asked = false;   // nothing plays: nothing was made again
                }
            };
        }

        relistenWhy = why;
        PublishStale();   // W64: until the tree is made again, the takes that play are older than the text
        relisten.Stop();
        relisten.Start();
    }

    /// <summary>The most blocks the path to the changes may hold to run live (Z76); a bigger change is rebuilt beside the playing tree and handed over.</summary>
    internal const int MaxLiveBlocks = 48;

    // the text of every block (its values and links), to see which blocks an edit changed
    private static Dictionary<string, string> Prints(AmpleDocument parsed) => parsed.Blocks.GroupBy(b => b.Name, StringComparer.Ordinal)
        .ToDictionary(g => g.Key, g => Fingerprint(g.First()) + "|" + string.Join(';', g.First().Froms.Select(f => f.Block + "." + f.Output + ">" + f.Input)), StringComparer.Ordinal);

    // W63/Z76: the blocks an edit changed join the hot set (the newest last); the oldest leave it while the path to them is over the ceiling, so a change at
    // the root of the song (the first notes) is rebuilt as takes beside the playing tree instead of running everything live. Null when the hot set did not change.
    private string? HotChanged(AmpleDocument parsed, string target)
    {
        Dictionary<string, string> now = Prints(parsed);
        string[] changed = [.. now.Where(p => printsAtListen.GetValueOrDefault(p.Key) != p.Value).Select(p => p.Key)];
        if (changed.Length == 0) return null;
        printsAtListen = now;
        foreach (string name in changed)
        {
            hotOrder.Remove(name);
            hotOrder.Add(name);
        }

        while (hotOrder.Count > 0 && FusePolicy.LiveCount(parsed, target, hotOrder) > MaxLiveBlocks) hotOrder.RemoveAt(0);
        string what = string.Join(", ", changed.Take(3)) + (changed.Length > 3 ? "…" : string.Empty);
        return hotOrder.Count == 0
            ? $"{what} changed: too much under it to run live, it is rebuilt beside what plays and comes in when it is ready"
            : $"{what} changed: the path to it runs live now";
    }

    internal static string Fingerprint(BlockNode node) => string.Join('\n', node.Parameters.Select(p => p.Name + "=" + p.Value).Concat(
        node.Sections.Select(SectionPrint)));

    private static string SectionPrint(SectionNode s) =>
        s.Path + "{" + string.Join(';', s.Parameters.Select(o => o.Name + "=" + o.Value).Concat(s.Sections.Select(SectionPrint))) + "}";
}
