using System.IO;
using Ample.Audio.Streaming;
using Ample.Language;

namespace Ample.Serendipity.Playback;

/// <summary>Where the take of a block a Pulse tree plays from stands (plan/pulse/README.md 1, 3).</summary>
public enum PulseTake
{
    /// <summary>Its take was in the cache: it plays.</summary>
    Ready,

    /// <summary>No take yet: it plays silent and its take is built in the background (RENDER on the board).</summary>
    Rendering,

    /// <summary>The text changed under it: the take of before plays while the new one is built (STALE on the board).</summary>
    Stale,
}

/// <summary>
/// The project as Pulse sees it (plan/pulse/README.md 3.1, "compile, do not render"): a Fuse tree asks it for the take of every block that cannot run live
/// (reverse, join, trim, a placed instrument, a block the budget cut). A take in the cache is given at once; for one that is not, the tree gets the take of
/// before (while the text changed under it) or silence, and the take is built in the background, the blocks nearest the playhead and the smallest
/// builds first. When one lands <see cref="Landed"/> is raised (on a pool thread) and the next tree finds it in the cache. Everything else (the notes, the
/// templates, the files) is the inner project's. It builds only what a Build builds, through the same engine, so no plan hash changes.
/// </summary>
public sealed class PulseProject : IFuseProject
{
    /// <summary>Why the notes of a block are not there yet: the one notes pass of the song still runs (not a failure: they come in on a bar line).</summary>
    internal const string NotesPending = "Pulse makes the notes of the song in one pass; it comes in on a bar line";

    private readonly IFuseProject inner;
    private readonly object gate = new();
    private readonly Dictionary<string, WaveSource> lastGood = new(StringComparer.Ordinal);   // block + port: the take of before (STALE while a new one builds)
    private readonly Dictionary<string, Job> queue = new(StringComparer.Ordinal);
    private readonly Dictionary<string, PulseTake> states = new(StringComparer.Ordinal);
    private readonly Dictionary<string, (Job Job, CancellationTokenSource Stop)> running = new(StringComparer.Ordinal);   // the background builds now
    private int ending;   // builds of an older text that still run after a newer build of their block took their entry (under the gate)
    private string text = string.Empty;
    private int holds;   // the trees being made (Hold)
    private readonly Dictionary<string, WaveSource> ready = new(StringComparer.Ordinal);   // block + port: found or built for the text now
    private Task<PulsePass?>? pass;   // the one pass of the text now (the notes, the takes in the cache)
    private string passText = string.Empty;
    private string passSong = string.Empty;   // the song of the pass: a pass of another song stops it (a song chosen while the notes of another were made)
    private CancellationTokenSource? passStop;
    private bool askedEarly;   // a tree asked before the pass was there: it is made again when the pass lands
    private int passGeneration;   // the pass now: the end and the notes of an older pass (another song, cancelled) never touch it
    private readonly Dictionary<string, byte[]> early = new(StringComparer.Ordinal);   // PULSE2: the notes the pass handed on before it ended
    private static readonly AsyncLocal<HashSet<string>?> Waits = new();   // what the branch being made waits for (PULSE2)
    private static readonly AsyncLocal<HashSet<string>?> RemadeWaits = new();   // what a branch made again still waits for

    /// <summary>The data id of a silent take (no take in the cache yet).</summary>
    public const string SilentPrefix = "pulse-silent:";

    /// <summary>
    /// A Pulse project for branches that are not a song tree of the host (H5, a Performance set's clips): the rate and the length of a silent take, the
    /// frame heard now and the line a branch comes in at are given here, so whoever plays the clips does not set what the host sets around a tree.
    /// </summary>
    /// <param name="inner">The project.</param>
    /// <param name="rate">The song's rate (a silent take's).</param>
    /// <param name="frames">The length of a silent take (the song's length).</param>
    /// <param name="playhead">The frame heard now, for the order of the background builds; null for 0.</param>
    /// <param name="nextLine">The line a branch that is ready comes in at; null for 0 (then give each <see cref="SwapInput.LineAfter"/>).</param>
    /// <returns>The project.</returns>
    public static PulseProject ForClips(IFuseProject inner, int rate, long frames, Func<long>? playhead = null, Func<long>? nextLine = null) =>
        new(inner) { SilentRate = rate, SilentFrames = frames, Playhead = playhead ?? (() => 0), NextLine = nextLine ?? (() => 0) };

    /// <summary>Initializes a new instance of the <see cref="PulseProject"/> class.</summary>
    /// <param name="inner">The project.</param>
    public PulseProject(IFuseProject inner)
    {
        this.inner = inner ?? throw new ArgumentNullException(nameof(inner));
        filesSeen = inner.FilesRevision;
    }

    /// <summary>
    /// Gets or sets the line every branch of this project comes in at when its own <see cref="SwapInput.LineAfter"/> is not set (H1 for a Performance set: the
    /// next bar of the clip's own clock after the frame the swap plays), or null for <see cref="NextLine"/>.
    /// </summary>
    public Func<long, long>? BranchLine { get; set; }

    /// <summary>Gets or sets the frames a branch that comes in is faded in over (<c>pulse.come-in fade</c>); 0: none.</summary>
    public int FadeInFrames { get; set; }

    /// <summary>Gets the project behind it.</summary>
    public IFuseProject Inner => inner;

    private readonly Dictionary<string, PulseProject> children = new(OperatingSystem.IsWindows() ? StringComparer.OrdinalIgnoreCase : StringComparer.Ordinal);

    /// <summary>
    /// The Pulse of a song an import-amplet block plays live (P8, plan/amplet-render-block/pulse-live.md): its own takes and background builds (a song
    /// has its own block names and its own text), over the same project, on this one's clock, cancelled with it.
    /// </summary>
    /// <param name="songPath">The full path of the imported song.</param>
    /// <param name="offset">A frame of this song minus the same moment as a frame of the imported song: each place of a song has its own child.</param>
    /// <returns>The child.</returns>
    public PulseProject ChildFor(string songPath, long offset)
    {
        PulseProject child;
        lock (gate)
        {
            string key = songPath + "@" + offset.ToString(System.Globalization.CultureInfo.InvariantCulture);   // #2654: per song and place
            if (!children.TryGetValue(key, out child!))
            {
                child = new PulseProject(inner) { OpenRun = OpenRun };
                child.CameIn += b => CameIn?.Invoke(b);
                children[key] = child;
            }
        }

        child.SilentRate = SilentRate;
        child.SilentFrames = SilentFrames;
        child.Playhead = () => Math.Max(0, Playhead() - offset);
        child.NextLine = () => Math.Max(0, NextLine() - offset);
        child.BranchLine = BranchLine is { } line ? frame => line(frame + offset) - offset : null;
        child.FadeInFrames = FadeInFrames;
        return child;
    }

    /// <summary>Gets or sets the take frame that is heard now (from bar 1 at the song's rate), for the order of the background builds.</summary>
    public Func<long> Playhead { get; set; } = () => 0;

    /// <summary>Raised on a pool thread when a take that was missing is built (the block; the tree can be made again to play it).</summary>
    public event Action<string>? Landed;

    /// <summary>Gets the last background build that failed (the block and why), or null.</summary>
    public string? LastError { get; private set; }

    /// <summary>Gets the block whose take is being built in the background now, or an empty text.</summary>
    public string Building
    {
        get
        {
            lock (gate) return string.Join(',', running.Keys.Order(StringComparer.Ordinal));
        }
    }

    /// <summary>Gets or sets what opens a run in the Build Log for a background build (the block), or null for none.</summary>
    public Func<string, BuildRun?>? OpenRun { get; set; }

    private readonly List<LaterBranch> laters = [];
    private readonly Dictionary<string, string> measuredBy = new(StringComparer.Ordinal);   // a block whose take another block measures -> that block
    private readonly List<List<Stream>> streams = [];
    private static readonly AsyncLocal<string?> Remaking = new();
    private static readonly SemaphoreSlim Making = new(Math.Max(1, Environment.ProcessorCount - 2));   // half the cores left 64 branches waiting after 30 s

