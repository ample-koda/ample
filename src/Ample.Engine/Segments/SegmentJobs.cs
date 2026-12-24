namespace Ample.Engine.Segments;

/// <summary>
/// The job adapter of plan/pulse/segments-on-demand.md 10.3: a window that a <see cref="SegmentInput"/> reports as missing becomes a job of the
/// <see cref="SegmentScheduler"/>. The job makes the exact segments of the window one chunk (one segment) at a time with an <see cref="ISegmentPlanner"/>,
/// publishes each into the <see cref="SegmentStore"/> only while the work is still current, and then feeds the inputs that still want it. Rules:
/// a superseded job (an edit of a block it reads) publishes nothing and feeds nothing; a job whose inputs have all moved away (a seek) publishes nothing more;
/// two inputs that need the same window of a block share one job; the planner (one caller at a time) is locked per chunk, never for a whole job.
/// </summary>
public sealed partial class SegmentJobs : IDisposable
{
    private sealed class Entry(string block, long start, long end, string key, long generation, IReadOnlyList<string> reads, IReadOnlyList<SegmentRange> cover,
        SegmentClass cls, long deadline)
    {
        public string Block { get; } = block;

        public long Start { get; } = start;

        public long End { get; } = end;

        public string Key { get; } = key;

        public long Generation { get; } = generation;

        public IReadOnlyList<string> Reads { get; } = reads;

        public IReadOnlyList<SegmentRange> Cover { get; } = cover;

        public SegmentClass Class { get; } = cls;

        public long Deadline { get; } = deadline;

        public CancellationTokenSource Cancel { get; } = new();

        // who waits for the window, and the place each one asked for it. The array is replaced under SegmentJobs.gate (Join) and never changed once it is here, so the
        // stale check of a running job reads it without the gate
        private volatile (SegmentInput Input, int Epoch)[] inputs = [];

        public (SegmentInput Input, int Epoch)[] Inputs => inputs;

        /// <summary>Under the gate: adds an input, or renews the place of one that is here already.</summary>
        /// <param name="input">The input.</param>
        /// <param name="epoch">The place it asks for (<see cref="SegmentInput.SeekGeneration"/>).</param>
        public void Join(SegmentInput input, int epoch) => inputs = Joined(inputs, input, epoch);

        public SegmentTicket? Ticket { get; set; }

        public string Scheduled { get; set; } = string.Empty;   // the key the scheduler knows the job by

        public int Next { get; set; }   // only the job's own chunks touch it, one at a time
    }

    private readonly SegmentScheduler scheduler;
    private readonly SegmentStore store;
    private readonly ISegmentPlanner planner;
    private readonly Func<string, long, long, Func<bool>?, string> keyOf;
    private readonly PlanPool? pool;                   // null: one caller at a time (plannerGate); not null: callers use their own fronts and the pool (S2)
    private readonly IConcurrentPlanner? concurrent;   // the planner when the pool is on
    private readonly object plannerGate = new();   // guards: the planner (one caller at a time); held for one segment, or for one bar of the background walk
    private int foreground;                        // callers that wait for the planner or hold it for a request somebody waits for (not the background walk); read without a lock
    private int serving;                         // callers (a subset of foreground) whose request the walk works for: a seek's key; the walk does not stand aside for them (T11 S5)
    private int closing;                         // set when the jobs are disposed: the walk lanes drop what they hold
    private long lastForeground;                   // the time (Stopwatch ticks) a foreground caller last let go of the planner
    private readonly object gate = new();          // guards: live and who joins its entries; never held while work runs
    private readonly Dictionary<string, Entry> live = new(StringComparer.Ordinal);
    private readonly List<Attachment> attached = [];   // guarded by gate; the feeder thread reads a copy
    private Thread? feeder;
    private bool disposed;
    private int serial;
    private long published, discarded, cancelled;

    /// <summary>Initializes a new instance of the <see cref="SegmentJobs"/> class.</summary>
    /// <param name="scheduler">Runs the jobs.</param>
    /// <param name="store">Where the exact segments are published.</param>
    /// <param name="planner">Makes the ranges.</param>
    /// <param name="keyOf">The content key of the range <c>[start, end)</c> of a block (the same one the inputs use).</param>
    public SegmentJobs(SegmentScheduler scheduler, SegmentStore store, ISegmentPlanner planner, Func<string, long, long, string> keyOf)
        : this(scheduler, store, planner, Wrap(keyOf), null)
    {
    }

