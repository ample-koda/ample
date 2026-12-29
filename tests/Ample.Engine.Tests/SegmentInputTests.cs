using Ample.Engine.Engine;
using Ample.Language;
using Ample.Testing;

namespace Ample.Core.Tests;

public sealed class SegmentInputTests
{
    private const long Bar = 100;   // frames in a small test bar
    private const short Sentinel = 12345;

    private static short Value(long frame, int channel) => unchecked((short)((frame * 31) + (channel * 7) + 5));

    private static string Key(long start, long end) => $"seg|{start}|{end}";

    // every window of `bars` bars of a take of `total` bars is held as one segment, except the windows named in `skip`
    private static SegmentStore Held(long total, int windowBars, params int[] skip)
    {
        SegmentStore store = new(1 << 24, Bar);
        for (int w = 0; w * windowBars < total; w++)
        {
            if (skip.Contains(w)) continue;
            long a = w * windowBars * Bar, b = Math.Min(total, (w + 1) * windowBars) * Bar;
            Publish(store, a, b);
        }

        return store;
    }

    private static void Publish(SegmentStore store, long a, long b)
    {
        short[][] samples = [new short[b - a], new short[b - a]];
        for (long f = a; f < b; f++)
        {
            samples[0][f - a] = Value(f, 0);
            samples[1][f - a] = Value(f, 1);
        }

        foreach (SegmentRange seg in store.Cover(a, b))
        {
            short[][] part = [samples[0][(int)(seg.Start - a)..(int)(seg.End - a)], samples[1][(int)(seg.Start - a)..(int)(seg.End - a)]];
            Assert.True(store.Publish(Key(seg.Start, seg.End), seg.Start, seg.End, part, seg.Length));
        }
    }

    private static void FeedAll(SegmentInput input)
    {
        for (int i = 0; i < 100; i++)
        {
            if (input.Feed() is SegmentFeed.End or SegmentFeed.Missing or SegmentFeed.Full) return;
        }
    }

    [Fact]
    public void Held_segments_play_back_exactly_and_the_end_is_not_a_shortage()
    {
        SegmentInput input = new(Held(8, 2), Key, 8 * Bar, windowBars: 2);
        short[] l = new short[8 * Bar], r = new short[8 * Bar];
        int got = 0;
        for (int round = 0; round < 40 && got < l.Length; round++)
        {
            input.Feed();
            got += input.Pull(l.AsSpan(got, Math.Min(37, l.Length - got)), r.AsSpan(got, Math.Min(37, l.Length - got)));
        }

        Assert.Equal(8 * Bar, got);
        for (int f = 0; f < got; f++)
        {
            Assert.Equal(Value(f, 0), l[f]);
            Assert.Equal(Value(f, 1), r[f]);
        }

        long before = input.Underruns;
        Assert.Equal(0, input.Pull(new short[50], new short[50]));   // past the end of the take
        Assert.Equal(before, input.Underruns);
        Assert.True(input.Finished);
    }

    // Pins: after a seek the position is still the old one (0 for a new input), and the playhead and the status line showed that
    [Fact]
    public void The_place_after_a_seek_is_the_one_that_was_asked_for_and_then_goes_on()
    {
        SegmentInput input = new(Held(8, 2), Key, 8 * Bar, windowBars: 2);
        input.Seek(5 * Bar);
        Assert.Equal((0, 5 * Bar), (input.Position, input.Place));
        FeedAll(input);
        Assert.Equal(30, input.Pull(new short[30], new short[30]));
        Assert.Equal((5 * Bar) + 30, input.Place);
        input.Seek(Bar);
        Assert.Equal(((5 * Bar) + 30, Bar), (input.Position, input.Place));
    }

    [Fact]
    public void Frames_that_wait_in_the_ring_are_not_played_when_the_take_is_cut_before_them()
    {
        SegmentInput input = new(Held(8, 2), Key, 8 * Bar, windowBars: 2);
        FeedAll(input);
        long cut = Bar + 7;
        Assert.True(input.Written > cut);   // the frames behind the new end are in the ring already
        input.CutAt(cut);
        short[] l = new short[2 * Bar], r = new short[2 * Bar];
        Assert.Equal(cut, input.Pull(l, r));
        Assert.True(input.Finished);
        Assert.Equal(0, input.Pull(l, r));
        Assert.Equal(0, input.Underruns);
    }