    /// <summary>Gets or sets the song frame of the bar line a branch that is ready comes in at (the host: the next bar line at least half a second ahead).</summary>
    public Func<long> NextLine { get; set; } = () => 0;

    /// <summary>Raised on a pool thread when a branch came in on its own (the block it ends in).</summary>
    public event Action<string>? CameIn;

    /// <summary>Gets how many branches wait to come in on their own.</summary>
    public int Late
    {
        get
        {
            lock (gate) return laters.Count;
        }
    }

    /// <summary>A new list for the streams a branch that comes in later opens (closed with <see cref="Cancel"/>).</summary>
    public List<Stream> Streams
    {
        get
        {
            List<Stream> mine = [];
            lock (gate) streams.Add(mine);
            return mine;
        }
    }

    /// <summary>Gets the run Pulse is in now: a <see cref="Cancel"/> ends it, and a branch made for it must not come into the next one.</summary>
    internal CancellationToken Run
    {
        get
        {
            lock (gate) return cancelled.Token;
        }
    }

    /// <summary>
    /// Lets a branch of the first tree that was made late come in (<see cref="HandOver"/>) and keeps its streams. When its run was cancelled meanwhile (Stop,
    /// another song), the branch is retired and its streams are closed: nothing of it reaches the next run (its state, its streams).
    /// </summary>
    /// <param name="source">The block at the bottom of the branch.</param>
    /// <param name="swap">Where it comes in.</param>
    /// <param name="made">The branch.</param>
    /// <param name="opened">The streams it opened.</param>
    /// <param name="run">The run it was made for (<see cref="Run"/> when its making started).</param>
    internal void HandOverLate(string source, SwapInput swap, FuseChainVoice made, List<Stream> opened, CancellationToken run)
    {
        ArgumentNullException.ThrowIfNull(made);
        ArgumentNullException.ThrowIfNull(opened);
        bool gone;
        lock (gate)
        {
            gone = run.IsCancellationRequested;
            if (!gone) streams.Add(opened);
        }

        if (gone)
        {
            made.RetireAll();
            foreach (Stream st in opened) st.Dispose();
            return;
        }

        HandOver(source, swap, made, run);
    }

    /// <summary>Keeps the streams of a branch made late until Pulse ends.</summary>
    /// <param name="opened">The streams.</param>
    public void KeepStreams(List<Stream> opened)
    {
        lock (gate) streams.Add(opened);
    }

    /// <summary>
    /// Forgets what was said about a block's source, so a branch being made says it again. Branches of one source are made at the same time (the inputs of a
    /// mixer): only the first of them forgets, so a branch that has said its state and is about to ask for it (<see cref="Later"/>) never finds it
    /// forgotten by another one (#2748: it played as a branch that was there, and was never made again).
    /// </summary>
    /// <param name="block">The block.</param>
    /// <returns>Dispose it when the branch is made (or given up).</returns>
    public IDisposable Unmark(string block)
    {
        lock (gate)
        {
            int others = making.GetValueOrDefault(block);
            if (others == 0) states.Remove(block);
            making[block] = others + 1;
        }

        return new MakeScope(this, block);
    }

    // the branches of a source that are being made now (under the gate)
    private readonly Dictionary<string, int> making = new(StringComparer.Ordinal);

    private sealed class MakeScope(PulseProject owner, string block) : IDisposable
    {
        private int done;

        public void Dispose()
        {
            if (Interlocked.Exchange(ref done, 1) != 0) return;
            lock (owner.gate)
            {
                int left = owner.making.GetValueOrDefault(block) - 1;
                if (left <= 0) owner.making.Remove(block);
                else owner.making[block] = left;
            }
        }
    }

    /// <summary>A branch that plays silence, as long as a silent take (a branch that is not made yet).</summary>
    /// <param name="rate">The rate.</param>
    /// <param name="channels">The channels.</param>
    /// <returns>The voice.</returns>
    public FuseChainVoice Silent(int rate, int channels) =>
        new(new TakeInput(new TakeStream(new NAudio.Wave.WaveFileReader(new SilentWave(rate, 2, SilentFrames)), rate, channels, "pulse silent")), []);

    /// <summary>
    /// The branch of a source as the tree gets it: as it is when its source is there; when its notes or its take are not there yet, a voice that plays it
    /// (silent, or the take of before) and changes to the real branch on a bar line when they come (<see cref="SwapInput"/>), without the tree being
    /// made again.
    /// </summary>
    /// <param name="source">The block at the bottom of the branch.</param>
    /// <param name="branch">The branch as it was made now.</param>
    /// <param name="make">Makes the branch again (when what it waits for is there).</param>
    /// <returns>The voice for the tree.</returns>
    public FuseChainVoice Later(string source, FuseChainVoice branch, Func<Task<FuseChainVoice?>> make) => Later(source, branch, make, null);

    /// <summary>
    /// The branch of a source as the tree gets it (<see cref="Later(string, FuseChainVoice, Func{Task{FuseChainVoice}})"/>), with what it waits for
    /// (<see cref="BeginWaits"/>): it is made again only when one of those lands (PULSE2: every landing made all 172 waiting branches again).
    /// </summary>
    /// <param name="source">The block at the bottom of the branch.</param>
    /// <param name="branch">The branch as it was made now.</param>
    /// <param name="make">Makes the branch again.</param>
    /// <param name="waits">What it waits for ("notes:", "pass:" or "take:" and a key), or null when that is not known (then every landing tries it).</param>
    /// <returns>The voice for the tree.</returns>
    public FuseChainVoice Later(string source, FuseChainVoice branch, Func<Task<FuseChainVoice?>> make, IReadOnlySet<string>? waits)
    {
        ArgumentNullException.ThrowIfNull(branch);
        if (Remaking.Value == source)
        {
            if (waits is not null && RemadeWaits.Value is { } still)
            {
                lock (still) still.UnionWith(waits);
            }

            return branch;   // being made again for its hand-over: the hand-over decides
        }

        SwapInput swap;
        lock (gate)
        {
            if (!states.TryGetValue(source, out PulseTake take) || take == PulseTake.Ready) return branch;
            swap = new SwapInput(branch);
            laters.Add(new LaterBranch(source, swap, make) { Waits = waits is null ? null : [.. waits] });
        }

        // what it waits for may have landed while it was made (the pass ended, its notes or its take came): it is tried at once, or it would wait for good
        if (waits is { Count: > 0 }) TryLaters(Answered);
        return Outer(source, swap, branch.MonoOut);
    }

    /// <summary>
    /// The voice around a branch that comes in later: one stage that passes the sound on, so the branch is heavy and gets a ring of its own (the
    /// workers render it ahead, not the audio thread; a benchmark of a song of 324 blocks had 28 late buffers without it).
    /// </summary>
    /// <param name="source">The block at the bottom of the branch.</param>
    /// <param name="swap">The bottom.</param>
    /// <param name="mono">Whether the branch is mono.</param>
    /// <returns>The voice.</returns>
    public static FuseChainVoice Outer(string source, SwapInput swap, bool mono) =>
        new(swap, [(FuseBranch.PulseStage + source, new Pass(), new BlockMeter())]) { MonoOut = mono };

    // passes the sound on as it is
    private sealed class Pass : Ample.Audio.Streaming.IStreamingEffect
    {
        public string BlockType => "pulse";

        public bool Exact => true;

        public int LatencyFrames => 0;

        public void Process(Span<int> interleaved, int frames)
        {
        }

        public void Reset()
        {
        }
    }

