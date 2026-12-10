using System.Diagnostics;

namespace Ample.Engine.Segments;

/// <summary>The handle of a background checkpoint walk (<see cref="SegmentJobs.StartCheckpointWalk"/>); dispose it to stop it (the checkpoints it made stay).</summary>
public sealed class SegmentWalk : IDisposable
{
    private readonly CancellationTokenSource cancel = new();
    private long units, aborted, deferred;

    internal SegmentWalk(long quietTicks) => QuietTicks = quietTicks;

    internal long QuietTicks { get; }

    internal CancellationToken Token => cancel.Token;

    internal bool Stopped => cancel.IsCancellationRequested;

    internal void Unit() => Interlocked.Increment(ref units);

    internal void AddUnits(int n) => Interlocked.Add(ref units, n);

    internal void Abort() => Interlocked.Increment(ref aborted);

    internal void Defer() => Interlocked.Increment(ref deferred);

    /// <summary>Gets the ticket of the walk's job (Background class); Done when every block reached the end of its take.</summary>
    public SegmentTicket Ticket { get; internal set; } = null!;

    /// <summary>Gets how many bars (one block at one bar line) the walk took.</summary>
    public long Units => Interlocked.Read(ref units);

    /// <summary>Gets how many bars were stopped half way because a caller that waits asked for the planner (the finished bars stay).</summary>
    public long Aborted => Interlocked.Read(ref aborted);

    /// <summary>Gets how many times the walk stood aside before a bar because a caller was waiting, or had used the planner a moment ago.</summary>
    public long Deferred => Interlocked.Read(ref deferred);

    /// <summary>Stops the walk at its next check; what it made stays.</summary>
    public void Dispose() => cancel.Cancel();
}

/// <summary>The state of a block at a bar line made again was not the one recorded: a twin or an input is not deterministic, which breaks every exactness claim.</summary>
public sealed class CheckpointMismatchException(string message) : Exception(message);

public sealed partial class SegmentJobs
{
    /// <summary>
    /// Starts the background walk of plan 23 T1b: a Background job (the lowest class, so every other job of the scheduler goes first) that takes the checkpoints of the song one bar of
    /// one block at a time, the block that is furthest behind first, so a seek far into the song starts from the nearest saved state instead of from the first bar. The walk uses the
    /// planner only when no caller waits for it and none used it in the last <paramref name="quiet"/> (a request that waits is served first, and its bars are not undone); a bar it is
    /// in the middle of when a caller asks is stopped at its next check and dropped, the bars it finished stay. It knows nothing of where the person will seek.
    /// </summary>
    /// <param name="quiet">How long the planner must have been unused by callers that wait before a bar of the walk starts.</param>
    /// <returns>The handle; dispose it to stop.</returns>
    public SegmentWalk StartCheckpointWalk(TimeSpan? quiet = null)
    {
        if (planner is not ICheckpointPlanner walker) throw new NotSupportedException("this planner makes no checkpoints");
        SegmentWalk walk = new((long)((quiet ?? TimeSpan.FromMilliseconds(20)).TotalSeconds * Stopwatch.Frequency));
        string key = "walk#" + Interlocked.Increment(ref serial);
        // with the pool on and a planner that can walk on lanes, a step is one batch of lanes; otherwise one bar at a time under the planner gate, as before
        Func<bool> step = pool is not null && planner is IParallelWalkPlanner lanes ? () => WalkStepLanes(lanes, walk) : () => WalkStep(walker, walk);
        walk.Ticket = scheduler.Submit(new SegmentJob(key, SegmentClass.Background, long.MaxValue, walker.WalkReads, scheduler.Generation, step));
        return walk;
    }

    private bool WalkStep(ICheckpointPlanner walker, SegmentWalk walk)
    {
        bool over;
        lock (gate) over = disposed;
        if (over || walk.Stopped) return true;
        if (!Quiet(walk) || PlaybackWaits() || !Monitor.TryEnter(plannerGate))
        {
            walk.Defer();
            Thread.Sleep(1);
            return false;
        }

        try
        {
            if (Volatile.Read(ref foreground) > 0)
            {
                walk.Defer();
                return false;
            }

            bool more = walker.WalkOne(() => walk.Stopped || Volatile.Read(ref foreground) > 0, walk.Token);
            if (more) walk.Unit();
            return !more;
        }
        catch (OperationCanceledException)
        {
            walk.Abort();
            return walk.Stopped;
        }
        finally
        {
            Monitor.Exit(plannerGate);
        }
    }

