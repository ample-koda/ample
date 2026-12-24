using Ample.Language;

namespace Ample.Server.Lite;

/// <summary>
/// The turns of the public language tooling (the checks of Lite and its language server; security finding 164). A check is a parse on the server's own processor,
/// so only a few run at the same time, and one client (a cookie, and an address) has at most one running: a slow song of one visitor holds up that visitor, not the
/// others. Who waits longest goes first. A check also gets a fixed allowance of steps, time and memory for everything it evaluates.
/// </summary>
/// <param name="limits">The limits.</param>
/// <param name="timeSource">The clock of the allowances (tests give their own), or null for the clock of the machine.</param>
/// <param name="mayWait">How many requests may wait for a turn (tests give their own).</param>
/// <remarks>The check of a share that brings tracker modules takes a turn here too (security finding 168): it runs in its request, on the same processor.</remarks>
public sealed class LiteChecks(LiteLimits limits, Func<long>? timeSource = null, int mayWait = LiteChecks.MaxWaiting)
{
    /// <summary>How many requests may wait for a turn (a connection of the language server waits by itself and is not counted).</summary>
    internal const int MaxWaiting = 64;

    private readonly object sync = new();
    private readonly LinkedList<Waiter> waiting = [];
    private readonly HashSet<string> running = new(StringComparer.Ordinal);
    private int free = limits.ConcurrentChecks;
    private int requestsWaiting;

    /// <summary>Gets how many checks wait for their turn.</summary>
    internal int Waiting
    {
        get
        {
            lock (sync) return waiting.Count;
        }
    }

    /// <summary>A new allowance for one check, which counts from now.</summary>
    /// <returns>The allowance.</returns>
    public EvaluationAllowance Allowance() =>
        new(limits.CheckSteps, TimeSpan.FromSeconds(limits.CheckSeconds), limits.CheckMegabytes * 1024L * 1024L, timeSource);

    /// <summary>Waits for the turn of a request, for a short time.</summary>
    /// <param name="keys">The keys of the client.</param>
    /// <param name="cancellationToken">Cancelled when the page goes away: the place is given up.</param>
    /// <returns>The turn, given back when it is disposed.</returns>
    /// <exception cref="LiteRejectedException">Too many wait, or the turn did not come in time (status 429).</exception>
    public async Task<IDisposable> EnterRequestAsync(IReadOnlyList<string> keys, CancellationToken cancellationToken)
    {
        lock (sync)
        {
            if (requestsWaiting >= mayWait) throw Busy();
            requestsWaiting++;
        }

        try
        {
            using CancellationTokenSource patience = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
            patience.CancelAfter(TimeSpan.FromSeconds(limits.CheckWaitSeconds));
            return await EnterAsync(keys, patience.Token).ConfigureAwait(false);
        }
        catch (OperationCanceledException) when (!cancellationToken.IsCancellationRequested)
        {
            throw Busy();
        }
        finally
        {
            lock (sync) requestsWaiting--;
        }
    }

    /// <summary>Waits for a turn for as long as it takes.</summary>
    /// <param name="keys">The keys of the client.</param>
    /// <param name="cancellationToken">Gives the place up.</param>
    /// <returns>The turn, given back when it is disposed.</returns>
    public async Task<IDisposable> EnterAsync(IReadOnlyList<string> keys, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(keys);
        cancellationToken.ThrowIfCancellationRequested();
        Waiter me = new(keys);
        lock (sync)
        {
            waiting.AddLast(me);
            GiveTurns();
        }

        // the turn is given or taken back under the lock, so it is never both
        using CancellationTokenRegistration giveUp = cancellationToken.Register(() =>
        {
            lock (sync)
            {
                if (waiting.Remove(me)) me.Turn.SetCanceled(cancellationToken);
            }
        });
        await me.Turn.Task.ConfigureAwait(false);
        return new Turn(this, keys);
    }

    // with the lock held: the longest waiting whose client has none running, while there are places
    private void GiveTurns()
    {
        for (LinkedListNode<Waiter>? node = waiting.First; node is not null && free > 0;)
        {
            LinkedListNode<Waiter>? next = node.Next;
            if (!node.Value.Keys.Any(running.Contains))
            {
                running.UnionWith(node.Value.Keys);
                free--;
                waiting.Remove(node);
                node.Value.Turn.SetResult();
            }

            node = next;
        }
    }

    private void Leave(IReadOnlyList<string> keys)
    {
        lock (sync)
        {
            running.ExceptWith(keys);
            free++;
            GiveTurns();
        }
    }

    private static LiteRejectedException Busy() =>
        new("AMPL930", 429, "The checks of Remix are busy: try again in a moment.") { RetryAfterSeconds = 5 };

    private sealed class Waiter(IReadOnlyList<string> keys)
    {
        public IReadOnlyList<string> Keys => keys;

        // the one who waited goes on by itself, never inside the lock of the one who left
        public TaskCompletionSource Turn { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
    }

    private sealed class Turn(LiteChecks checks, IReadOnlyList<string> keys) : IDisposable
    {
        private int done;

        public void Dispose()
        {
            if (Interlocked.Exchange(ref done, 1) == 0) checks.Leave(keys);
        }
    }
}
