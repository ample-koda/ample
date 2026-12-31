using System.IO;
using Ample.Audio.Streaming;
using Ample.Language;
using Ample.Serendipity.Playback;
using Modes = Ample.Audio.Engine.ChannelMode;

namespace Ample.Serendipity;

/// <summary>
/// Pulse, the third mode (plan/native-studio-fuse.md 1, plan/pulse/README.md): Play starts the song at once. The tree of the master is planned with no hot
/// set and the whole policy (every block that can run live runs live, autotune and granular as disclosed approximations), the instruments play from their
/// notes, and every block that can only play from a take gets it from the cache, or plays silent (RENDER) while it is built in the background, nearest the
/// playhead and smallest first, and comes in on the next bar line when it lands (the hand-over of Z44). Edits behave as in Fuse.
/// </summary>
public sealed partial class FuseChainHost
{
    private bool pulse;   // the song plays in Pulse
    private PulseProject? pulseProject;
    private System.Windows.Threading.Dispatcher? pulseDispatcher;

    /// <summary>Gets whether the chain plays in Pulse.</summary>
    public bool PulseMode => pulse;

    /// <summary>Gets how many takes Pulse still builds in the background (0 outside Pulse).</summary>
    public int PulseWaiting => pulse && pulseProject is { } p ? p.Waiting : 0;

    /// <summary>What of the Pulse tree is not in yet, with the last build that failed (a diagnostic for the scripted runs).</summary>
    internal string PulseNotReady => pulseProject is not { } p
        ? string.Empty
        : string.Join(", ", p.States().Where(s => s.Value != PulseTake.Ready).Select(s => s.Key + "=" + s.Value)) + (p.LastError is { } why ? "; last error: " + why : string.Empty);

    /// <summary>Plays the whole song in Pulse: at once, with no full build first; the missing takes come in on a bar line when they are built.</summary>
    /// <param name="song">The song.</param>
    /// <param name="everyLine">Plays the live tree in every Pulse mode: the other modes play takes, where no line can be taken out.</param>
    /// <returns>False when the song has no master block.</returns>
    public bool PlayPulse(SongDocument song, bool everyLine = false)
    {
        ArgumentNullException.ThrowIfNull(song);
        if (session() is not { } current || MasterOf(current, song) is not { } master) return false;
        Asked++;
        Logged?.Invoke("start", "Pulse play: " + Path.GetFileName(song.Path), null);
        hotOnly = false;   // no hot set: everything that can run live runs live
        hotOrder.Clear();
        pulse = true;
        pulseDispatcher = System.Windows.Threading.Dispatcher.CurrentDispatcher;
        diagnostics.Clear();
        StopSegments();
        Launch(() => StartPulseAsync(song, master.Name, everyLine), "Pulse cannot start: ");
        return true;
    }

    /// <summary>
    /// Starts a tree that nobody awaits (Play, a seek, a remake after an edit, a block heard on its own): a start that throws says so. A task that is not
    /// awaited and faults is silent, and Play seemed to do nothing (the segment modes, 2026-12-13; Fuse play, seek and relisten, E4 issue 2527). On the UI thread.
    /// </summary>
    /// <param name="start">The start.</param>
    /// <param name="failure">The words before the reason on the status line and in the log.</param>
    internal void Launch(Func<Task> start, string failure)
    {
        ArgumentNullException.ThrowIfNull(start);
        System.Diagnostics.Debug.Assert(System.Windows.Threading.Dispatcher.FromThread(Thread.CurrentThread) is not null, "Launch runs on the UI thread: the host's fields are the UI thread's");
        _ = SayIfFailsAsync(start, failure);   // fire-and-forget-ok: SayIfFailsAsync catches, logs and says every failure
    }

    private async Task SayIfFailsAsync(Func<Task> start, string failure)
    {
        try
        {
            await start();
        }
        catch (Exception e) when (e is not OutOfMemoryException and not OperationCanceledException)
        {
            // the tree never came: the pause and the place held for it are let go, so the next Play or seek starts clean
            pausedWhileMade = null;
            seekTarget = null;
            pendingSeek = null;
            Log("error", failure + e.Message, null);
            StatusChanged?.Invoke(failure + e.Message);
        }
    }

    // Z115: the master of a song from the model of its last check when no check is running (a parse of a big song took 0.3 to 0.5 s of the UI
    // thread at Play); a song that is being checked is parsed here
    // (or from the parse the notes made on open kept for this text: no parse on the UI thread then either)
    private BlockNode? MasterOf(IFuseProject current, SongDocument song) =>
        (song.Parsed is { } checkedModel && !song.IsChecking ? checkedModel : pulseProject?.KnownParse(song.Text) ?? current.Parse(song.Text)).Blocks
            .FirstOrDefault(b => b.Type == "master" && !b.Skipped);

    // every tree is made through here: in Pulse the background builds wait meanwhile (they would take cores from it, and the tree's notes come first)
    private async Task ListenAsync(SongDocument song, string block, string? limitReason, long startFrame = 0, int cut = 0, bool soon = false, bool seek = false)
    {
        // from here the new chain is on its way (Pulse first prepares its notes while the old one still plays): a knob turned now is also kept for the new one
        CutTakes notLanded = cutTakes;
        listening++;
        try
        {
            await ListenPreparedAsync(song, block, limitReason, startFrame, cut, soon, seek);
        }
        finally
        {
            if (--listening == 0)
            {
                GiveTurnedMeanwhile();
                if (ReferenceEquals(cutTakes, notLanded)) turnsAsked.Clear();   // no new tree came: the next move of the knob asks again, not this one
            }
        }
    }

