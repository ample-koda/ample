namespace Ample.Core.Tests;

/// <summary>
/// The stale check of a running segment job ("does anybody still wait for this?"), which every worker asks every few hundred frames. Work that is wanted is told so without the gate
/// of <see cref="SegmentJobs"/>; a seek is seen at the next check, and an input that joined is never overlooked.
/// </summary>
public sealed class SegmentStaleCheckTests
{
    private const long Bar = 100;
    private const long Window = 2 * Bar;   // the whole take is one window of one segment: one job, so what is published is that job's
    private const string Block = "blk";
    private const int Workers = 8;
    private static readonly TimeSpan Patience = TimeSpan.FromSeconds(30);
    private static readonly string[] Reads = [Block];

    private static string Key(string block, long start, long end) => $"{block}|{start}|{end}";

    // makes silence; Inside runs in the middle of a segment and gets the stale check the planner is given
    private sealed class FakePlanner : ISegmentPlanner
    {
        public Action<Func<bool>>? Inside { get; set; }

        public bool Looks { get; init; } = true;   // false: a planner that does not ask the stale check itself

        public long Length(string block) => Window;

        public SegmentResult Range(SegmentRequest request, CancellationToken token)
        {
            Inside?.Invoke(request.Obsolete!);
            if (Looks && request.Obsolete!()) throw new OperationCanceledException("obsolete");
            long n = request.To - request.From;
            return new SegmentResult([new short[n], new short[n]], true);
        }
    }

    // one job for the first window, and the inputs that asked for it; the job runs when the first input asks
    private sealed class Rig : IDisposable
    {
        private readonly SegmentStore store = new(1 << 24, Bar);
        private readonly SegmentScheduler scheduler = new(1);

        public Rig(Action<Func<bool>> inside, bool looks = true)
        {
            Jobs = new SegmentJobs(scheduler, store, new FakePlanner { Inside = inside, Looks = looks }, Key);
        }

        public SegmentJobs Jobs { get; }

        // an input that misses the first window and has not asked for it yet
        public SegmentInput Input()
        {
            SegmentInput input = new(store, (a, b) => Key(Block, a, b), Window, 2);
            Assert.Equal(SegmentFeed.Missing, input.Feed());
            return input;
        }

        public SegmentTicket Ask(SegmentInput input) => Jobs.Ensure(Block, input, Reads, SegmentClass.Interactive, 0)!;

        public void Dispose()
        {
            Jobs.Dispose();
            scheduler.Dispose();
        }
    }

    private static Thread[] Start(int count, Action<int> body)
    {
        Thread[] threads = new Thread[count];
        for (int i = 0; i < count; i++)
        {
            int index = i;
            threads[i] = new Thread(() => body(index)) { IsBackground = true, Name = "stale-check-" + i };
            threads[i].Start();
        }

        return threads;
    }

    private static bool Join(Thread[] threads)
    {
        bool all = true;
        foreach (Thread t in threads) all &= t.Join(Patience);
        return all;
    }

    [Fact]
    public void Workers_whose_work_is_wanted_do_not_wait_for_the_gate()
    {
        // the gate is held until every worker has had its answers: a check that takes the gate cannot answer, however fast the machine is
        using ManualResetEventSlim inside = new(false), held = new(false);
        using CountdownEvent answered = new(Workers);
        int obsolete = 0;
        bool joined = false;
        using Rig rig = new(stale =>
        {
            inside.Set();
            Assert.True(held.Wait(Patience));   // a failure here ends the job as failed, and nothing is published
            Thread[] workers = Start(Workers, _ =>
            {
                for (int i = 0; i < 1000; i++)
                {
                    if (stale()) Interlocked.Increment(ref obsolete);
                }

                answered.Signal();
            });
            joined = Join(workers);
        });
        SegmentTicket ticket = rig.Ask(rig.Input());
        Assert.True(inside.Wait(Patience));   // the job takes the gate before each segment: it is past that, or it would never get to its checks
        int waiting = Workers;
        rig.Jobs.HoldingGate(() =>
        {
            held.Set();
            answered.Wait(Patience);
            waiting = answered.CurrentCount;   // read while the gate is still held
        });
        Assert.True(ticket.Wait(Patience));
        Assert.True(waiting == 0, $"{waiting} of {Workers} workers waited for the gate to be told that their work is wanted");
        Assert.True(joined);
        Assert.Equal(0, obsolete);
        Assert.Equal(1, rig.Jobs.Published);
    }