    // what the tree waited for may be there now: every waiting branch is made again off the audio thread, and the ones whose source is there come in.
    // E1 (#2550): a branch is claimed (Busy) in the same lock that picks it, so two landings at once never make and hand over one branch twice.
    // E2 (#2551): a remake that a Cancel overtakes stops (before it waits for a turn, before it is made, before it comes in) and retires what it made.
    internal void TryLaters(Func<string, bool> concerns)
    {
        LaterBranch[] waiting;
        CancellationToken stop;
        lock (gate)
        {
            waiting = [.. laters.Where(l => !l.Busy && (l.Waits is not { Count: > 0 } w || w.Any(concerns)))];
            foreach (LaterBranch later in waiting) later.Busy = true;
            stop = cancelled.Token;
        }

        Interlocked.Add(ref retried, waiting.Length);
        foreach (LaterBranch later in waiting)
        {
            Task remake = RunAside(() => RemakeAsync(later, stop), later.Source);
            lock (gate)
            {
                remakes.RemoveAll(t => t.IsCompleted);
                remakes.Add(remake);
            }
        }
    }

    private async Task RemakeAsync(LaterBranch later, CancellationToken stop)
    {
        Remaking.Value = later.Source;
        HashSet<string> still = new(StringComparer.Ordinal);
        RemadeWaits.Value = still;
        FuseChainVoice? made = null;
        try
        {
            await Turns.WaitAsync(stop).ConfigureAwait(false);   // a few at a time, in the order they were asked for: the audio and the rings come first
        }
        catch (OperationCanceledException)
        {
            return;   // cancelled while it waited for a turn: never made
        }

        try
        {
            if (!stop.IsCancellationRequested) made = await later.Make().ConfigureAwait(false);
        }
#pragma warning disable CA1031 // a branch that cannot be made again keeps playing what it plays
        catch (Exception ex)
#pragma warning restore CA1031
        {
            LastError = later.Source + ": " + ex.GetType().Name + ": " + ex.Message;
        }
        finally
        {
            Turns.Release();
        }

        bool stillWaits, gone;
        lock (gate)
        {
            gone = stop.IsCancellationRequested;   // Cancel takes the gate too: a remake is handed over before it, or not at all
            stillWaits = !gone && (made is null || (states.TryGetValue(later.Source, out PulseTake take) && take != PulseTake.Ready));
            if (gone)
            {
                // the project let go of it (Stop, another song): nothing comes in
            }
            else if (stillWaits)
            {
                HashSet<string> now;
                lock (still) now = [.. still];
                later.Waits = now.Count > 0 ? now : null;   // what it waits for now (its notes came, its take did not)
                later.Busy = false;
            }
            else
            {
                laters.Remove(later);
            }
        }

        if (gone || stillWaits)
        {
            made?.RetireAll();
            return;
        }

        HandOver(later.Source, later.Swap, made!, stop);
    }

    /// <summary>Gets the remakes of waiting branches that run now (tests: what they wait for instead of a sleep). A hand-over's wait for its bar line is not one.</summary>
    /// <returns>A task that ends when every remake started so far has ended.</returns>
    internal Task RemakesDone()
    {
        lock (gate) return Task.WhenAll([.. remakes]);
    }

    /// <summary>Gets or sets the turns a remake waits for (tests: their own; the default is shared by every project, a few branches at a time).</summary>
    internal SemaphoreSlim Turns { get; set; } = Making;

    /// <summary>
    /// Runs work of Pulse on a pool thread, never bare (review rule 3): a failure is written to <see cref="LastError"/> (the status line shows it) and to the
    /// trace, and the task never faults.
    /// </summary>
    /// <param name="work">The work.</param>
    /// <param name="what">What the work is: the start of the error text.</param>
    /// <returns>The task, done when the work is done or failed.</returns>
    internal Task RunAside(Func<Task> work, string what)
    {
        Task run = Task.Run(async () =>
        {
            try
            {
                await work().ConfigureAwait(false);
            }
#pragma warning disable CA1031 // a failure of the background work is noted, the project goes on
            catch (Exception ex)
#pragma warning restore CA1031
            {
                LastError = what + ": " + ex.GetType().Name + ": " + ex.Message;
                System.Diagnostics.Trace.WriteLine("Pulse " + LastError);
            }
        });
        return run;
    }

    private readonly List<Task> remakes = [];
    private CancellationTokenSource cancelled = new();

    /// <summary>Gets or sets one step of the wait of a hand-over for its bar line (tests: a fake clock). The default waits 50 ms.</summary>
    internal Func<Task> HandOverTick { get; set; } = () => Task.Delay(50);

    /// <summary>
    /// Lets a branch that is ready come in on its own at the next bar line (<see cref="NextLine"/>); the branch it replaces is retired once the line
    /// went by. When no line can be had in time, the new branch is retired and the old one plays on.
    /// </summary>
    /// <param name="source">The block at the bottom of the branch.</param>
    /// <param name="swap">Where it comes in.</param>
    /// <param name="made">The branch.</param>
    /// <param name="run">The run it was made for: after a <see cref="Cancel"/> its state is not written into the next run, and nobody is told it came in.</param>
    public void HandOver(string source, SwapInput swap, FuseChainVoice made, CancellationToken run = default)
    {
        ArgumentNullException.ThrowIfNull(swap);
        ArgumentNullException.ThrowIfNull(made);
        FuseChainVoice old = swap.Current;
        if (swap.TakeBack() is { } replaced && !ReferenceEquals(replaced, made)) replaced.RetireAll();   // E1: a branch that waited to come in and is replaced is never heard
        if (old.MonoOut != made.MonoOut) Interlocked.Increment(ref monoChanged);   // the tree above was made with the stand-in's channels
        for (int tries = 0; tries < 8; tries++)
        {
            long at = (swap.LineAfter ?? BranchLine) is { } line ? line(swap.Frame) : NextLine();   // H1: a branch on a clock of its own
            if (!swap.ComeIn(made, at, FadeInFrames, join: true))
            {
                Thread.Sleep(50);
                continue;
            }

            Interlocked.MemoryBarrier();   // the branch is set before Retired is read; RetireAll sets Retired before it reads the branch
            if (swap.Retired && ReferenceEquals(swap.TakeBack(), made))
            {
                made.RetireAll();   // the tree went while the branch was set: nobody would ever retire it
                return;
            }

            bool gone;
            lock (gate)
            {
                gone = run.IsCancellationRequested;
                if (!gone) states[source] = PulseTake.Ready;
            }

            RunAside(() => RetireAfterLineAsync(swap, old, made, at), "hand-over " + source);   // also after a Cancel: the tree may play on until a new one takes over
            if (gone) return;
            try
            {
                CameIn?.Invoke(source);
            }
#pragma warning disable CA1031 // a listener's failure is its own
            catch (Exception ex)
#pragma warning restore CA1031
            {
                LastError = "CameIn: " + ex.GetType().Name + ": " + ex.Message;
            }

            return;
        }

        LastError = source + ": no bar line after the frame it plays could be had; it plays what it played";   // never without a word
        made.RetireAll();
    }

    // E2 (#2551): the branch it replaced is retired once the line went by, however long the song was paused: never while it is still heard. A Cancel
    // does not end the wait (the tree may play on until a new one takes over); the tree going (SwapInput.RetireAll: Stop, another song) does. The old
    // branch is retired whenever it is no longer the one the swap plays, also when the tree went after the line: the swap no longer holds it then.
    private async Task RetireAfterLineAsync(SwapInput swap, FuseChainVoice old, FuseChainVoice made, long at)
    {
        while ((swap.Frame <= at || (swap.Plays(old) && !ReferenceEquals(swap.Current, old))) && !swap.Retired) await HandOverTick().ConfigureAwait(false);
        if (!swap.Retired && ReferenceEquals(swap.Current, made)) made.Heard?.Invoke();   // not when it was taken back (H7)
        if (!ReferenceEquals(swap.Current, old)) old.RetireAll();
    }

