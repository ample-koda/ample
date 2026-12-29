using System.Diagnostics;
using System.IO;
using Ample.Audio.Streaming;
using Ample.Language;
using Ample.Serendipity.Playback;
using Ample.Testing;
using NAudio.Wave;

namespace Ample.Serendipity.Tests;

/// <summary>
/// W1, W10: the heavy branches of a live tree rendered ahead on workers into rings. A tree with rings gives the samples of the same tree pulled on one thread
/// (the same take frames, a lap, a seek, a warm-up of a hand-over); the audio thread does not allocate; an empty ring is silence and an underrun, never a wait.
/// </summary>
[Collection(MeasuredAlone.Name)]   // it measures time and counts underruns
public sealed class FuseAheadTests
{
    private const int Rate = 48000;

    [Fact]
    public void A_live_song_ends_on_the_frame_it_was_told_and_leaves_the_other_voices_alone()
    {
        (float[] Out, FuseChainVoice Voice) Run(long end)
        {
            FuseChainVoice voice = new(new Ramp(), []) { Playing = true };
            voice.EndIn(end);
            float[] all = new float[480 * 6 * 2];
            Array.Fill(all, 0.25f);   // what other voices gave
            for (int k = 0; k < 6; k++) voice.Render(all.AsSpan(k * 960, 960), 480);
            return (all, voice);
        }

        (float[] on, FuseChainVoice round) = Run(-1);
        (float[] cut, FuseChainVoice once) = Run(1000);
        Assert.False(round.Ended);
        Assert.True(once.Ended);
        Assert.Equal(on[..((960 - 240) * 2)], cut[..((960 - 240) * 2)]);   // the same up to the fade
        Assert.All(cut[(1000 * 2)..], s => Assert.Equal(0.25f, s));
        Assert.True(Math.Abs(cut[(999 * 2) + 1] - 0.25f) < 0.01f, "the last frame is faded");
        once.EndIn(-1);
        Assert.True(once.Ended);   // a late look of the window does not start it again
    }

    [Fact]
    public void A_tree_with_rings_gives_the_samples_of_the_tree_on_one_thread_over_a_lap()
    {
        using FuseWorkers pool = new(3);
        (FuseChainVoice plain, List<TakeStream> a) = Tree(null);
        (FuseChainVoice ahead, List<TakeStream> b) = Tree(pool);
        try
        {
            Assert.True(ahead.Branches().Count >= 4, "the heavy inputs, the nested sum and the heavy key have rings");
            Assert.Contains(ahead.Branches(), r => r.Voice.Input is MixSource);   // a ring with rings under it
            int[] want = Play(plain, a, null, Rate * 3 / 2);   // 1.5 s over a take of 1 s: a lap
            int[] got = Play(ahead, b, ahead, Rate * 3 / 2);
            Assert.Contains(want, s => s != 0);
            AssertSame(want, got);
            Assert.All(ahead.Branches(), r => Assert.Equal(0, r.Underruns));
        }
        finally
        {
            plain.RetireAll();
            ahead.RetireAll();
            Dispose(a, b);
        }
    }

    [Theory]
    [InlineData(FuseBranch.CrowdInputs - 1, 0)]   // a few synths stay on the audio thread
    [InlineData(FuseBranch.CrowdInputs, FuseBranch.CrowdInputs)]
    public void Synths_in_a_mixer_with_many_inputs_play_ahead_with_the_same_samples(int lines, int rings)
    {
        using FuseWorkers pool = new(3);
        FuseChainVoice plain = Synths(lines, null), ahead = Synths(lines, pool);
        try
        {
            Assert.Equal(rings, ahead.Branches().Count);
            Assert.Empty(plain.Branches());
            Assert.DoesNotContain(ahead.Branches(), r => r.Interactive);   // hundreds of short rings would all wait for the one interactive worker
            int[] want = Play(plain, [], null, Rate / 2);
            int[] got = Play(ahead, [], ahead, Rate / 2);
            Assert.Contains(want, s => s != 0);
            AssertSame(want, got);
            Assert.All(ahead.Branches(), r => Assert.Equal(0, r.Underruns));
        }
        finally
        {
            plain.RetireAll();
            ahead.RetireAll();
        }
    }

