using Ample.Engine.Engine;
using Ample.Language;

namespace Ample.Core.Tests;

[Collection("Build resource measurements (process-wide gauge)")]
public sealed class SegmentJobsTests
{
    private const long Bar = 100;
    private const string Block = "blk";
    private static readonly TimeSpan Patience = TimeSpan.FromSeconds(30);
    private static readonly string[] ReadsLead = ["lead"];

    private static short Value(long frame, int channel) => unchecked((short)((frame * 31) + (channel * 7) + 5));

    private static string Key(string block, long start, long end) => $"{block}|{start}|{end}";

    // a planner that makes the test pattern; OnRange runs inside the call (it can block, seek, edit)
    private sealed class FakePlanner(long length) : ISegmentPlanner
    {
        public Action<SegmentRequest, CancellationToken>? OnRange { get; set; }

        public int Calls;

        public bool HonoursToken { get; set; } = true;

        public long Length(string block) => length;

        public SegmentResult Range(SegmentRequest request, CancellationToken token)
        {
            Interlocked.Increment(ref Calls);
            OnRange?.Invoke(request, token);
            if (HonoursToken) token.ThrowIfCancellationRequested();
            long n = request.To - request.From;
            short[][] frames = [new short[n], new short[n]];
            for (long f = 0; f < n; f++)
            {
                frames[0][f] = Value(request.From + f, 0);
                frames[1][f] = Value(request.From + f, 1);
            }

            return new SegmentResult(frames, true);
        }
    }

    private static SegmentInput InputOf(SegmentStore store, long bars, int windowBars = 2) =>
        new(store, (a, b) => Key(Block, a, b), bars * Bar, windowBars);

    private static void Await(Func<bool> done)
    {
        DateTime end = DateTime.UtcNow + Patience;
        while (!done())
        {
            Assert.True(DateTime.UtcNow < end, "timed out");
            Thread.Sleep(2);
        }
    }

    private static void AssertPlays(SegmentInput input, long from, int frames, Action? pump = null)
    {
        short[] l = new short[frames], r = new short[frames];
        int got = 0;
        Await(() =>
        {
            got += input.Pull(l.AsSpan(got), r.AsSpan(got));
            pump?.Invoke();   // the ring holds two windows: whoever feeds goes on as the audio thread makes room
            return got == frames;
        });
        for (int i = 0; i < frames; i++)
        {
            Assert.Equal(Value(from + i, 0), l[i]);
            Assert.Equal(Value(from + i, 1), r[i]);
        }
    }

    [Fact]
    public void A_window_the_store_cannot_hold_is_given_up_after_a_few_tries_and_told_once()
    {
        SegmentStore store = new(64, Bar);   // too small for any segment
        using SegmentScheduler scheduler = new(1);
        FakePlanner planner = new(8 * Bar);
        using SegmentJobs jobs = new(scheduler, store, planner, Key);
        int told = 0;
        jobs.FeederFailed += (_, _) => Interlocked.Increment(ref told);
        jobs.Attach(Block, InputOf(store, 8), ReadsLead, SegmentClass.Interactive, 0);
        Await(() => Volatile.Read(ref told) == 1);
        int calls = Volatile.Read(ref planner.Calls);
        Thread.Sleep(200);
        Assert.Equal(calls, Volatile.Read(ref planner.Calls));
        Assert.Equal(1, Volatile.Read(ref told));
    }

    [Fact]
    public void A_read_that_fails_for_now_is_tried_again()
    {
        SegmentStore store = new(1 << 24, Bar);
        using SegmentScheduler scheduler = new(2);
        int fails = 2;
        using SegmentJobs jobs = new(scheduler, store, new FakePlanner(8 * Bar), (b, a, z) => Interlocked.Decrement(ref fails) >= 0 ? throw new IOException("in use") : Key(b, a, z));
        SegmentInput input = InputOf(store, 8);
        jobs.Attach(Block, new SegmentInput(store, (a, z) => Key(Block, a, z), 8 * Bar, 2), ReadsLead, SegmentClass.Interactive, 0);
        Await(() => jobs.Published > 0);
        Assert.Empty(jobs.Refused);
    }

