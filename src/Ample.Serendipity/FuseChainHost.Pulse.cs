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
    /// <returns>False when the song has no master block.</returns>
    public bool PlayPulse(SongDocument song)
    {
        ArgumentNullException.ThrowIfNull(song);
        if (session() is not { } current || MasterOf(current, song) is not { } master) return false;
        Logged?.Invoke("start", "Pulse play: " + Path.GetFileName(song.Path), null);
        hotOnly = false;   // no hot set: everything that can run live runs live
        hotOrder.Clear();
        pulse = true;
        pulseDispatcher = System.Windows.Threading.Dispatcher.CurrentDispatcher;
        diagnostics.Clear();
        StopSegments();
        Launch(() => StartPulseAsync(song, master.Name), "Pulse cannot start: ");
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
            Log("error", failure + e.Message, null);
            StatusChanged?.Invoke(failure + e.Message);
        }
    }

    // Z115: the master of a song from the model of its last check when no check is running (a parse of a big song took 0.3 to 0.5 s of the UI
    // thread at Play); a song that is being checked is parsed here
    private static BlockNode? MasterOf(IFuseProject current, SongDocument song) =>
        (song.Parsed is { } checkedModel && !song.IsChecking ? checkedModel : current.Parse(song.Text)).Blocks
            .FirstOrDefault(b => b.Type == "master" && !b.Skipped);

    // every tree is made through here: in Pulse the background builds wait meanwhile (they would take cores from it, and the tree's notes come first)
    private async Task ListenAsync(SongDocument song, string block, string? limitReason, long startFrame = 0, int cut = 0, bool soon = false, bool seek = false)
    {
        // from here the new chain is on its way (Pulse first prepares its notes while the old one still plays): a knob turned now is also kept for the new one
        listening++;
        try
        {
            await ListenPreparedAsync(song, block, limitReason, startFrame, cut, soon, seek);
        }
        finally
        {
            if (--listening == 0) GiveTurnedMeanwhile();
        }
    }

    private async Task ListenPreparedAsync(SongDocument song, string block, string? limitReason, long startFrame, int cut, bool soon, bool seek)
    {
        PulseProject? held = pulse ? Project() as PulseProject : null;
        int cancels = playCancels;
        if (held is not null)
        {
            string pulseText = song.Text;
            AmpleDocument parsed = await Task.Run(() => held.ParseForPlay(pulseText));   // Z115: a parse of a big song is 0.3 to 0.5 s, off the UI thread
            StreamTiming timing0 = FusePlan.TimingOf(parsed, 1);
            held.SilentRate = timing0.SongRate;
            held.SilentFrames = (long)SongBars(parsed) * timing0.SamplesPerBar;   // as long as a block take that is not placed
            held.Playhead = () => voice?.Position ?? startFrame;
            int songRate = timing0.SongRate;
            int deviceRate = StudioAudioOutput.Shared.ProbeFormat().Rate is var d and > 0 ? d : songRate;
            // a branch comes in on the first bar line at least half a second ahead (the rings of the tree read ahead of what is heard)
            held.NextLine = () => ToChain(
                StudioTransport.TakeFrameAt(StudioTransport.NextBarLine(StudioAudioOutput.Shared.FramesPlayed + (deviceRate / 2))), songRate, deviceRate);
            // at the song's very start a bar line is a whole bar of silence away: in the first bar a branch that is ready comes in at once, where it is
            long firstBar = timing0.SamplesPerBar;
            held.BranchLine = startFrame == 0
                ? frame => frame < firstBar ? frame + (songRate / 20) : held.NextLine()
                : null;
            held.BeginTree();
            held.Hold(true);
            // W15: the notes of every note block and the takes in the cache in one pass; when nothing plays yet it may hold the start only a moment,
            // what it has not found by then plays silent (RENDER) and comes in on a bar line when the pass lands
            Task prepared = held.Prepare(song.Path, song.Text, NotesOf(parsed));
            await Task.WhenAny(prepared, Task.Delay(voice is null ? PassWaitMs : 60_000));
        }

        // the first start of Pulse may not wait for a slow branch (a SoundFont, a sample set): what is not made a moment after the pass plays silent
        // and comes in on its own on a bar line (SwapInput), as every branch whose notes or take come later
        if (cancels != playCancels)
        {
            held?.Hold(false);
            return;   // stopped while the notes were prepared
        }

        PulseStart? start = held is not null && voice is null ? new PulseStart(Task.Delay(StartWaitMs), held) : null;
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
    internal static int PassWaitMs { get; set; } = 300;   // measured: 1.5 s held the first sound at 3.1 s, 0.3 s gives 1.8 to 2.5 s

    /// <summary>The note blocks and outputs every live instrument of the song plays from (its notes input; a midi-render's sequence too).</summary>
    /// <param name="parsed">The song.</param>
    /// <returns>The blocks and outputs.</returns>
    internal static IReadOnlyCollection<(string Block, string Output)> NotesOf(AmpleDocument parsed)
    {
        ArgumentNullException.ThrowIfNull(parsed);
        HashSet<(string, string)> found = [];
        foreach (BlockNode b in parsed.Blocks.Where(b => !b.Skipped && StreamingInstruments.Types.Contains(b.Type)))
        {
            foreach (FromLine f in b.Froms.Where(f => !f.Disabled && (f.Input == "notes" || (b.Type == "midi-render" && f.Input == "sequence")))) found.Add((f.Block, f.Output));
        }

        return found;
    }

    /// <summary>
    /// The song's length in bars as the build counts it for a block take that is not placed (BuildEngine.SongBars: the end of the last placement, else a
    /// bars value, else 8), for the length of a silent take. A sequencer's playlist length is not inferred here.
    /// </summary>
    /// <param name="parsed">The song.</param>
    /// <returns>The bars.</returns>
    internal static int SongBars(AmpleDocument parsed)
    {
        ArgumentNullException.ThrowIfNull(parsed);
        int bars = 0;
        foreach (BlockNode b in parsed.Blocks.Where(b => !b.Skipped))
        {
            int end = b.Parts.Count > 0 ? b.Parts.Max(p => p.At + p.Length - 1)
                : b.Parameters.FirstOrDefault(p => p.Name == "bars") is { Number: double n } ? (int)n : 0;
            bars = Math.Max(bars, end);
        }

        return bars == 0 ? 8 : bars;
    }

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

    /// <summary>
    /// The placement of a branch the build places at a bar (an input of a mixer or bus, <see cref="FusePlan.PlacedBar"/>): its bottom is wrapped in a
    /// <see cref="PlacedInput"/> that is silent before that song frame and after its own length; the song frame, or 0 when it plays as it is.
    /// </summary>
    /// <param name="parsed">The song.</param>
    /// <param name="plan">The branch.</param>
    /// <param name="rate">The rate of the tree.</param>
    /// <param name="bottom">Its bottom, wrapped when placed.</param>
    /// <returns>The song frame it is placed at.</returns>
    internal static long Placed(AmpleDocument parsed, FusePlan plan, int rate, ref IFuseInput bottom)
    {
        ArgumentNullException.ThrowIfNull(plan);
        if (plan.PlacedBar <= 1) return 0;
        long at = (long)(plan.PlacedBar - 1) * FusePlan.TimingOf(parsed, rate).SamplesPerBar;   // the build's range starts at bar 1
        int spb = FusePlan.TimingOf(parsed, rate).SamplesPerBar;
        long length = bottom is TailedInput tailed ? tailed.TotalFrames   // Z99: the tail is part of what is placed
            : bottom.FirstTake?.LengthFrames ?? (bottom as InstrumentInput)?.Instrument.LengthFrames ?? long.MaxValue;
        if (parsed.Blocks.FirstOrDefault(b => b.Name == plan.Source) is { Parts: [var part] }) length = Math.Min(length, (long)part.Length * spb);   // its own bars
        bottom = new PlacedInput(bottom, at, length);
        return at;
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
            FuseChainVoice? v = await Task.Run(() =>
            {
                if (held is not null) HeldMeters.Value = held;
                return SubVoiceAsync(current, path, text, parsed, p.Value, rate, channels, mine, took);
            });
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

                    if (made.Voice is { } voice) pulse.HandOverLate(block, swap, voice, made.Opened, run);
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
        if (plan.Inputs is { Count: > 0 } inputs && parsed.Blocks.FirstOrDefault(b => b.Name == plan.Source) is { } mixer)
        {
            string? Value(string name) => mixer.Parameters.FirstOrDefault(p => p.Name == name)?.Value.Trim().Trim('"');
            bool placed = (Value("pan") ?? "c").Split(' ', StringSplitOptions.RemoveEmptyEntries).Any(p => p is not ("c" or "centre" or "center" or "0"))
                || Value("channels") == "stereo";
            mono = Value("channels") == "mono" || (inputs.Values.All(i => ExpectedMono(parsed, spec, i)) && !placed);   // as BottomAsync decides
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
        if (!pulse) return current;
        if (!ReferenceEquals(pulseProject?.Inner, current))
        {
            pulseProject?.Cancel();
            pulseProject = new PulseProject(current);
            pulseProject.CameIn += PulseCameIn;
            pulseProject.OpenRun = b => OpenLog?.Invoke(b, "Pulse");   // every background build shows in the Build Log
        }

        return pulseProject;
    }

    // a branch came in on its own (a pool thread): the board says so; nothing else is made again
    private void PulseCameIn(string block)
    {
        if (!pulse || pulseDispatcher is not { } ui) return;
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