    private sealed class LaterBranch(string source, SwapInput swap, Func<Task<FuseChainVoice?>> make)
    {
        public string Source => source;

        public SwapInput Swap => swap;

        public Func<Task<FuseChainVoice?>> Make => make;

        public bool Busy { get; set; }

        public HashSet<string>? Waits { get; set; }
    }

    private long retried;

    private static readonly AsyncLocal<int> Background = new();

    /// <summary>Gets whether the build that runs in this flow is a Pulse background build (Z116: the project builds it on fewer cores).</summary>
    public static bool InBackground => Background.Value > 0;

    /// <summary>
    /// Gets how many blocks the Pulse background build that runs in this flow may render at once: its share of <see cref="BackgroundParallelism"/>
    /// (the budget is shared by the background builds of a project that run side by side), or 0 when this flow is not one.
    /// </summary>
    public static int BackgroundShare => Background.Value;

    /// <summary>Gets how many background builds of one project run side by side: two when the budget has room for two of at least two cores each.</summary>
    public static int BackgroundJobs => Math.Max(1, BackgroundParallelism / 2);

    /// <summary>
    /// Gets or sets how many blocks a Pulse background build renders at once (Z116): a quarter of the cores, so the workers of the live tree keep theirs
    /// and the build allocates at a pace the GC follows without long pauses; it takes longer.
    /// </summary>
    public static int BackgroundParallelism { get; set; } = Math.Max(1, Environment.ProcessorCount / 4);
    private long monoChanged;

    /// <summary>Gets how many branches came in mono where their stand-in was stereo, or the other way (the blocks above them were made for the stand-in).</summary>
    public long MonoChanged => Interlocked.Read(ref monoChanged);

    /// <summary>Gets how many times a waiting branch was made again (a test, the benchmark).</summary>
    public long Retried => Interlocked.Read(ref retried);

    /// <summary>
    /// Starts the list of what the branch being made waits for (PULSE2): the notes, the pass or a take this project could not give yet are added to it
    /// while the branch is made (in this async flow); give it to <see cref="Later(string, FuseChainVoice, Func{Task{FuseChainVoice}}, IReadOnlySet{string})"/>.
    /// </summary>
    /// <returns>The list.</returns>
    public static HashSet<string> BeginWaits()
    {
        HashSet<string> mine = new(StringComparer.Ordinal);
        Waits.Value = mine;
        return mine;
    }

    private static void Wait(string what)
    {
        if (Waits.Value is { } w)
        {
            lock (w) w.Add(what);
        }
    }

    /// <summary>A tree is made: the states start again (a block the tree before asked for, such as an instrument whose notes were not there yet, may run live now).</summary>
    public void BeginTree()
    {
        lock (gate) states.Clear();
    }

    /// <summary>
    /// Says that the take of a block is asked for only so that another block can measure it (a normalize measures its input, Neural Eclipse): while it builds,
    /// the count, the board and the hint name the measuring block, never the block under it, which plays live (a fade).
    /// </summary>
    /// <param name="block">The block whose take is measured.</param>
    /// <param name="measurer">The block that measures it.</param>
    public void MeasuredBy(string block, string measurer)
    {
        lock (gate) measuredBy[block] = measurer;
    }

    /// <summary>Gets the block that measures the take of a block, or null when its take is its own.</summary>
    /// <param name="block">The block.</param>
    /// <returns>The measuring block, or null.</returns>
    public string? MeasurerOf(string block)
    {
        lock (gate) return measuredBy.GetValueOrDefault(block);
    }

    /// <summary>Gets the measuring blocks and the block whose take each one measures.</summary>
    /// <returns>Measuring block -> measured block.</returns>
    public IReadOnlyDictionary<string, string> Measurers()
    {
        lock (gate) return measuredBy.GroupBy(p => p.Value, StringComparer.Ordinal).ToDictionary(g => g.Key, g => g.First().Key, StringComparer.Ordinal);
    }

    // under the gate: the name a take's state is shown under
    private string StateName(string block) => measuredBy.TryGetValue(block, out string? measurer) ? measurer : block;

    /// <summary>Marks a block whose branch plays silent until the tree is made again (it was not made in time) as RENDER.</summary>
    /// <param name="block">The block.</param>
    public void MarkRendering(string block)
    {
        lock (gate) states[block] = PulseTake.Rendering;
    }

    /// <inheritdoc/>
    public string ProjectRoot => inner.ProjectRoot;

    /// <inheritdoc/>
    public long FilesRevision => inner.FilesRevision;

    /// <inheritdoc/>
    public SpecData Spec => inner.Spec;

    /// <inheritdoc/>
    public IReadOnlySet<string> StaleBlocks => inner.StaleBlocks;

    /// <inheritdoc/>
    public Ample.Audio.Streaming.TwinMeasures? Measures => inner.Measures;

    /// <summary>Gets how the take of every block asked for stands (since the text was last changed).</summary>
    /// <returns>The states by block.</returns>
    public IReadOnlyDictionary<string, PulseTake> States()
    {
        lock (gate) return new Dictionary<string, PulseTake>(states, StringComparer.Ordinal);
    }

    /// <summary>Gets how many takes wait to be built (the one that builds included).</summary>
    public int Waiting
    {
        get
        {
            lock (gate) return queue.Count + running.Count;
        }
    }

    /// <summary>
    /// Holds the background builds while a tree is made (they would share the cores with the notes of the tree, which come first): the one
    /// that builds stops and waits again (what it finished under it stays in the cache), or lets them go on.
    /// </summary>
    /// <param name="hold">Whether to hold them (each hold is let go once).</param>
    public void Hold(bool hold)
    {
        lock (gate)
        {
            holds = Math.Max(0, holds + (hold ? 1 : -1));
            if (hold)
            {
                foreach ((string key, (Job job, CancellationTokenSource stop)) in running)
                {
                    queue[key] = job;
                    stop.Cancel();
                }
            }
        }

        if (!hold) Next();
    }

    /// <summary>Gets whether the background builds are held (a tree is being made).</summary>
    public bool Held
    {
        get
        {
            lock (gate) return holds > 0;
        }
    }

    /// <inheritdoc/>
    public AmpleDocument Parse(string text) => inner.Parse(text);

    /// <inheritdoc />
    /// <remarks>One parse per text (the one the order of the background builds keeps): the notes made on open, the options and the tree of Play share it
    /// (each parse of Transcendence was 1.3 s). Like the pass, it is the parse of the text: a module file changed since is read at the next text.</remarks>
    public AmpleDocument ParseForPlay(string text) => OrderDoc(text) ?? inner.ParseForPlay(text);   // a song that cannot be parsed throws as before

    /// <inheritdoc />
    public AmpleDocument ParseForEdit(string text) => OrderDoc(text) ?? inner.ParseForEdit(text);

    /// <summary>The parse for play of a text when it is made already, else null (never parses: the UI thread asks it).</summary>
    /// <param name="text">The text.</param>
    /// <returns>The song, or null.</returns>
    internal AmpleDocument? KnownParse(string text)
    {
        lock (orderGate)
        {
            return orderParse is { } known && string.Equals(known.Text, text, StringComparison.Ordinal) && known.Doc.IsValueCreated ? known.Doc.Value : null;
        }
    }