    [Fact]
    public void A_missing_window_is_reported_and_its_frames_are_not_made_up()
    {
        SegmentStore store = Held(8, 2, 2);   // frames 400..599 are not held
        SegmentInput input = new(store, Key, 8 * Bar, windowBars: 2);
        for (int i = 0; i < 10; i++) input.Feed();
        Assert.Equal(SegmentFeed.Full, input.Feed());   // the ring holds 512 frames: the missing window (to 600) does not fit yet, so it is not asked about
        Assert.Equal(100, input.Pull(new short[100], new short[100]));   // room for it now
        Assert.Equal(SegmentFeed.Missing, input.Feed());
        Assert.Equal(4 * Bar, input.MissingStart);
        Assert.Equal(6 * Bar, input.MissingEnd);
        short[] l = new short[500], r = new short[500];
        Array.Fill(l, Sentinel);
        Array.Fill(r, Sentinel);
        int got = 100 + input.Pull(l, r);
        Assert.Equal(4 * Bar, got);   // up to the gap, not a frame more
        for (int f = 0; f < got - 100; f++) Assert.Equal(Value(100 + f, 0), l[f]);
        Assert.All(l.AsSpan(got - 100).ToArray(), s => Assert.Equal(Sentinel, s));   // nothing was written for the missing frames
        Assert.Equal(500 - (got - 100), input.Underruns);

        Publish(store, 4 * Bar, 6 * Bar);   // the planner made it
        for (int i = 0; i < 10; i++) input.Feed();
        Assert.Equal(-1, input.MissingStart);
        short[] l2 = new short[400], r2 = new short[400];
        Assert.Equal(400, input.Pull(l2, r2));
        for (int f = 0; f < 400; f++)
        {
            Assert.Equal(Value(got + f, 0), l2[f]);
            Assert.Equal(Value(got + f, 1), r2[f]);
        }
    }

    [Fact]
    public void A_seek_makes_the_old_frames_unreadable_at_once_and_plays_the_new_place_exactly()
    {
        SegmentInput input = new(Held(8, 2), Key, 8 * Bar, windowBars: 2);
        FeedAll(input);
        Assert.Equal(64, input.Pull(new short[64], new short[64]));
        input.Seek((5 * Bar) + 30);
        short[] l = new short[40], r = new short[40];
        Array.Fill(l, Sentinel);
        Assert.Equal(0, input.Pull(l, r));   // the worker has not fed the new place: nothing of the old one is played
        Assert.All(l, s => Assert.Equal(Sentinel, s));
        FeedAll(input);
        Assert.Equal(40, input.Pull(l, r));
        for (int f = 0; f < 40; f++)
        {
            Assert.Equal(Value((5 * Bar) + 30 + f, 0), l[f]);
            Assert.Equal(Value((5 * Bar) + 30 + f, 1), r[f]);
        }
    }

