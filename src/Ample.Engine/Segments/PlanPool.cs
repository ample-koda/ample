using System.Runtime.ExceptionServices;

namespace Ample.Engine.Segments;

/// <summary>Whom a batch of the <see cref="PlanPool"/> is for: a foreground batch is something a person waits for (a seek), a background batch is not (the checkpoint walk).</summary>
public enum PlanPriority
{
    /// <summary>A person waits for it: taken before any background task.</summary>
    Foreground,

    /// <summary>Nobody waits for it: taken only when no foreground task is queued.</summary>
    Background,
}

/// <summary>
/// The worker threads of the parallel planner (plan/pulse/parallel-planner.md 4.1, step S2). <see cref="Run"/> hands a batch of tasks to the pool; the CALLING thread takes tasks of its
/// own batch too while it waits, and returns when every task has run, was skipped or failed. Rules, each of them guarded by a test:
/// <list type="bullet">
/// <item>a task never starts another batch (<see cref="Run"/> from inside a task throws): no nested fork-join, so a full pool cannot starve a caller that waits for its children;</item>
/// <item>a batch is handed out in the order it was given (the caller puts the inputs first and the longest chain first), and a worker takes foreground batches before background ones;</item>
/// <item>after a task failed or the batch became obsolete, the tasks that have not started are skipped, the running ones finish, and <see cref="Run"/> throws the first failure
/// (a real failure before a cancellation);</item>
/// <item>nothing waits while it holds a lock of the planner: a task is plain work, so whoever a waiter waits for is running.</item>
/// </list>
/// "Workers" in the settings of the planner means threads that work on one batch: the caller plus <see cref="Threads"/> pool threads.
/// </summary>
public sealed class PlanPool : IDisposable
{
    /// <summary>The name of the environment variable that sets how many threads work on a batch when nobody says (default 1: serial, as before S2).</summary>
    public const string WorkersVariable = "AMPLE_PULSE_WORKERS";

    [ThreadStatic]
    private static bool inTask;

    private sealed class Batch(Action<Func<bool>>[] tasks, Func<bool>? obsolete, PlanPriority priority)
    {
        public Action<Func<bool>>[] Tasks { get; } = tasks;

        public Func<bool>? Obsolete { get; } = obsolete;

        public PlanPriority Priority { get; } = priority;

        public int Next { get; set; }   // guarded by PlanPool.sync: the next task to hand out

        public int Running { get; set; }   // guarded by PlanPool.sync

        public int Ran;   // tasks that started (Interlocked)

        public Exception? Failure { get; set; }   // guarded by PlanPool.sync: the first failure that is not a cancellation

        public OperationCanceledException? Cancelled { get; set; }   // guarded by PlanPool.sync: the first cancellation

        public bool Skipped { get; set; }   // guarded by PlanPool.sync: a task was not started because the batch was obsolete

        // a task failed or was cancelled: nothing more starts
        public volatile bool StopFlag;

        // asked outside the lock, by a task that is about to start and by the task that runs
        public bool Stopped() => StopFlag || (Obsolete is not null && Obsolete());
    }

    private readonly object sync = new();   // guards: the queues, every Batch counter, the statistics, disposed; never held while a task or an obsolete function runs
    private readonly List<Batch> foreground = [];
    private readonly List<Batch> background = [];
    private readonly Thread[] threads;
    private bool disposed;
    private int running, peak;
    private long tasksRun, helped, skipped, batches, peakManaged, peakWorkingSet;

    /// <summary>Gets or sets a test seam called with the name of a point ("pick": a task is about to start) where a thread may be made to wait (null in production).</summary>
    public Action<string>? Probe { get; set; }