    [Fact]
    public void A_window_somebody_now_needs_goes_before_the_work_that_was_ahead_of_it()
    {
        SegmentStore store = new(1 << 24, Bar);
        using SegmentScheduler scheduler = new(1);   // one worker: the order of the queue is what runs
        using ManualResetEventSlim go = new(false);
        using ManualResetEventSlim held = new(false);
        scheduler.Submit(new SegmentJob("first", SegmentClass.Interactive, 0, ReadsLead, scheduler.Generation, () => { held.Set(); go.Wait(Patience); return true; }));
        Assert.True(held.Wait(Patience));
        System.Collections.Concurrent.ConcurrentQueue<string> order = new();
        FakePlanner planner = new(8 * Bar) { OnRange = (_, _) => order.Enqueue("window") };
        using SegmentJobs jobs = new(scheduler, store, planner, Key);
        SegmentInput input = InputOf(store, 8);
        Assert.Equal(SegmentFeed.Missing, input.Feed());
        SegmentTicket early = jobs.Ensure(Block, input, ReadsLead, SegmentClass.Prefetch, 100)!;   // asked ahead of time
        SegmentTicket other = scheduler.Submit(new SegmentJob("other", SegmentClass.Horizon, 50, ReadsLead, scheduler.Generation, () => { order.Enqueue("other"); return true; }));
        Assert.Same(early, jobs.Ensure(Block, input, ReadsLead, SegmentClass.Interactive, 0));   // the playhead is there now
        go.Set();
        Assert.True(early.Wait(Patience));
        Assert.True(other.Wait(Patience));
        Assert.Equal("window", order.First());
    }

    [Fact]
    public void Closing_the_jobs_stops_a_segment_that_is_being_made()
    {
        SegmentStore store = new(1 << 24, Bar);
        using SegmentScheduler scheduler = new(1);
        using ManualResetEventSlim inside = new(false);
        bool stopped = false;
        FakePlanner planner = new(8 * Bar)
        {
            OnRange = (_, token) =>
            {
                inside.Set();
                stopped = token.WaitHandle.WaitOne(Patience);   // a long segment that watches its token
            },
        };
        SegmentJobs jobs = new(scheduler, store, planner, Key);
        SegmentInput input = InputOf(store, 8);
        Assert.Equal(SegmentFeed.Missing, input.Feed());
        SegmentTicket ticket = jobs.Ensure(Block, input, ReadsLead, SegmentClass.Interactive, 0)!;
        Assert.True(inside.Wait(Patience));
        jobs.Dispose();
        Assert.True(ticket.Wait(Patience));
        Assert.True(stopped);
        Assert.Equal(0, jobs.Published);
    }

    [Fact]
    public void A_full_ring_is_not_a_window_that_cannot_be_played()
    {
        SegmentStore store = new(1 << 24, Bar, 1);   // a window is two segments, and the ring (512 frames) takes only one of the third
        using SegmentScheduler scheduler = new(2);
        using SegmentJobs jobs = new(scheduler, store, new FakePlanner(32 * Bar), Key);
        SegmentInput input = InputOf(store, 32);
        jobs.Attach(Block, input, ReadsLead, SegmentClass.Interactive, 0);
        Await(() => jobs.Published >= 6);
        Thread.Sleep(300);   // nobody pulls: the ring stays full
        Assert.Empty(jobs.Refused);
        short[] l = new short[24 * (int)Bar], r = new short[24 * (int)Bar];
        int got = 0;
        DateTime until = DateTime.UtcNow + TimeSpan.FromSeconds(10);
        while (got < l.Length && DateTime.UtcNow < until)
        {
            got += input.Pull(l.AsSpan(got), r.AsSpan(got));
            Thread.Sleep(2);
        }

        string refused = string.Join("; ", jobs.Refused.Values.Select(v => v.Message));
        Assert.True(got == l.Length, $"got {got} of {l.Length}; published {jobs.Published}; missing {input.MissingStart}-{input.MissingEnd}; refused {refused}");
        Assert.Empty(jobs.Refused);
    }