    [Fact]
    public void Pull_and_Seek_allocate_nothing_in_steady_state_and_on_a_seek()
    {
        SegmentInput input = new(Held(64, 4), Key, 64 * Bar, windowBars: 4);
        short[] l = new short[64], r = new short[64];
        FeedAll(input);
        for (int i = 0; i < 20; i++) input.Pull(l, r);   // warm up the JIT
        Assert.Null(AudioThreadBytes.Measure(() => () =>
        {
            List<(long Frame, long Bytes)> counted = [];
            for (int round = 0; round < 50; round++)
            {
                input.Feed();
                long a = GC.GetAllocatedBytesForCurrentThread();
                for (int i = 0; i < 4; i++) input.Pull(l, r);
                long bytes = GC.GetAllocatedBytesForCurrentThread() - a;
                if (bytes != 0) counted.Add((round, bytes));
            }

            return new AudioThreadBytes.Pass(counted, " (steady pulls)");
        }));

        Assert.Null(AudioThreadBytes.Measure(() => () =>
        {
            List<(long Frame, long Bytes)> counted = [];
            for (int round = 0; round < 50; round++)
            {
                long a = GC.GetAllocatedBytesForCurrentThread();
                input.Seek((round * 97) % (60 * Bar));
                input.Pull(l, r);   // pending seek: nothing to copy
                long bytes = GC.GetAllocatedBytesForCurrentThread() - a;
                FeedAll(input);
                long b = GC.GetAllocatedBytesForCurrentThread();
                int pulled = input.Pull(l, r);
                bytes += GC.GetAllocatedBytesForCurrentThread() - b;
                Assert.Equal(64, pulled);
                if (bytes != 0) counted.Add((round, bytes));
            }

            return new AudioThreadBytes.Pass(counted, " (seeks)");
        }));
    }

    // a full ring: Feed must answer Full from the ring's state alone (no key, no store read, no arrays), whatever the store holds
    private static SegmentInput FullRing(out int[] keyCalls, out SegmentStore store)
    {
        int[] calls = [0];
        keyCalls = calls;
        store = Held(8, 2);
        SegmentInput input = new(store, (a, b, _) =>
        {
            Interlocked.Increment(ref calls[0]);
            return Key(a, b);
        }, 8 * Bar, windowBars: 2);
        for (int i = 0; i < 20 && input.Feed() != SegmentFeed.Full; i++)
        {
        }

        Assert.Equal(SegmentFeed.Full, input.Feed());
        return input;
    }

    [Fact]
    public void A_full_ring_is_answered_without_a_key_a_store_read_or_an_allocation_and_playback_stays_exact()
    {
        SegmentInput input = FullRing(out int[] keyCalls, out SegmentStore store);
        long hitsBefore = store.HitsOf(Key(2 * Bar, 4 * Bar), 2 * Bar, 4 * Bar) + store.HitsOf(Key(4 * Bar, 6 * Bar), 4 * Bar, 6 * Bar);
        int keysBefore = Volatile.Read(ref keyCalls[0]);
        long underBefore = input.Underruns;
        int gcBefore = GC.CollectionCount(0);
        for (int i = 0; i < 100; i++) input.Feed();   // warm up the JIT
        int notFull = 0;
        string? allocated = AudioThreadBytes.Steady(1, _ =>
        {
            for (int i = 0; i < 1000; i++) if (input.Feed() != SegmentFeed.Full) notFull++;
        });
        Assert.Equal(0, notFull);
        int gcs = GC.CollectionCount(0) - gcBefore;
        long hitsAfter = store.HitsOf(Key(2 * Bar, 4 * Bar), 2 * Bar, 4 * Bar) + store.HitsOf(Key(4 * Bar, 6 * Bar), 4 * Bar, 6 * Bar);
        Assert.True(allocated is null, $"1000 Feed calls on a full ring allocated:{allocated} ({gcs} gen0 collections)");
        Assert.Equal(keysBefore, Volatile.Read(ref keyCalls[0]));
        Assert.Equal(hitsBefore, hitsAfter);
        Assert.Equal(underBefore, input.Underruns);

        short[] l = new short[8 * Bar], r = new short[8 * Bar];
        int got = 0;
        for (int round = 0; round < 200 && got < l.Length; round++)
        {
            input.Feed();
            int n = Math.Min(37, l.Length - got);
            got += input.Pull(l.AsSpan(got, n), r.AsSpan(got, n));
        }

        Assert.Equal(8 * Bar, got);
        for (int f = 0; f < got; f++)
        {
            Assert.Equal(Value(f, 0), l[f]);
            Assert.Equal(Value(f, 1), r[f]);
        }
    }