    [Fact]
    public void A_seek_with_rings_drops_what_the_workers_read_ahead_and_plays_the_new_place()
    {
        using FuseWorkers pool = new(2);
        (FuseChainVoice plain, List<TakeStream> a) = Tree(null);
        (FuseChainVoice ahead, List<TakeStream> b) = Tree(pool);
        try
        {
            Play(plain, a, null, 9600);
            Play(ahead, b, ahead, 9600);
            Assert.True(ahead.FillAhead(5000), "the rings are full before the seek: the worker went first (CLAUDE.md, the order of the other thread)");
            plain.SeekTo(30000);
            ahead.SeekTo(30000);
            AssertSame(Play(plain, a, null, 24000), Play(ahead, b, ahead, 24000));
        }
        finally
        {
            plain.RetireAll();
            ahead.RetireAll();
            Dispose(a, b);
        }
    }

    [Fact]
    public void A_hand_over_warm_up_with_rings_is_the_warm_up_on_one_thread()
    {
        using FuseWorkers pool = new(2);
        (FuseChainVoice plain, List<TakeStream> a) = Tree(null, warmUp: 9600);
        (FuseChainVoice ahead, List<TakeStream> b) = Tree(pool, warmUp: 9600);
        try
        {
            Assert.True(plain.Prime(40000));
            Assert.True(ahead.Prime(40000));   // the warm-up waits for the rings off the audio thread, and fills them before it is heard
            Assert.All(ahead.Branches(), r => Assert.True(r.FillShare > 0.9, "full before it plays"));
            AssertSame(Play(plain, a, null, 24000), Play(ahead, b, ahead, 24000));
        }
        finally
        {
            plain.RetireAll();
            ahead.RetireAll();
            Dispose(a, b);
        }
    }

    // #2570: a ring above a full ring empties it again; the workers refilled it in time, except on a busy PC. No worker here: this thread does it all.
    [Fact]
    public void Filled_ahead_means_that_every_ring_is_full_also_one_that_another_ring_pulled_from()
    {
        using FuseWorkers none = new(0);
        (FuseChainVoice ahead, List<TakeStream> takes) = Tree(none);
        try
        {
            Assert.True(ahead.FillAhead(5000));
            Play(ahead, takes, null, 3840);   // less than half of a ring: the ring of the group takes as much again from the full rings under it
            Assert.True(ahead.FillAhead(5000));
            Assert.All(ahead.Branches(), r => Assert.True(r.FillShare > 0.9, $"the ring of {r.Block} is {r.FillShare:P0} full"));
        }
        finally
        {
            ahead.RetireAll();
            Dispose(takes);
        }
    }

    [Fact]
    public void The_audio_thread_does_not_allocate_while_it_reads_rings_also_through_a_seek()
    {
        using FuseWorkers pool = new(2);
        (FuseChainVoice ahead, List<TakeStream> takes) = Tree(pool);
        try
        {
            Assert.True(ahead.Prime(0));
            FuseBranch hot = ahead.Branches()[0];
            float[] buffer = new float[480 * 2];
            for (int i = 0; i < 200; i++)
            {
                Array.Clear(buffer);
                ahead.Render(buffer, 480);
                if (i == 100) ahead.SeekTo(20000);
                if (i == 120) FuseBranch.MarkHot(ahead.Branches(), ["hall"]);   // Z106: a hot ring before the measured windows
            }

            string?[] windows = new string?[5];
            for (int w = 0; w < windows.Length; w++)
            {
                int window = w;
                windows[w] = AudioThreadBytes.Steady(100, i =>
                {
                    Array.Clear(buffer);
                    ahead.Render(buffer, 480);   // empty rings now and then (no wait between buffers): silence, never an allocation
                    if (i == 50) ahead.SeekTo(12000 * (window + 1));   // a seek on the audio thread: the workers move the branches
                    if (i == 70) hot.SetHot(window % 2 == 0);   // Z106: the hot set changes while it plays (any thread may say so)
                });
            }

            Assert.True(windows[^1] is null, "allocated per window: " + string.Join(", ", windows));
            Assert.True(windows.Count(x => x is not null) <= 1, "allocated per window: " + string.Join(", ", windows));
        }
        finally
        {
            ahead.RetireAll();
            Dispose(takes);
        }
    }