    /// <summary>Initializes a new instance of the <see cref="SegmentJobs"/> class with a key function that can stop early.</summary>
    /// <param name="scheduler">Runs the jobs.</param>
    /// <param name="store">Where the exact segments are published.</param>
    /// <param name="planner">Makes the ranges.</param>
    /// <param name="keyOf">The content key of a range; the function it is given turns true when nobody wants the key any more (a seek), and the key function may then stop
    /// (for example <c>SegmentPlanner.SegKey</c> with its obsolete argument, which stops a state pass between bars). Not used when the pool is on: the planner's own
    /// <see cref="IConcurrentPlanner.SegKey"/> is asked on a front per call.</param>
    /// <param name="workers">How many threads work on one cold key (the calling thread and workers - 1 pool threads). Null: <c>AMPLE_PULSE_WORKERS</c>, else 1 (serial, one caller at a
    /// time under the planner gate, as before). A number above 1 asked for here needs an <see cref="IConcurrentPlanner"/> and is refused otherwise; the environment value is
    /// ignored for a planner that is not one.</param>
    public SegmentJobs(SegmentScheduler scheduler, SegmentStore store, ISegmentPlanner planner, Func<string, long, long, Func<bool>?, string> keyOf, int? workers = null)
    {
        ArgumentNullException.ThrowIfNull(scheduler);
        ArgumentNullException.ThrowIfNull(store);
        ArgumentNullException.ThrowIfNull(planner);
        ArgumentNullException.ThrowIfNull(keyOf);
        this.scheduler = scheduler;
        this.store = store;
        this.planner = planner;
        this.keyOf = keyOf;
        int n = workers ?? PlanPool.ConfiguredWorkers();
        if (n > 1 && planner is IConcurrentPlanner c)
        {
            concurrent = c;
            pool = new PlanPool(n - 1);
        }
        else if (n > 1 && workers is not null)
        {
            throw new NotSupportedException($"{n} workers: the planner is not an IConcurrentPlanner, so it can only be used by one caller at a time");
        }

        Workers = pool is null ? 1 : n;
    }

    /// <summary>Gets how many threads work on a cold key (1: serial under the planner gate).</summary>
    public int Workers { get; }

    /// <summary>Gets or sets how many missing bars (all chains together) make a key cold enough for the parallel warm-up; a near key is cheaper alone.</summary>
    public int MinWarmBars { get; set; } = 8;

    /// <summary>Gets the pool of the parallel warm-up, or null when <see cref="Workers"/> is 1.</summary>
    public PlanPool? Pool => pool;

    /// <summary>
    /// The content key of a range, asked under the planner's lock: a planner that works out keys keeps state (one caller at a time), so a worker that feeds an input
    /// uses this as the input's key function. It waits for the segment being made, which is why it is for worker threads only, never the audio thread.
    /// </summary>
    /// <param name="block">The block.</param>
    /// <param name="start">The first frame.</param>
    /// <param name="end">The frame after the last one.</param>
    /// <returns>The key.</returns>
    public string KeyOf(string block, long start, long end) => KeyOf(block, start, end, null);

    /// <summary>The same, and it stops (throws <see cref="OperationCanceledException"/>) while it waits for the planner or works out the key, when <paramref name="obsolete"/> turns true.</summary>
    /// <param name="block">The block.</param>
    /// <param name="start">The first frame.</param>
    /// <param name="end">The frame after the last one.</param>
    /// <param name="obsolete">True when nobody waits for the key any more.</param>
    /// <returns>The key.</returns>
    public string KeyOf(string block, long start, long end, Func<bool>? obsolete)
    {
        WaitForExactStart(obsolete);
        // closing makes every key obsolete: a cold key pass can take minutes, and Dispose waits for the thread that runs it
        Func<bool>? caller = obsolete;
        obsolete = () => Volatile.Read(ref closing) != 0 || (caller?.Invoke() ?? false);
        // with the pool on, a key is a request the walk works for (WarmTo makes the place the walk's target): counted as serving before it counts as waiting, so the walk never
        // sees it as a caller to stand aside for
        bool serve = concurrent is not null;
        if (serve) Interlocked.Increment(ref serving);
        try
        {
            EnterPlanner(obsolete);
            try
            {
                if (concurrent is null) return keyOf(block, start, end, obsolete);
                // the pool is on: no gate. The cold chains are brought forward on the pool (this thread is one of its workers while it waits), then the key is read from the tables
                IConcurrentPlanner front = concurrent.Fork();
                front.WarmTo(block, start, end, pool!, PlanPriority.Foreground, obsolete, MinWarmBars, CancellationToken.None);
                return front.SegKey(block, start, end, obsolete);
            }
            catch (OperationCanceledException)
            {
                Interlocked.Increment(ref cancelled);
                throw;
            }
            finally
            {
                LeavePlanner();
            }
        }
        finally
        {
            if (serve) Interlocked.Decrement(ref serving);
        }
    }