    [Fact]
    public void A_feed_between_the_target_and_the_epoch_of_a_seek_does_not_play_the_new_place_twice()
    {
        SegmentInput input = new(Held(8, 2), Key, 8 * Bar, windowBars: 2);
        input.Seek(Bar);   // not adopted yet, so the feed in the next seek is the one that takes a place over
        short[] l = new short[50], r = new short[50];
        int early = 0;
        input.BeforeSeekIsVisible = () =>
        {
            input.Feed();
            early = input.Pull(l, r);
        };
        input.Seek(4 * Bar);
        Assert.True(early == 0 || l[0] != Value(4 * Bar, 0), "the new place was played before its seek was done");

        FeedAll(input);
        Assert.Equal(50, input.Pull(l, r));
        for (int f = 0; f < 50; f++) Assert.Equal(Value((4 * Bar) + f, 0), l[f]);
    }

    [Fact]
    public void A_seek_while_the_ring_is_full_moves_to_the_new_place()
    {
        SegmentInput input = FullRing(out _, out _);
        input.Seek((6 * Bar) + 30);
        FeedAll(input);
        short[] l = new short[60], r = new short[60];
        Assert.Equal(60, input.Pull(l, r));
        for (int f = 0; f < 60; f++)
        {
            Assert.Equal(Value((6 * Bar) + 30 + f, 0), l[f]);
            Assert.Equal(Value((6 * Bar) + 30 + f, 1), r[f]);
        }
    }

    [Fact]
    public void With_the_feeder_thread_first_a_full_ring_then_a_seek_and_a_puller_still_play_exactly()
    {
        SegmentInput input = new(Held(8, 2), Key, 8 * Bar, windowBars: 2);
        using CancellationTokenSource stop = new();
        using ManualResetEventSlim filled = new();
        Thread feeder = new(() =>
        {
            while (!stop.IsCancellationRequested)
            {
                if (input.Feed() == SegmentFeed.Full) filled.Set();
                Thread.Yield();
            }
        });
        feeder.Start();
        try
        {
            Assert.True(filled.Wait(5000));   // the ring is full before the puller or the seek exist
            input.Seek((5 * Bar) + 17);
            short[] l = new short[2 * Bar], r = new short[2 * Bar];
            int got = 0;
            DateTime end = DateTime.UtcNow.AddSeconds(10);
            while (got < l.Length && DateTime.UtcNow < end)
            {
                int n = Math.Min(41, l.Length - got);
                got += input.Pull(l.AsSpan(got, n), r.AsSpan(got, n));
                Thread.Yield();
            }

            Assert.Equal(2 * Bar, got);
            for (int f = 0; f < got; f++)
            {
                Assert.Equal(Value((5 * Bar) + 17 + f, 0), l[f]);
                Assert.Equal(Value((5 * Bar) + 17 + f, 1), r[f]);
            }
        }
        finally
        {
            stop.Cancel();
            feeder.Join();
        }
    }