    [Fact]
    public void An_empty_ring_is_silence_and_an_underrun_and_the_branch_keeps_its_take_frames()
    {
        using FuseWorkers none = new(0);   // no thread fills the ring: the test is the worker, so the order is forced
        using TakeStream t1 = Take(220, 1), t2 = Take(220, 1);
        FuseChainVoice plain = new(t1, [("tone", Effect("eq", ("low", "6")), new BlockMeter())]);
        FuseBranch ring = new(new FuseChainVoice(t2, [("tone", Effect("eq", ("low", "6")), new BlockMeter())]), none, 2048);
        try
        {
            int[] want = new int[4800 * 2];
            Pulled(plain, [t1], want, 4800);
            int[] heard = new int[480 * 2];
            Array.Fill(heard, 7);
            Assert.Equal(480, ring.Read(heard, 480));
            Assert.All(heard, s => Assert.Equal(0, s));
            Assert.Equal(1, ring.Underruns);
            // the frames come now: the first 480 were heard as silence, so they are dropped and the next read is at frame 480, in line with the others
            int[] rest = new int[(4800 - 480) * 2];
            int done = 0;
            while (done < 4800 - 480)
            {
                for (int guard = 0; guard < 2000 && !ring.Voice.Ready(); guard++)
                {
                    t2.Pump();
                    Thread.Sleep(1);
                }

                while (ring.TryFill())
                {
                }

                int n = Math.Min(480, 4800 - 480 - done);
                ring.Read(rest.AsSpan(done * 2, n * 2), n);
                done += n;
            }

            Assert.Equal(1, ring.Underruns);
            AssertSame(want.AsSpan(480 * 2), rest);
        }
        finally
        {
            ring.RetireAll();
            plain.RetireAll();
        }
    }

    [Fact]
    public void A_read_of_an_empty_ring_never_waits_for_a_worker()
    {
        // the shortest of a few: on a busy machine this thread can lose its turn in the middle of one read (#2570)
        using FuseWorkers none = new(0);
        double shortest = double.MaxValue;
        for (int i = 0; i < 10; i++)
        {
            FuseBranch ring = new(new FuseChainVoice(new NeverReady(), []), none, 2048);
            int[] heard = new int[480 * 2];
            Stopwatch clock = Stopwatch.StartNew();
            Assert.Equal(480, ring.Read(heard, 480));
            shortest = Math.Min(shortest, clock.Elapsed.TotalMilliseconds);
            ring.RetireAll();
        }

        Assert.True(shortest < 50, $"the shortest read took {shortest:0.0} ms");
    }

    [Fact]
    public void A_seek_asked_after_the_ring_was_filled_never_plays_the_old_place()
    {
        using FuseWorkers none = new(0);
        using TakeStream t1 = Take(330, 1), t2 = Take(330, 1);
        FuseChainVoice plain = new(t1, [("tone", Effect("eq", ("high", "-9")), new BlockMeter())]);
        FuseBranch ring = new(new FuseChainVoice(t2, [("tone", Effect("eq", ("high", "-9")), new BlockMeter())]), none, 4096);
        try
        {
            Fill(ring, t2);   // the writer first: the whole ring holds the old place
            Assert.True(ring.FillShare > 0.8);
            plain.SeekTo(24000);
            ring.SeekTo(24000);
            int[] heard = new int[480 * 2];
            ring.Read(heard, 480);
            Assert.All(heard, s => Assert.Equal(0, s));   // the seek is on its way: silence, not the old frames
            Assert.Equal(0, ring.Underruns);   // and not a miss
            int[] want = new int[2400 * 2];
            Pulled(plain, [t1], want, 2400);
            Fill(ring, t2);
            int[] got = new int[2400 * 2];
            ring.Read(got, 2400);
            Assert.Equal(24000 + 2400, ring.NextFrame());
            AssertSame(want, got);
        }
        finally
        {
            ring.RetireAll();
            plain.RetireAll();
        }
    }

    [Fact]
    public void The_worker_of_a_branch_feeds_its_own_takes_and_the_samples_stay_the_same()
    {
        // Z104: the takes under a ring are read ahead by that ring's writer, not by the one feeder thread; the samples are those of the tree on one thread
        using FuseWorkers none = new(0);   // no thread: the test's FillAhead is the writer, so nobody else can have read the takes ahead
        (FuseChainVoice plain, List<TakeStream> a) = Tree(null);
        (FuseChainVoice ahead, List<TakeStream> b) = Tree(none);
        try
        {
            IReadOnlyList<FuseBranch> rings = ahead.Branches();
            List<TakeStream> fed = [.. rings.SelectMany(r => r.Voice.OwnTakes())];
            Assert.Equal(fed.Count, fed.Distinct().Count());   // each take has one writer
            Assert.Equal(b.Count - 1, fed.Count);   // every take but the bare one the top mix pulls itself
            Assert.All(fed, t => Assert.True(t.FedByBranch));
            Assert.Single(b, t => !t.FedByBranch);
            Assert.All(rings, r => Assert.Equal(r.Voice.OwnTakes().Count, r.Takes));
            Assert.Contains(rings, r => r.Takes == 0);   // the nested sum: its two inputs have rings of their own
            int[] want = Play(plain, a, null, Rate);
            int[] got = PlayFedByRings(ahead, b, Rate);
            Assert.Contains(want, s => s != 0);
            AssertSame(want, got);
            Assert.All(rings, r => Assert.Equal(0, r.Underruns));
        }
        finally
        {
            plain.RetireAll();
            ahead.RetireAll();
            Dispose(a, b);
        }
    }

