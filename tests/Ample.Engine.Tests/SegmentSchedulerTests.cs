namespace Ample.Core.Tests;

public sealed class SegmentSchedulerTests
{
    private static readonly TimeSpan Patience = TimeSpan.FromSeconds(20);
    private static readonly string[] Reads = [];

    private static SegmentJob Once(string key, SegmentClass cls, long deadline, Action work, string[]? reads = null, long generation = 0) =>
        new(key, cls, deadline, reads ?? Reads, generation, () =>
        {
            work();
            return true;
        });

    // a job that holds the only worker until released, so what is submitted next is ordered by the queue alone
    private static (SegmentTicket Ticket, ManualResetEventSlim Release) Hold(SegmentScheduler scheduler, SegmentClass cls = SegmentClass.Interactive)
    {
        ManualResetEventSlim started = new(false), release = new(false);
        SegmentTicket t = scheduler.Submit(Once("hold-" + Guid.NewGuid(), cls, 0, () =>
        {
            started.Set();
            Assert.True(release.Wait(Patience));
        }));
        Assert.True(started.Wait(Patience));
        return (t, release);
    }

    [Fact]
    public void Jobs_run_by_class_then_by_deadline()
    {
        using SegmentScheduler scheduler = new(1);
        (SegmentTicket hold, ManualResetEventSlim release) = Hold(scheduler);
        List<string> order = [];
        void Note(string s)
        {
            lock (order) order.Add(s);
        }

        SegmentTicket[] tickets =
        [
            scheduler.Submit(Once("bg", SegmentClass.Background, 1, () => Note("bg"))),
            scheduler.Submit(Once("pre", SegmentClass.Prefetch, 1, () => Note("pre"))),
            scheduler.Submit(Once("h20", SegmentClass.Horizon, 20, () => Note("h20"))),
            scheduler.Submit(Once("h10", SegmentClass.Horizon, 10, () => Note("h10"))),
            scheduler.Submit(Once("now", SegmentClass.Interactive, 99, () => Note("now"))),
        ];
        release.Set();
        foreach (SegmentTicket t in tickets) Assert.True(t.Wait(Patience));
        Assert.True(hold.Wait(Patience));
        Assert.Equal(["now", "h10", "h20", "pre", "bg"], order);
    }

    [Fact]
    public void A_queued_job_is_superseded_when_a_block_it_reads_changes()
    {
        using SegmentScheduler scheduler = new(1);
        (_, ManualResetEventSlim release) = Hold(scheduler);
        int ran = 0;
        SegmentTicket stale = scheduler.Submit(Once("a", SegmentClass.Horizon, 1, () => Interlocked.Increment(ref ran), ["lead"], scheduler.Generation));
        SegmentTicket other = scheduler.Submit(Once("b", SegmentClass.Horizon, 2, () => Interlocked.Increment(ref ran), ["bass"], scheduler.Generation));
        long g = scheduler.Invalidate("lead");
        Assert.Equal(SegmentJobEnd.Superseded, stale.End);
        SegmentTicket fresh = scheduler.Submit(Once("a", SegmentClass.Horizon, 1, () => Interlocked.Increment(ref ran), ["lead"], g));
        release.Set();
        Assert.True(other.Wait(Patience));
        Assert.True(fresh.Wait(Patience));
        Assert.Equal(2, ran);   // the stale one never ran
        Assert.Equal(SegmentJobEnd.Done, fresh.End);
        Assert.Equal(SegmentJobEnd.Superseded, scheduler.Submit(Once("old", SegmentClass.Horizon, 1, () => Interlocked.Increment(ref ran), ["lead"], 0)).End);
    }

    [Fact]
    public void A_running_job_stops_at_its_next_chunk_when_it_becomes_stale()
    {
        using SegmentScheduler scheduler = new(1);
        int chunks = 0;
        ManualResetEventSlim inFirst = new(false), go = new(false);
        SegmentTicket t = scheduler.Submit(new SegmentJob("long", SegmentClass.Horizon, 1, ["lead"], 0, () =>
        {
            if (Interlocked.Increment(ref chunks) == 1)
            {
                inFirst.Set();
                Assert.True(go.Wait(Patience));
            }

            return chunks >= 1000;
        }));
        Assert.True(inFirst.Wait(Patience));
        scheduler.Invalidate("lead");
        go.Set();
        Assert.True(t.Wait(Patience));
        Assert.Equal(SegmentJobEnd.Superseded, t.End);
        Assert.Equal(1, chunks);   // dropped at the boundary after the chunk that was running
    }

