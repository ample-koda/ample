namespace Ample.Engine.Segments;

/// <summary>Priority classes of plan/pulse/segments-on-demand.md 10.3, highest first.</summary>
public enum SegmentClass
{
    /// <summary>What the playhead needs within the next quantum horizon.</summary>
    Interactive = 0,

    /// <summary>Segments the playhead reaches within a few seconds, earliest deadline first.</summary>
    Horizon = 1,

    /// <summary>The loop, the next section, predicted seeks.</summary>
    Prefetch = 2,

    /// <summary>Run-ahead checkpoints, analyses, whole takes.</summary>
    Background = 3,
}

/// <summary>Why a ticket did not complete.</summary>
public enum SegmentJobEnd
{
    /// <summary>Not finished yet.</summary>
    Pending,

    /// <summary>Finished and its result is valid.</summary>
    Done,

    /// <summary>A block it reads changed after it was asked (its generation is older): its partial output was dropped.</summary>
    Superseded,

    /// <summary>The queue of its class was full and a more urgent job took its place (or it was the least urgent).</summary>
    Dropped,

    /// <summary>The scheduler was disposed.</summary>
    Stopped,

    /// <summary>The job threw.</summary>
    Failed,
}

/// <summary>
/// A job: <paramref name="Step"/> is called again and again, each call being one chunk (a ring chunk, a part of a segment), and returns true when it
/// is finished. Between chunks the scheduler checks the generation and whether a higher class waits; nothing is ever killed.
/// </summary>
/// <param name="Key">The claim: at most one live job per key; asking again joins the live job (and raises its class and deadline when more urgent).</param>
/// <param name="Class">The priority class.</param>
/// <param name="Deadline">When the result is needed, on any monotonic scale chosen by the caller (earliest first within a class).</param>
/// <param name="Reads">The blocks whose edits make this job stale.</param>
/// <param name="Generation">The generation the caller saw when it asked; see <see cref="SegmentScheduler.Invalidate"/>.</param>
/// <param name="Step">One chunk of work; returns true when done.</param>
public sealed record SegmentJob(string Key, SegmentClass Class, long Deadline, IReadOnlyList<string> Reads, long Generation, Func<bool> Step);

/// <summary>The handle of a submitted job.</summary>
public sealed class SegmentTicket
{
    private volatile int end;

    internal SegmentTicket(string key) => Key = key;

    /// <summary>Gets the job's key.</summary>
    public string Key { get; }

    /// <summary>Gets how the job ended (Pending while it is queued or running).</summary>
    public SegmentJobEnd End => (SegmentJobEnd)end;

    /// <summary>Gets the exception of a failed job.</summary>
    public Exception? Error { get; internal set; }

    /// <summary>Gets how many times the job was put back after a chunk because a higher class waited.</summary>
    public int Preemptions { get; internal set; }

    /// <summary>Waits until the job ended.</summary>
    /// <param name="timeout">The longest wait.</param>
    /// <returns>True when it ended in time.</returns>
    public bool Wait(TimeSpan timeout) => Ended.Wait(timeout);

    internal ManualResetEventSlim Ended { get; } = new(false);

    internal void Finish(SegmentJobEnd how)
    {
        if (Interlocked.CompareExchange(ref end, (int)how, 0) == 0) Ended.Set();
    }
}

/// <summary>
/// The deadline scheduler of plan 10.3 and 13.2: classes, earliest deadline first inside a class, cancellation by generation at chunk boundaries,
/// cooperative preemption between chunks, bounded queues (backpressure) and keyed claims. It is for worker threads only: the audio thread never
/// calls it. One lock guards the queues and is held only to pick or put back a job, never while a chunk runs, so a long job never makes another wait
/// for it (CLAUDE.md: a lock is named by what it guards).
/// </summary>
public sealed class SegmentScheduler : IDisposable
{
    private sealed class Live(SegmentJob job, SegmentTicket ticket)
    {
        public SegmentJob Job { get; set; } = job;

        public SegmentTicket Ticket { get; } = ticket;

        public bool Running { get; set; }
    }

    private readonly object queues = new();   // guards: queued, byKey, newest and the generation counter
    private readonly List<Live> queued = [];
    private readonly Dictionary<string, Live> byKey = new(StringComparer.Ordinal);
    private readonly Dictionary<string, long> newest = new(StringComparer.Ordinal);
    private readonly int[] capacity;
    private readonly Thread[] workers;
    private long generation;
    private bool stopped;