    [Fact]
    public void A_pull_that_gives_fewer_frames_than_asked_keeps_the_branch_in_time()
    {
        // Z104: a take read ahead less far than the run (a chain with a look-ahead needs more than one chunk after a seek) gave fewer frames; the ring
        // padded them with silence and the branch stayed that many frames behind the others for good (the stutter, then parts out of time)
        using FuseWorkers none = new(0);
        Ramp whole = new(), shortOnce = new() { ShortAt = 3 };
        FuseChainVoice plain = new(whole, [("level", Effect("volume", ("gain", "-3")), new BlockMeter())]);
        FuseBranch ring = new(new FuseChainVoice(shortOnce, [("level", Effect("volume", ("gain", "-3")), new BlockMeter())]), none, 4096);
        int[] want = new int[5760 * 2], got = new int[5760 * 2];
        for (int at = 0; at < 5760; at += 480) plain.Pull(want.AsSpan(at * 2, 480 * 2), 480);
        bool waiting = FuseWorkers.BeginWait();   // the test is the worker: the reader fills the ring itself
        try
        {
            for (int at = 0; at < 5760; at += 480) ring.Read(got.AsSpan(at * 2, 480 * 2), 480);
        }
        finally
        {
            FuseWorkers.EndWait(waiting);
        }

        Assert.True(shortOnce.Shorted, "the third pull gave half its frames, the fourth none");
        Assert.True(ring.ShortPulls >= 1);
        AssertSame(want, got);
        Assert.Equal(0, ring.Underruns);
    }

    [Fact]
    public void A_branch_that_fell_far_behind_and_fills_only_at_real_time_moves_to_the_reader_and_is_heard_again()
    {
        // Forever Electric under load (2026-12-17): the music bus fell behind and then filled at real time, so every chunk paid the debt and the bus
        // stayed silent for good; past the ring's depth twice over, the branch stutters: it moves a ring ahead of the reader and is heard in time again
        using FuseWorkers none = new(0);   // the test is the worker
        Ramp ramp = new();
        FuseBranch ring = new(new FuseChainVoice(ramp, [("level", Effect("volume", ("gain", "0")), new BlockMeter())]), none, 4096);
        int[] heard = new int[512 * 2];
        long readerAt = 0;

        // it is heard in time for a while
        for (int i = 0; i < 8; i++)
        {
            ring.TryFill();
            ring.Read(heard, 512);
            readerAt += 512;
        }

        // the worker stalls for a second: the reader hears silence
        for (int i = 0; i < 90; i++)
        {
            ring.Read(heard, 512);
            readerAt += 512;
        }

        // then it fills one chunk per read, real time: it never gets ahead of the reader by itself
        bool inTime = false;
        for (int i = 0; i < 200; i++)
        {
            ring.TryFill();
            ring.Read(heard, 512);
            inTime = Ramped(heard, readerAt);
            readerAt += 512;
        }

        Assert.True(inTime, "the last read is the branch at the reader's frame");
        Assert.True(ring.Resyncs >= 1);
    }

    [Fact]
    public void A_ring_made_slow_on_purpose_costs_what_it_is_told()
    {
        // the debug switch that plays a slow PC (owner, 2026-12-17): the ring of that block costs 0.8 s per second of audio, the others what they cost
        using FuseWorkers none = new(0);
        FuseBranch slow = new(new FuseChainVoice(new Ramp(), [("zz slowed", Effect("volume", ("gain", "0")), new BlockMeter())]), none, 4096);
        FuseBranch other = new(new FuseChainVoice(new Ramp(), [("zz quick", Effect("volume", ("gain", "0")), new BlockMeter())]), none, 4096);
        FuseBranch.SlowOnPurpose = ("zz slowed", 0.8);
        try
        {
            slow.TryFill();
            other.TryFill();
        }
        finally
        {
            FuseBranch.SlowOnPurpose = null;
        }

        Assert.Equal("zz slowed", slow.Block);
        Assert.InRange(slow.CostPerSecond, 0.79, 5);
        Assert.True(other.CostPerSecond < 0.5, $"{other.CostPerSecond}");
    }