    // the parse that Pulse made for the notes pass, for the tree that is made next from the same text (taken once)
    private (string Text, AmpleDocument Parsed)? preparsed;

    private AmpleDocument? TakePreparsed(string text)
    {
        (string Text, AmpleDocument Parsed)? kept = preparsed;
        preparsed = null;
        return kept is { } k && k.Text == text ? k.Parsed : null;
    }

    private async Task ListenPreparedAsync(SongDocument song, string block, string? limitReason, long startFrame, int cut, bool soon, bool seek)
    {
        SetLineMarks(song, block);
        PulseProject? held = pulse ? Project() as PulseProject : null;
        int cancels = playCancels, stopped = stops;
        bool sounded = voice is not null;   // then a Stop ends what sounds, and no cancel is counted
        if (held is not null)
        {
            string pulseText = song.Text;
            Trace?.Invoke("prepared: start");
            AmpleDocument parsed = await Task.Run(() => held.ParseForPlay(pulseText));
            Trace?.Invoke("prepared: parsed");   // Z115: a parse of a big song is 0.3 to 0.5 s, off the UI thread
            preparsed = (pulseText, parsed);   // the tree below uses this parse: a second one cost 1.5 s of a cold start
            StreamTiming timing0 = FusePlan.TimingOf(parsed, 1);
            held.UseTiming(timing0);
            held.SilentRate = timing0.SongRate;
            held.SilentFrames = timing0.Song?.Frames(1, SongBars(parsed)) ?? (long)SongBars(parsed) * timing0.SamplesPerBar;   // as long as a block take that is not placed
            held.Playhead = () => voice?.Position ?? startFrame;
            int songRate = timing0.SongRate;
            int deviceRate = StudioAudioOutput.Shared.ProbeFormat().Rate is var d and > 0 ? d : songRate;
            // a branch comes in on the first bar line at least half a second ahead (the rings of the tree read ahead of what is heard)
            held.NextLine = () => ToChain(
                StudioTransport.TakeFrameAt(StudioTransport.NextBarLine(StudioAudioOutput.Shared.FramesPlayed + (deviceRate / 2))), songRate, deviceRate);
            // at the song's very start a bar line is a whole bar of silence away: in the first bar a branch that is ready comes in at once, where it is;
            // later on the first bar line after the frame the branch plays now (its rings read ahead of what is heard, more than the half second)
            SongClock? clock0 = timing0.Song;
            long firstBar = clock0?.BarFrames(1) ?? timing0.SamplesPerBar;
            bool fromStart = startFrame == 0;
            PulseComeIn comeIn = session() is StudioSession open ? (await open.PulseOptionsAsync(parsed)).ComeIn : PulseComeIn.Bar;   // a remote project: on the bar
            held.BranchLine = frame => ComeInLine(comeIn, frame, held.NextLine(), firstBar, fromStart, songRate, clock0);
            held.FadeInFrames = comeIn == PulseComeIn.Fade ? songRate * FadeInMs / 1000 : 0;
            held.BeginTree();
            held.Hold(true);
            // W15: the notes of every note block and the takes in the cache in one pass; when nothing plays yet it may hold the start only a moment,
            // what it has not found by then plays silent (RENDER) and comes in on a bar line when the pass lands
            Task prepared = held.Prepare(song.Path, song.Text, PassOf(parsed, held.Spec));
            // a remake while a tree plays waits for the pass (the old tree plays on meanwhile); a jump does not: the old tree plays the old place, and a
            // jump during the first pass waited for all of it (7.4 s on a cold Transcendence)
            await Task.WhenAny(prepared, Task.Delay(QuickStart(voice is null, seek) ? PassWaitMs : 60_000));
            Trace?.Invoke(prepared.IsCompleted ? "prepared: pass done" : "prepared: pass still runs");
        }

        // the first start of Pulse may not wait for a slow branch (a SoundFont, a sample set): what is not made a moment after the pass plays silent
        // and comes in on its own on a bar line (SwapInput), as every branch whose notes or take come later
        if (cancels != playCancels || (sounded && stopped != stops))
        {
            held?.Hold(false);
            return;   // stopped while the notes were prepared
        }

        PulseStart? start = held is not null && QuickStart(voice is null, seek) ? new PulseStart(Task.Delay(StartWaitMs), held) : null;
        StartBy.Value = start;
        try
        {
            await ListenCoreAsync(song, block, limitReason, startFrame, cut, soon, seek);
        }
        finally
        {
            StartBy.Value = null;
            held?.Hold(false);
        }

        if (held is not null && ReferenceEquals(doc, song) && plan is { } made) PulseSaid(made, held);
    }

    /// <summary>How long Pulse lets the one pass hold the start when nothing plays yet, in milliseconds.</summary>
    internal const int StartWaitMs = 1500;

    /// <summary>How long Pulse lets the one pass hold the first start (PULSE2: the notes come in per block now, so the tree need not wait for all).</summary>
    /// <summary>Whether a Pulse tree starts as soon as it can (what is not ready plays silent and comes in on a bar line): nothing plays yet, or a jump.</summary>
    /// <param name=nothingPlays>Whether no tree plays.</param>
    /// <param name=jump>Whether the tree is made for a jump.</param>
    /// <returns>True for a quick start; false for a remake while a tree plays, which waits for the pass.</returns>
    internal static bool QuickStart(bool nothingPlays, bool jump) => nothingPlays || jump;

    internal static int PassWaitMs { get; set; } = 300;   // measured: 1.5 s held the first sound at 3.1 s, 0.3 s gives 1.8 to 2.5 s

