namespace Ample.Core.Tests;

/// <summary>
/// Threads that get ready each on their own, start their work together, and all end. The first one that fails (also before the start) cancels the others, so none
/// of them waits for a partner that will not come; every wait has a limit.
/// </summary>
internal static class ThreadTeam
{
    /// <summary>Runs the threads and waits for all of them.</summary>
    /// <typeparam name="T">What a thread needs for its work.</typeparam>
    /// <param name="count">How many threads.</param>
    /// <param name="prepare">Makes what thread i needs, before the common start.</param>
    /// <param name="work">The work of thread i; it looks at the token, which is cancelled when another thread failed.</param>
    /// <param name="limit">The longest time for all of it; the work is cancelled then.</param>
    /// <param name="token">The caller's token.</param>
    public static void Run<T>(int count, Func<int, T> prepare, Action<int, T, CancellationToken> work, TimeSpan limit, CancellationToken token)
    {
        CancellationTokenSource stop = CancellationTokenSource.CreateLinkedTokenSource(token);
        Barrier start = new(count);
        Exception? first = null;
        List<Thread> started = [];
        void Fail(Exception e)
        {
            Interlocked.CompareExchange(ref first, e, null);   // the ones the cancel stops come after it
            stop.Cancel();
        }

        try
        {
            for (int i = 0; i < count; i++)
            {
                int index = i;
                Thread t = new(() =>
                {
                    try
                    {
                        T ready = prepare(index);
                        start.SignalAndWait(stop.Token);
                        work(index, ready, stop.Token);
                    }
                    catch (Exception e)
                    {
                        Fail(e);
                    }
                })
                { IsBackground = true, Name = "team-" + i };
                t.Start();
                started.Add(t);
            }
        }
        catch (Exception e)
        {
            Fail(e);   // a thread that could not be started is missing at the start as well
        }

        bool ended = Join(started, limit);
        if (!ended)
        {
            Fail(new TimeoutException($"the threads were not done after {limit}"));
            ended = Join(started, Grace);
        }

        // a thread that goes on may still use the barrier and the token: they are left to it
        if (!ended) throw new TimeoutException("a thread went on after it was cancelled", first);
        start.Dispose();
        stop.Dispose();
        token.ThrowIfCancellationRequested();
        if (first is not null) throw new InvalidOperationException("a thread of the team failed: " + first.Message, first);
    }

    private static readonly TimeSpan Grace = TimeSpan.FromSeconds(30);

    private static bool Join(List<Thread> threads, TimeSpan limit)
    {
        long end = Environment.TickCount64 + (long)limit.TotalMilliseconds;
        return threads.TrueForAll(t => t.Join((int)Math.Clamp(end - Environment.TickCount64, 0, int.MaxValue)));
    }
}