    [Fact]
    public void The_frames_a_ring_holds_never_read_below_0_while_it_is_written_and_read_at_once()
    {
        // a worker reads HeldFrames of other rings while their writer and reader move on: with written read before read, a reader that took frames
        // between the two made it negative (Debug > Live rings showed -163 %, 2026-12-17); the seam moves the ring between the two reads
        using FuseWorkers none = new(0);
        FuseBranch ring = new(new FuseChainVoice(new Ramp(), [("level", Effect("volume", ("gain", "0")), new BlockMeter())]), none, 4096);
        int[] heard = new int[512 * 2];
        ring.TryFill();
        ring.BetweenHeldReads = () =>
        {
            ring.BetweenHeldReads = null;   // Read asks for the fill itself
            ring.TryFill();
            ring.TryFill();
            ring.Read(heard, 512);
            ring.Read(heard, 512);
            ring.Read(heard, 512);
        };

        Assert.True(ring.HeldFrames >= 0);
    }

    [Fact]
    public void Empty_rings_whose_takes_are_not_ready_do_not_keep_the_worker_from_a_ring_that_can_fill()
    {
        // Forever Electric under load (2026-12-17): every worker took the emptiest ring and the first of equals; rings that could not fill yet (their
        // takes not read) stayed empty and first, so a ring later in the list that could fill waited behind them
        using FuseWorkers pool = new(1, interactive: false);
        FuseBranch[] waiting = [.. Enumerable.Range(0, 4).Select(_ => new FuseBranch(new FuseChainVoice(new NeverReady(), []), pool, 4096))];
        FuseBranch ready = new(new FuseChainVoice(new Ramp(), []), pool, 4096);
        try
        {
            Assert.True(SpinWait.SpinUntil(() => ready.HeldFrames > 0, 3000), "the ring that can fill is filled");
        }
        finally
        {
            ready.RetireAll();
            foreach (FuseBranch w in waiting) w.RetireAll();
        }
    }

    // an input whose take is never read ahead: its chain is never ready
    private sealed class NeverReady : IFuseInput
    {
        public int Channels => 2;

        public TakeStream? FirstTake => null;

        public int SampleRate => Rate;

        public int Contiguous() => 0;

        public long NextFrame() => 0;

        public int Pull(Span<int> into, int frames) => 0;

        public void ReadyNow()
        {
        }

        public void RetireAll()
        {
        }

        public void SeekTo(long to)
        {
        }
    }

    [Fact]
    public void A_ring_that_holds_a_hot_block_is_the_short_interactive_one_and_plays_the_same_samples()
    {
        // Z106: the branch of the block being edited is heard after a short ring, so the edit is heard soon; the others keep their deep rings
        using FuseWorkers pool = new(2);
        (FuseChainVoice plain, List<TakeStream> a) = Tree(null);
        (FuseChainVoice ahead, List<TakeStream> b) = Tree(pool);
        try
        {
            IReadOnlyList<FuseBranch> rings = ahead.Branches();
            int deep = ahead.AheadFrames;
            Assert.Equal(2, FuseBranch.MarkHot(rings, ["hall"]));   // the nested sum's input with the reverb, and the ring of the sum around it
            int shortRing = Rate * FuseBranch.InteractiveMs / 1000;
            foreach (FuseBranch r in rings)
            {
                bool holds = r.Blocks.Contains("hall");
                Assert.Equal(holds, r.Interactive);
                Assert.Equal(holds ? shortRing : Rate * FuseBranch.BackgroundMs / 1000, r.CapacityFrames);
            }

            Assert.Equal(deep, ahead.AheadFrames);   // the keyed branch still has its two deep rings
            Assert.True(ahead.Prime(0));   // as the host does: the seek drops what the deep rings held
            Assert.All(rings.Where(r => r.Hot), r => Assert.InRange(r.HeldFrames, 1, shortRing));   // never deeper than the short ring
            AssertSame(Play(plain, a, null, Rate), Play(ahead, b, ahead, Rate));
            Assert.Equal(0, FuseBranch.MarkHot(rings, null));   // the hot set is gone: deep again
            Assert.All(rings, r => Assert.False(r.Interactive));
        }
        finally
        {
            plain.RetireAll();
            ahead.RetireAll();
            Dispose(a, b);
        }
    }