    /// <summary>The note blocks and outputs every live instrument of the song plays from (its notes input; a midi-render's sequence too).</summary>
    /// <param name="parsed">The song.</param>
    /// <returns>The blocks and outputs.</returns>
    internal static IReadOnlyCollection<(string Block, string Output)> NotesOf(AmpleDocument parsed)
    {
        ArgumentNullException.ThrowIfNull(parsed);
        HashSet<(string, string)> found = [];
        foreach (BlockNode b in parsed.Blocks.Where(b => !b.Skipped && StreamingInstruments.PlaysInRealTime(b.Type)))
        {
            foreach (FromLine f in b.Froms.Where(f => !f.Disabled && (f.Input == "notes" || (b.Type == "midi-render" && f.Input == "sequence")))) found.Add((f.Block, f.Output));
        }

        return found;
    }

    /// <summary>What the one pass builds: the notes of every live instrument and the controls a block reads (their takes are then in the cache, so
    /// the host reads a control and builds none: a build of the session per control took 8 to 24 s on Transcendence, 2026-12-17).</summary>
    /// <param name="parsed">The song.</param>
    /// <param name="spec">The templates.</param>
    /// <returns>The blocks and outputs.</returns>
    internal static IReadOnlyCollection<(string Block, string Output)> PassOf(AmpleDocument parsed, SpecData spec)
    {
        ArgumentNullException.ThrowIfNull(parsed);
        HashSet<(string, string)> found = [.. NotesOf(parsed)];
        foreach (BlockNode b in parsed.Blocks.Where(b => !b.Skipped)) foreach (ControlLines.Line c in ControlLines.Of(b, spec)) found.Add((c.Block, c.Output));
        return found;
    }

    /// <summary>
    /// The song's length in bars as the build counts it for a block take that is not placed (BuildEngine.SongBars: the end of the last placement, else a
    /// bars value, else 8), for the length of a silent take. A sequencer's playlist length is not inferred here.
    /// </summary>
    /// <param name="parsed">The song.</param>
    /// <returns>The bars.</returns>
    internal static int SongBars(AmpleDocument parsed) => FusePlan.SongBars(parsed);

    /// <summary>What a measuring block waits for, in plain words ("master_loud measures its input (the take of mix) ..."), for those whose take still builds.</summary>
    /// <param name="measurers">Measuring block -> the block whose take it measures.</param>
    /// <param name="takes">The states of the takes, under the measuring block's name.</param>
    /// <returns>The sentences, or an empty text.</returns>
    internal static string MeasuresSaid(IReadOnlyDictionary<string, string> measurers, IReadOnlyDictionary<string, PulseTake> takes)
    {
        ArgumentNullException.ThrowIfNull(measurers);
        ArgumentNullException.ThrowIfNull(takes);
        return string.Join(" ", measurers.Where(m => takes.GetValueOrDefault(m.Key) == PulseTake.Rendering).OrderBy(m => m.Key, StringComparer.Ordinal)
            .Select(m => $"{m.Key} measures its input (the take of {m.Value}, built in the background) and plays at 0 dB until then."));
    }

    /// <summary>Gets the measuring blocks of the Pulse tree that plays and the block whose take each measures (empty outside Pulse).</summary>
    public IReadOnlyDictionary<string, string> Measuring => pulseProject?.Measurers() ?? new Dictionary<string, string>();

    // the status line and the log of Pulse: how many blocks run live, play a take, or render in the background
    private void PulseSaid(FusePlan made, PulseProject project)
    {
        IReadOnlyDictionary<string, PulseTake> takes = project.States();
        int rendering = takes.Count(t => t.Value == PulseTake.Rendering), stale = takes.Count(t => t.Value == PulseTake.Stale);
        int live = made.AllLive().Count(), near = made.AllApproximate().Count();
        string waits = rendering + stale == 0 ? "every take was in the cache"
            : $"{rendering + stale} take(s) build in the background ({rendering} silent until then, RENDER) and come in on a bar line";
        string line = $"Pulse: {live} blocks live ({near} approximations), {takes.Count - rendering - stale} from takes; {waits}.";
        string measures = MeasuresSaid(project.Measurers(), takes);
        if (measures.Length > 0) line += " " + measures;
        Log("info", line, null, "pulse", line);
        StatusChanged?.Invoke(line);
    }

    /// <summary>The frames of some bars of the song at the rate of a tree: on the clock of the song when its tempo or meter changes later.</summary>
    /// <param name="timing">The timing of the song.</param>
    /// <param name="bar">The first bar, from 1.</param>
    /// <param name="bars">How many.</param>
    /// <returns>The frames.</returns>
    internal static long FramesOf(StreamTiming timing, int bar, int bars) => TimeLength.FramesOf(timing, bar, bars);