    private static Func<string, long, long, Func<bool>?, string> Wrap(Func<string, long, long, string> keyOf)
    {
        ArgumentNullException.ThrowIfNull(keyOf);
        return (b, a, z, _) => keyOf(b, a, z);
    }

    // waits for the planner in slices, so a caller whose place has moved on does not queue behind a long segment
    // a caller that waits is counted from the moment it asks, so the background walk (which looks at the count before every bar and between its chunks) steps aside
    private void EnterPlanner(Func<bool>? obsolete)
    {
        Interlocked.Increment(ref foreground);
        try
        {
            // with the pool on there is no gate for callers that wait (the planner is safe for them, S1); only the walk still takes it, to be one walker
            while (pool is null && !Monitor.TryEnter(plannerGate, 5))
            {
                if (obsolete is not null && obsolete()) throw new OperationCanceledException("nobody waits for this any more");
            }
        }
        catch
        {
            Interlocked.Decrement(ref foreground);
            Volatile.Write(ref lastForeground, System.Diagnostics.Stopwatch.GetTimestamp());
            throw;
        }
    }

    private void LeavePlanner()
    {
        if (pool is null) Monitor.Exit(plannerGate);
        Volatile.Write(ref lastForeground, System.Diagnostics.Stopwatch.GetTimestamp());
        Interlocked.Decrement(ref foreground);
    }

    /// <summary>Gets how many times work was stopped before it finished because nobody wanted its result any more (a seek moved the place, or an edit).</summary>
    public long Cancelled => Interlocked.Read(ref cancelled);

    /// <summary>Gets how many segments the jobs published.</summary>
    public long Published => Interlocked.Read(ref published);

    /// <summary>Gets how many made segments were thrown away because the work was stale or no input wanted it any more.</summary>
    public long Discarded => Interlocked.Read(ref discarded);

    /// <summary>Gets how many windows have a live job.</summary>
    public int Live
    {
        get
        {
            lock (gate) return live.Count;
        }
    }

    /// <summary>Records an edit: the scheduler supersedes the jobs that read these blocks, and a segment being made for them is stopped at its next check.</summary>
    /// <param name="blocks">The edited blocks.</param>
    /// <returns>The new generation (what the next <see cref="Ensure"/> carries).</returns>
    public long Invalidate(params string[] blocks)
    {
        long g = scheduler.Invalidate(blocks);
        List<Entry> hit;
        lock (gate)
        {
            hit = [.. live.Values.Where(e => e.Reads.Any(r => blocks.Contains(r, StringComparer.Ordinal)))];
            foreach (Entry e in hit) live.Remove(e.Key);
        }

        foreach (Entry e in hit) e.Cancel.Cancel();
        return g;
    }