    [Fact]
    public void The_blocks_of_a_ring_that_is_filling_say_render_until_it_is_full()
    {
        // Z106: the short delay after Play, a seek or an edit is shown as RENDER for the blocks whose rings fill, and goes when they are full
        using FuseWorkers none = new(0);
        (FuseChainVoice ahead, List<TakeStream> b) = Tree(none);
        try
        {
            IReadOnlyList<FuseBranch> rings = ahead.Branches();
            Dictionary<string, FuseKind> states = new() { ["hall"] = FuseKind.Realtime, ["tone"] = FuseKind.Approximation, ["loud"] = FuseKind.Realtime };
            Dictionary<string, FuseKind> filling = FuseChainHost.FillingStates(states, rings);
            Assert.Equal(FuseKind.Rendering, filling["hall"]);
            Assert.Equal(FuseKind.Rendering, filling["tone"]);
            Assert.Equal(FuseKind.Realtime, filling["loud"]);   // on the top chain, pulled by the audio thread itself: no ring to fill
            Assert.True(ahead.FillAhead(5000));
            Assert.All(rings, r => Assert.False(r.Filling));
            Assert.Equal(states, FuseChainHost.FillingStates(states, rings));
            ahead.SeekTo(20000);   // a seek empties them again
            Assert.Equal(FuseKind.Rendering, FuseChainHost.FillingStates(states, rings)["hall"]);
        }
        finally
        {
            ahead.RetireAll();
            Dispose(b);
        }
    }

    [Fact]
    public void A_precise_wait_ends_on_time_and_on_the_signal()
    {
        // Z105: a worker sleeps between turns instead of spinning, and a high-resolution timer wakes it on time (a timed WaitOne lasts a timer tick)
        using AutoResetEvent signal = new(false);
        using PreciseWait pause = new(signal);
        // Windows 10 1803 or later has CREATE_WAITABLE_TIMER_HIGH_RESOLUTION; a machine where it is coarser than a plain timed wait uses that (#2644).
        // Held to the plain wait of the program itself, both measured in turn: what the machine has to do meanwhile is then in both (#2570). One round can still
        // have bad luck, a wait that is really too long is so in every round.
        using AutoResetEvent never = new(false);
        List<string> rounds = [];
        bool onTime = false;
        for (int round = 0; round < 10 && !onTime; round++)
        {
            double took = double.MaxValue, plain = double.MaxValue;
            for (int i = 0; i < 20; i++)
            {
                Stopwatch clock = Stopwatch.StartNew();
                Assert.False(pause.Wait(300));
                took = Math.Min(took, clock.Elapsed.TotalMilliseconds);
                clock.Restart();
                Assert.False(never.WaitOne(1));
                plain = Math.Min(plain, clock.Elapsed.TotalMilliseconds);
            }

            Assert.True(took >= 0.25, $"it sleeps: {took:0.00} ms");
            rounds.Add($"{took:0.00} beside {plain:0.00}");
            onTime = took < Math.Max(0.9, plain) * 1.5;
        }

        Assert.True(onTime, "300 microseconds take longer than a plain wait of 1 ms, in ms: " + string.Join(", ", rounds));
        signal.Set();
        Assert.True(pause.Wait(60_000_000), "the signal ends the wait, not the time");
    }

    [Fact]
    public void A_precise_wait_keeps_the_timer_only_when_it_is_not_slower_than_a_plain_wait()
    {
        // #2644: on the test VM the high-resolution timer took 2.2 to 4.3 ms for 300 us, a plain 1 ms wait 1.1 ms
        Assert.False(PreciseWait.PickTimer([2.16, 4.0, 3.1], [1.12, 1.95, 1.3]));
        Assert.True(PreciseWait.PickTimer([0.31, 0.5], [1.0, 15.6]));
        Assert.True(PreciseWait.PickTimer([1.0], [1.0]));   // a tie keeps the timer
        Assert.True(PreciseWait.PickTimer([], [1.0]));
    }

    // as Play, but the takes under the rings are never pumped here: only the rings' writer (FillAhead, this thread) reads them ahead
    private static int[] PlayFedByRings(FuseChainVoice top, List<TakeStream> takes, int frames)
    {
        int[] all = new int[frames * 2];
        int done = 0;
        while (done < frames)
        {
            Assert.True(top.FillAhead(5000), "the rings filled");
            for (int guard = 0; guard < 5000 && !top.Ready(); guard++)
            {
                foreach (TakeStream t in takes.Where(t => !t.FedByBranch)) t.Pump();
                Thread.Sleep(1);
            }

            int n = Math.Min(480, frames - done);
            Assert.Equal(n, top.Pull(all.AsSpan(done * 2, n * 2), n));
            done += n;
        }

        return all;
    }