    /// <summary>
    /// The placement of a branch the build places at a bar (an input of a mixer or bus, <see cref="FusePlan.PlacedBar"/>): its bottom is wrapped in a
    /// <see cref="PlacedInput"/> that is silent before that song frame and after its own length; the song frame, or 0 when it starts with the song.
    /// </summary>
    /// <param name="current">The project, for the files a song takes its length from.</param>
    /// <param name="parsed">The song.</param>
    /// <param name="plan">The branch.</param>
    /// <param name="rate">The rate of the tree.</param>
    /// <param name="bottom">Its bottom, wrapped when placed.</param>
    /// <returns>The song frame it is placed at.</returns>
    internal static long Placed(IFuseProject current, AmpleDocument parsed, FusePlan plan, int rate, ref IFuseInput bottom)
    {
        ArgumentNullException.ThrowIfNull(plan);
        if (plan.PlacedBar < 1) return 0;
        StreamTiming timing = FusePlan.TimingOf(parsed, rate);
        // the time it is placed on: the song from bar 1, or a send that begins with the earliest of its sounds (InputPlaces)
        BlockNode? around = plan.PlacedIn is { } name ? parsed.Blocks.FirstOrDefault(b => b.Name == name) : null;
        int first = around is null ? 1 : Ample.Engine.Engine.BuildEngine.TakeStartBar(parsed, around);
        long at = FramesOf(timing, first, plan.PlacedBar - first);
        long length = bottom is TailedInput tailed ? tailed.TotalFrames   // Z99: the tail is part of what is placed
            : bottom is JoinSource joined ? joined.TotalFrames   // every part of a join and the gaps
            : bottom is CutSource cut ? cut.TotalFrames   // the bars of the effect that reads it, not those of the sound
            : bottom is TimeSource turned ? turned.TotalFrames
            : bottom is SendSource sent && FuseChainVoice.LongestLap(sent.Voices) is var longest and > 0 ? longest   // all of its inputs, not the first
            : bottom.FirstTake?.LengthFrames ?? (bottom as InstrumentInput)?.Instrument.LengthFrames ?? long.MaxValue;
        if (bottom is not CutSource && parsed.Blocks.FirstOrDefault(b => b.Name == plan.Source) is { Parts: [var part] })
        {
            length = Math.Min(length, FramesOf(timing, plan.PlacedBar, part.Length));   // its own bars
        }

        // the lap: the song, and what rings on after it when the build has a tail; Pulse goes round with the song, and the echo rings on into the next lap
        long song = around is null ? FramesOf(timing, 1, BuildSongBars(parsed, current)) : SendFrames(current, parsed, around, timing);
        if (bottom is TakeInput { FirstTake: { } take } && length > song - at && song > at && Ample.Engine.Engine.BuildEngine.EchoEnds(parsed).Any(b => b.Name == plan.Source))
        {
            length = song - at;   // the take of an echo that the song cuts off: it goes round there too
            take.SetLoop(0, length);
            bottom = new PlacedInput(bottom, at, length, song);
            return at;
        }

        // an instrument whose last notes sound on into the tail of the build (LastNotes): it goes round with the song too
        if (bottom is InstrumentInput && length > song - at && song > at && Ample.Engine.Engine.BuildEngine.EchoEnds(parsed).Any(b => b.Name == plan.Source))
        {
            length = song - at;
            bottom = new PlacedInput(bottom, at, length, song);
            return at;
        }

        if (at == 0 && length >= song) return 0;   // the whole song: it goes round with it by itself; a shorter one is silent after its end, as in the build
        bottom = new PlacedInput(bottom, at, length, song);
        return at;
    }

    // the frames of the take of a send: as long as the build makes it, from the bar where it begins
    private static long SendFrames(IFuseProject current, AmpleDocument parsed, BlockNode send, StreamTiming timing) => FramesOf(
        timing, Ample.Engine.Engine.BuildEngine.TakeStartBar(parsed, send),
        Ample.Engine.Engine.BuildEngine.RenderedBars(send, parsed, Ample.Audio.Engine.BuildFiles.Of(current.ProjectRoot, StudioSession.FindAmpleRoot()), current.Spec));

    // the bars of the song as the build counts them, once per parsed song: a tracker or a sequencer without a placement takes its bars from its file
    private static readonly System.Runtime.CompilerServices.ConditionalWeakTable<AmpleDocument, object> BuildBars = new();
    private static readonly System.Runtime.CompilerServices.ConditionalWeakTable<AmpleDocument, object> RingingBars = new();

    private static int BuildSongBars(AmpleDocument parsed, IFuseProject current)
    {
        Ample.Audio.Engine.BuildFiles Files() => Ample.Audio.Engine.BuildFiles.Of(current.ProjectRoot, StudioSession.FindAmpleRoot());
        return (int)(current is PulseProject
            ? BuildBars.GetValue(parsed, p => Ample.Engine.Engine.BuildEngine.SongBars(p, Files(), current.Spec))
            : RingingBars.GetValue(parsed, p => Ample.Engine.Engine.BuildEngine.SoundingBars(p, Files(), current.Spec)));
    }