    /// <summary>Gets or sets how many lanes the walk uses when the pool is on (null: the workers, but at least one core is left free for the audio device).</summary>
    public int? WalkLanes { get; set; }

    /// <summary>Gets or sets how long a lane takes block-bars before the walk looks at the callers again (a free pool thread takes queued foreground tasks first).</summary>
    public TimeSpan WalkSlice { get; set; } = TimeSpan.FromMilliseconds(150);

    // the lanes the walk may use now: the most it is allowed, less one for each caller that is served by the walk (it works on a thread of its own), and at least one
    private int AllowedLanes()
    {
        int most = WalkLanes ?? Math.Max(1, Math.Min(Workers, Environment.ProcessorCount - 1));
        return Math.Max(1, most - Volatile.Read(ref serving));
    }

    // a caller that waits for the planner and is not served by the walk (it renders a window somebody is waiting for): the walk's bars are dropped for it
    private bool OtherCallersWait() => Volatile.Read(ref foreground) - Volatile.Read(ref serving) > 0;

    // playback has less than a window ahead or a window job is live: the lanes take no new bar and drop the one in hand, except while a cold seek waits for the very blocks the
    // walk works on (then the walk is the way the seek is served)
    private bool YieldToPlayback(IParallelWalkPlanner walker) => PlaybackWaits() && !(Volatile.Read(ref serving) > 0 && walker.TargetPending);

    // pool on: one batch of lanes (T11 S5). Each lane is a task of the pool at Background priority, so a free pool thread takes queued foreground tasks first; the lanes
    // look at the callers between chunks of a bar (hard stop) and at the lane count between bars (pause)
    private bool WalkStepLanes(IParallelWalkPlanner walker, SegmentWalk walk)
    {
        if (walk.Stopped || Volatile.Read(ref closing) != 0) return true;
        if (OtherCallersWait() || YieldToPlayback(walker) || (Volatile.Read(ref serving) == 0 && !Quiet(walk)))
        {
            walk.Defer();
            Thread.Sleep(1);
            return false;
        }

        int lanes = Math.Max(1, WalkLanes ?? Math.Max(1, Math.Min(Workers, Environment.ProcessorCount - 1)));
        int finished = 0;
        long taken = 0;
        bool Hard(Func<bool> batchStopped) => batchStopped() || walk.Stopped || Volatile.Read(ref closing) != 0 || OtherCallersWait() || YieldToPlayback(walker);
        Action<Func<bool>>[] tasks = new Action<Func<bool>>[lanes];
        for (int i = 0; i < lanes; i++)
        {
            int index = i;
            tasks[i] = batchStopped =>
            {
                try
                {
                    int n = walker.WalkLane(() => Hard(batchStopped), () => index >= AllowedLanes(), WalkSlice, walk.Token, out bool done);
                    walk.AddUnits(n);
                    Interlocked.Add(ref taken, n);
                    if (done) Volatile.Write(ref finished, 1);
                }
                catch (OperationCanceledException)
                {
                    walk.Abort();   // a bar in hand was dropped for a caller or a stop; the finished bars stay
                }
            };
        }

        try
        {
            pool!.Run(tasks, PlanPriority.Background, () => walk.Stopped || Volatile.Read(ref closing) != 0);
        }
        catch (OperationCanceledException)
        {
            return walk.Stopped;
        }
        catch (ObjectDisposedException)
        {
            return true;
        }

        if (Volatile.Read(ref finished) != 0 || walk.Stopped) return true;
        if (Interlocked.Read(ref taken) == 0) Thread.Sleep(1);   // nothing was ready (the blocks left are in hand of other lanes): do not spin
        return false;
    }

    private bool Quiet(SegmentWalk walk) =>
        Volatile.Read(ref foreground) == 0 && Stopwatch.GetTimestamp() - Volatile.Read(ref lastForeground) >= walk.QuietTicks;
}