    // an input whose samples count its frames; the pull ShortAt gives half of the frames asked for and the next one none, as a take that is not read
    // ahead far enough: the chain then gives fewer frames than its writer asked for
    private sealed class Ramp : IFuseInput
    {
        private long frame;
        private int pulls;

        public int ShortAt { get; init; }

        public bool Shorted { get; private set; }

        public int Channels => 2;

        public TakeStream? FirstTake => null;

        public int SampleRate => Rate;

        public int Contiguous() => 512 - (int)(frame % 512);

        public long NextFrame() => frame;

        public int Pull(Span<int> into, int frames)
        {
            int n = Math.Min(frames, Contiguous());
            pulls++;
            if (pulls == ShortAt)
            {
                n /= 2;   // half of the run is read ahead, then nothing more for now
                Shorted = true;
            }
            else if (ShortAt > 0 && pulls == ShortAt + 1)
            {
                n = 0;
            }

            for (int i = 0; i < n; i++)
            {
                into[2 * i] = (int)((frame + i) % 20000) - 10000;
                into[(2 * i) + 1] = 5000 - (int)((frame + i) % 10000);
            }

            frame += n;
            return n;
        }

        public void ReadyNow()
        {
        }

        public void RetireAll()
        {
        }

        public void SeekTo(long to) => frame = to;
    }

    private static void Fill(FuseBranch ring, TakeStream take)
    {
        for (int guard = 0; guard < 3000; guard++)
        {
            take.Pump();
            if (!ring.TryFill() && ring.FillShare > 0.8) return;
            if (!ring.Voice.Ready()) Thread.Sleep(1);
        }
    }

    // the tree: four inputs of a mixer (a chain, a keyed chain with a heavy key, a bare take, a nested sum of two chains), and two blocks on top
    private static (FuseChainVoice Top, List<TakeStream> Takes) Tree(FuseWorkers? pool, int warmUp = 0)
    {
        List<TakeStream> takes = [];
        TakeStream T(double hz, int seed)
        {
            TakeStream t = Take(hz, seed);
            takes.Add(t);
            return t;
        }

        static (string, IStreamingEffect, BlockMeter) S(string name, IStreamingEffect e) => (name, e, new BlockMeter());
        FuseChainVoice b1 = new(T(220, 1), [S("tone", Effect("eq", ("low", "6"), ("high", "-9"))), S("echo", Effect("delay", ("time", "130"), ("feedback", "55"), ("mix", "60")))]);
        FuseChainVoice key = new(T(55, 2), [S("keytone", Effect("eq", ("low", "9")))]);
        IStreamingEffect keyed = StreamingEffects.Create("compressor", Values(("threshold", "-24"), ("ratio", "6")), Rate, 2, keyed: true)!;
        FuseChainVoice b2 = new(
            new TakeInput(T(330, 3)), [S("duck", keyed), S("wall", Effect("limiter", ("ceiling", "-6"), ("lookahead", "4"), ("release", "60")))], 16384,
            new Dictionary<string, FuseChainVoice> { ["duck"] = key }, pool);
        FuseChainVoice b3 = new(T(440, 4), []);
        BlockNode inner = new() { Type = "bus", Name = "group" };
        inner.Parameters.Add(new Parameter("gains", "0 -6", 0));
        FuseChainVoice n1 = new(T(150, 5), [S("hall", Effect("reverb", ("size", "70"), ("decay", "80"), ("mix", "40")))]);
        FuseChainVoice n2 = new(T(600, 6), [S("thin", Effect("eq", ("high", "6")))]);
        MixSource group = new(inner, new Dictionary<string, FuseChainVoice> { ["in1"] = n1, ["in2"] = n2 }, workers: pool);
        FuseChainVoice b4 = new(group, [S("level", Effect("volume", ("gain", "-3")))]);
        BlockNode mixer = new() { Type = "mixer", Name = "mix" };
        mixer.Parameters.Add(new Parameter("gains", "0 -3 -6 -2", 0));
        mixer.Parameters.Add(new Parameter("pan", "l r c 30", 0));
        MixSource mix = new(mixer, new Dictionary<string, FuseChainVoice> { ["in1"] = b1, ["in2"] = b2, ["in3"] = b3, ["in4"] = b4 }, workers: pool);
        FuseChainVoice top = new(mix, [S("loud", Effect("volume", ("gain", "-2"))), S("cap", Effect("limiter", ("ceiling", "-3"), ("lookahead", "2"), ("release", "80")))])
        {
            WarmUpFrames = warmUp,
        };
        return (top, takes);
    }