    // the branches of a live sum, made side by side (each with its own list of streams and its own reasons, joined after in the order of the ports);
    // null when one cannot be made (the others are retired)
    private static async Task<Dictionary<string, FuseChainVoice>?> SubVoicesAsync(
        IFuseProject current, string path, string text, AmpleDocument parsed, IReadOnlyDictionary<string, FusePlan> plans, int rate, int channels,
        List<Stream> opened, IDictionary<string, string>? toTake)
    {
        // Pulse, the first start: the meters of a branch wait until it is in the tree, as a late one comes in on a bar line after a stand-in; also
        // inside a branch that is being made (its own late branches come in on their own line, later than the branch around them)
        Action<string, BlockMeter>? meterSink = StartBy.Value is not null ? BranchMeters.Value : null;
        List<(string Block, BlockMeter Meter)>? around = HeldMeters.Value;   // the meters of the branch this sum is in, while it is made
        List<(string Block, BlockMeter Meter)>?[] helds = new List<(string Block, BlockMeter Meter)>?[plans.Count];
        Task<(string Port, FuseChainVoice? Voice, List<Stream> Opened, Dictionary<string, string> Took)>[] jobs = [.. plans.Select(async (p, i) =>
        {
            List<Stream> mine = [];
            Dictionary<string, string> took = new(StringComparer.Ordinal);
            List<(string Block, BlockMeter Meter)>? held = meterSink is null ? null : [];
            helds[i] = held;
            long t0 = System.Diagnostics.Stopwatch.GetTimestamp();
            FuseChainVoice? v = await Task.Run(() =>
            {
                if (held is not null) HeldMeters.Value = held;
                return SubVoiceAsync(current, path, text, parsed, p.Value, rate, channels, mine, took);
            });
            Trace?.Invoke($"branch {p.Value.Target}: {System.Diagnostics.Stopwatch.GetElapsedTime(t0).TotalMilliseconds:0} ms");
            if (v is not null && held is not null)
            {
                v.Heard = () =>
                {
                    lock (held)
                    {
                        foreach ((string block, BlockMeter meter) in held) meterSink!(block, meter);
                    }
                };
            }

            return (p.Key, v, mine, took);
        })];
        if (StartBy.Value is { } start)
        {
            // Pulse, the first start: a branch that is not made by the deadline plays silent and comes in on its own when it is made
            await Task.WhenAny(Task.WhenAll(jobs), start.Deadline);
            Trace?.Invoke($"deadline: {jobs.Count(j => !j.IsCompleted)} of {jobs.Length} branches late");
            for (int i = 0; i < jobs.Length; i++)
            {
                if (jobs[i].IsCompleted) continue;
                helds[i] = null;   // its meters come in with it (Heard, after its bar line)
                FusePlan late = plans.Values.ElementAt(i);
                FuseChainVoice stand = start.Late(late.Target, jobs[i], rate, channels, ExpectedMono(parsed, current.Spec, late));
                jobs[i] = Task.FromResult((plans.Keys.ElementAt(i), (FuseChainVoice?)stand, new List<Stream>(), new Dictionary<string, string>()));
            }
        }

        (string Port, FuseChainVoice? Voice, List<Stream> Opened, Dictionary<string, string> Took)[] made = await Task.WhenAll(jobs);
        if (meterSink is not null && made.All(m => m.Voice is not null))
        {
            // the ones made in time (a stand-in has none: its branch hands them over): into the tree's set, or with the branch around this sum
            for (int i = 0; i < made.Length; i++)
            {
                if (helds[i] is not { } held) continue;
                if (around is null)
                {
                    made[i].Voice!.Heard?.Invoke();
                    continue;
                }

                lock (held)
                {
                    lock (around) around.AddRange(held);
                }
            }
        }

        foreach ((_, _, List<Stream> mine, Dictionary<string, string> took) in made)
        {
            opened.AddRange(mine);
            foreach ((string block, string why) in took) toTake?.TryAdd(block, why);
        }

        if (made.Any(m => m.Voice is null))
        {
            foreach ((_, FuseChainVoice? v, _, _) in made) v?.RetireAll();
            return null;
        }

        return made.ToDictionary(m => m.Port, m => m.Voice!, StringComparer.Ordinal);
    }

    /// <summary>
    /// The first tree of a Pulse start as the host makes it (for the benchmark and the tests): a branch that is not made <paramref name="deadlineMs"/>
    /// after the start plays silent and comes in on its own when it is made; the blocks of those branches are given.
    /// </summary>
    /// <param name="pulse">The Pulse project.</param>
    /// <param name="path">The song.</param>
    /// <param name="text">The text.</param>
    /// <param name="parsed">The parsed song.</param>
    /// <param name="plan">The plan.</param>
    /// <param name="rate">The rate.</param>
    /// <param name="opened">The streams the tree opens.</param>
    /// <param name="deadlineMs">The moment by which the tree must play.</param>
    /// <returns>The voice and the late blocks.</returns>
    internal static async Task<(FuseChainVoice? Voice, IReadOnlyList<string> Late)> FirstTreeAsync(
        PulseProject pulse, string path, string text, AmpleDocument parsed, FusePlan plan, int rate, List<Stream> opened, int deadlineMs)
    {
        ArgumentNullException.ThrowIfNull(pulse);
        pulse.BeginTree();
        PulseStart start = new(Task.Delay(deadlineMs), pulse);
        StartBy.Value = start;
        TreeShare.Value = Shares.Of(plan);   // PULSE2: as the host
        TreeTrackers.Value = new Ample.Audio.Tracker.TrackerTileTable(keepStates: FuseWorkers.ForStudio is not null);
        try
        {
            FuseChainVoice? voice = await SubVoiceAsync(pulse, path, text, parsed, plan, rate, 2, opened);
            return (voice, start.Blocks);
        }
        finally
        {
            StartBy.Value = null;
        }
    }

    /// <summary>The first start of Pulse (nothing plays yet): the moment by which the tree must play, and the branches that were not made by then.</summary>
    internal sealed class PulseStart(Task deadline, PulseProject pulse)
    {
        /// <summary>Gets the moment by which the tree must play.</summary>
        public Task Deadline => deadline;

        /// <summary>Gets the blocks whose branch was not made in time.</summary>
        public List<string> Blocks { get; } = [];

        /// <summary>A branch that is still being made: a silent stand-in plays, and the branch comes in on its own on a bar line when it is made.</summary>
        /// <param name="block">The block the branch ends in.</param>
        /// <param name="job">The making.</param>
        /// <param name="rate">The rate of the tree.</param>
        /// <param name="channels">The channels.</param>
        /// <returns>The voice to put in the tree now.</returns>
        /// <param name="mono">Whether the branch will most likely be mono (<see cref="ExpectedMono"/>): the blocks above are made for that.</param>
        public FuseChainVoice Late(
            string block, Task<(string Port, FuseChainVoice? Voice, List<Stream> Opened, Dictionary<string, string> Took)> job, int rate, int channels,
            bool mono = false)
        {
            ArgumentNullException.ThrowIfNull(job);
            lock (Blocks) Blocks.Add(block);
            pulse.MarkRendering(block);
            SwapInput swap = new(pulse.Silent(rate, channels));
            TreeTurns? turns = TurnsOfTree.Value;
            CancellationToken run = pulse.Run;   // the run it is made for: a branch that lands after a Cancel never reaches the next run
            pulse.RunAside(
                async () =>
                {
                    (string Port, FuseChainVoice? Voice, List<Stream> Opened, Dictionary<string, string> Took) made;
                    try
                    {
                        made = await job.ConfigureAwait(false);
                    }
                    catch (OperationCanceledException)
                    {
                        return;   // its making was stopped: nothing comes in
                    }

                    if (made.Voice is not { } voice) return;
                    turns?.Follow(voice);
                    pulse.HandOverLate(block, swap, voice, made.Opened, run);
                },
                "late branch " + block);
            return PulseProject.Outer(block, swap, mono);
        }
    }