    [Fact]
    public void A_full_queue_drops_the_least_urgent_job_of_its_class_and_never_refuses_interactive()
    {
        using SegmentScheduler scheduler = new(1, capacityPerClass: 2);
        (_, ManualResetEventSlim release) = Hold(scheduler);
        SegmentTicket p5 = scheduler.Submit(Once("p5", SegmentClass.Prefetch, 5, () => { }));
        SegmentTicket p6 = scheduler.Submit(Once("p6", SegmentClass.Prefetch, 6, () => { }));
        SegmentTicket p7 = scheduler.Submit(Once("p7", SegmentClass.Prefetch, 7, () => { }));
        Assert.Equal(SegmentJobEnd.Dropped, p7.End);   // the new one is the least urgent
        SegmentTicket p1 = scheduler.Submit(Once("p1", SegmentClass.Prefetch, 1, () => { }));
        Assert.Equal(SegmentJobEnd.Dropped, p6.End);   // a more urgent one takes the place of the latest
        Assert.Equal(2, scheduler.Waiting(SegmentClass.Prefetch));
        SegmentTicket[] now = [.. Enumerable.Range(0, 10).Select(i => scheduler.Submit(Once("i" + i, SegmentClass.Interactive, i, () => { })))];
        Assert.All(now, t => Assert.Equal(SegmentJobEnd.Pending, t.End));
        release.Set();
        Assert.True(p1.Wait(Patience));
        Assert.True(p5.Wait(Patience));
        Assert.All(now, t => Assert.True(t.Wait(Patience)));
        Assert.Equal(SegmentJobEnd.Done, p5.End);
    }

    [Fact]
    public void Asking_for_a_key_that_is_live_joins_it_and_a_more_urgent_ask_raises_it()
    {
        using SegmentScheduler scheduler = new(1);
        (_, ManualResetEventSlim release) = Hold(scheduler);
        int ran = 0;
        List<string> order = [];
        SegmentTicket first = scheduler.Submit(Once("seg", SegmentClass.Background, 1, () =>
        {
            Interlocked.Increment(ref ran);
            lock (order) order.Add("seg");
        }));
        SegmentTicket pre = scheduler.Submit(Once("pre", SegmentClass.Prefetch, 1, () =>
        {
            lock (order) order.Add("pre");
        }));
        SegmentTicket again = scheduler.Submit(Once("seg", SegmentClass.Interactive, 1, () => Interlocked.Increment(ref ran)));
        Assert.Same(first, again);
        release.Set();
        Assert.True(first.Wait(Patience));
        Assert.True(pre.Wait(Patience));
        Assert.Equal(1, ran);
        Assert.Equal(["seg", "pre"], order);   // raised from Background above the Prefetch job
    }

    [Fact]
    public void A_higher_class_job_preempts_a_long_job_between_its_chunks()
    {
        using SegmentScheduler scheduler = new(1);
        int chunks = 0;
        int chunksWhenInteractiveRan = -1;
        ManualResetEventSlim inSecond = new(false), go = new(false);
        SegmentTicket longJob = scheduler.Submit(new SegmentJob("long", SegmentClass.Background, 1, Reads, 0, () =>
        {
            if (Interlocked.Increment(ref chunks) == 2)
            {
                inSecond.Set();
                Assert.True(go.Wait(Patience));
            }

            return chunks >= 6;
        }));
        Assert.True(inSecond.Wait(Patience));
        SegmentTicket now = scheduler.Submit(Once("now", SegmentClass.Interactive, 1, () => chunksWhenInteractiveRan = Volatile.Read(ref chunks)));
        go.Set();
        Assert.True(now.Wait(Patience));
        Assert.True(longJob.Wait(Patience));
        Assert.Equal(2, chunksWhenInteractiveRan);   // it ran at the first boundary, not after the sixth chunk
        Assert.Equal(1, longJob.Preemptions);
        Assert.Equal(SegmentJobEnd.Done, longJob.End);
        Assert.Equal(6, chunks);
    }