    /// <summary>
    /// Starts the one pass of a text (the notes of the note blocks, the takes in the cache: <see cref="IFuseProject.PulsePassAsync"/>), or gives the one
    /// that runs. A tree made before it ends plays what is not known yet silent (RENDER), and <see cref="Landed"/> is raised when it ends.
    /// </summary>
    /// <param name="songPath">The song.</param>
    /// <param name="now">The text.</param>
    /// <param name="notes">The note blocks and outputs of the live instruments.</param>
    /// <returns>The pass.</returns>
    public Task Prepare(string songPath, string now, IReadOnlyCollection<(string Block, string Output)> notes)
    {
        FollowFiles();
        Forget(now);
        lock (gate)
        {
            if (pass is not null && passText == now && passSong == songPath) return pass;   // the same text in another song is another pass (its samples)
            // the other song is not heard: its notes wait. A pass of the same song with another text is left to end on purpose: what it makes goes into the cache the
            // new pass reads (its early notes are ignored by generation), so only the source of its token is let go, when it ends
            if (pass is { IsCompleted: false } && passSong != songPath) CancelPass(passStop);
            passText = now;
            passSong = songPath;
            CancellationTokenSource source = new();
            passStop = source;
            CancellationToken stop = source.Token;
            PassesStarted++;
            askedEarly = false;
            early.Clear();
            int generation = ++passGeneration;
            Task<PulsePass?> started = Task.Run(() => inner.PulsePassAsync(songPath, now, notes, (key, data) => EarlyNotes(generation, key, data), stop), stop);
            pass = started;
            _ = started.ContinueWith(
                done =>
                {
                    PassEnded = DateTime.UtcNow;
                    lock (gate)
                    {
                        if (ReferenceEquals(passStop, source)) passStop = null;   // nobody cancels an ended pass
                    }

                    source.Dispose();
                    bool early;
                    lock (gate)
                    {
                        // only the pass now answers its early asks; an older pass that ends later leaves them for the one that runs
                        early = askedEarly && passGeneration == generation;
                        if (passGeneration == generation) askedEarly = false;
                    }

                    if (early && done.IsCompletedSuccessfully && done.Result is not null) Tell("the notes and the takes in the cache", FromThePass);
                },
                TaskScheduler.Default);
            return started;
        }
    }

    // a source whose pass ended is disposed; a cancel that comes just after is nothing
    private static void CancelPass(CancellationTokenSource? source)
    {
        try
        {
            source?.Cancel();
        }
        catch (ObjectDisposedException)
        {
            // the pass ended and let its source go
        }
    }

    /// <summary>Gets how many passes were started (a diagnostic).</summary>
    internal int PassesStarted { get; private set; }

    /// <summary>Gets how many background take builds were queued (a diagnostic).</summary>
    internal int JobsQueued { get; private set; }

    /// <summary>Gets when the one pass ended (a diagnostic).</summary>
    internal DateTime? PassEnded { get; private set; }

    /// <summary>Whether all that a branch waits for (<see cref="BeginWaits"/>) is there now.</summary>
    /// <param name="waits">What it waits for.</param>
    /// <returns>True when it can be made with its real sound.</returns>
    internal bool IsThere(IReadOnlySet<string> waits) => waits.All(Answered);

    // whether what a branch waits for is there now (the pass of the text has ended, the notes were handed on, the take was built)
    private bool Answered(string wait)
    {
        lock (gate)
        {
            bool passDone = pass is { IsCompleted: true } && passText == text;
            if (wait.StartsWith("pass:", StringComparison.Ordinal)) return passDone;
            if (wait.StartsWith("notes:", StringComparison.Ordinal)) return passDone || early.ContainsKey(wait["notes:".Length..]);
            return wait.StartsWith("take:", StringComparison.Ordinal) && ready.ContainsKey(wait["take:".Length..]);
        }
    }

    // what the end of the pass answers: what waited for the pass, and notes it did not hand on before (they failed: the take plays)
    private static bool FromThePass(string wait) => wait.StartsWith("pass:", StringComparison.Ordinal) || wait.StartsWith("notes:", StringComparison.Ordinal);

    /// <summary>The keys of the notes that are there and the first bytes of one (a diagnostic).</summary>
    /// <returns>The text.</returns>
    public string NoteDebug()
    {
        lock (gate)
        {
            string pass1 = pass is { IsCompletedSuccessfully: true } done && done.Result is { } found ? string.Join(',', found.Notes.Keys.Take(6)) : "no pass";
            byte[]? one = early.Values.FirstOrDefault();
            return $"early {early.Count} [{string.Join(',', early.Keys.Take(6))}] pass [{pass1}] head {(one is null ? "-" : Convert.ToHexString(one.AsSpan(0, Math.Min(16, one.Length))))}";
        }
    }

    /// <summary>The notes of a block the pass made (the file the pass handed on), or null while they are not there.</summary>
    /// <param name="key">The block, a dot and the output (<c>kick_n.notes</c>).</param>
    /// <returns>The notes as a standard MIDI file.</returns>
    public byte[]? NoteBytes(string key)
    {
        lock (gate)
        {
            if (early.TryGetValue(key, out byte[]? known)) return known;
            if (pass is { IsCompletedSuccessfully: true } done && done.Result is { } found && found.Notes.TryGetValue(key, out byte[]? later)) return later;
        }

        return null;
    }

    // the notes of one block the pass handed on before it ended: the branches that wait for them come in now (PULSE2)
    private void EarlyNotes(int generation, string key, byte[] data)
    {
        lock (gate)
        {
            if (passGeneration != generation) return;   // the notes of an older pass (another song with the same text, too)
            early[key] = data;
        }

        TryLaters(w => w == "notes:" + key);
    }

    // the pass of a text: done (with what it found, or null when the project has none), still running, or not started
    private (PulsePass? Found, bool Pending) PassOf(string songPath, string now)
    {
        if (pass is not { } p || passText != now || passSong != songPath) return (null, false);
        if (!p.IsCompleted) return (null, true);
        return (p.IsCompletedSuccessfully ? p.Result : null, false);
    }

    /// <summary>
    /// The data of a control's output (a curve, a follow) that a live block reads: built now, beside the pass. A control is not a note block of the pass, so
    /// waiting for the pass would give nothing; a follow builds the sound it listens to as well.
    /// </summary>
    /// <param name="songPath">The song.</param>
    /// <param name="text">The text.</param>
    /// <param name="block">The control's block.</param>
    /// <param name="output">Its output.</param>
    /// <param name="cancellationToken">Stops this asker's wait; the build is shared and goes on for the others (Stop, <see cref="Cancel"/>, ends it).</param>
    /// <returns>The data, or null.</returns>
    public Task<byte[]?> ControlDataAsync(string songPath, string text, string block, string output, CancellationToken cancellationToken = default)
    {
        FollowFiles();
        // once per song and text: every tree (a seek makes one, a branch another) asks for the same controls, and each ask was a build of the session;
        // another song with the same text has other samples, so other controls
        lock (controlGate)
        {
            string identity = songPath + "\n" + text;
            if (!string.Equals(controlText, identity, StringComparison.Ordinal))
            {
                controls.Clear();
                controlText = identity;
                controlStop.Cancel();   // the builds of the text before are not needed any more (not disposed: running builds still hold its token)
                controlStop = new CancellationTokenSource();
            }

            string key = block + "." + output;
            if (controls.TryGetValue(key, out Task<byte[]?>? known) && !known.IsFaulted && !known.IsCanceled && !(known.IsCompletedSuccessfully && known.Result is null))
            {
                return known.WaitAsync(cancellationToken);
            }

            CancellationToken stop = controlStop.Token;
            Task<byte[]?> made = Task.Run(
                async () =>
            {
                long start = System.Diagnostics.Stopwatch.GetTimestamp();
                // the take of the control from the pass's dry run (it found every take in the cache): read, not built. A build of the session took 8 to 24 s
                // for each control of Transcendence (each one plans the whole song, one after the other), 2026-12-17
                byte[]? data = await CachedControlAsync(songPath, text, block, output, stop).ConfigureAwait(false);
                string how = data is null ? "built" : "from the cache";
                data ??= (await inner.BuildBlockDataAsync(songPath, text, block, output, stop).ConfigureAwait(false)).Data;
                stop.ThrowIfCancellationRequested();
                FuseChainHost.Trace?.Invoke($"control {key} {how}: {System.Diagnostics.Stopwatch.GetElapsedTime(start).TotalMilliseconds:0} ms");
                return data;
            },
                stop);
            controls[key] = made;
            return made.WaitAsync(cancellationToken);
        }
    }