    /// <summary>
    /// Asks for the window the input reports as missing. A job for the same window of the same block is joined, not made twice. Returns null when nothing is
    /// missing, or when a seek has left the place the window was found for (the next feed finds the window of the new place).
    /// </summary>
    /// <param name="block">The block whose take the input plays.</param>
    /// <param name="input">The input; it is fed when the window is held.</param>
    /// <param name="reads">The blocks whose edits make the work stale (the block and what it reads).</param>
    /// <param name="cls">The priority class.</param>
    /// <param name="deadline">When the frames are needed (the scheduler's scale).</param>
    /// <returns>The ticket of the (shared) job, or null.</returns>
    public SegmentTicket? Ensure(string block, SegmentInput input, IReadOnlyList<string> reads, SegmentClass cls, long deadline)
    {
        ArgumentNullException.ThrowIfNull(input);
        if (input.Missing is not { } missing || missing.End <= missing.Start) return null;
        (long start, long end, int epoch) = missing;   // the place comes with the window: read apart, a seek in between would make the old window wanted at the new place
        string windowKey = $"{block}|{start}|{end}";
        Entry entry;
        lock (gate)
        {
            if (input.SeekGeneration != epoch) return null;   // under the gate, so an old place never replaces a newer one that joined the same window
            if (live.TryGetValue(windowKey, out Entry? shared) && shared.Ticket is { End: SegmentJobEnd.Pending })
            {
                shared.Join(input, epoch);
                scheduler.Raise(shared.Scheduled, cls, deadline);
                return shared.Ticket;
            }

            if (Stuck(block, input, epoch, start) is { } stuck) return stuck;

            SegmentRange span = store.Aligned(start, end);
            string scheduled = windowKey + "#" + Interlocked.Increment(ref serial);   // a joined job is joined here, so a job that is finishing is never joined by mistake
            entry = new Entry(block, start, end, windowKey, scheduler.Generation, reads, store.Cover(span.Start, span.End), cls, deadline);
            entry.Scheduled = scheduled;
            entry.Join(input, epoch);
            live[windowKey] = entry;
            entry.Ticket = scheduler.Submit(new SegmentJob(scheduled, cls, deadline, reads, entry.Generation, () => Step(entry)));
            Tried(input, epoch, start, entry.Ticket);
            if (entry.Ticket.End != SegmentJobEnd.Pending) live.Remove(windowKey);   // stale or dropped at once
            return entry.Ticket;
        }
    }

    // how often the same window is made for the same place without playing getting further before it is given up
    private const int MostTries = 3;

    private sealed class Attempt
    {
        public int Epoch;
        public long Start, Written, Generation;
        public int Count;
        public bool Told;
        public SegmentTicket? Last;
    }

    private readonly System.Runtime.CompilerServices.ConditionalWeakTable<SegmentInput, Attempt> attempts = new();   // guarded by gate

    // under the gate: a window whose job ran to its end again and again while the input got no further (the store cannot hold it, or making it fails) is not asked for any more;
    // a seek, an edit or any progress starts the count again
    private SegmentTicket? Stuck(string block, SegmentInput input, int epoch, long start)
    {
        if (!attempts.TryGetValue(input, out Attempt? a) || a.Epoch != epoch || a.Start != start || a.Written != input.Written || a.Generation != scheduler.Generation) return null;
        if (a.Count < MostTries || a.Last is null) return null;
        if (!a.Told)
        {
            a.Told = true;
            string why = a.Last.Error is { } error ? ": " + error.Message : " (is the segment cache too small for it?)";
            InvalidOperationException e = new($"the window at frame {start} was made {MostTries} times and still cannot be played{why}", a.Last.Error);
            refused[block] = e;
            FeederFailed?.Invoke(block, e);
        }

        return a.Last;
    }

    // under the gate: only a job that ran to its end counts; one that was superseded or dropped says nothing about the window
    private void Tried(SegmentInput input, int epoch, long start, SegmentTicket ticket)
    {
        Attempt a = attempts.GetOrCreateValue(input);
        if (a.Epoch != epoch || a.Start != start || a.Written != input.Written || a.Generation != scheduler.Generation)
        {
            (a.Epoch, a.Start, a.Written, a.Generation, a.Count, a.Told, a.Last) = (epoch, start, input.Written, scheduler.Generation, 0, false, null);
        }
        else if (a.Last is { End: SegmentJobEnd.Done or SegmentJobEnd.Failed })
        {
            a.Count++;
        }

        a.Last = ticket;
    }

    /// <summary>Worker thread: feeds the input what is held, and asks for the window after it when that one is missing. Safe to call again and again.</summary>
    /// <param name="block">The block whose take the input plays.</param>
    /// <param name="input">The input.</param>
    /// <param name="reads">The blocks whose edits make the work stale.</param>
    /// <param name="cls">The priority class of a job this asks for.</param>
    /// <param name="deadline">When the frames are needed.</param>
    public void Pump(string block, SegmentInput input, IReadOnlyList<string> reads, SegmentClass cls, long deadline) =>
        Pump(block, input, reads, cls, deadline, -1);