    [Theory]
    [InlineData(0)]
    [InlineData(1)]
    [InlineData(2)]
    [InlineData(3)]
    public void A_seek_makes_the_bar_it_goes_to_first_and_nothing_before_it(int barInWindow)
    {
        SegmentStore store = new(1 << 24, Bar, 1);   // one segment a bar, a window of four
        using SegmentScheduler scheduler = new(1);
        System.Collections.Concurrent.ConcurrentQueue<long> asked = new();
        FakePlanner planner = new(16 * Bar) { OnRange = (r, _) => asked.Enqueue(r.From / Bar) };
        using SegmentJobs jobs = new(scheduler, store, planner, Key);
        SegmentInput input = InputOf(store, 16, windowBars: 4);
        long at = ((4 + barInWindow) * Bar) + 37;
        input.Seek(at);
        jobs.Attach(Block, input, ReadsLead, SegmentClass.Interactive, 0);
        AssertPlays(input, at, (int)(2 * Bar));
        Assert.Equal(4 + barInWindow, asked.First());
        Assert.DoesNotContain(asked, bar => bar < 4 + barInWindow);
    }

    [Fact]
    public void A_missing_window_is_made_published_and_fed()
    {
        SegmentStore store = new(1 << 24, Bar);
        using SegmentScheduler scheduler = new(2);
        FakePlanner planner = new(8 * Bar);
        SegmentJobs jobs = new(scheduler, store, planner, Key);
        SegmentInput input = InputOf(store, 8);
        Assert.Equal(SegmentFeed.Missing, input.Feed());
        SegmentTicket? ticket = jobs.Ensure(Block, input, ReadsLead, SegmentClass.Interactive, 0);
        Assert.NotNull(ticket);
        AssertPlays(input, 0, 8 * (int)Bar, () => jobs.Pump(Block, input, ReadsLead, SegmentClass.Interactive, 0));   // the ring holds two windows
        Assert.Equal(4, jobs.Published);
        Assert.Equal(0, jobs.Discarded);
    }

    [Fact]
    public void A_seek_during_a_job_publishes_nothing_for_the_old_place_and_the_new_window_is_made()
    {
        SegmentStore store = new(1 << 24, Bar);
        using SegmentScheduler scheduler = new(2);
        FakePlanner planner = new(8 * Bar);
        using ManualResetEventSlim inside = new(false), release = new(false);
        planner.OnRange = (r, _) =>
        {
            if (r.From != 0) return;
            inside.Set();
            Assert.True(release.Wait(Patience, CancellationToken.None));
        };
        SegmentJobs jobs = new(scheduler, store, planner, Key);
        SegmentInput input = InputOf(store, 8);
        input.Feed();
        SegmentTicket old = jobs.Ensure(Block, input, ReadsLead, SegmentClass.Interactive, 0)!;
        Assert.True(inside.Wait(Patience));
        input.Seek(6 * Bar);   // the person jumped while bars 1-2 were being made
        release.Set();
        Assert.True(old.Wait(Patience));
        Assert.Equal(2 * Bar, store.Missing(Key(Block, 0, 2 * Bar), 0, 2 * Bar).Sum(g => g.Length));   // bars 1-2 are not held
        Assert.Equal(0, jobs.Published);
        Assert.Equal(1, jobs.Discarded);
        input.Feed();
        Assert.Equal(6 * Bar, input.MissingStart);
        jobs.Pump(Block, input, ReadsLead, SegmentClass.Interactive, 0);
        AssertPlays(input, 6 * Bar, 2 * (int)Bar);
        Assert.Equal(1, jobs.Published);
    }

    [Fact]
    public void A_seek_after_the_feed_asks_nothing_for_the_window_of_the_old_place()
    {
        SegmentStore store = new(1 << 24, Bar);
        using SegmentScheduler scheduler = new(1);
        FakePlanner planner = new(8 * Bar);
        using SegmentJobs jobs = new(scheduler, store, planner, Key);
        SegmentInput input = InputOf(store, 8);
        Assert.Equal(SegmentFeed.Missing, input.Feed());   // bars 1-2 are missing at the old place
        input.Seek(6 * Bar);   // before anybody asked for them
        SegmentTicket? old = jobs.Ensure(Block, input, ReadsLead, SegmentClass.Interactive, 0);
        Assert.True(old?.Wait(Patience) ?? true);
        Assert.Equal(0, planner.Calls);   // no work for the place that was left
        Assert.Null(old);
        jobs.Pump(Block, input, ReadsLead, SegmentClass.Interactive, 0);
        AssertPlays(input, 6 * Bar, 2 * (int)Bar);
        Assert.Equal(1, jobs.Published);
    }