    /// <summary>
    /// Files the songs read changed on the disk (a sample, an imported song): the pass, the controls and the builds of the text are let go, so the
    /// next ask makes them again; the text is the same, its notes and takes may not be.
    /// </summary>
    public void FilesChanged()
    {
        PulseProject[] kids;
        Interlocked.Exchange(ref filesSeen, inner.FilesRevision);   // before anything goes: a change from here on is a next one
        lock (orderGate) orderParse = null;   // a parse holds what the files gave it (components, sequences, imported songs); one that runs is not kept
        lock (gate)
        {
            filesGeneration++;
            kids = [.. children.Values];
            CancelPass(passStop);
            passGeneration++;   // the end and the early notes of the pass before change nothing now
            pass = null;
            passText = string.Empty;
            passSong = string.Empty;
            askedEarly = false;
            early.Clear();
            text = string.Empty;   // the next text is new to Forget: its queue, states and builds start again
            queue.Clear();
            states.Clear();
            ready.Clear();
            foreach ((_, CancellationTokenSource stop) in running.Values) stop.Cancel();
        }

        StopControls();
        foreach (PulseProject kid in kids) kid.FilesChanged();
    }

    /// <summary>
    /// Files changed on the disk: lets go what was kept when one of them is read by what is kept (or may be). A file that is not a song (a sample, a
    /// component, a sequence) always counts; a song counts only when the text of the song of the pass, or what it reads, names it; the song of the pass
    /// itself does not (its editor follows it). A pass that is not there has nothing to keep and no text to follow: it counts.
    /// </summary>
    /// <param name="paths">The project paths of the files, with <c>/</c>; null: not known.</param>
    /// <returns>True when what was kept is let go.</returns>
    public bool FilesChanged(IReadOnlyCollection<string>? paths)
    {
        if (paths is not null && !Affects(paths)) return false;
        FilesChanged();
        return true;
    }

    // one rule for who lets go: this project and its children
    private bool Affects(IReadOnlyCollection<string> paths)
    {
        string song, text;
        PulseProject[] kids;
        lock (gate)
        {
            song = passSong;
            text = passText;
            kids = [.. children.Values];
        }

        foreach (string relative in paths)
        {
            string full = Path.GetFullPath(Path.Combine(ProjectRoot, relative));
            if (string.Equals(song, full, StringComparison.OrdinalIgnoreCase)) continue;   // the song of the pass: its text comes from its editor
            if (!string.Equals(Path.GetExtension(relative), ".amplet", StringComparison.OrdinalIgnoreCase) || song.Length == 0) return true;
            if (SongReads.MayRead(ProjectRoot, text, relative)) return true;
        }

        return kids.Any(k => k.Affects(paths));
    }

    private long filesSeen;
    private int filesGeneration;   // under the gate: a look that was on its way when the files changed is not kept

    // the project says that files changed since this one last let go of what it kept (a sequence the Studio itself wrote): every ask starts here.
    // A song never raises it (Wrote counts files that are no song), so every file it stands for is one FilesChanged(paths) lets go for

    private void FollowFiles()
    {
        if (inner.FilesRevision != Interlocked.Read(ref filesSeen)) FilesChanged();
    }

    /// <summary>Whether a file is the song this one prepared: its text comes from its editor, so a save of it is no change of a file.</summary>
    /// <param name="fullPath">The full path.</param>
    /// <returns>True when it is.</returns>
    internal bool IsSong(string fullPath)
    {
        lock (gate) return string.Equals(passSong, fullPath, StringComparison.OrdinalIgnoreCase);
    }

    // ends the shared builds of the controls (Stop): a follow builds the whole sound it listens to, which must not run on after Stop
    private void StopControls()
    {
        lock (controlGate)
        {
            controls.Clear();
            controlText = null;
            controlStop.Cancel();   // not disposed: the builds still hold its token
            controlStop = new CancellationTokenSource();
        }
    }

    // the data of a control's take that is in the cache (after the pass of this text, which is waited for), or null when it has none
    private async Task<byte[]?> CachedControlAsync(string songPath, string text, string block, string output, CancellationToken cancellationToken)
    {
        Task<PulsePass?>? running;
        lock (gate)
        {
            running = pass is { } p && passText == text && passSong == songPath ? p : null;
        }

        if (running is not null)
        {
            try
            {
                // the pass builds the controls too (FuseChainHost.PassOf) and holds their bytes
                if (await running.WaitAsync(cancellationToken).ConfigureAwait(false) is { } done && done.Notes.TryGetValue(block + "." + output, out byte[]? held)
                    && Ample.Audio.Engine.ControlCurve.IsControl(held))
                {
                    return held;
                }
            }
#pragma warning disable CA1031 // a pass that failed: the control is built instead
            catch (Exception ex) when (ex is not OperationCanceledException || !cancellationToken.IsCancellationRequested)
#pragma warning restore CA1031
            {
                return null;
            }
        }

        WaveSource? cached = await CachedBlockAsync(songPath, text, block, output, cancellationToken).ConfigureAwait(false);
        if (cached is null || FuseChainHost.IsStandIn(cached) || !inner.HasSound(cached)) return null;

        await using Stream stream = inner.OpenBlockSound(cached, cancellationToken);
        using MemoryStream bytes = new();
        await stream.CopyToAsync(bytes, cancellationToken).ConfigureAwait(false);
        byte[] data = bytes.ToArray();
        return Ample.Audio.Engine.ControlCurve.IsControl(data) ? data : null;
    }

    private readonly object controlGate = new();
    private readonly Dictionary<string, Task<byte[]?>> controls = new(StringComparer.Ordinal);
    private string? controlText;   // the song and text of the controls held
    private CancellationTokenSource controlStop = new();   // ends the shared control builds (Stop, another song or text)

    /// <inheritdoc/>
    public Task<(byte[]? Data, int Bars, string Message)> BuildBlockDataAsync(
        string songPath, string text, string block, string output, CancellationToken cancellationToken = default)
    {
        lock (gate)
        {
            (PulsePass? found, bool pending) = PassOf(songPath, text);
            if (found is not null && found.Notes.TryGetValue(block + "." + output, out byte[]? data)) return Task.FromResult<(byte[]?, int, string)>((data, found.Bars, string.Empty));
            if (pending && passText == text && early.TryGetValue(block + "." + output, out byte[]? handed))
            {
                return Task.FromResult<(byte[]?, int, string)>((handed, 0, string.Empty));   // PULSE2: its block is built, the pass goes on
            }

            if (pending)
            {
                askedEarly = true;
                Wait("notes:" + block + "." + output);
                return Task.FromResult<(byte[]?, int, string)>((null, 0, NotesPending));
            }
        }

        return inner.BuildBlockDataAsync(songPath, text, block, output, cancellationToken);
    }

    /// <summary>
    /// The take of a block in the cache (a tree asks it for the length of a target, Z99): from the one pass of this text, which made a dry run of the
    /// whole song anyway (while it runs: not known yet, the branch is made again when it lands), or from a background build; a dry run of the project only when there is no pass of this text.
    /// Measured on a song of 141 blocks: ten dry runs of about a second each per Play, all of them beside the pass and the instruments being made.
    /// </summary>
    /// <param name="songPath">The song.</param>
    /// <param name="text">The text.</param>
    /// <param name="block">The block.</param>
    /// <param name="port">One output port, or null.</param>
    /// <param name="cancellationToken">Stops the look.</param>
    /// <returns>The sound, or null when the block has no take in the cache.</returns>
    public async Task<WaveSource?> CachedBlockAsync(string songPath, string text, string block, string? port = null, CancellationToken cancellationToken = default)
    {
        FollowFiles();
        lock (gate)
        {
            if (text == this.text && ready.TryGetValue(Key(block, port), out WaveSource? built) && Usable(built) is not null) return built;
            (PulsePass? found, bool pending) = PassOf(songPath, text);
            if (found is not null) return Usable(found.Sound(block, port));
            if (pending)
            {
                // the pass runs: not known yet (a tree made now has a stand-in under it and is made again when the pass lands). Waiting here held a
                // tree whose pass waited for that tree (a deadlock in a test), and a dry run of its own is what this saves.
                Wait("pass:" + Key(block, port));
                return null;
            }
        }

        return await inner.CachedBlockAsync(songPath, text, block, port, cancellationToken).ConfigureAwait(false);
    }