    [Fact]
    public void An_interactive_job_does_not_wait_for_a_long_background_job_on_the_other_worker()
    {
        using SegmentScheduler scheduler = new(2);
        ManualResetEventSlim started = new(false), release = new(false);
        SegmentTicket slow = scheduler.Submit(Once("slow", SegmentClass.Background, 1, () =>
        {
            started.Set();
            Assert.True(release.Wait(Patience));
        }));
        Assert.True(started.Wait(Patience));
        SegmentTicket other = scheduler.Submit(Once("other", SegmentClass.Background, 2, () => { }));
        SegmentTicket now = scheduler.Submit(Once("now", SegmentClass.Interactive, 1, () => { }));
        Assert.True(now.Wait(TimeSpan.FromSeconds(5)), "the interactive job waited for the long one");
        Assert.False(other.Wait(TimeSpan.FromMilliseconds(300)));   // the reserved worker never takes background work
        Assert.Equal(SegmentJobEnd.Pending, slow.End);
        release.Set();
        Assert.True(other.Wait(Patience));
    }

    [Fact]
    public void Two_asks_with_one_key_while_a_long_job_runs_make_one_job_and_other_keys_are_not_held_up()
    {
        using SegmentScheduler scheduler = new(2);
        ManualResetEventSlim started = new(false), release = new(false);
        int ran = 0;
        SegmentTicket a = scheduler.Submit(Once("A", SegmentClass.Horizon, 1, () =>
        {
            Interlocked.Increment(ref ran);
            started.Set();
            Assert.True(release.Wait(Patience));
        }));
        Assert.True(started.Wait(Patience));
        Assert.Same(a, scheduler.Submit(Once("A", SegmentClass.Horizon, 1, () => Interlocked.Increment(ref ran))));
        SegmentTicket b = scheduler.Submit(Once("B", SegmentClass.Horizon, 1, () => { }));
        Assert.True(b.Wait(TimeSpan.FromSeconds(5)), "a job with another key waited for A");
        release.Set();
        Assert.True(a.Wait(Patience));
        Assert.Equal(1, ran);
    }

    [Fact]
    public void A_job_that_throws_ends_as_failed_and_the_worker_goes_on()
    {
        using SegmentScheduler scheduler = new(1);
        SegmentTicket bad = scheduler.Submit(Once("bad", SegmentClass.Horizon, 1, () => throw new InvalidOperationException("boom")));
        SegmentTicket good = scheduler.Submit(Once("good", SegmentClass.Horizon, 2, () => { }));
        Assert.True(bad.Wait(Patience));
        Assert.True(good.Wait(Patience));
        Assert.Equal(SegmentJobEnd.Failed, bad.End);
        Assert.IsType<InvalidOperationException>(bad.Error);
        Assert.Equal(SegmentJobEnd.Done, good.End);
    }

    [Fact]
    public async Task Disposing_ends_queued_jobs_as_stopped()
    {
        SegmentScheduler scheduler = new(1);
        (_, ManualResetEventSlim release) = Hold(scheduler);
        SegmentTicket queued = scheduler.Submit(Once("q", SegmentClass.Horizon, 1, () => { }));
        Task dispose = Task.Run(scheduler.Dispose);
        for (int probe = 0; scheduler.Submit(Once("probe" + probe, SegmentClass.Horizon, 9, () => { })).End != SegmentJobEnd.Stopped; probe++) Thread.Yield();   // Dispose has the lock now
        release.Set();
        await dispose.WaitAsync(Patience);
        Assert.Equal(SegmentJobEnd.Stopped, queued.End);
        Assert.Equal(SegmentJobEnd.Stopped, scheduler.Submit(Once("late", SegmentClass.Horizon, 1, () => { })).End);
    }
}