    /// <summary>
    /// Whether a branch that is not made yet will most likely be mono (item 4 of PULSE2: the blocks above a stand-in are made for its channels, and 31 of
    /// 60 branches of Transcendence came in with other channels than their stereo stand-in): a live instrument is mono (a synth without panned notes, a
    /// summed SoundFont), a mixer or bus is what its channels value says or what its inputs are, a take is not known (stereo); then the live blocks.
    /// </summary>
    /// <param name="parsed">The song.</param>
    /// <param name="spec">The templates.</param>
    /// <param name="plan">The branch.</param>
    /// <returns>True when it will be mono.</returns>
    internal static bool ExpectedMono(AmpleDocument parsed, SpecData spec, FusePlan plan)
    {
        ArgumentNullException.ThrowIfNull(parsed);
        ArgumentNullException.ThrowIfNull(plan);
        bool mono;
        if (plan.Cut is not null)
        {
            mono = ExpectedMono(parsed, spec, plan.Inputs![FusePlan.CutPort]);
        }
        else if (plan.Timed is { } type && parsed.Blocks.FirstOrDefault(b => b.Name == plan.Source) is { } turned)
        {
            // a cut writes a stereo file, whatever goes in; the others keep the channels of their sound
            mono = Ample.Audio.Engine.ChannelMode.Of(turned, parsed) == "mono" || (type != "cut" && ExpectedMono(parsed, spec, plan.Inputs![FusePlanTime.Sound]));
        }
        else if (plan.Inputs is { Count: > 0 } inputs && parsed.Blocks.FirstOrDefault(b => b.Name == plan.Source) is { } mixer)
        {
            string? Value(string name) => mixer.Parameters.FirstOrDefault(p => p.Name == name)?.Value.Trim().Trim('"');
            bool placed = LiveTwins.Places(mixer) || Value("channels") == "stereo";
            mono = mixer.Type == "join" ? Ample.Audio.Engine.ChannelMode.Of(mixer, parsed) == "mono"   // a join's file is stereo, whatever goes in
                : Value("channels") == "mono" || (inputs.Values.All(i => ExpectedMono(parsed, spec, i)) && !placed);   // as BottomAsync decides
        }
        else
        {
            mono = plan.NotesFrom is not null || plan.PlaysOwn;
        }

        foreach (string live in plan.Live)
        {
            if (parsed.Blocks.FirstOrDefault(b => b.Name == live) is not { } node) continue;
            mono = StreamingEffects.MonoAfter(node.Type, FuseParameters.Of(node, spec, AmpleVersions.Of(parsed)), plan.OutputOf(live), mono, Modes.Of(node, parsed), plan.SectionsOf(live));
        }

        return mono;
    }

    // set while the first tree of a Pulse start is made (it flows into the tasks that make its branches)
    private static readonly AsyncLocal<PulseStart?> StartBy = new();

    // the project the tree is made from: in Pulse the one that never renders in the caller's time, made once per open project
    private IFuseProject? Project()
    {
        if (session() is not { } current) return null;
        return pulse ? PulseOf(current) : current;
    }

    /// <summary>Files of the project changed on the disk (a sample, an imported song): Pulse makes its pass and controls again at the next ask.</summary>
    /// <param name="paths">The files, from the project, with <c>/</c>; null: not known.</param>
    /// <param name="untold">Those of them Pulse was not told about yet (a file the Studio wrote itself was told at the write); null: all.</param>
    public void FilesChanged(IReadOnlyCollection<string>? paths = null, IReadOnlyCollection<string>? untold = null)
    {
        preparsed = null;
        if (pulseProject is { } p)
        {
            p.FilesChanged(untold ?? paths);   // one rule (PulseProject.FilesChanged): a song nothing reads is no reason to make the pass again
        }

        TrackerFilesChanged(paths);
    }

    // the Pulse project of the open project, made once per project (Play in Pulse and the notes made when a song is opened share it)
    private PulseProject PulseOf(IFuseProject current)
    {
        if (!ReferenceEquals(pulseProject?.Inner, current))
        {
            pulseProject?.Cancel();
            pulseProject = new PulseProject(current);
            pulseProject.CameIn += PulseCameIn;
            pulseProject.Landed += _ => pulseDispatcher?.BeginInvoke(SoundLanded);
            pulseProject.OpenRun = b => OpenLog?.Invoke(b, "Pulse");   // every background build shows in the Build Log
        }

        return pulseProject;
    }