    /// <summary>
    /// The take of a block as Pulse plays it: from the cache, else the take of before or silence while it is built in the background. Never renders
    /// in the caller's time.
    /// </summary>
    /// <param name="songPath">The song.</param>
    /// <param name="text">The text as it is now.</param>
    /// <param name="block">The block.</param>
    /// <param name="port">One output port, or null.</param>
    /// <param name="cancellationToken">Stops the look.</param>
    /// <param name="run">The run in the Build Log the tree opened for it: it says where the take comes from and is closed (the background build has its own).</param>
    /// <returns>The sound to play now.</returns>
    public async Task<(WaveSource? Sound, string Message)> BuildBlockAsync(
        string songPath, string text, string block, string? port = null, CancellationToken cancellationToken = default, BuildRun? run = null)
    {
        string key = Key(block, port);
        FollowFiles();
        Forget(text);
        int files;
        WaveSource? cached = null;
        bool known = false, pending = false;
        lock (gate)
        {
            files = filesGeneration;
            (PulsePass? found, pending) = PassOf(songPath, text);
            // a take whose data is gone (cleared, moved away) is no take: it is found or built again, never opened
            if (ready.TryGetValue(key, out WaveSource? built) && Usable(built) is not null) (cached, known) = (built, true);
            else if (found is not null) (cached, known) = (Usable(found.Sound(block, port)), true);
            if (pending && !known) askedEarly = true;
            if (pending && !known) Wait("pass:" + key);
        }

        if (!known && !pending) cached = await inner.CachedBlockAsync(songPath, text, block, port, cancellationToken).ConfigureAwait(false);
        if (cached is not null)
        {
            lock (gate)
            {
                // looked up for a text or files of before: it plays now, and the next ask looks again
                if (files == filesGeneration && text == this.text) (lastGood[key], ready[key]) = (cached, cached);
                states[StateName(block)] = PulseTake.Ready;
            }

            run?.Note("info", $"Pulse: {block} plays from its take in the cache.", block);
            run?.Close();
            return (cached, $"{block} plays from its take.");
        }

        WaveSource heard;
        (long Distance, int Size) order = pending ? default : Order(text, block);   // UI-LAG: outside the gate (it parses the song)
        lock (gate)
        {
            bool before = lastGood.TryGetValue(key, out WaveSource? old) && Usable(old) is not null;
            heard = before ? old! : new WaveSource(block, SilentPrefix + key);
            states[StateName(block)] = before ? PulseTake.Stale : PulseTake.Rendering;
            // a build of an older text that still runs (it was told to stop) is not the build of this text: without a job of its own the newest take was never made
            if (!pending && !(running.TryGetValue(key, out var busy) && busy.Job.Text == text))
            {
                queue[key] = new Job(songPath, text, block, port, order);
                JobsQueued++;
            }
        }

        if (!pending) Wait("take:" + key);

        // while the pass runs nothing is queued for it: the block waits for the pass (notes, takes in the cache) and comes in on a bar line
        string said = pending ? $"{block} waits for the pass over the song and comes in on a bar line." : $"{block} has no take yet: it is built in the background and comes in on a bar line.";
        run?.Note("info", "Pulse: " + (pending ? said : $"{block} has no take yet: it is built in the background (its own run) and comes in on a bar line."), block);
        run?.Close();
        Next();
        return (heard, said);
    }

    // the sound when its data is there (a silent stand-in has none), else null
    private WaveSource? Usable(WaveSource? sound) =>
        sound is null || sound.DataId.StartsWith(SilentPrefix, StringComparison.Ordinal) || inner.HasSound(sound) ? sound : null;

    /// <inheritdoc/>
    public bool HasSound(WaveSource source) => Usable(source) is not null;

    /// <inheritdoc/>
    public Stream OpenBlockSound(WaveSource source, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(source);
        return source.DataId.StartsWith(SilentPrefix, StringComparison.Ordinal) ? new SilentWave(SilentRate, 2, SilentFrames) : inner.OpenBlockSound(source, cancellationToken);
    }

    /// <summary>Gets or sets the rate of a silent take (the song's rate, set by the host before a tree is made).</summary>
    public int SilentRate { get; set; } = 44100;

    /// <summary>Gets or sets the frames of a silent take (the song's length).</summary>
    public long SilentFrames { get; set; } = 44100L * 60;

    /// <summary>Stops the background builds and forgets them (Stop, another song).</summary>
    public void Cancel()
    {
        List<Stream>[] open;
        PulseProject[] kids;
        lock (gate)
        {
            kids = [.. children.Values];
            open = [.. streams];
            streams.Clear();
            laters.Clear();
            cancelled.Cancel();   // E2: the remakes it started stop (RemakeAsync)
            cancelled = new CancellationTokenSource();
        }

        foreach (PulseProject kid in kids) kid.Cancel();   // P8: the imported songs end with it
        StopControls();

        RunAside(
            async () =>
            {
                await Task.Delay(500).ConfigureAwait(false);   // the output thread may still read a stream for one buffer
                foreach (List<Stream> list in open) foreach (Stream st in list) st.Dispose();
            },
            "close the streams of the cancelled builds");
        lock (gate)
        {
            queue.Clear();
            states.Clear();
            measuredBy.Clear();
            foreach ((_, CancellationTokenSource stop) in running.Values) stop.Cancel();
        }
    }

    // a new text: the builds of the old one are dropped (their takes would not be heard) and the states start again; the takes of before stay for STALE
    private void Forget(string now)
    {
        lock (gate)
        {
            if (now == text) return;
            text = now;
            queue.Clear();
            states.Clear();
            ready.Clear();
            foreach ((_, CancellationTokenSource stop) in running.Values) stop.Cancel();
        }
    }

    private StreamTiming? timingOfTakes;

    /// <summary>Tells the timing of the song that plays next: at another tempo or meter a take of before does not play on in place of the new one, it would be out of time.</summary>
    /// <param name="timing">The timing.</param>
    internal void UseTiming(StreamTiming timing)
    {
        lock (gate)
        {
            if (timingOfTakes is { } was && !was.SameBars(timing)) lastGood.Clear();
            timingOfTakes = timing;
        }
    }

    // the order of a background build: the blocks that sound nearest the playhead first (one that already sounds: 0), then the smallest builds
    private (long Distance, int Size) Order(string now, string block)
    {
        try
        {
            if (OrderDoc(now) is not { } doc) return (long.MaxValue, int.MaxValue);
            (int startBar, int size) = Reach(doc, block);
            long start = Ample.Engine.Engine.BuildEngine.SongClockOf(doc).BarStart(startBar);
            return (Math.Max(0, start - Playhead()), size);
        }
        catch (Ample.Core.Abstractions.AmpleException)
        {
            return (long.MaxValue, int.MaxValue);
        }
    }

    // UI-LAG: the song of the order, parsed once per text (each block of a cold song parsed it again, inside the gate: the UI thread's States() waited
    // seconds for it, and the parses of 324 blocks filled the heap)
    private (string Text, Lazy<AmpleDocument?> Doc)? orderParse;
    private readonly object orderGate = new();

