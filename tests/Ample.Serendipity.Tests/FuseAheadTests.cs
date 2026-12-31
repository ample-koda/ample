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

    // an effect has no lock between Reset and Process (IStreamingEffect.Reset): a seek asked by another thread while the worker fills is done by the worker
    [Fact]
    public void A_seek_never_resets_an_effect_while_a_worker_is_in_it()
    {
        using FuseWorkers pool = new(2);
        Watched watched = new();
        FuseBranch ring = new(new FuseChainVoice(new Ramp(), [("watched", watched, new BlockMeter())]), pool, 4096);
        try
        {
            for (int i = 1; i <= 200; i++)
            {
                (int before, int filled) = (watched.Resets, watched.Fills);
                ring.SeekTo(i * 1000L);
                Assert.True(SpinWait.SpinUntil(() => watched.Resets > before, 10_000), "the worker did not move the chain");
                // the next seek comes at once, or after the first part the worker filled: it fills on in both
                if (i % 2 == 0) Assert.True(SpinWait.SpinUntil(() => watched.Fills > filled, 10_000), "the worker did not fill");
            }

            Assert.Equal(0, watched.Overlaps);
        }
        finally
        {
            ring.RetireAll();
        }
    }

    // the thread of a worker has nobody above it: what a chain throws there ended the program (without the catch this test ends the test host)
    [Fact]
    public void A_chain_that_throws_on_a_worker_is_silent_and_told_and_the_worker_goes_on()
    {
        using FuseWorkers pool = new(1, interactive: false);
        Throws broken = new();
        FuseBranch bad = new(new FuseChainVoice(new Ramp(), [("bad one", broken, new BlockMeter())]), pool, 4096);
        try
        {
            Assert.True(SpinWait.SpinUntil(() => bad.Faulted, 10_000), "the fault was not caught");
            FuseBranch good = new(new FuseChainVoice(new Ramp(), []), pool, 4096);
            try
            {
                Assert.True(SpinWait.SpinUntil(() => good.HeldFrames > 0, 10_000), "the worker does not fill the other rings any more");
            }
            finally
            {
                good.RetireAll();
            }

            Assert.Equal(1, broken.Calls);   // it is not pulled again and again
            Assert.Equal(0, bad.HeldFrames);
            Assert.True(bad.FillUp(5000, reads: true), "nothing more comes of a chain that threw: Play does not wait for it");
            broken.Mended = true;
            bad.SeekTo(20000);
            Assert.True(SpinWait.SpinUntil(() => bad.HeldFrames > 0, 10_000), "it does not play again after a jump");
            Assert.False(bad.Faulted);
        }
        finally
        {
            bad.RetireAll();
        }
    }

    // the reader took the silence of a chain that threw for a late ring: it moved it to a later place, where it threw again, every two rings
    [Fact]
    public void A_chain_that_threw_while_it_was_heard_stays_silent_is_told_once_and_is_no_miss()
    {
        const int Ring = 4096, Read = 512;
        using FuseWorkers pool = new(1, interactive: false);
        Throws broken = new() { Good = 2 };
        List<string> told = [];
        Action<string, Exception>? before = LiveFault.Told;
        LiveFault.Told = (what, _) => { lock (told) told.Add(what); };
        FuseBranch ring = new(new FuseChainVoice(new Ramp(), [("bad one", broken, new BlockMeter())]), pool, Ring);
        try
        {
            // also that the ring knows of it: the call is counted before it throws, and what is read in between is a miss
            bool threw = SpinWait.SpinUntil(() => broken.Calls == 3 && ring.Faulted && ring.HeldFrames > 0, 10_000);
            Assert.True(threw, "the chain did not throw in its third part");
            long underruns = ring.Underruns;
            int[] sound = new int[Read * 2];
            bool heard = false;
            for (int i = 0; i < 10 * Ring / Read; i++)
            {
                Assert.Equal(Read, ring.Read(sound, Read));
                heard |= i == 0 && sound.Any(v => v != 0);
                if (i > 2) Assert.All(sound, v => Assert.Equal(0, v));
                SpinWait.SpinUntil(() => !ring.Seeking, 1000);   // where the reader moved it, the worker has done so
            }

            Assert.True(heard, "what the chain gave before it threw is heard");
            Assert.Equal(underruns, ring.Underruns);
            Assert.Equal(3, broken.Calls);
            ring.SeekTo(500);   // a jump: it is tried again, throws the same, and that is not told a second time
            Assert.True(SpinWait.SpinUntil(() => broken.Calls == 4 && ring.Faulted, 10_000), "a jump does not try it again");
            lock (told) Assert.Single(told);
        }
        finally
        {
            LiveFault.Told = before;
            ring.RetireAll();
        }
    }

    // the place of the last jump was noted only at its end: after one that threw half way, the way back found "already there"
    [Fact]
    public void After_a_jump_that_threw_a_jump_back_moves_the_chain()
    {
        Throws effect = new() { Mended = true };
        FuseChainVoice voice = new(new Ramp(), [("one", effect, new BlockMeter())]);
        voice.SeekTo(1000);
        effect.InReset = true;
        Assert.Throws<InvalidOperationException>(() => voice.SeekTo(5000));
        effect.InReset = false;
        voice.SeekTo(1000);
        Assert.Equal(1000, voice.NextFrame());
    }

    // a chain that throws while it is moved to a place never got there, and what keeps its frames whole (a page, a cut) waited for it without an end
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void A_chain_that_throws_in_a_jump_does_not_keep_the_one_beside_it_silent(bool cut)
    {
        using FuseWorkers pool = new(2);
        FuseChainVoice bad = new(new Ramp(), [("bad one", new Throws { InReset = true }, new BlockMeter())]);
        if (cut) bad = new(new CutSource(bad, skip: 0, length: 60_000, inputFrames: long.MaxValue, warm: 0, pool), []);
        FuseChainVoice good = new(new Ramp(), [("good one", new Throws { Mended = true }, new BlockMeter())]);
        BlockNode mixer = new() { Name = "m", Type = "mixer" };
        mixer.Parameters.Add(new Parameter("inputs", "2", 0));
        MixSource both = new(mixer, new Dictionary<string, FuseChainVoice>(StringComparer.Ordinal) { ["in1"] = bad, ["in2"] = good }, workers: pool);
        FuseBranch page = new(new FuseChainVoice(both, []), pool, 8192);
        try
        {
            page.KeepWhole();
            page.SeekTo(10_500);
            Assert.True(SpinWait.SpinUntil(() => !page.Seeking && page.HeldFrames >= 1024, 10_000), "the page waits for the chain that threw");
            int[] sound = new int[2 * 1024];
            Assert.Equal(1024, page.Read(sound, 1024));
            Assert.Contains(sound, v => v != 0);
        }
        finally
        {
            page.RetireAll();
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
        (Func<double>? was, Func<double>? wasNormal) = (FuseBranch.OutputMs, FuseBranch.NormalOutputMs);
        StudioAudioOutput output = StudioAudioOutput.ForTests();   // as the main window sets them: a short ring asks the output for its latency in every buffer
        FuseBranch.OutputMs = () => output.OutputLatency.TotalMilliseconds;
        FuseBranch.NormalOutputMs = () => output.LatencyMs;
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
            (FuseBranch.OutputMs, FuseBranch.NormalOutputMs) = (was, wasNormal);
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

    private sealed class Throws : IStreamingEffect
    {
        private int calls;
        private volatile bool mended;

        public string BlockType => "throws";

        public bool Exact => true;

        public int LatencyFrames => 0;

        public int Calls => Volatile.Read(ref calls);

        // how many parts go well before it throws
        public int Good { get; init; }

        public bool InReset { get; set; }

        public bool Mended
        {
            get => mended;
            set => mended = value;
        }

        public void Process(Span<int> interleaved, int frames)
        {
            if (Interlocked.Increment(ref calls) > Good && !mended && !InReset) throw new InvalidOperationException("this effect fails");
        }

        public void Reset()
        {
            if (InReset) throw new InvalidOperationException("this effect fails in a jump");
        }
    }

    // counts when one thread is in it while another comes in
    private sealed class Watched : IStreamingEffect
    {
        private int inside, fills, overlaps, resets;

        public string BlockType => "watched";

        public bool Exact => true;

        public int LatencyFrames => 0;

        public int Overlaps => Volatile.Read(ref overlaps);

        public int Resets => Volatile.Read(ref resets);

        public int Fills => Volatile.Read(ref fills);

        public void Process(Span<int> interleaved, int frames)
        {
            Enter();
            Thread.SpinWait(5000);   // long enough for the other thread to come in
            Interlocked.Decrement(ref inside);
            Interlocked.Increment(ref fills);
        }

        public void Reset()
        {
            Enter();
            Thread.SpinWait(500);
            Interlocked.Decrement(ref inside);
            Interlocked.Increment(ref resets);
        }

        private void Enter()
        {
            if (Interlocked.Increment(ref inside) > 1) Interlocked.Increment(ref overlaps);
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
            int shortRing = Rate * FuseBranch.ShortMs / 1000;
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

    // Pins: a short ring was 30 ms with every output, and the safe one can ask for its whole 40 ms at once when its thread wakes late
    [Theory]
    [InlineData(null, 30)]
    [InlineData(double.NaN, 30)]
    [InlineData(6.0, 30)]   // the small buffers of live playing: the delay of a knob stays
    [InlineData(40.0, 50)]
    [InlineData(39.2, 50)]
    [InlineData(9000.0, 510)]
    public void A_short_ring_holds_what_the_output_can_ask_at_once(double? outputMs, int ringMs)
    {
        Func<double>? was = FuseBranch.OutputMs;
        FuseBranch.OutputMs = outputMs is { } ms ? () => ms : null;
        try
        {
            using FuseWorkers none = new(0);
            Assert.Equal(ringMs, FuseBranch.ShortMs);
            FuseBranch live = new(new FuseChainVoice(new Ramp(), []), none, Rate * FuseBranch.ShortMs / 1000, interactive: true);
            Assert.Equal(Rate * ringMs / 1000, live.CapacityFrames);
            if (outputMs is 40.0)
            {
                while (live.Wants()) live.TryFill();
                int asked = Rate * 40 / 1000;
                live.ReadInTime(new int[2 * asked], asked);
                Assert.Equal(0, live.Underruns);
            }

            live.RetireAll();
        }
        finally
        {
            FuseBranch.OutputMs = was;
        }
    }

    // Pins: an output with small buffers that misses goes back to the normal one while the song plays, and the rings of the tree stayed at 30 ms until the next one.
    // Both kinds: a ring that is always short (a live instrument) and one that a knob made short
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void A_short_ring_follows_an_output_that_goes_back_to_its_normal_latency(bool instrument)
    {
        (Func<double>? was, Func<double>? wasNormal) = (FuseBranch.OutputMs, FuseBranch.NormalOutputMs);
        double now = 6;
        FuseBranch.OutputMs = () => now;
        FuseBranch.NormalOutputMs = () => 40;
        try
        {
            using FuseWorkers none = new(0);
            IStreamingEffect level = Effect("volume", ("gain", "0"));
            IFuseInput input = instrument ? new InstrumentInput(new Tone(), Rate, 2) : new Ramp();
            FuseBranch ring = FuseBranch.For(new FuseChainVoice(input, [("level", level, new BlockMeter())]), none)!;
            if (!instrument) Assert.Equal(1, FuseBranch.MarkHot([ring], ["level"]));
            Assert.Equal((true, Rate * 30 / 1000), (ring.Interactive, ring.CapacityFrames));
            while (ring.Wants()) ring.TryFill();
            now = 40;
            Assert.Equal(Rate * 50 / 1000, ring.CapacityFrames);
            while (ring.Wants()) ring.TryFill();
            int asked = Rate * 40 / 1000;
            ring.ReadInTime(new int[2 * asked], asked);
            Assert.Equal(0, ring.Underruns);
            now = 6;   // and back: it holds less again
            Assert.Equal(Rate * 30 / 1000, ring.CapacityFrames);
            ring.RetireAll();
        }
        finally
        {
            (FuseBranch.OutputMs, FuseBranch.NormalOutputMs) = (was, wasNormal);
        }
    }

    // an instrument that came in late has a long ring until its knob is turned: what is in the ring is played, and nothing is missing at the change
    [Fact]
    public void A_long_ring_that_becomes_short_while_it_plays_misses_nothing()
    {
        using FuseWorkers none = new(0);
        FuseBranch Ring() => FuseBranch.For(new FuseChainVoice(new Ramp(), [("level", Effect("volume", ("gain", "0")), new BlockMeter())]), none)!;
        FuseBranch turned = Ring(), left = Ring();
        const int Buffer = 441;
        for (int buffer = 0; buffer < 100; buffer++)
        {
            while (turned.Wants()) turned.TryFill();
            while (left.Wants()) left.TryFill();
            if (buffer == 10)
            {
                Assert.True(turned.HeldFrames > Rate / 10, "the ring is not long: this row proves nothing");
                Assert.Equal(1, FuseBranch.MarkHot([turned], ["level"]));
            }

            int[] got = new int[2 * Buffer], want = new int[2 * Buffer];
            turned.ReadInTime(got, Buffer);
            left.ReadInTime(want, Buffer);
            Assert.Equal(want, got);
        }

        Assert.True(turned.HeldFrames <= turned.CapacityFrames && turned.CapacityFrames < left.CapacityFrames, "the ring did not become short");
        Assert.Equal((0L, 0L), (turned.Underruns, left.Underruns));
        turned.RetireAll();
        left.RetireAll();
    }

    // the small pieces of a short ring give effects that work in blocks of their own the same samples: a convolution (blocks of 4096) and a limiter that looks ahead
    [Fact]
    public void A_short_ring_of_a_convolution_and_a_limiter_plays_the_samples_of_a_direct_pull()
    {
        static FuseChainVoice Chain()
        {
            double[] response = [.. Enumerable.Range(0, 2000).Select(i => Math.Cos(i * i) * Math.Exp(-6.0 * i / 2000) / 12)];
            Ample.Audio.Engine.ConvolutionImpulse impulse = Ample.Audio.Engine.ConvolutionImpulse.Of(response, 0.4, 1, 0, Ample.Audio.Engine.SampleMath.Legacy);
            return new FuseChainVoice(
                new Ramp(),
                [
                    ("room", StreamingEffects.Convolution(_ => string.Empty, impulse, 2)!, new BlockMeter()),
                    ("wall", Effect("limiter", ("ceiling", "-12"), ("lookahead", "4"), ("release", "60")), new BlockMeter()),
                ]);
        }

        using FuseWorkers none = new(0);
        const int Buffer = 441;
        FuseChainVoice direct = Chain();
        FuseBranch ring = new(Chain(), none, Rate * FuseBranch.InteractiveMs / 1000, interactive: true);
        int[] want = new int[2 * Buffer], got = new int[2 * Buffer];
        bool sound = false;
        for (int buffer = 0; buffer < 150; buffer++)
        {
            Array.Clear(want);
            for (int done = 0; done < Buffer;)
            {
                int n = direct.Pull(want.AsSpan(2 * done), Buffer - done);
                Assert.True(n > 0);
                done += n;
            }

            while (ring.Wants()) ring.TryFill();
            ring.ReadInTime(got, Buffer);
            Assert.True(want.AsSpan().SequenceEqual(got), $"buffer {buffer} differs");
            sound |= want.Any(v => v != 0);
        }

        Assert.True(sound);
        Assert.Equal(0, ring.Underruns);
        ring.RetireAll();
        direct.RetireAll();
    }

    private sealed class Tone : IStreamingInstrument
    {
        public string BlockType => "synth";

        public int Channels => 2;

        public long LengthFrames => 100L * Rate;

        public long Position { get; private set; }

        public void Render(Span<int> interleaved, int frames, int channels)
        {
            interleaved[..(frames * channels)].Fill(500);
            Position += frames;
        }

        public void Restart() => Position = 0;

        public bool NoteOn(int pitch, int velocity) => false;

        public void NoteOff(int pitch)
        {
        }
    }

    // Pins: a short ring waited until a whole chunk of 512 frames was free, so it could stand at 812 of its 1323 frames for good
    // No pool: this thread does what a worker does, only when the ring asks for it
    [Fact]
    public void A_short_ring_is_filled_up_before_each_buffer_and_plays_the_same_samples()
    {
        using FuseWorkers none = new(0);
        FuseBranch ring = new(new FuseChainVoice(new Ramp(), []), none, Rate * FuseBranch.InteractiveMs / 1000, interactive: true);
        const int Buffer = 441;
        int[] got = new int[2 * Buffer];
        long frame = 0;
        for (int buffer = 0; buffer < 200; buffer++)
        {
            for (int piece = 0; piece < 50 && ring.Wants(); piece++) ring.TryFill();
            Assert.True(ring.HeldFrames > ring.CapacityFrames - FuseBranch.ShortPiece, $"{ring.HeldFrames} of {ring.CapacityFrames} frames before buffer {buffer}");
            ring.ReadInTime(got, Buffer);
            for (int f = 0; f < Buffer; f++, frame++) Assert.Equal((int)(frame % 20000) - 10000, got[2 * f]);
        }

        Assert.Equal(0, ring.Underruns);
        ring.RetireAll();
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