    // a feeder thread, a pulling thread paced like the audio thread, and seeks from a third; Value is one to one over a take under 65536 frames, so a pulled
    // frame names its place. Rules: a run is consecutive; a run continues the one before only when no seek came between; otherwise it starts at a target that was asked
    [Theory]
    [InlineData(10, 4000)]   // a buffer every 10 ms, nobody waits
    [InlineData(0, 3000)]    // as fast as it goes: a tight race
    [Trait("Speed", "Slow")]
    public void Under_a_feeder_a_paced_puller_and_seeks_no_frame_is_played_from_the_wrong_place(int paceMs, int runMs)
    {
        const int Bars = 64;
        const long Length = Bars * Bar;
        int[] frameOf = new int[65536];
        Array.Fill(frameOf, -1);
        for (int f = 0; f < Length; f++) frameOf[(ushort)Value(f, 0)] = f;
        SegmentInput input = new(Held(Bars, 4), Key, Length, windowBars: 4);
        long[] targets = new long[1_000_000];
        int started = 0, completed = 0;
        bool stop = false;
        long feeds = 0, pulls = 0, played = 0, runs = 0, seeks = 0;
        string? failure = null;

        Thread feeder = new(() =>
        {
            while (!Volatile.Read(ref stop))
            {
                if (input.Feed() != SegmentFeed.Filled) Thread.Yield();
                feeds++;
            }
        })
        { IsBackground = true };
        Thread seeker = new(() =>
        {
            Random random = new(11);
            while (!Volatile.Read(ref stop) && started < targets.Length)
            {
                long t = random.Next(0, (int)Length + 1);
                targets[started] = t;
                Volatile.Write(ref started, started + 1);
                input.Seek(t);
                Volatile.Write(ref completed, completed + 1);
                seeks++;
                Thread.Sleep(random.Next(0, 3));
            }
        })
        { IsBackground = true };
        feeder.Start();
        seeker.Start();

        Random size = new(5);
        short[] l = new short[128], r = new short[128];
        long previousEnd = 0;   // a new input starts at frame 0
        int placedBy = -1;
        System.Diagnostics.Stopwatch clock = System.Diagnostics.Stopwatch.StartNew();
        while (clock.ElapsedMilliseconds < runMs && failure is null)
        {
            int before = Volatile.Read(ref completed);
            int asked = size.Next(1, 100);
            int n = input.Pull(l.AsSpan(0, asked), r.AsSpan(0, asked));
            pulls++;
            if (n > 0)
            {
                int after = Volatile.Read(ref started);
                long start = frameOf[(ushort)l[0]];
                bool ok = start >= 0 && Value(start, 1) == r[0];
                for (int i = 1; ok && i < n; i++) ok = l[i] == Value(start + i, 0) && r[i] == Value(start + i, 1);
                if (!ok)
                {
                    failure = $"a run of {n} frames from {start} is not consecutive";
                }
                else
                {
                    // a run may go on from the one before only when every seek that was done before this pull began had already put the place there
                    // (placedBy: the last seek whose target a run started at); otherwise it has to start at the target of a seek that was asked since
                    bool continues = start == previousEnd && before <= placedBy + 1;
                    if (!continues)
                    {
                        int found = -1;
                        for (int k = after - 1; k > placedBy && found < 0; k--)
                        {
                            if (targets[k] == start) found = k;
                        }

                        if (found < 0)
                        {
                            failure = $"a run starts at {start}: the one before ended at {previousEnd} (placed by seek {placedBy}); "
                                + $"seeks {placedBy + 1}..{after} were asked, none to there; {before} were done before this pull";
                        }
                        else placedBy = found;
                    }

                    previousEnd = start + n;
                    played += n;
                    runs++;
                }
            }

            if (paceMs > 0) Thread.Sleep(paceMs);
        }

        Volatile.Write(ref stop, true);
        feeder.Join();
        seeker.Join();
        if (failure is not null) Console.Error.WriteLine("STRESSFAIL " + failure);
        Assert.Null(failure);
        Assert.True(seeks > 20 && runs > 20, $"too little happened: {seeks} seeks, {runs} runs");
        Console.Error.WriteLine($"STRESS pace={paceMs}: feeds={feeds} pulls={pulls} runs={runs} frames={played} seeks={seeks} underruns={input.Underruns}");
    }

    [Fact]
    public async Task Segments_made_by_the_planner_play_as_Builds_take()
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
        SegmentInput input = new(store, (a, b) => planner.SegKey("echo", a, b), planner.Length("echo"), windowBars: 4);
        Assert.Equal(SegmentFeed.Missing, input.Feed());   // nothing was made yet: reported, not played
        Assert.Equal(0, input.MissingStart);
        for (long w = 0; w < Bars; w += 4) planner.Range("echo", w * Frame, (w + 4) * Frame);   // what the scheduler's job does for a missing window
        long length = planner.Length("echo");
        short[] l = new short[length], r = new short[length];
        int got = 0;
        while (got < length)
        {
            input.Feed();
            int n = input.Pull(l.AsSpan(got, (int)Math.Min(4096, length - got)), r.AsSpan(got, (int)Math.Min(4096, length - got)));
            Assert.True(n > 0, $"stuck at {got}: missing {input.MissingStart}");
            got += n;
        }

        Assert.Equal(0, PulseSegmentPlannerTests.Differ([l, r], want, 0, length));
    }
}