    private AmpleDocument? OrderDoc(string now)
    {
        FollowFiles();
        Lazy<AmpleDocument?> doc;
        lock (orderGate)
        {
            if (orderParse is not { } known || !string.Equals(known.Text, now, StringComparison.Ordinal))
            {
                orderParse = (now, new Lazy<AmpleDocument?>(() =>
                {
                    try
                    {
                        return inner.ParseForPlay(now);
                    }
                    catch (Ample.Core.Abstractions.AmpleException)
                    {
                        return null;
                    }
                }));
            }

            doc = orderParse.Value.Doc;
        }

        try
        {
            return doc.Value;
        }
        catch
        {
            // a file that could not be read for a moment: the next ask reads it again (a Lazy keeps its exception)
            lock (orderGate)
            {
                if (orderParse is { } kept && ReferenceEquals(kept.Doc, doc)) orderParse = null;
            }

            throw;
        }
    }

    /// <summary>The first bar a block sounds at (the earliest placement in it or under it; bar 1 when none) and how many blocks its build needs.</summary>
    /// <param name="doc">The song.</param>
    /// <param name="block">The block.</param>
    /// <returns>The bar and the count.</returns>
    public static (int StartBar, int Size) Reach(AmpleDocument doc, string block)
    {
        ArgumentNullException.ThrowIfNull(doc);
        HashSet<string> seen = new(StringComparer.Ordinal);
        Stack<string> todo = new([block]);
        int first = int.MaxValue;
        while (todo.TryPop(out string? name))
        {
            if (!seen.Add(name) || doc.Blocks.FirstOrDefault(b => b.Name == name && !b.Skipped) is not { } node) continue;
            foreach (Part part in node.Parts) first = Math.Min(first, part.At);
            foreach (FromLine f in node.Froms) if (!f.Disabled) todo.Push(f.Block);
        }

        return (first == int.MaxValue ? 1 : first, seen.Count);
    }

    /// <summary>The order of the waiting builds (for a test): the keys, most urgent first.</summary>
    /// <returns>The keys.</returns>
    public IReadOnlyList<string> Queue()
    {
        lock (gate) return [.. queue.OrderBy(j => j.Value.Order.Distance).ThenBy(j => j.Value.Order.Size).ThenBy(j => j.Key, StringComparer.Ordinal).Select(j => j.Key)];
    }

    // the most urgent waiting builds, BackgroundJobs at a time, each on its share of the cores (Z116: the live tree and the GC keep theirs; a long
    // build, such as a convolution over the whole song, no longer holds up the others)
    private void Next()
    {
        while (StartOne())
        {
        }
    }

    private bool StartOne()
    {
        Job job;
        CancellationTokenSource stop;
        string key;
        int jobs = FuseWorkers.Pressed ? 1 : BackgroundJobs;   // the live tree is behind: one build at a time makes room for it
        lock (gate)
        {
            if (holds > 0 || running.Count + ending >= jobs || queue.Count == 0) return false;
            key = queue.OrderBy(j => j.Value.Order.Distance).ThenBy(j => j.Value.Order.Size).ThenBy(j => j.Key, StringComparer.Ordinal).First().Key;
            job = queue[key];
            queue.Remove(key);
            stop = new CancellationTokenSource();
            if (running.ContainsKey(key)) ending++;   // the build of an older text of this block: it has no entry from here on, and still has its place
            running[key] = (job, stop);
        }

        int share = FuseWorkers.Pressed ? 1 : Math.Max(1, BackgroundParallelism / jobs);
        RunAside(async () =>
        {
            WaveSource? built = null;
            BuildRun? log = null;
            try
            {
                log = OpenRun?.Invoke(job.Block);
                Background.Value = share;   // Z116: its share of the cores, so the live tree and the GC keep up
                (built, _) = await inner.BuildBlockAsync(job.Path, job.Text, job.Block, job.Port, stop.Token, log).ConfigureAwait(false);
            }
#pragma warning disable CA1031 // a background build that fails in any way stays RENDER: the queue must go on (one failure stopped every build after it)
            catch (Exception ex)
#pragma warning restore CA1031
            {
                built = null;   // a failed build stays RENDER; the next Play or edit asks again
                log?.Fail(ex is OperationCanceledException ? "Build stopped." : "Build failed: " + ex.Message, stopped: ex is OperationCanceledException);
                if (ex is not OperationCanceledException) LastError = job.Block + ": " + ex.GetType().Name + ": " + ex.Message;
            }
            finally
            {
                log?.Close();   // one that is left open would stay in the status bar
            }

            bool mine;
            lock (gate)
            {
                if (running.TryGetValue(key, out var now) && ReferenceEquals(now.Stop, stop)) running.Remove(key);
                else ending--;
                mine = !stop.IsCancellationRequested && job.Text == text && built is not null;
                if (mine)
                {
                    lastGood[key] = built!;
                    ready[key] = built!;
                    states[StateName(job.Block)] = PulseTake.Ready;
                }
            }

            stop.Dispose();
            Next();   // first: a listener that fails must not stop the queue (it did in a benchmark)
            if (mine) Tell(job.Block, w => w == "take:" + key);
        }, job.Block);
        return true;
    }

    // raises Landed; a listener that throws is noted and does not stop what raised it
    private void Tell(string what, Func<string, bool> concerns)
    {
        TryLaters(concerns);   // a branch that waited for this comes in on its own
        try
        {
            Landed?.Invoke(what);
        }
#pragma warning disable CA1031 // a listener's failure is its own; the queue and the pass go on
        catch (Exception ex)
#pragma warning restore CA1031
        {
            LastError = "Landed: " + ex.GetType().Name + ": " + ex.Message;
        }
    }

    private static string Key(string block, string? port) => port is null ? block : block + "." + port;

    private sealed record Job(string Path, string Text, string Block, string? Port, (long Distance, int Size) Order);

    /// <summary>A WAV of silence of a given length that is never held in memory: the header, then zeros (a take that is not built yet).</summary>
    public sealed class SilentWave : Stream
    {
        private readonly byte[] header;
        private readonly long length;
        private long position;

        public SilentWave(int rate, int channels, long frames)
        {
            long data = Math.Max(0, frames) * channels * 2;
            data = Math.Min(data, uint.MaxValue - 36);
            using MemoryStream h = new();
            using (BinaryWriter w = new(h, System.Text.Encoding.ASCII, leaveOpen: true))
            {
                w.Write("RIFF"u8);
                w.Write((uint)(36 + data));
                w.Write("WAVEfmt "u8);
                w.Write(16);
                w.Write((short)1);
                w.Write((short)channels);
                w.Write(rate);
                w.Write(rate * channels * 2);
                w.Write((short)(channels * 2));
                w.Write((short)16);
                w.Write("data"u8);
                w.Write((uint)data);
            }

            header = h.ToArray();
            length = header.Length + data;
        }

        public override bool CanRead => true;

        public override bool CanSeek => true;

        public override bool CanWrite => false;

        public override long Length => length;

        public override long Position
        {
            get => position;
            set => position = Math.Clamp(value, 0, length);
        }

        public override int Read(byte[] buffer, int offset, int count) => Read(buffer.AsSpan(offset, count));

        public override int Read(Span<byte> buffer)
        {
            int n = (int)Math.Min(buffer.Length, length - position);
            if (n <= 0) return 0;
            int fromHeader = position < header.Length ? (int)Math.Min(n, header.Length - position) : 0;
            if (fromHeader > 0) header.AsSpan((int)position, fromHeader).CopyTo(buffer);
            buffer[fromHeader..n].Clear();
            position += n;
            return n;
        }

        public override long Seek(long offset, SeekOrigin origin)
        {
            Position = origin switch { SeekOrigin.Begin => offset, SeekOrigin.Current => position + offset, _ => length + offset };
            return position;
        }

        public override void Flush()
        {
        }

        public override void SetLength(long value) => throw new NotSupportedException();

        public override void Write(byte[] buffer, int offset, int count) => throw new NotSupportedException();
    }
}