    /// <summary>Initializes a new instance of the <see cref="SegmentScheduler"/> class.</summary>
    /// <param name="workers">The worker threads; worker 0 only takes Interactive and Horizon jobs (at least 1; with 1 it takes all).</param>
    /// <param name="capacityPerClass">How many jobs may wait per class (Interactive is never refused).</param>
    public SegmentScheduler(int workers, int capacityPerClass = 64)
    {
        int n = Math.Max(1, workers);
        capacity = [int.MaxValue, capacityPerClass, capacityPerClass, capacityPerClass];
        this.workers = new Thread[n];
        for (int i = 0; i < n; i++)
        {
            int index = i;
            this.workers[i] = new Thread(() => Work(n > 1 && index == 0)) { IsBackground = true, Name = "segment-worker-" + i, Priority = i == 0 ? ThreadPriority.Normal : ThreadPriority.BelowNormal };
            this.workers[i].Start();
        }
    }

    /// <summary>Gets how many jobs wait per class (not counting running ones).</summary>
    /// <param name="cls">The class.</param>
    /// <returns>The number waiting.</returns>
    public int Waiting(SegmentClass cls)
    {
        lock (queues) return queued.Count(l => l.Job.Class == cls);
    }

    /// <summary>Records that blocks changed: every live job that reads one of them and was asked before is superseded at its next chunk boundary.</summary>
    /// <param name="blocks">The edited blocks.</param>
    /// <returns>The new generation; jobs asked after this carry it.</returns>
    public long Invalidate(params string[] blocks)
    {
        lock (queues)
        {
            long g = ++generation;
            foreach (string b in blocks) newest[b] = g;
            List<Live> stale = [.. queued.Where(IsStale)];
            foreach (Live l in stale)
            {
                queued.Remove(l);
                byKey.Remove(l.Job.Key);
                l.Ticket.Finish(SegmentJobEnd.Superseded);
            }

            return g;
        }
    }

    /// <summary>Gets the current generation (the one a new job should carry).</summary>
    public long Generation
    {
        get
        {
            lock (queues) return generation;
        }
    }

    /// <summary>Gets a value indicating whether none of the blocks was edited after <paramref name="generation"/>.</summary>
    /// <param name="reads">The blocks a result depends on.</param>
    /// <param name="generation">The generation the work was asked at.</param>
    /// <returns>True when the work is still current.</returns>
    public bool IsCurrent(IReadOnlyList<string> reads, long generation)
    {
        lock (queues) return !IsStale(reads, generation);
    }

    /// <summary>
    /// Runs a short action only if the work is still current, and decides that under the same lock as <see cref="Invalidate"/>: a check and the write after it are one
    /// step, so an edit cannot slip in between. Keep the action to a copy (a publish into the store); never a slow step.
    /// </summary>
    /// <param name="reads">The blocks a result depends on.</param>
    /// <param name="generation">The generation the work was asked at.</param>
    /// <param name="action">The short action.</param>
    /// <returns>True when the action ran.</returns>
    public bool RunIfCurrent(IReadOnlyList<string> reads, long generation, Action action)
    {
        lock (queues)
        {
            if (IsStale(reads, generation)) return false;
            action();
            return true;
        }
    }

    /// <summary>Asks for a job. A live job with the same key is joined instead of a second one made.</summary>
    /// <param name="job">The job.</param>
    /// <returns>The ticket (already ended when the job is stale or dropped at once).</returns>
    public SegmentTicket Submit(SegmentJob job)
    {
        lock (queues)
        {
            if (stopped)
            {
                SegmentTicket dead = new(job.Key);
                dead.Finish(SegmentJobEnd.Stopped);
                return dead;
            }

            if (byKey.TryGetValue(job.Key, out Live? live))
            {
                if (!live.Running && (job.Class < live.Job.Class || (job.Class == live.Job.Class && job.Deadline < live.Job.Deadline)))
                {
                    live.Job = live.Job with { Class = job.Class, Deadline = job.Deadline };   // the join makes the claim more urgent, never less
                }

                return live.Ticket;
            }

            SegmentTicket ticket = new(job.Key);
            Live made = new(job, ticket);
            if (IsStale(made))
            {
                ticket.Finish(SegmentJobEnd.Superseded);
                return ticket;
            }

            int count = queued.Count(l => l.Job.Class == job.Class);
            if (count >= capacity[(int)job.Class])
            {
                // full: the least urgent of the class (latest deadline) goes, which may be the new job
                Live worst = queued.Where(l => l.Job.Class == job.Class).MaxBy(l => l.Job.Deadline)!;
                if (worst.Job.Deadline <= job.Deadline)
                {
                    ticket.Finish(SegmentJobEnd.Dropped);
                    return ticket;
                }

                queued.Remove(worst);
                byKey.Remove(worst.Job.Key);
                worst.Ticket.Finish(SegmentJobEnd.Dropped);
            }

            queued.Add(made);
            byKey[job.Key] = made;
            Monitor.PulseAll(queues);
            return ticket;
        }
    }