    [Fact]
    [Trait("Speed", "Slow")]
    public void Every_worker_sees_a_seek_at_its_next_check_and_never_before_it()
    {
        const int Rounds = 300;
        int seekBegun = 0, seekDone = 0, rounds = 0;   // the last round whose seek was about to start, and the last one whose seek had returned
        int early = 0, lost = 0;
        using Barrier meet = new(Workers + 1);
        using ManualResetEventSlim ready = new(false);
        bool joined = false, met = true;
        Func<bool>? check = null;
        using ManualResetEventSlim release = new(false);
        using Rig rig = new(stale =>
        {
            check = stale;
            ready.Set();
            release.Wait(Patience + Patience);
        });
        SegmentInput input = rig.Input();
        SegmentTicket ticket = rig.Ask(input);
        Assert.True(ready.Wait(Patience));
        Thread[] workers = Start(Workers, _ =>
        {
            for (int round = 1; round <= Rounds; round++)
            {
                if (!meet.SignalAndWait(Patience)) return;   // the input is at its place, the seek of this round may come
                while (true)
                {
                    bool moved = Volatile.Read(ref seekDone) >= round;
                    bool obsolete = check!();
                    if (obsolete)
                    {
                        if (Volatile.Read(ref seekBegun) < round) Interlocked.Increment(ref early);
                        break;
                    }

                    if (moved)
                    {
                        Interlocked.Increment(ref lost);
                        break;
                    }
                }

                if (!meet.SignalAndWait(Patience)) return;   // everyone has seen it
            }
        });
        for (int round = 1; round <= Rounds && met; round++)
        {
            met = meet.SignalAndWait(Patience);
            Volatile.Write(ref seekBegun, round);
            input.Seek(0);
            Volatile.Write(ref seekDone, round);
            met &= meet.SignalAndWait(Patience);
            input.Feed();
            Assert.Same(ticket, rig.Ask(input));   // back at the same window: the running job is joined again, at the new place
            rounds++;
        }

        joined = Join(workers);
        release.Set();
        Assert.True(ticket.Wait(Patience));
        Assert.True(joined && met, "the workers and the seeks did not meet");
        Assert.Equal(Rounds, rounds);
        Assert.Equal(0, lost);
        Assert.Equal(0, early);
        Assert.Equal(1, rig.Jobs.Published);   // the input is at its place after the last round, so the segment is kept
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void A_job_of_two_inputs_goes_on_when_one_seeks_and_stops_when_both_did(bool both)
    {
        using ManualResetEventSlim inside = new(false), moved = new(false);
        int after = 0;
        using Rig rig = new(stale =>
        {
            inside.Set();
            Assert.True(moved.Wait(Patience));
            Join(Start(Workers, _ =>
            {
                if (stale()) Interlocked.Increment(ref after);
            }));
        });
        SegmentInput first = rig.Input(), second = rig.Input();
        SegmentTicket ticket = rig.Ask(first);
        Assert.True(inside.Wait(Patience));
        Assert.Same(ticket, rig.Ask(second));
        first.Seek(Bar);
        if (both) second.Seek(Bar);
        moved.Set();
        Assert.True(ticket.Wait(Patience));
        Assert.Equal(both ? Workers : 0, after);
        Assert.Equal(both ? 0 : 1, rig.Jobs.Published);
        Assert.Equal(0, rig.Jobs.Live);
    }

    [Fact]
    public void An_input_that_joins_while_a_worker_finds_the_work_unwanted_keeps_it_going()
    {
        // the worker has read the inputs and found nobody at its place; before it answers another input joins. The answer is only given under the gate, so the join is seen
        using ManualResetEventSlim inside = new(false), moved = new(false);
        bool obsolete = true;
        using Rig rig = new(stale =>
        {
            inside.Set();
            Assert.True(moved.Wait(Patience));
            obsolete = stale();
        });
        SegmentInput first = rig.Input(), second = rig.Input();
        SegmentTicket ticket = rig.Ask(first);
        Assert.True(inside.Wait(Patience));
        first.Seek(Bar);
        SegmentTicket? joined = null;
        int hooked = 0;
        rig.Jobs.BeforeNotWanted = () =>
        {
            if (Interlocked.Exchange(ref hooked, 1) == 0) joined = rig.Ask(second);
        };
        moved.Set();
        Assert.True(ticket.Wait(Patience));
        Assert.Same(ticket, joined);
        Assert.False(obsolete);
        Assert.Equal(1, rig.Jobs.Published);
    }

    [Fact]
    public void A_check_of_wanted_work_makes_no_garbage()
    {
        long made = -1;
        using Rig rig = new(stale =>
        {
            stale();   // the first call may set things up
            long before = GC.GetAllocatedBytesForCurrentThread();
            for (int i = 0; i < 10_000; i++) stale();
            made = GC.GetAllocatedBytesForCurrentThread() - before;
        });
        SegmentTicket ticket = rig.Ask(rig.Input());
        Assert.True(ticket.Wait(Patience));
        Assert.Equal(0, made);
    }

    /// <summary>Where an input joins a job that nobody wants any more, after the check that said so.</summary>
    public enum LateJoin
    {
        /// <summary>Before the job has thrown: the catch filter of the job finds the work wanted again, and the ticket says Failed.</summary>
        BeforeTheThrow,

        /// <summary>After the filter, before the job leaves the live jobs: the ticket says Done and the joined input got nothing.</summary>
        BeforeTheJobIsForgotten,

        /// <summary>As the one before, for a planner that finished the segment without looking: what it made is thrown away.</summary>
        AfterASegmentNobodyWants,
    }

    [Theory]
    [InlineData(LateJoin.BeforeTheThrow, SegmentJobEnd.Failed)]
    [InlineData(LateJoin.BeforeTheJobIsForgotten, SegmentJobEnd.Done)]
    [InlineData(LateJoin.AfterASegmentNobodyWants, SegmentJobEnd.Done)]
    public void An_input_that_joins_a_job_after_it_was_found_unwanted_is_fed_by_the_next_ask(LateJoin when, SegmentJobEnd end)
    {
        // the ticket such an input gets ends without a window for it; the feeder asks again as long as the window is missing. More rounds than the tries after which a
        // window is given up: a join does not count as a try, so losing the race again and again never makes the input give up
        const int Rounds = 5;
        SegmentInput? leaving = null, late = null;
        SegmentTicket? joined = null;
        Rig? made = null;
        bool racing = true, unwanted = false;
        using Rig rig = new(stale =>
        {
            if (racing)
            {
                leaving!.Seek(Bar);
                unwanted = stale();
                if (when == LateJoin.BeforeTheThrow) joined = made!.Ask(late!);
                if (when != LateJoin.AfterASegmentNobodyWants) throw new OperationCanceledException("obsolete");
            }
        }, looks: when != LateJoin.AfterASegmentNobodyWants);
        made = rig;
        late = rig.Input();
        rig.Jobs.BeforeForget = () =>
        {
            if (racing && when != LateJoin.BeforeTheThrow) joined = rig.Ask(late);
        };
        for (int round = 0; round < Rounds; round++)
        {
            (joined, unwanted) = (null, false);
            leaving = rig.Input();
            SegmentTicket ticket = rig.Ask(leaving);
            Assert.True(ticket.Wait(Patience));
            Assert.True(unwanted);
            Assert.Same(ticket, joined);
            Assert.Equal(end, ticket.End);
            Assert.Equal(0, rig.Jobs.Published);
            Assert.Equal(0, rig.Jobs.Live);
        }

        racing = false;
        using (rig.Jobs.Attach(Block, late, Reads, SegmentClass.Interactive, 0))
        {
            Assert.True(SpinWait.SpinUntil(() => late.BufferedFrames == Window || rig.Jobs.Refused.Count > 0, Patience), "the feeder did not ask again");
        }

        Assert.Empty(rig.Jobs.Refused);
        Assert.Equal(1, rig.Jobs.Published);
    }

    [Fact]
    public void A_join_makes_one_new_list_and_none_when_nothing_changes()
    {
        using Rig rig = new(_ => { });
        SegmentInput first = rig.Input(), second = rig.Input();
        (SegmentInput Input, int Epoch)[] one = SegmentJobs.Joined([], first, 1), both = SegmentJobs.Joined(one, second, 1);
        SegmentJobs.Joined(both, first, 2);   // the first call may set things up
        long start = GC.GetAllocatedBytesForCurrentThread();
        object array = new (SegmentInput, int)[2];
        long afterArray = GC.GetAllocatedBytesForCurrentThread();
        (SegmentInput Input, int Epoch)[] renewed = SegmentJobs.Joined(both, second, 2);
        long afterRenewal = GC.GetAllocatedBytesForCurrentThread();
        (SegmentInput Input, int Epoch)[] same = SegmentJobs.Joined(renewed, second, 2);
        long afterSame = GC.GetAllocatedBytesForCurrentThread();
        GC.KeepAlive(array);
        Assert.Equal(afterArray - start, afterRenewal - afterArray);   // one array of the two inputs and nothing beside it
        Assert.Equal(0, afterSame - afterRenewal);
        Assert.Same(renewed, same);
        Assert.Equal([(first, 1)], one);
        Assert.Equal([(first, 1), (second, 1)], both);   // what a running check may be reading is not changed
        Assert.Equal([(first, 1), (second, 2)], renewed);
    }
}