    // madeStart: a window a job has just made; when it is still missing (the store could not hold it) it is not asked for again, or the job would loop for ever
    private void Pump(string block, SegmentInput input, IReadOnlyList<string> reads, SegmentClass cls, long deadline, long madeStart)
    {
        ArgumentNullException.ThrowIfNull(input);
        SegmentFeed fed;
        lock (input)
        {
            while ((fed = input.Feed()) == SegmentFeed.Filled)
            {
            }
        }

        // a full ring (or the end of the take) says nothing about what is missing: what was missing before may be made by now, and asking again would count against it
        if (fed is SegmentFeed.Full or SegmentFeed.End) return;
        if (input.MissingStart == madeStart && madeStart >= 0) return;
        Ensure(block, input, reads, cls, deadline);
    }

    private sealed class Attachment(string block, SegmentInput input, IReadOnlyList<string> reads, SegmentClass cls, long deadline) : IDisposable
    {
        public string Block { get; } = block;

        public SegmentInput Input { get; } = input;

        public IReadOnlyList<string> Reads { get; } = reads;

        public SegmentClass Class { get; } = cls;

        public long Deadline { get; } = deadline;

        public SegmentJobs? Owner { get; set; }

        public bool Failed { get; set; }   // nothing feeds the input any more

        public bool ExactFailed { get; set; }   // the exact producer gave up; Adaptive Live may still feed it

        public int Errors { get; set; }   // passing errors in a row; only the feeder thread touches these two

        public long RetryAt { get; set; }

        public void Dispose()
        {
            SegmentJobs? owner = Owner;
            if (owner is null) return;
            Owner = null;
            lock (owner.gate) owner.attached.Remove(this);
        }
    }

    /// <summary>
    /// Hands an input to the feeder thread this object owns: from now on the thread keeps the input fed and asks for the windows it misses, as the audio thread drains the ring.
    /// The audio thread cannot call anything that waits, so the feeder polls (about every 2 ms) instead of being woken; it is the one owner of the Pump calls for attached inputs.
    /// </summary>
    /// <param name="block">The block whose take the input plays.</param>
    /// <param name="input">The input.</param>
    /// <param name="reads">The blocks whose edits make the work stale.</param>
    /// <param name="cls">The priority class of the jobs this asks for.</param>
    /// <param name="deadline">When the frames are needed.</param>
    /// <returns>Dispose it to stop feeding that input.</returns>
    public IDisposable Attach(string block, SegmentInput input, IReadOnlyList<string> reads, SegmentClass cls, long deadline)
    {
        ArgumentNullException.ThrowIfNull(input);
        Attachment a = new(block, input, reads, cls, deadline) { Owner = this };
        input.HandedOver += frame =>
        {
            Interlocked.Increment(ref handOvers);
            AdaptiveLog?.Invoke($"adaptive: {block}: exact segments took over at frame {frame}");
        };
        lock (gate)
        {
            ObjectDisposedException.ThrowIf(disposed, this);
            attached.Add(a);
            feeder ??= StartFeeder();
        }

        return a;
    }

    private readonly System.Collections.Concurrent.ConcurrentDictionary<string, Exception> refused = new(StringComparer.Ordinal);

    /// <summary>Gets the blocks whose input the feeder gave up on, with the failure (a refusal of the planner is one).</summary>
    public IReadOnlyDictionary<string, Exception> Refused => refused;

    /// <summary>Occurs once per input when the feeder could not make what it needs (block name, the failure); raised on the feeder thread.</summary>
    public event Action<string, Exception>? FeederFailed;

    private const int MostPassing = 5;   // about 3 s of trying

    private static bool Passing(Exception e) => e is IOException or UnauthorizedAccessException or Microsoft.Data.Sqlite.SqliteException;

    private Thread StartFeeder()
    {
        Thread t = new(FeedLoop) { IsBackground = true, Name = "segment-feeder" };
        t.Start();
        return t;
    }