    /// <summary>
    /// Makes the notes of a song that is opened or chosen in the background (the one notes pass of Pulse), so a later Play in Pulse finds the pass
    /// running or done instead of starting it. Nothing while something plays (the pass of a new text would end the tree's pass).
    /// </summary>
    /// <param name="song">The song.</param>
    /// <returns>The work, or null when nothing is started.</returns>
    public Task? WarmNotes(SongDocument song)
    {
        ArgumentNullException.ThrowIfNull(song);
        if (!WarmNotesOn) return null;
        System.Windows.Threading.Dispatcher ui = System.Windows.Threading.Dispatcher.CurrentDispatcher;
        string name = System.IO.Path.GetFileName(song.Path);
        (string Path, string Text) asked = (song.Path, song.Text);
        Task? work = WarmNotes(song.Path, song.Text, (seconds, count, levels) => ui.BeginInvoke(() =>
        {
            // the song asked several times (opened, chosen, checked) waits for one pass: it is said once (it was said four times)
            if (notesSaid == asked) return;
            notesSaid = asked;
            Log("info", $"Pulse: the notes of {name} are made ({count} blocks, {levels} SoundFont levels, {seconds:0.0} s).", null);
            if (!Sounding) StatusChanged?.Invoke($"Notes ready: {name}");
        }));
        if (work is not null) StatusChanged?.Invoke($"Notes: {name}…");
        return work;
    }

    private (string Path, string Text)? notesSaid;   // the song and text whose notes were said last

    /// <summary>Gets or sets whether a song's notes are made when it is opened (AMPLE_PULSE_WARM=0 switches it off).</summary>
    internal static bool WarmNotesOn { get; set; } = Environment.GetEnvironmentVariable("AMPLE_PULSE_WARM") != "0";

    /// <summary>
    /// Makes the twin of every SoundFont block of a song once and drops it, so its dry pass (the level Build gives its take, 4 to 10 s per block on
    /// Transcendence) is in the project's measures before Play makes the tree; the same request as the tree's (its parse, the chain's rate, the notes of
    /// the pass), so the tree finds it by its key. One at a time: the dry pass uses several threads itself.
    /// </summary>
    /// <param name="current">The project.</param>
    /// <param name="parsed">The song as Play parses it.</param>
    /// <param name="held">The Pulse project whose pass made the notes.</param>
    /// <returns>How many twins were made.</returns>
    internal static int MeasureTwins(IFuseProject current, AmpleDocument parsed, PulseProject held)
    {
        ArgumentNullException.ThrowIfNull(current);
        ArgumentNullException.ThrowIfNull(parsed);
        ArgumentNullException.ThrowIfNull(held);
        if (current.Measures is not { } measures) return 0;
        int rate = ChainRate(parsed), made = 0;
        foreach (BlockNode b in parsed.Blocks.Where(b => !b.Skipped && StreamingInstruments.SoundFonts.Contains(b.Type)))
        {
            if (b.Froms.FirstOrDefault(f => !f.Disabled && (f.Input == "notes" || (b.Type == "midi-render" && f.Input == "sequence"))) is not { } from) continue;
            if (held.NoteBytes(from.Block + "." + from.Output) is not { } data) continue;
            try
            {
                if (FuseInstruments.Create(current.Spec, current.ProjectRoot, parsed, b, data, rate, measures) is { } twin)
                {
                    made++;
                    (twin as IDisposable)?.Dispose();
                }
            }
#pragma warning disable CA1031 // a twin that cannot be made here is made (or refused) by the tree as before
            catch (Exception failed)
#pragma warning restore CA1031
            {
                System.Diagnostics.Trace.WriteLine($"Pulse: the twin of {b.Name} could not be measured ahead: {failed.Message}");
            }
        }

        return made;
    }

    /// <summary>Gets the Pulse project of the open project, or null before one was made (for tests).</summary>
    internal PulseProject? PulseNow => pulseProject;

    /// <summary>The work of <see cref="WarmNotes(SongDocument)"/> for a path and a text.</summary>
    /// <param name="path">The song.</param>
    /// <param name="text">Its text.</param>
    /// <param name="done">Told the seconds, the note blocks and the SoundFont twins measured when the work is done.</param>
    /// <returns>The work, or null when nothing is started.</returns>
    internal Task? WarmNotes(string path, string text, Action<double, int, int>? done = null)
    {
        if (Sounding || session() is not { } current) return null;
        PulseProject held = PulseOf(current);
        return Task.Run(async () =>
        {
            try
            {
                System.Diagnostics.Stopwatch clock = System.Diagnostics.Stopwatch.StartNew();
                AmpleDocument parsed = held.ParseForPlay(text);
                IReadOnlyCollection<(string Block, string Output)> notes = PassOf(parsed, held.Spec);
                if (notes.Count == 0) return;
                await held.Prepare(path, text, notes).ConfigureAwait(false);
                int levels = MeasureTwins(current, parsed, held);
                done?.Invoke(clock.Elapsed.TotalSeconds, notes.Count, levels);
            }
            catch (OperationCanceledException)
            {
                // another song was chosen: its pass runs now
            }
#pragma warning disable CA1031 // a failure here only means Play makes the notes itself, as before
            catch (Exception failed)
#pragma warning restore CA1031
            {
                System.Diagnostics.Trace.WriteLine("Pulse: the notes made on open failed: " + failed.Message);
            }
        });
    }

    // a branch came in on its own (a pool thread): the board says so; nothing else is made again
    private void PulseCameIn(string block)
    {
        if (!pulse || pulseDispatcher is not { } ui) return;
        cameInLate = true;   // said before its bar line: the tree has it a moment later (KnowLate)
        // UI-LAG: a burst of branches is one refresh of the states, and the song is not parsed again (that took ~300 ms of the UI thread per branch)
        pulseCameIn ??= new Coalescer<string>(
            flush => ui.BeginInvoke(System.Windows.Threading.DispatcherPriority.Background, flush),
            came =>
            {
                if (!pulse || plan is not { } p) return;
                foreach (string b in came) Log("info", $"Pulse: {b} came in on a bar line.", null);
                PublishStates(p);
            });
        pulseCameIn.Add(block);
    }