    [Fact]
    public void A_seek_while_the_feed_works_out_a_key_goes_on_at_the_new_place()
    {
        SegmentStore store = new(1 << 24, Bar);
        using SegmentScheduler scheduler = new(1);
        FakePlanner planner = new(8 * Bar);
        System.Collections.Concurrent.ConcurrentQueue<long> asked = new();
        planner.OnRange = (r, _) => asked.Enqueue(r.From);
        using SegmentJobs jobs = new(scheduler, store, planner, Key);
        SegmentInput? input = null;
        bool jumped = false;
        input = new SegmentInput(store, (a, b) =>
        {
            if (!jumped)
            {
                jumped = true;
                input!.Seek(6 * Bar);   // after the feed looked at the place, before it writes down what is missing there
            }

            return Key(Block, a, b);
        }, 8 * Bar, 2);
        jobs.Pump(Block, input, ReadsLead, SegmentClass.Interactive, 0);   // one pump, nobody else feeds the input
        AssertPlays(input, 6 * Bar, 2 * (int)Bar);
        Assert.All(asked, from => Assert.True(from >= 6 * Bar, $"frame {from} belongs to the place that was left"));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void An_edit_during_a_job_drops_what_it_made_and_feeds_nothing(bool plannerHonoursTheToken)
    {
        SegmentStore store = new(1 << 24, Bar);
        using SegmentScheduler scheduler = new(2);
        FakePlanner planner = new(8 * Bar);
        using ManualResetEventSlim inside = new(false), release = new(false);
        planner.HonoursToken = plannerHonoursTheToken;
        planner.OnRange = (_, token) =>
        {
            inside.Set();
            if (plannerHonoursTheToken)
            {
                release.Wait(token);
            }
            else
            {
                Assert.True(release.Wait(Patience, CancellationToken.None));
            }
        };
        SegmentJobs jobs = new(scheduler, store, planner, Key);
        SegmentInput input = InputOf(store, 8);
        input.Feed();
        SegmentTicket old = jobs.Ensure(Block, input, ReadsLead, SegmentClass.Interactive, 0)!;
        Assert.True(inside.Wait(Patience));
        long generation = jobs.Invalidate("lead");
        release.Set();
        Assert.True(old.Wait(Patience));
        Assert.Equal(SegmentJobEnd.Superseded, old.End);
        Assert.Equal(0, jobs.Published);
        Assert.Equal(2 * Bar, store.Missing(Key(Block, 0, 2 * Bar), 0, 2 * Bar).Sum(g => g.Length));   // nothing was published
        Assert.Equal(0, input.Pull(new short[10], new short[10]));   // and nothing was fed
        Assert.True(generation > 0);

        planner.OnRange = null;   // the edit's own run makes it
        jobs.Pump(Block, input, ReadsLead, SegmentClass.Interactive, 0);
        AssertPlays(input, 0, 8 * (int)Bar, () => jobs.Pump(Block, input, ReadsLead, SegmentClass.Interactive, 0));
    }

    [Fact]
    public void Two_inputs_that_need_the_same_window_share_one_job()
    {
        SegmentStore store = new(1 << 24, Bar);
        using SegmentScheduler scheduler = new(2);
        FakePlanner planner = new(2 * Bar);
        using ManualResetEventSlim inside = new(false), release = new(false);
        planner.OnRange = (_, _) =>
        {
            inside.Set();
            Assert.True(release.Wait(Patience, CancellationToken.None));
        };
        SegmentJobs jobs = new(scheduler, store, planner, Key);
        SegmentInput a = InputOf(store, 2), b = InputOf(store, 2);
        a.Feed();
        b.Feed();
        SegmentTicket? ta = jobs.Ensure(Block, a, ReadsLead, SegmentClass.Interactive, 0);
        Assert.True(inside.Wait(Patience));
        SegmentTicket? tb = jobs.Ensure(Block, b, ReadsLead, SegmentClass.Horizon, 5);
        Assert.Same(ta, tb);
        Assert.Equal(1, jobs.Live);
        release.Set();
        AssertPlays(a, 0, 2 * (int)Bar);
        AssertPlays(b, 0, 2 * (int)Bar);
        Assert.Equal(1, planner.Calls);
        Assert.Equal(1, jobs.Published);
    }

    [Fact]
    public async Task What_the_input_plays_after_the_jobs_made_it_is_Builds_take()
    {
        const int Bars = 8;
        string song = PulseSegmentPlannerTests.Header()
            + $"midi-clip chords at 1 for {Bars} {{\n  chords Am F C G\n}}\n"
            + $"bass synth at 1 for {Bars} {{\n  from chords.notes -> notes\n}}\n"
            + "delay echo {\n  time 250 ms\n  feedback 35 %\n  from synth.audio -> audio\n}\n"
            + "master master {\n  from echo.audio -> audio\n}\n";
        using EngineRig rig = await EngineRig.CreateAsync();
        AmpleDocument doc = EngineRig.Parse(song);
        BuildReport report = await rig.Engine.BuildAsync(doc);
        Dictionary<string, byte[]> notes = new(StringComparer.Ordinal) { ["chords"] = PulseSegmentPlannerTests.NotesOf(rig, report, "chords") };
        short[][] want = PulseSegmentPlannerTests.Take(rig, report, "echo");
        const int Frame = PulseSegmentPlannerTests.Bar;
        SegmentStore store = new(1L << 28, Frame);
        Planner planner = new(EngineRig.Spec, doc, notes, Bars, PulseSegmentPlannerTests.FromStart, Start.Checkpoint, new Checkpoints(), store, new StateLedger());
        using SegmentScheduler scheduler = new(2);
        SegmentJobs jobs = new(scheduler, store, planner, (b, a, z) => planner.SegKey(b, a, z));
        long length = planner.Length("echo");
        SegmentInput input = new(store, (a, z) => jobs.KeyOf("echo", a, z), length, windowBars: 4);
        input.Feed();
        SegmentTicket first = jobs.Ensure("echo", input, ["echo"], SegmentClass.Interactive, 0)!;
        Assert.True(first.Wait(Patience), "first window");
        Assert.True(first.End == SegmentJobEnd.Done, $"{first.End} {first.Error}");
        short[] l = new short[length], r = new short[length];
        int got = 0;
        Await(() =>
        {
            got += input.Pull(l.AsSpan(got, (int)Math.Min(4096, length - got)), r.AsSpan(got, (int)Math.Min(4096, length - got)));
            jobs.Pump("echo", input, ["echo"], SegmentClass.Interactive, 0);
            return got == length;
        });
        Assert.Equal(0, PulseSegmentPlannerTests.Differ([l, r], want, 0, length));
    }

    // the listening test of phase 5 showed it: a jump far into the song starts a state pass of hundreds of bars; the next jump waited for it for seconds
    [Fact]
    public async Task A_seek_stops_the_state_pass_of_the_old_place_and_the_new_place_gets_exact_audio()
    {
        const int Bars = 40;
        string song = PulseSegmentPlannerTests.Header()
            + $"midi-clip chords at 1 for {Bars} {{\n  chords Am F C G\n}}\n"
            + $"bass synth at 1 for {Bars} {{\n  from chords.notes -> notes\n}}\n"
            + "delay echo {\n  time 250 ms\n  feedback 35 %\n  from synth.audio -> audio\n}\n"
            + "master master {\n  from echo.audio -> audio\n}\n";
        using EngineRig rig = await EngineRig.CreateAsync();
        AmpleDocument doc = EngineRig.Parse(song);
        BuildReport report = await rig.Engine.BuildAsync(doc);
        Dictionary<string, byte[]> notes = new(StringComparer.Ordinal) { ["chords"] = PulseSegmentPlannerTests.NotesOf(rig, report, "chords") };
        short[][] want = PulseSegmentPlannerTests.Take(rig, report, "echo");
        const int Frame = PulseSegmentPlannerTests.Bar;
        SegmentStore store = new(1L << 29, Frame);
        StateLedger ledger = new();
        Planner planner = new(EngineRig.Spec, doc, notes, Bars, PulseSegmentPlannerTests.FromStart, Start.Checkpoint, new Checkpoints(), store, ledger);
        // the old pass is held after its fourth step until the seek is done, so how fast it runs does not count (it used to be past step 20 before the test looked)
        using ManualResetEventSlim sought = new();
        planner.Probe = at =>
        {
            if (at == "step" && ledger.Advanced >= 4) sought.Wait(Patience);
        };
        using SegmentScheduler scheduler = new(2);
        SegmentJobs jobs = new(scheduler, store, planner, (b, a, z, obsolete) => planner.SegKey(b, a, z, obsolete));
        long length = planner.Length("echo");
        SegmentInput input = new(store, (a, z, obsolete) => jobs.KeyOf("echo", a, z, obsolete), length, windowBars: 4, priming: SegmentPriming.Off);   // the start rule waits for a lead after a seek; this test counts the steps up to the first sound
        string[] reads = ["echo", "synth"];
        bool stop = false;
        Thread feeder = new(() =>
        {
            while (!Volatile.Read(ref stop))
            {
                jobs.Pump("echo", input, reads, SegmentClass.Interactive, 0);
                Thread.Sleep(1);
            }
        })
        { IsBackground = true };
        feeder.Start();
        try
        {
            input.Seek(37L * Frame);   // far: the key of its first segment needs the state at bar 37
            Await(() => ledger.Advanced >= 4);
            int atSeek = ledger.Advanced;
            Assert.True(atSeek < 8, $"the state pass was not held: {atSeek} steps");
            long target = (6L * Frame) + 17;
            input.Seek(target);
            sought.Set();
            short[] l = new short[2 * Frame], r = new short[2 * Frame];
            int got = 0;
            int advancedWhenFirstAudio = -1;
            Await(() =>
            {
                int n = input.Pull(l.AsSpan(got), r.AsSpan(got));
                if (n > 0 && advancedWhenFirstAudio < 0) advancedWhenFirstAudio = ledger.Advanced;
                got += n;
                return got == l.Length;
            });
            Assert.Equal(0, PulseSegmentPlannerTests.Differ([l, r], want, target, target + l.Length));   // Build's own frames
            Assert.True(jobs.Cancelled >= 1, "nothing was cancelled");
            // the pass for bar 37 needs about 2 steps per bar (the instrument and the effect), 74 in all; the new place and its window of 4 bars end at bar 12, 24 steps
            Assert.True(advancedWhenFirstAudio <= 30, $"the new place waited for the old pass: {advancedWhenFirstAudio} steps, {atSeek} when the seek came");
            int last = planner.AdvancedBars.ToArray().Max(b => b.Bar);
            Assert.True(last < 20, $"the old pass went on to bar {last}");
        }
        finally
        {
            sought.Set();
            Volatile.Write(ref stop, true);
            feeder.Join();
        }
    }

    [Fact]
    public void An_attached_input_is_kept_fed_by_the_jobs_own_thread_until_it_is_detached()
    {
        SegmentStore store = new(1 << 24, Bar);
        using SegmentScheduler scheduler = new(2);
        using SegmentJobs jobs = new(scheduler, store, new FakePlanner(40 * Bar), Key);
        SegmentInput input = InputOf(store, 40);
        IDisposable attachment = jobs.Attach(Block, input, ReadsLead, SegmentClass.Interactive, 0);
        AssertPlays(input, 0, 40 * (int)Bar);   // nobody pumps: the ring holds two windows, the owner refills it as it is drained
        attachment.Dispose();
        input.Seek(0);
        Thread.Sleep(100);
        Assert.Equal(0, input.Pull(new short[10], new short[10]));   // detached: nothing feeds the new place
    }
}