    /// <summary>Stops the workers; queued jobs end as Stopped. A running chunk finishes first.</summary>
    public void Dispose()
    {
        lock (queues)
        {
            if (stopped) return;
            stopped = true;
            foreach (Live l in queued) l.Ticket.Finish(SegmentJobEnd.Stopped);
            queued.Clear();
            byKey.Clear();
            Monitor.PulseAll(queues);
        }

        foreach (Thread t in workers) t.Join();
    }

    private bool IsStale(Live l) => IsStale(l.Job.Reads, l.Job.Generation);

    // called under the lock
    private bool IsStale(IReadOnlyList<string> reads, long generation)
    {
        foreach (string b in reads)
        {
            if (newest.TryGetValue(b, out long g) && g > generation) return true;
        }

        return false;
    }

    // called under the lock
    private Live? Pick(bool interactiveOnly, SegmentClass? higherThan = null)
    {
        Live? best = null;
        foreach (Live l in queued)
        {
            if (interactiveOnly && l.Job.Class > SegmentClass.Horizon) continue;
            if (higherThan is { } cut && l.Job.Class >= cut) continue;
            if (best is null || l.Job.Class < best.Job.Class || (l.Job.Class == best.Job.Class && l.Job.Deadline < best.Job.Deadline)) best = l;
        }

        return best;
    }

    private void Work(bool reserved)
    {
        Live? current = null;
        while (true)
        {
            lock (queues)
            {
                while (current is null)
                {
                    if (stopped) return;
                    current = Pick(reserved);
                    if (current is null) Monitor.Wait(queues);
                    else Claim(current);
                }
            }

            bool finished = false;
            Exception? error = null;
            try
            {
                finished = current.Job.Step();   // one chunk, outside the lock
            }
            catch (Exception e)
            {
                error = e;
            }

            lock (queues)
            {
                if (error is not null)
                {
                    current.Ticket.Error = error;
                    Finish(current, SegmentJobEnd.Failed);
                    current = null;
                }
                else if (stopped)
                {
                    Finish(current, SegmentJobEnd.Stopped);
                    return;
                }
                else if (IsStale(current))
                {
                    Finish(current, SegmentJobEnd.Superseded);   // its partial output is dropped by the caller (the ticket never says Done)
                    current = null;
                }
                else if (finished)
                {
                    Finish(current, SegmentJobEnd.Done);
                    current = null;
                }
                else
                {
                    // a chunk boundary: yield to a strictly higher class this worker may take, otherwise carry on with the same job
                    Live? higher = Pick(reserved, current.Job.Class);
                    if (higher is not null)
                    {
                        current.Running = false;
                        current.Ticket.Preemptions++;
                        queued.Add(current);
                        Claim(higher);
                        Monitor.PulseAll(queues);
                        current = higher;
                    }
                }
            }
        }
    }

    // a caller that joined a job needs it sooner than the one that asked for it: queued or running, it gets the more urgent class and deadline (never a less urgent one)
    internal void Raise(string key, SegmentClass cls, long deadline)
    {
        lock (queues)
        {
            if (!byKey.TryGetValue(key, out Live? live) || cls > live.Job.Class || (cls == live.Job.Class && deadline >= live.Job.Deadline)) return;
            live.Job = live.Job with { Class = cls, Deadline = deadline };
            Monitor.PulseAll(queues);
        }
    }

    // called under the lock: a picked job leaves the queue at once, so no other worker takes it
    private void Claim(Live l)
    {
        queued.Remove(l);
        l.Running = true;
    }

    // called under the lock
    private void Finish(Live l, SegmentJobEnd how)
    {
        byKey.Remove(l.Job.Key);
        l.Ticket.Finish(how);
    }
}