    private Coalescer<string>? pulseCameIn;

    // What the sound at the bottom of the whole tree waits for (its take, its notes) while a stand-in plays. Of says which version of it: a name such as "take:x" is the same
    // for the take after an edit.
    private sealed record SoundWait(IReadOnlySet<string> Waits, string Of)
    {
        public bool Asked { get; set; }   // the tree is being made again for it

        public int Tries { get; set; }
    }

    private const int SoundTries = 3;   // a tree that cannot be made is not asked for without end
    private SoundWait? soundWait;       // of the tree that plays; null: it waits for nothing
    private string? soundCame;          // the version the tree that plays was made again for: once for the same one

    // The sound at the bottom of the tree has no swap, as a branch of a mixer has: when it is there the tree is made again at the place that is heard. Without this a song
    // whose only sound plays from a take that was not built yet stayed silent. On the UI thread.
    private void SoundLanded()
    {
        if (!pulse || voice is null || soundWait is not { Asked: false, Tries: < SoundTries } wait || soundCame == wait.Of || pulseProject?.IsThere(wait.Waits) != true) return;
        wait.Asked = true;
        wait.Tries++;
        Relisten("the sound of the song is ready", DragRelistenDelay);
    }

    // the tree was asked for again: when the old one still plays it could not be made, and what it waits for is still wanted
    private void SoundTried(SoundWait? before)
    {
        if (before is null || !ReferenceEquals(soundWait, before)) return;
        before.Asked = false;
        SoundLanded();
    }

    /// <summary>
    /// The frame a Pulse branch that is ready comes in at: in the first bar of a play from the start at once (a twentieth of a second ahead), else the
    /// first bar line after the frame its swap plays now, and never before the line a half second ahead of what is heard.
    /// </summary>
    /// <param name="frame">The frame the swap plays now (the tree reads ahead of what is heard).</param>
    /// <param name="heardLine">The first bar line half a second ahead of what is heard (0 before the grid is set).</param>
    /// <param name="barFrames">The frames of one bar of the tree.</param>
    /// <param name="fromStart">Whether the song plays from its start.</param>
    /// <param name="rate">The rate of the tree.</param>
    /// <returns>The frame, after <paramref name="frame"/>.</returns>
    /// <summary>How long <c>pulse.come-in fade</c> fades a branch in.</summary>
    internal const int FadeInMs = 15;

    /// <summary>The frame a branch that is ready comes in at, by <c>pulse.come-in</c>: on a bar line (<see cref="PulseLine"/>), or a moment after the frame the swap plays.</summary>
    /// <param name="comeIn">The setting.</param>
    /// <param name="frame">The frame the swap plays now.</param>
    /// <param name="heardLine">The first bar line half a second ahead of what is heard.</param>
    /// <param name="barFrames">Frames per bar.</param>
    /// <param name="fromStart">Whether the tree started at the song's start.</param>
    /// <param name="rate">The song's rate.</param>
    /// <param name="clock">The clock of a song whose bars differ in length, or null.</param>
    /// <returns>The song frame.</returns>
    internal static long ComeInLine(PulseComeIn comeIn, long frame, long heardLine, long barFrames, bool fromStart, int rate, SongClock? clock = null) =>
        comeIn == PulseComeIn.Bar ? PulseLine(frame, heardLine, barFrames, fromStart, rate, clock) : frame + (rate / 20);   // 50 ms: time to move the branch there

    internal static long PulseLine(long frame, long heardLine, long barFrames, bool fromStart, int rate, SongClock? clock = null)
    {
        if (fromStart && frame < barFrames) return frame + (rate / 20);
        long after = clock is not null ? clock.BarStart(clock.BarAt(frame) + 1) : barFrames > 0 ? ((frame / barFrames) + 1) * barFrames : frame + (rate / 20);   // a line the swap has not played yet
        return Math.Max(heardLine, after);
    }

    // Pulse ends (Stop, Fuse play, listening to one block): its background builds stop
    private void EndPulse()
    {
        if (!pulse) return;
        StopSegments();
        pulse = false;
        pulseProject?.Cancel();
    }

    /// <summary>The board states of a Pulse tree: a take that is built in the background is Rendering (silent) or Stale (the take of before plays).</summary>
    /// <param name="states">The states of the plan.</param>
    /// <returns>The same states with the takes of Pulse.</returns>
    private Dictionary<string, FuseKind> PulseStates(Dictionary<string, FuseKind> states) =>
        pulse && pulseProject is { } p ? WithPulseTakes(states, p.States()) : states;

    /// <summary>The board states with the takes of Pulse: a block planned as a take that is built in the background is Rendering or Stale.</summary>
    /// <param name="states">The states of the plan.</param>
    /// <param name="takes">The takes of Pulse.</param>
    /// <returns>The states.</returns>
    internal static Dictionary<string, FuseKind> WithPulseTakes(Dictionary<string, FuseKind> states, IReadOnlyDictionary<string, PulseTake> takes)
    {
        ArgumentNullException.ThrowIfNull(states);
        ArgumentNullException.ThrowIfNull(takes);
        foreach ((string block, PulseTake take) in takes)
        {
            if (!states.TryGetValue(block, out FuseKind kind)) continue;
            if (take == PulseTake.Rendering) states[block] = FuseKind.Rendering;   // silent until it is there (a take, or a branch made late)
            else if (take == PulseTake.Stale && kind == FuseKind.Cached) states[block] = FuseKind.Stale;
        }

        return states;
    }
}