    // a mixer of synths without blocks, as in a song with many lines
    private static FuseChainVoice Synths(int lines, FuseWorkers? pool)
    {
        Dictionary<string, FuseChainVoice> inputs = [];
        for (int i = 0; i < lines; i++)
        {
            byte[] notes = System.Text.Encoding.UTF8.GetBytes($"{{\"notes\":[{{\"bar\":1,\"beat\":0,\"beats\":2,\"pitch\":{36 + (i % 48)},\"velocity\":100}}]}}");
            IStreamingInstrument synth = StreamingInstruments.Create("synth", Values(("wave", i % 2 == 0 ? "saw" : "square"), ("gain", "-30")), notes, TwinTimings.Sixteen(1, 96000, Rate, Rate), 2)!;
            inputs["in" + (i + 1)] = new FuseChainVoice(new InstrumentInput(synth, Rate, 2), []);
        }

        BlockNode mixer = new() { Type = "mixer", Name = "mix" };
        mixer.Parameters.Add(new Parameter("inputs", lines.ToString(System.Globalization.CultureInfo.InvariantCulture), 0));
        return new FuseChainVoice(new MixSource(mixer, inputs, workers: pool), []);
    }

    // pulled as the audio thread pulls it, 480 frames at a time; the tree on one thread waits for its takes, the tree with rings for its rings, between buffers
    private static int[] Play(FuseChainVoice top, List<TakeStream> takes, FuseChainVoice? rings, int frames)
    {
        int[] all = new int[frames * 2];
        Pulled(top, takes, all, frames, rings);
        return all;
    }

    private static void Pulled(FuseChainVoice top, IReadOnlyList<TakeStream> takes, int[] into, int frames, FuseChainVoice? rings = null)
    {
        int done = 0;
        while (done < frames)
        {
            for (int guard = 0; guard < 5000 && !top.Ready(); guard++)
            {
                foreach (TakeStream t in takes) t.Pump();
                Thread.Sleep(1);
            }

            if (rings is not null) Assert.True(rings.FillAhead(5000), "the rings filled");
            int n = Math.Min(480, frames - done);
            int got = top.Pull(into.AsSpan(done * 2, n * 2), n);
            Assert.Equal(n, got);
            done += n;
        }
    }

    private static void AssertSame(ReadOnlySpan<int> want, ReadOnlySpan<int> got)
    {
        Assert.Equal(want.Length, got.Length);
        for (int i = 0; i < want.Length; i++)
        {
            if (want[i] != got[i]) Assert.Fail($"sample {i} (frame {i / 2}): {want[i]} on one thread, {got[i]} with rings");
        }
    }

    private static Func<string, string> Values(params (string Name, string Value)[] values) =>
        n => values.FirstOrDefault(v => v.Name == n).Value ?? string.Empty;

    private static IStreamingEffect Effect(string type, params (string Name, string Value)[] values) =>
        StreamingEffects.Create(type, Values(values), Rate, 2) ?? throw new InvalidOperationException(type);

    private static void Dispose(params List<TakeStream>[] lists)
    {
        foreach (List<TakeStream> l in lists)
        {
            foreach (TakeStream t in l) t.Dispose();
        }
    }

    // a second of a tone with noise under it (a compressor and a reverb have something to do), stereo, looping over its length
    private static TakeStream Take(double hz, int seed)
    {
        using MemoryStream bytes = new();
        using (WaveFileWriter writer = new(bytes, new WaveFormat(Rate, 16, 2)))
        {
            Random noise = new(seed);
            short[] pcm = new short[Rate * 2];
            for (int f = 0; f < Rate; f++)
            {
                double env = (f / 6000) % 2 == 0 ? 1 : 0.2;
                pcm[2 * f] = (short)((14000 * env * Math.Sin(2 * Math.PI * hz * f / Rate)) + noise.Next(-1500, 1500));
                pcm[(2 * f) + 1] = (short)((11000 * env * Math.Sin(2 * Math.PI * hz * 1.01 * f / Rate)) + noise.Next(-1500, 1500));
            }

            writer.WriteSamples(pcm, 0, pcm.Length);
        }

        TakeStream take = new(new WaveFileReader(new MemoryStream(bytes.ToArray())), Rate, 2, "take");
        take.SetLoop(0, take.LengthFrames);
        return take;
    }

    // whether the frames are those of the ramp from the frame on
    private static bool Ramped(int[] heard, long from)
    {
        int frames = heard.Length / 2;
        for (int i = 0; i < frames; i++)
        {
            if (heard[2 * i] != (int)((from + i) % 20000) - 10000) return false;
        }

        return true;
    }
}