    private void FeedLoop()
    {
        while (true)
        {
            Attachment[] now;
            lock (gate)
            {
                if (disposed) return;
                now = [.. attached];
            }

            foreach (Attachment a in now)
            {
                if (a.Owner is null || a.Failed || a.ExactFailed || Environment.TickCount64 < a.RetryAt) continue;
                try
                {
                    // pulse.mode quick: the adaptive thread alone feeds the input, nothing exact is asked for
                    if (AdaptiveLive is not { StayApproximate: true }) Pump(a.Block, a.Input, a.Reads, a.Class, a.Deadline);
                    a.Errors = 0;
                }
                catch (OperationCanceledException)
                {
                    // a seek moved the place while its key was worked out: the next round starts at the new place
                }
                catch (Exception e) when (Passing(e) && a.Errors < MostPassing)
                {
                    a.RetryAt = Environment.TickCount64 + (100L << a.Errors++);   // a file in use, a busy database: tried again, a little later each time
                }
                catch (Exception e)
                {
                    // a refusal of the planner (a block it cannot make) or any other failure must not end this thread: an unhandled exception here takes the host down.
                    // The failure is kept per block and told once, and the exact side does not ask again. It ends the exact producer only: with Adaptive Live on, the
                    // approximate producer goes on feeding the input (at this place and after a seek); without it the input plays what it holds, then silence
                    a.ExactFailed = true;
                    if (AdaptiveLive is null) a.Failed = true;
                    refused[a.Block] = e;
                    FeederFailed?.Invoke(a.Block, e);
                }
            }

            Volatile.Write(ref playbackBusy, PlaybackBehind(now) ? 1 : 0);
            Interlocked.Increment(ref feedRounds);
            Thread.Sleep(2);
        }
    }

    // playback is behind when an input that is fed has less than one window ahead of the audio thread (also while it waits for its first frames after a seek), or a window job
    // is queued or running; the walk then leaves the cores to it and works only in the slack (T11 S5)
    private bool PlaybackBehind(Attachment[] now)
    {
        foreach (Attachment a in now)
        {
            if (a.Owner is not null && !a.Failed && Behind(a.Input)) return true;
        }

        lock (gate) return now.Length > 0 && live.Count > 0;
    }

    internal static bool Behind(SegmentInput input) => !input.Finished && !input.FedToEnd && input.BufferedFrames < input.WindowFrames;

    private int playbackBusy;   // written by the feeder thread each round, read by the walk
    private long feedRounds;

    /// <summary>For tests: how many rounds the feeder thread has finished (a test that asserts something did not happen waits for rounds, not for a time).</summary>
    internal long FeedRounds => Interlocked.Read(ref feedRounds);

    /// <summary>Gets or sets a test seam: when not null, it says whether playback is behind (null: the feeder's own reading of the attached inputs).</summary>
    internal bool? PlaybackOverride { get; set; }

    private bool PlaybackWaits() => PlaybackOverride ?? Volatile.Read(ref playbackBusy) != 0;

    /// <summary>Stops the feeder thread (inputs stay as they are).</summary>
    public void Dispose()
    {
        Thread? t;
        lock (gate)
        {
            if (disposed) return;
            disposed = true;
            t = feeder;
            attached.Clear();
        }

        Entry[] running;
        lock (gate) running = [.. live.Values];
        foreach (Entry e in running) e.Cancel.Cancel();   // closing does not wait for a segment nobody will hear

        Volatile.Write(ref closing, 1);
        adaptiveStop.Cancel();
        t?.Join();
        adaptiveThread?.Join();
        checking?.Wait();
        pool?.Dispose();
    }

    private bool Step(Entry e)
    {
        try
        {
            return Chunk(e);
        }
        catch (OperationCanceledException) when (e.Cancel.IsCancellationRequested || !AnyWanted(e))
        {
            Forget(e);   // an edit or a seek stopped the segment; after an edit the scheduler sees the stale generation and ends the ticket as Superseded
            return true;
        }
        catch
        {
            Forget(e);
            throw;
        }
    }

