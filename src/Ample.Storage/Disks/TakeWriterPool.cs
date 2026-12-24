namespace Ample.Storage.Disks;

/// <summary>
/// The writers of takes and segments (plan D step 7): one queue per disk, with the number of writers <see cref="DiskWriters"/> gives it (1 by default),
/// so several disks write at once and one disk is not asked for more than it does well. A live write (a Pulse segment) goes before the takes that
/// wait on the same disk. A write that has not started when its token is cancelled is dropped; one in progress finishes.
/// </summary>
public sealed class TakeWriterPool
{
    private readonly Func<string, (string Lane, int Writers)> laneOf;
    private readonly Dictionary<string, Gate> gates = new(StringComparer.Ordinal);

    /// <summary>Initializes a pool.</summary>
    /// <param name="laneOf">The queue of a folder and its writers.</param>
    public TakeWriterPool(Func<string, (string Lane, int Writers)> laneOf)
    {
        this.laneOf = laneOf;
    }

    /// <summary>Gets the pool of the process, with the person's <c>disks.json</c> in the AMPLE user folder.</summary>
    public static TakeWriterPool Shared { get; } = new(folder => DiskWriters.Load(Library.Library.DefaultHome()).LaneOf(folder));

    /// <summary>Runs a write into a folder when a writer of its disk is free.</summary>
    /// <typeparam name="T">The result.</typeparam>
    /// <param name="folder">The folder the write goes to.</param>
    /// <param name="write">The write.</param>
    /// <param name="cancellationToken">Drops the write when it is cancelled before its turn.</param>
    /// <param name="live">Whether it goes before the waiting writes that are not live.</param>
    /// <returns>The result of the write.</returns>
    public async Task<T> RunAsync<T>(string folder, Func<Task<T>> write, CancellationToken cancellationToken, bool live = false)
    {
        ArgumentNullException.ThrowIfNull(write);
        Gate gate = Enter(folder, live, cancellationToken, out Task turn);
        await turn.ConfigureAwait(false);
        try
        {
            cancellationToken.ThrowIfCancellationRequested();
            return await write().ConfigureAwait(false);
        }
        finally
        {
            gate.Leave();
        }
    }

    /// <summary>Runs a write into a folder on this thread when a writer of its disk is free (a worker thread, never the audio thread).</summary>
    /// <typeparam name="T">The result.</typeparam>
    /// <param name="folder">The folder the write goes to.</param>
    /// <param name="write">The write.</param>
    /// <param name="live">Whether it goes before the waiting writes that are not live.</param>
    /// <returns>The result of the write.</returns>
    public T Run<T>(string folder, Func<T> write, bool live)
    {
        ArgumentNullException.ThrowIfNull(write);
        Gate gate = Enter(folder, live, CancellationToken.None, out Task turn);
        turn.GetAwaiter().GetResult();
        try
        {
            return write();
        }
        finally
        {
            gate.Leave();
        }
    }

    /// <summary>The writes running or waiting on the disk of a folder (where an extra take folder is chosen, plan D step 8).</summary>
    /// <param name="folder">The folder.</param>
    /// <returns>The count.</returns>
    public int Waiting(string folder)
    {
        (string lane, _) = laneOf(folder);
        lock (gates)
        {
            return gates.TryGetValue(lane, out Gate? gate) ? gate.Count : 0;
        }
    }

    private Gate Enter(string folder, bool live, CancellationToken cancellationToken, out Task turn)
    {
        (string lane, int writers) = laneOf(folder);
        Gate gate;
        lock (gates)
        {
            if (!gates.TryGetValue(lane, out gate!)) gates[lane] = gate = new Gate();
        }

        turn = gate.Enter(Math.Clamp(writers, 1, DiskWriters.Max), live, cancellationToken);
        return gate;
    }

    /// <summary>A queue of one disk: so many writes at once, the live ones first.</summary>
    private sealed class Gate
    {
        private readonly Queue<TaskCompletionSource> liveWaiting = new();
        private readonly Queue<TaskCompletionSource> waiting = new();
        private int running;
        private readonly object sync = new();
        private int capacity = 1;

        internal Task Enter(int writers, bool live, CancellationToken cancellationToken)
        {
            TaskCompletionSource ticket = new(TaskCreationOptions.RunContinuationsAsynchronously);
            lock (sync)
            {
                capacity = writers;
                if (running < capacity && liveWaiting.Count == 0 && waiting.Count == 0)
                {
                    running++;
                    return Task.CompletedTask;
                }

                (live ? liveWaiting : waiting).Enqueue(ticket);
            }

            if (cancellationToken.CanBeCanceled)
            {
                // a cancelled ticket stays in its queue and is skipped when its turn comes; the await sees the cancel at once
                CancellationTokenRegistration registration = cancellationToken.Register(() => ticket.TrySetCanceled(cancellationToken));
                ticket.Task.ContinueWith(_ => registration.Dispose(), CancellationToken.None, TaskContinuationOptions.ExecuteSynchronously, TaskScheduler.Default);
            }

            return ticket.Task;
        }

        internal int Count
        {
            get
            {
                lock (sync) return running + liveWaiting.Count + waiting.Count;
            }
        }

        internal void Leave()
        {
            lock (sync)
            {
                running--;
                while (running < capacity && (liveWaiting.Count > 0 || waiting.Count > 0))
                {
                    TaskCompletionSource next = liveWaiting.Count > 0 ? liveWaiting.Dequeue() : waiting.Dequeue();
                    if (next.TrySetResult()) running++;
                }
            }
        }
    }
}