    /// <summary>Initializes a new instance of the <see cref="PlanPool"/> class.</summary>
    /// <param name="threads">How many pool threads (0: the calling thread does everything). A batch is worked on by these and by the thread that runs it.</param>
    public PlanPool(int threads)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(threads);
        this.threads = new Thread[threads];
        for (int i = 0; i < threads; i++)
        {
            this.threads[i] = new Thread(Worker) { IsBackground = true, Name = "plan-pool-" + i };
            this.threads[i].Start();
        }
    }

    /// <summary>
    /// How many threads should work on one batch when the caller does not say: the value of <c>AMPLE_PULSE_WORKERS</c> (1 to 64), else <see cref="DefaultWorkers"/> for this machine.
    /// </summary>
    /// <returns>The number of threads (the caller is one of them).</returns>
    public static int ConfiguredWorkers() =>
        int.TryParse(Environment.GetEnvironmentVariable(WorkersVariable), System.Globalization.NumberStyles.None,
            System.Globalization.CultureInfo.InvariantCulture, out int n) ? Math.Clamp(n, 1, 64) : DefaultWorkers(Environment.ProcessorCount, GC.GetGCMemoryInfo().TotalAvailableMemoryBytes);

    /// <summary>
    /// The default of a machine: 4 where it has the cores and the memory for it (8 logical processors and about 16 GB; every worker holds twins of its own, and 8 workers peaked at 4.9 GB on a heavy
    /// song), else 1.
    /// </summary>
    /// <param name="processors">The logical processors.</param>
    /// <param name="memoryBytes">The memory the process may use.</param>
    /// <returns>1 or 4.</returns>
    public static int DefaultWorkers(int processors, long memoryBytes) => processors >= 8 && memoryBytes >= 15L << 30 ? 4 : 1;

    /// <summary>Gets the number of pool threads (a batch has one more: the caller).</summary>
    public int Threads => threads.Length;

    /// <summary>Gets how many tasks ran (by the pool threads and by callers).</summary>
    public long TasksRun => Interlocked.Read(ref tasksRun);

    /// <summary>Gets how many of the tasks the callers ran themselves while they waited.</summary>
    public long Helped => Interlocked.Read(ref helped);

    /// <summary>Gets how many tasks were skipped because their batch failed or became obsolete.</summary>
    public long Skipped => Interlocked.Read(ref skipped);

    /// <summary>Gets how many batches were run.</summary>
    public long Batches => Interlocked.Read(ref batches);

    /// <summary>
    /// Gets the most managed heap bytes seen (<see cref="GC.GetTotalMemory"/>) when a batch started or a task ended while batches ran: what the pool's work held
    /// in memory, with everything else in the process.
    /// </summary>
    public long PeakManagedBytes => Interlocked.Read(ref peakManaged);

    /// <summary>Gets the most working set bytes of the process seen at the same moments (the memory the pool makes visible until the memory gate of S4 exists).</summary>
    public long PeakWorkingSetBytes => Interlocked.Read(ref peakWorkingSet);

    // sampled at the start of a batch and at the end of every task: cheap (one call each), and a number that a log or a benchmark can print
    private void SampleMemory()
    {
        long managed = GC.GetTotalMemory(false), set = Environment.WorkingSet;
        long seen;
        while (managed > (seen = Interlocked.Read(ref peakManaged)) && Interlocked.CompareExchange(ref peakManaged, managed, seen) != seen)
        {
        }

        while (set > (seen = Interlocked.Read(ref peakWorkingSet)) && Interlocked.CompareExchange(ref peakWorkingSet, set, seen) != seen)
        {
        }
    }

    /// <summary>Gets the most tasks that ran at the same moment.</summary>
    public int PeakConcurrency => Volatile.Read(ref peak);

    /// <summary>Gets a value indicating whether foreground tasks are waiting for a thread (a background task may check it between its chunks and step aside).</summary>
    public bool ForegroundWanted
    {
        get
        {
            lock (sync) return foreground.Exists(b => b.Next < b.Tasks.Length && !b.StopFlag);
        }
    }

    /// <summary>
    /// Runs the tasks and returns when none is running or can start. Each task is given a function that turns true when the batch is stopped (a task failed, or
    /// <paramref name="obsolete"/> turned true) and must look at it between its chunks of work.
    /// </summary>
    /// <param name="tasks">The tasks, in the order they should start.</param>
    /// <param name="priority">Foreground or background.</param>
    /// <param name="obsolete">True when nobody waits for the result any more; tasks that have not started are then skipped and <see cref="OperationCanceledException"/> is thrown.</param>
    public void Run(IReadOnlyList<Action<Func<bool>>> tasks, PlanPriority priority = PlanPriority.Foreground, Func<bool>? obsolete = null)
    {
        ArgumentNullException.ThrowIfNull(tasks);
        if (inTask) throw new InvalidOperationException("a task of the plan pool must not start another batch (no nested fork-join)");
        if (tasks.Count == 0) return;
        Batch batch = new([.. tasks], obsolete, priority);
        lock (sync)
        {
            ObjectDisposedException.ThrowIf(disposed, this);
            (priority == PlanPriority.Foreground ? foreground : background).Add(batch);
            Interlocked.Increment(ref batches);
            SampleMemory();
            Monitor.PulseAll(sync);
        }

        try
        {
            // the caller works on its own batch (and only on that one) while it waits
            while (true)
            {
                int i;
                lock (sync)
                {
                    if (batch.Next >= batch.Tasks.Length) break;
                    i = batch.Next++;
                    batch.Running++;
                }

                Execute(batch, i, caller: true);
            }
        }
        finally
        {
            lock (sync)
            {
                batch.Next = batch.Tasks.Length;   // an exception in the loop above: nothing more is handed out
                while (batch.Running > 0) Monitor.Wait(sync);
                (priority == PlanPriority.Foreground ? foreground : background).Remove(batch);
            }

            Interlocked.Add(ref skipped, batch.Tasks.Length - Volatile.Read(ref batch.Ran));
        }

        if (batch.Failure is { } failure) ExceptionDispatchInfo.Capture(failure).Throw();
        if (batch.Cancelled is { } cancelled) ExceptionDispatchInfo.Capture(cancelled).Throw();
        if (batch.Skipped) throw new OperationCanceledException("the batch is obsolete: nobody waits for it any more");
    }

    // runs task i of the batch (it is counted in batch.Running by the caller of this method); never throws
    private void Execute(Batch batch, int i, bool caller)
    {
        bool wasInTask = inTask;
        inTask = true;
        int now = Interlocked.Increment(ref running);
        int seen;
        while (now > (seen = Volatile.Read(ref peak)) && Interlocked.CompareExchange(ref peak, now, seen) != seen)
        {
        }

        try
        {
            Probe?.Invoke("pick");
            if (batch.Stopped())
            {
                lock (sync)
                {
                    if (batch.Failure is null && batch.Cancelled is null) batch.Skipped = true;
                    batch.Next = batch.Tasks.Length;
                }

                batch.StopFlag = true;
                return;
            }

            Interlocked.Increment(ref batch.Ran);
            Interlocked.Increment(ref tasksRun);
            if (caller) Interlocked.Increment(ref helped);
            batch.Tasks[i](batch.Stopped);
        }
        catch (OperationCanceledException e)
        {
            Stop(batch, cancelled: e, failure: null);
        }
        catch (Exception e)
        {
            Stop(batch, cancelled: null, failure: e);
        }
        finally
        {
            inTask = wasInTask;
            SampleMemory();
            Interlocked.Decrement(ref running);
            lock (sync)
            {
                batch.Running--;
                Monitor.PulseAll(sync);
            }
        }
    }

    // a failed or cancelled task: the first of each kind is kept, nothing more is handed out, and the tasks that run look at the batch's stop function
    private void Stop(Batch batch, OperationCanceledException? cancelled, Exception? failure)
    {
        lock (sync)
        {
            if (failure is not null) batch.Failure ??= failure;
            if (cancelled is not null) batch.Cancelled ??= cancelled;
            batch.Next = batch.Tasks.Length;
        }

        batch.StopFlag = true;
    }

    private void Worker()
    {
        while (true)
        {
            Batch batch;
            int i;
            lock (sync)
            {
                while (true)
                {
                    if (disposed) return;
                    if (TryPick(out batch!, out i)) break;
                    Monitor.Wait(sync);
                }

                batch.Running++;
            }

            Execute(batch, i, caller: false);
        }
    }

    // guarded by sync: a foreground batch before a background one, a batch in the order it was given
    private bool TryPick(out Batch? batch, out int i)
    {
        foreach (List<Batch> queue in new[] { foreground, background })
        {
            foreach (Batch b in queue)
            {
                if (b.Next >= b.Tasks.Length) continue;
                batch = b;
                i = b.Next++;
                return true;
            }
        }

        batch = null;
        i = -1;
        return false;
    }

    /// <summary>Stops the pool threads (a task that runs finishes first).</summary>
    public void Dispose()
    {
        lock (sync)
        {
            if (disposed) return;
            disposed = true;
            Monitor.PulseAll(sync);
        }

        foreach (Thread t in threads) t.Join();
    }
}