    private bool Chunk(Entry e)
    {
        Func<bool> stale = () => e.Cancel.IsCancellationRequested || !AnyWanted(e);
        List<SegmentInput> wanted = Wanted(e);
        if (wanted.Count == 0)
        {
            Forget(e);   // every input moved on (a seek): nothing more is made for this window
            return true;
        }

        if (e.Cancel.IsCancellationRequested) return true;
        if (e.Next < e.Cover.Count)
        {
            SegmentRange seg = e.Cover[e.Next];
            string key = KeyOf(e.Block, seg.Start, seg.End, stale);
            if (store.Missing(key, seg.Start, seg.End).Count > 0)
            {
                SegmentResult made;
                EnterPlanner(stale);
                try
                {
                    made = (concurrent?.Fork() ?? planner).Range(new SegmentRequest(e.Block, seg.Start, seg.End, true, stale), e.Cancel.Token);
                }
                catch (OperationCanceledException)
                {
                    Interlocked.Increment(ref cancelled);
                    throw;
                }
                finally
                {
                    LeavePlanner();
                }

                if (Wanted(e).Count == 0)
                {
                    Interlocked.Increment(ref discarded);   // a seek came while it was made: it is exact, but nobody wants it here any more
                    Forget(e);
                    return true;
                }

                bool ran = scheduler.RunIfCurrent(e.Reads, e.Generation, () => store.Publish(key, seg.Start, seg.End, made.Frames, seg.Length));
                if (!ran)
                {
                    Interlocked.Increment(ref discarded);
                    Forget(e);
                    return true;
                }

                Interlocked.Increment(ref published);
            }

            e.Next++;
            return false;
        }

        Forget(e);
        if (!scheduler.IsCurrent(e.Reads, e.Generation)) return true;
        foreach (SegmentInput input in wanted) Pump(e.Block, input, e.Reads, e.Class, e.Deadline, e.Start);
        return true;
    }

    // The stale check of every worker, asked every few hundred frames, so "wanted" is answered without the gate. "Not wanted" ends the job and is rare,
    // so that answer is only given under the gate: an input that joined before it is always seen
    private bool AnyWanted(Entry e)
    {
        if (AnyAtItsPlace(e.Inputs)) return true;
        BeforeNotWanted?.Invoke();
        lock (gate) return AnyAtItsPlace(e.Inputs);
    }

    /// <summary>The inputs of a job once an input asks for it from a place. The given array is never changed: running stale checks may be reading it.</summary>
    /// <param name="now">The inputs so far.</param>
    /// <param name="input">The input that asks.</param>
    /// <param name="epoch">The place it asks for.</param>
    /// <returns>The same array when the input is in it with that place, or else one new array.</returns>
    internal static (SegmentInput Input, int Epoch)[] Joined((SegmentInput Input, int Epoch)[] now, SegmentInput input, int epoch)
    {
        int at = 0;
        while (at < now.Length && !ReferenceEquals(now[at].Input, input)) at++;
        if (at < now.Length && now[at].Epoch == epoch) return now;
        (SegmentInput Input, int Epoch)[] next = new (SegmentInput, int)[Math.Max(now.Length, at + 1)];
        now.CopyTo(next, 0);
        next[at] = (input, epoch);
        return next;
    }

    private static bool AnyAtItsPlace((SegmentInput Input, int Epoch)[] inputs)
    {
        foreach ((SegmentInput input, int epoch) in inputs)
        {
            if (input.SeekGeneration == epoch) return true;
        }

        return false;
    }

    /// <summary>Gets or sets a test seam: runs when a stale check found no input at its place, before it makes sure under the gate.</summary>
    internal Action? BeforeNotWanted { get; set; }

    /// <summary>Gets or sets a test seam: runs when a job is about to leave the live jobs, while its ticket is still pending (an input may join it here).</summary>
    internal Action? BeforeForget { get; set; }

    /// <summary>For tests: runs an action while the gate is held (what a stale check of wanted work must not wait for).</summary>
    /// <param name="action">The action.</param>
    internal void HoldingGate(Action action)
    {
        lock (gate) action();
    }

    private List<SegmentInput> Wanted(Entry e)
    {
        lock (gate) return [.. e.Inputs.Where(i => i.Input.SeekGeneration == i.Epoch).Select(i => i.Input)];
    }

    private void Forget(Entry e)
    {
        BeforeForget?.Invoke();
        lock (gate)
        {
            if (live.TryGetValue(e.Key, out Entry? now) && ReferenceEquals(now, e)) live.Remove(e.Key);
        }
    }
}
