namespace Ample.Core.Tests;

/// <summary>A thread that fails never leaves the others of its <see cref="ThreadTeam"/> waiting.</summary>
public sealed class ThreadTeamTests
{
    private const int Count = 8;
    private static readonly TimeSpan Limit = TimeSpan.FromSeconds(30);

    [Fact]
    public void The_work_starts_when_every_thread_is_ready()
    {
        int ready = 0, early = 0, done = 0;
        ThreadTeam.Run(
            Count,
            i =>
            {
                Interlocked.Increment(ref ready);
                return i * 10;
            },
            (i, mine, _) =>
            {
                if (Volatile.Read(ref ready) != Count || mine != i * 10) Interlocked.Increment(ref early);
                Interlocked.Increment(ref done);
            },
            Limit,
            CancellationToken.None);
        Assert.Equal(0, early);
        Assert.Equal(Count, done);
    }

    [Fact]
    public void A_thread_that_fails_before_the_start_ends_the_ones_that_wait_there()
    {
        Thread?[] threads = new Thread?[Count];
        using CountdownEvent others = new(Count - 1);
        int worked = 0;
        ArgumentException cause = new("no front");
        InvalidOperationException told = Assert.Throws<InvalidOperationException>(() => ThreadTeam.Run(
            Count,
            i =>
            {
                threads[i] = Thread.CurrentThread;
                if (i == 0)
                {
                    others.Wait(Limit);   // the others have come to the start: it is them the failure would leave there
                    throw cause;
                }

                others.Signal();
                return i;
            },
            (_, _, _) => Interlocked.Increment(ref worked),
            Limit,
            CancellationToken.None));
        Assert.Same(cause, told.InnerException);
        Assert.Equal(0, worked);
        Assert.All(threads, t => Assert.False(t!.IsAlive));
    }

    [Fact]
    public void A_thread_that_fails_at_work_stops_the_others()
    {
        Thread?[] threads = new Thread?[Count];
        int stopped = 0;
        ArgumentException cause = new("no segment");
        InvalidOperationException told = Assert.Throws<InvalidOperationException>(() => ThreadTeam.Run(
            Count,
            i => threads[i] = Thread.CurrentThread,
            (i, _, token) =>
            {
                if (i == 0) throw cause;
                if (token.WaitHandle.WaitOne(Limit)) Interlocked.Increment(ref stopped);
                token.ThrowIfCancellationRequested();
            },
            Limit + Limit,
            CancellationToken.None));
        Assert.Same(cause, told.InnerException);
        Assert.Equal(Count - 1, stopped);
        Assert.All(threads, t => Assert.False(t!.IsAlive));
    }

    [Fact]
    public void The_callers_token_and_the_limit_stop_threads_that_wait()
    {
        using CancellationTokenSource caller = new();
        Assert.Throws<OperationCanceledException>(() => ThreadTeam.Run(
            Count,
            i =>
            {
                if (i == 0) caller.Cancel();
                return i;
            },
            (_, _, token) => token.WaitHandle.WaitOne(Limit),
            Limit,
            caller.Token));
        InvalidOperationException late = Assert.Throws<InvalidOperationException>(() => ThreadTeam.Run(
            Count, i => i, (_, _, token) => token.WaitHandle.WaitOne(Limit), TimeSpan.FromMilliseconds(1), CancellationToken.None));
        Assert.IsType<TimeoutException>(late.InnerException);
    }
}
