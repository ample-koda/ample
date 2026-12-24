namespace Ample.Serendipity;

/// <summary>
/// The build gate of a session: builds and dry runs share it (they run side by side; <see cref="Ample.Engine.Engine.PlanClaims"/> keeps two of them
/// from rendering the same plan), a clean-up of the takebank has it alone (no build may read or store a take while takes are deleted). Waiters are let
/// in in the order they came, so a clean-up that waits is not passed by new builds, and a build that comes after it waits for it.
/// </summary>
internal sealed class BuildGate : IDisposable
{
    private readonly object sync = new();
    private readonly LinkedList<Waiter> waiting = new();
    private int shared;
    private bool exclusive;
    private bool disposed;

    /// <summary>Gets whether anything holds the gate now (a build, a dry run or a clean-up).</summary>
    public bool Busy
    {
        get
        {
            lock (sync) return shared > 0 || exclusive;
        }
    }

    /// <summary>Takes a share of the gate (a build or a dry run): waits only for a clean-up that holds it or came first.</summary>
    /// <param name="cancellationToken">Stops the wait.</param>
    /// <returns>The share; dispose it to give it back.</returns>
    public Task<IDisposable> SharedAsync(CancellationToken cancellationToken) => EnterAsync(false, cancellationToken);

    /// <summary>Takes the gate alone (a clean-up of the takebank): waits until every build that holds it has ended.</summary>
    /// <param name="cancellationToken">Stops the wait.</param>
    /// <returns>The gate; dispose it to give it back.</returns>
    public Task<IDisposable> ExclusiveAsync(CancellationToken cancellationToken) => EnterAsync(true, cancellationToken);

    /// <summary>Takes a share only when nothing holds the gate and nothing waits (a look that must not run beside a build); null otherwise.</summary>
    /// <returns>The share, or null.</returns>
    public IDisposable? TrySharedWhenIdle()
    {
        lock (sync)
        {
            ObjectDisposedException.ThrowIf(disposed, this);
            if (shared > 0 || exclusive || waiting.Count > 0) return null;
            Take(false);
            return new Lease(this, false);
        }
    }

    /// <inheritdoc/>
    public void Dispose()
    {
        lock (sync) disposed = true;
    }

    private Task<IDisposable> EnterAsync(bool alone, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        Waiter waiter;
        lock (sync)
        {
            ObjectDisposedException.ThrowIf(disposed, this);
            if (waiting.Count == 0 && Fits(alone))
            {
                Take(alone);
                return Task.FromResult<IDisposable>(new Lease(this, alone));
            }

            waiter = new Waiter(alone);
            waiter.Node = waiting.AddLast(waiter);
        }

        if (cancellationToken.CanBeCanceled)
        {
            waiter.Stop = cancellationToken.Register(() =>
            {
                bool removed;
                lock (sync)
                {
                    removed = waiter.Node?.List is not null;
                    if (removed) waiting.Remove(waiter.Node!);
                }

                if (removed)
                {
                    waiter.Done.TrySetCanceled(cancellationToken);
                    Pump();   // a clean-up that gave up may let the builds behind it in
                }
            });
        }

        return waiter.Done.Task;
    }

    private bool Fits(bool alone) => alone ? shared == 0 && !exclusive : !exclusive;

    private void Take(bool alone)
    {
        if (alone) exclusive = true;
        else shared++;
        StudioActivity.Shared.BuildStarts();
    }

    private void Leave(bool alone)
    {
        lock (sync)
        {
            if (alone) exclusive = false;
            else shared--;
        }

        Pump();
        StudioActivity.Shared.BuildEnds();
    }

    // lets in the waiters at the head of the line that fit now (every build before the next clean-up, or that clean-up alone)
    private void Pump()
    {
        List<Waiter> let = [];
        lock (sync)
        {
            while (waiting.First is { } first && Fits(first.Value.Alone))
            {
                waiting.RemoveFirst();
                Take(first.Value.Alone);
                let.Add(first.Value);
            }
        }

        foreach (Waiter w in let)
        {
            w.Stop.Dispose();
            if (!w.Done.TrySetResult(new Lease(this, w.Alone))) Leave(w.Alone);   // cancelled meanwhile: give it back
        }
    }

    private sealed class Waiter(bool alone)
    {
        public bool Alone { get; } = alone;

        public TaskCompletionSource<IDisposable> Done { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);

        public LinkedListNode<Waiter>? Node { get; set; }

        public CancellationTokenRegistration Stop { get; set; }
    }

    private sealed class Lease(BuildGate owner, bool alone) : IDisposable
    {
        private int done;

        public void Dispose()
        {
            if (Interlocked.Exchange(ref done, 1) == 0) owner.Leave(alone);
        }
    }
}
