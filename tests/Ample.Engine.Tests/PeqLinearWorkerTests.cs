using Ample.Audio.Streaming;
using Ample.Language;

namespace Ample.Core.Tests;

/// <summary>
/// The worker of the live linear phase with bands that move (StreamingPeqLinear.cs): the sound never waits for it, a filter that fails holds nothing, a
/// turn of a knob gives the same sound whenever the worker gets to its filters, and a short loop plays the filters of its place. The worker is held or
/// made to fail through <see cref="IWorkerSeam"/>, never with a sleep; a wait has a limit only so that a fault ends the test instead of hanging it.
/// </summary>
[Trait("Speed", "Slow")]
public sealed class PeqLinearWorkerTests
{
    private const int Rate = LiveTwinRig.Rate, Bar = 14700, Frames = 3 * Bar, Buffer = 512;

    // the last bits of a float near full scale
    private const double Bits = 2.5e-7;

    private const string Phase = "  phase { mode linear  quality low  follow-curves on }\n";

    private const string Moves = "  band 1 { type peak  hz auto(1:300, 4:5000)  gain auto(1:-9, 2:9, 4:-3)  q 1.5 }\n";

    private const string Listens = "  band 1 { type peak  hz 700 Hz  gain -12 dB  q 1  dynamic above  threshold -30 dB  ratio 4  attack 2 ms  release 10 ms }\n";

    private static readonly TimeSpan Limit = TimeSpan.FromSeconds(20);

    private static readonly LiveTwinRig.Place Place = new(4, true, Bar, 3);

    private static readonly LiveTwinRig.Sound Tone = Make();

    private enum Order
    {
        Prompt,
        Held,
        Resumed,
    }

    [Fact]
    public async Task A_worker_that_stands_still_does_not_hold_the_sound()
    {
        (float[] Left, float[] Right) usual = Whole(Twin(Moves).Twin);
        (IStreamingEffect twin, IWorkerSeam seam) = Twin(Moves);
        Gate gate = new();
        seam.BeforeWork((point, worker) =>
        {
            if (worker && point >= 0) gate.Hold();
        });
        (float[] Left, float[] Right) heard = Empty(twin);
        try
        {
            LiveTwinRig.Play(twin, true, Tone, 0, Buffer, [Buffer], heard.Left, heard.Right);
            await gate.Reached.WaitAsync(Limit);
            // the worker holds one filter from here on; more than the 24 filters that are kept go by
            await Within(
                Task.Run(() => LiveTwinRig.Play(twin, true, Tone, Buffer, Frames, [Buffer], heard.Left, heard.Right)),
                "the sound waits for a worker that stands still");
            Assert.False(gate.IsOpen);
            Same("with a worker that stands still", usual, heard);
            Assert.True(((IOffThreadEffect)twin).InlineBlocks > 0);
        }
        finally
        {
            gate.Open();
        }
    }

    [Fact]
    public async Task A_seek_does_not_wait_for_a_worker_that_stands_still()
    {
        (float[] Left, float[] Right) usual = Whole(Twin(Moves).Twin);
        (IStreamingEffect twin, IWorkerSeam seam) = Twin(Moves);
        Gate gate = new();
        seam.BeforeWork((point, worker) =>
        {
            if (worker && point >= 0) gate.Hold();
        });
        try
        {
            float[] start = new float[2 * Buffer];
            ((IFloatStreamingEffect)twin).ProcessFloat(start, Buffer, 0);
            await gate.Reached.WaitAsync(Limit);
            await Within(Task.Run(twin.Reset), "a seek waits for a worker that stands still");
            Same("after a seek with a worker that stands still", usual, await Within(Task.Run(() => Whole(twin)), "the sound after the seek waits"));

            // the worker goes on and ends the filter that the seek left behind: the next seek starts clean again
            gate.Open();
            Idle(seam);
            twin.Reset();
            Same("after the worker went on", usual, Whole(twin));
        }
        finally
        {
            gate.Open();
        }
    }

    [Fact]
    public async Task A_worker_that_fails_takes_nothing_down_and_the_sound_is_the_same()
    {
        (float[] Left, float[] Right) usual = Whole(Twin(Moves).Twin);
        (IStreamingEffect twin, IWorkerSeam seam) = Twin(Moves);
        TaskCompletionSource failed = new(TaskCreationOptions.RunContinuationsAsynchronously);
        seam.BeforeWork((point, worker) =>
        {
            if (!worker || point < 0) return;
            failed.TrySetResult();
            throw new InvalidOperationException("a filter that fails on the worker (test)");
        });
        (float[] Left, float[] Right) heard = Empty(twin);
        LiveTwinRig.Play(twin, true, Tone, 0, Buffer, [Buffer], heard.Left, heard.Right);
        await failed.Task.WaitAsync(Limit);
        await Within(
            Task.Run(() => LiveTwinRig.Play(twin, true, Tone, Buffer, Frames, [Buffer], heard.Left, heard.Right)),
            "the sound waits for a filter the worker failed on");
        Same("with a worker that fails", usual, heard);
        Idle(seam);
    }

    [Fact]
    public async Task A_filter_that_fails_on_the_audio_thread_holds_nothing_after_a_seek()
    {
        (float[] Left, float[] Right) usual = Whole(Twin(Moves).Twin);
        (IStreamingEffect twin, IWorkerSeam seam) = Twin(Moves);
        Gate gate = new();
        int fails = 1;
        seam.BeforeWork((point, worker) =>
        {
            if (point < 0) gate.Hold();   // the worker makes nothing: every filter is made by the thread that plays
            else if (!worker && Volatile.Read(ref fails) == 1) throw new InvalidOperationException("a filter that fails where it plays (test)");
        });
        try
        {
            Assert.Throws<InvalidOperationException>(() => Whole(twin));
            Volatile.Write(ref fails, 0);
            await Within(Task.Run(twin.Reset), "a seek waits for a filter that failed on the audio thread");
            Same("after a filter that failed", usual, await Within(Task.Run(() => Whole(twin)), "the sound after the failure waits"));
        }
        finally
        {
            gate.Open();
        }
    }

    [Theory]
    [InlineData(Moves, "2:9", "2:-9")]
    [InlineData(Listens, "gain -12 dB", "gain -3 dB")]
    public void A_turn_gives_the_same_sound_whenever_the_worker_gets_to_its_filters(string band, string was, string will)
    {
        (float[] Left, float[] Right) prompt = Turned(band, was, will, Order.Prompt);
        (float[] Left, float[] Right) usual = Whole(Twin(band).Twin);
        Assert.NotEqual(usual.Left.Select(BitConverter.SingleToInt32Bits), prompt.Left.Select(BitConverter.SingleToInt32Bits));   // the turn is heard
        Same("with a worker that never ran", prompt, Turned(band, was, will, Order.Held));
        Same("with a worker that stood still over the turn", prompt, Turned(band, was, will, Order.Resumed));
    }

    [Fact]
    public void A_short_loop_of_a_band_on_a_curve_sounds_as_the_same_place_played_through()
    {
        // a sound that repeats every 64 frames, and a loop of those 64 frames inside one step of the filter grid (256 frames) where the gain moves:
        // what goes in is the same when the place is played through, so what comes out is too
        const int Lap = 64, From = (20 * 256) + Lap, Laps = 120;
        const string Shelf = "  band 1 { type highshelf  hz 500 Hz  gain auto(1:-12, 2:12)  q 0.7 }\n";
        float[] left = new float[Frames], right = new float[Frames];
        for (int i = 0; i < Frames; i++)
        {
            double t = 2 * Math.PI * i / Lap;
            left[i] = (float)((0.3 * Math.Sin(t)) + (0.2 * Math.Sin((3 * t) + 1)));   // sample-math-ok: test input only
            right[i] = (float)((0.3 * Math.Sin(2 * t)) + (0.2 * Math.Sin((5 * t) + 2)));   // sample-math-ok: test input only
        }

        LiveTwinRig.Sound sound = new(left, right);
        IStreamingEffect through = Twin(Shelf, sound).Twin, loop = Twin(Shelf, sound).Twin;
        int late = through.LatencyFrames;
        Assert.Equal(0, late % Lap);   // the answer of a lap comes out at the same place of a later lap
        (float[] Left, float[] Right) played = Empty(through), looped = Empty(loop);
        LiveTwinRig.Play(through, true, sound, 0, From + Lap + late + Buffer, [Buffer], played.Left, played.Right);
        for (int k = 0; k < Laps; k++) LiveTwinRig.Play(loop, true, sound, From, From + Lap, [Lap], looped.Left, looped.Right);

        double worst = 0, moved = 0;
        for (int i = From; i < From + Lap; i++)
        {
            worst = Math.Max(worst, Math.Max(Math.Abs(played.Left[i + late] - looped.Left[i]), Math.Abs(played.Right[i + late] - looped.Right[i])));
            moved = Math.Max(moved, Math.Abs(played.Left[i + late] - played.Left[i + late + 512]));
        }

        Assert.True(moved > 0.01, $"the filter does not move here: {moved:0.0E+0}");   // else any filter of the neighbourhood would pass
        Assert.True(worst <= 1e-5, $"the loop is not the sound of its place: largest distance {worst:0.0E+0}");
    }

    [Theory]
    [InlineData(Moves)]
    [InlineData(Listens)]
    public async Task After_short_loops_and_seeks_the_sound_is_the_build_again(string band)
    {
        BlockNode block = Block(band);
        IStreamingEffect twin = Twin(band).Twin;
        Assert.True(twin.Exact);
        (float[] Left, float[] Right) built = await LiveTwinRig.BuildAsync(block, Place, Tone);
        EffectSections sections = new(block.Sections, EngineRig.Spec.Templates["peq"].Sections);
        int late = twin.LatencyFrames, memory = StreamingEffects.MemoryOf("peq", LiveTwinRig.Reader(block, 4), Rate, sections);
        (float[] Left, float[] Right) heard = Empty(twin);
        // laps shorter than a partition (more of them than filters are kept), then seeks, with no reset in between
        for (int k = 0; k < 200; k++) LiveTwinRig.Play(twin, true, Tone, 5000, 5100, [100], heard.Left, heard.Right);
        foreach (long seek in new long[] { 30000, 200, 17000, 9000, 25000, 17001 }) LiveTwinRig.Play(twin, true, Tone, seek, seek + 300, [300], heard.Left, heard.Right);
        const long To = Bar + 777;
        LiveTwinRig.Play(twin, true, Tone, To - memory, Frames, [Buffer], heard.Left, heard.Right);
        double worst = LiveTwinRig.Worst((built.Left[..^late], built.Right[..^late]), heard.Left, heard.Right, To, late);
        Assert.True(worst <= Bits, $"largest distance to the build {worst:0.0E+0} from frame {To} on, after {memory} frames of the place");
    }

    // Live that does not wait (the project setting liveNotReady at dry or inexact): with the worker held still no filter is made on the thread that plays,
    // the filter that was heard last goes on and it is counted; with the worker back the curve is at its place again, in the bits of the sound that waits.
    [Theory]
    [InlineData("medium", LiveNotReady.Dry)]
    [InlineData("medium", LiveNotReady.Inexact)]
    [InlineData("high", LiveNotReady.Dry)]
    [InlineData("high", LiveNotReady.Inexact)]
    public async Task Live_that_does_not_wait_makes_no_filter_where_it_plays_and_is_back_when_the_worker_is(string quality, string choice)
    {
        int taps = quality == "high" ? 32768 : 8192;
        BlockNode block = Parser.Parse(
            $"composition \"x\" {{ ample 4  tempo 240  master-seed 7 }}\n\npeq b {{\n{Phase.Replace("quality low", "quality " + quality, StringComparison.Ordinal)}{Moves}}}\n",
            EngineRig.Spec).Blocks.Single(b => b.Name == "b");
        IStreamingEffect Fresh() => LiveTwinRig.Twin(block, Place, Tone) ?? throw new InvalidOperationException("no live form");
        (float[] Left, float[] Right) usual = Whole(Fresh());   // nothing said: it waits, the exact sound
        IStreamingEffect twin = Fresh();
        IWorkerSeam seam = (IWorkerSeam)twin;
        IOffThreadEffect counts = (IOffThreadEffect)twin;
        seam.WhenNotReady(choice);
        Gate gate = new();
        int held = 0, here = 0;
        seam.BeforeWork((point, worker) =>
        {
            if (!worker) Interlocked.Increment(ref here);
            else if (point >= 0 && Volatile.Read(ref held) == 1) gate.Hold();
        });
        (float[] Left, float[] Right) heard = Empty(twin);
        // held for longer than the filters that were ready ahead: half a filter and two grid points
        int stops = 8 * Buffer, goes = stops + (((taps / 2) + (taps / 4)) / Buffer * Buffer) + (8 * Buffer);
        try
        {
            // the worker keeps up: every filter is ready before it is heard
            for (int at = 0; at < stops; at += Buffer)
            {
                LiveTwinRig.Play(twin, true, Tone, at, at + Buffer, [Buffer], heard.Left, heard.Right);
                Idle(seam);
            }

            long lateBefore = counts.LateBlocks;
            Volatile.Write(ref held, 1);
            await Within(
                Task.Run(() => LiveTwinRig.Play(twin, true, Tone, stops, goes, [Buffer], heard.Left, heard.Right)),
                "the sound waits for a worker that stands still");
            Assert.False(gate.IsOpen);
            Assert.Equal(0, Volatile.Read(ref here));
            Assert.Equal(0, counts.InlineBlocks);
            Assert.True(counts.LateBlocks > lateBefore, "a filter that was not ready is counted");
            Volatile.Write(ref held, 0);
            gate.Open();
            for (int at = goes; at < Frames; at += Buffer)
            {
                Idle(seam);
                LiveTwinRig.Play(twin, true, Tone, at, Math.Min(Frames, at + Buffer), [Buffer], heard.Left, heard.Right);
            }

            Assert.Equal(0, Volatile.Read(ref here));
        }
        finally
        {
            gate.Open();
        }

        // at high the filter is longer than what is left of this sound: the last loop below has no frames then, and the stretch between is still compared
        int back = Math.Min(usual.Left.Length, goes + (2 * taps) + (taps / 2) + twin.LatencyFrames);
        double between = 0;
        for (int i = stops; i < back; i++) between = Math.Max(between, Math.Abs(usual.Left[i] - heard.Left[i]));
        Assert.True(between > 1e-4, FormattableString.Invariant($"the filter that went on is the exact one ({between:0.0E+0}): the worker was not late in this test"));
        for (int i = back; i < usual.Left.Length; i++)
        {
            Assert.True(
                BitConverter.SingleToInt32Bits(usual.Left[i]) == BitConverter.SingleToInt32Bits(heard.Left[i])
                && BitConverter.SingleToInt32Bits(usual.Right[i]) == BitConverter.SingleToInt32Bits(heard.Right[i]),
                FormattableString.Invariant($"with the worker back the sound still differs at frame {i} (back from {back})"));
        }
    }

    // The filter that was heard last stays whole for as long as it is heard: the slots go round after 24 filters, and the one it is in is passed over.
    // The designs of 22 points in a row fail and the next ones are good, so by then the slot would be used again: until those good filters are heard, the
    // sound must be the one of a worker that fails from the same point on for good.
    [Theory]
    [InlineData(LiveNotReady.Dry)]
    [InlineData(LiveNotReady.Inexact)]
    public void The_filter_that_was_heard_last_is_not_given_away_while_it_is_heard(string choice)
    {
        const int Grid = 256, From = 60, Fails = 22;   // low: 2048 taps, a filter per 256 frames
        (float[] Left, float[] Right) Heard(long until)
        {
            (IStreamingEffect twin, IWorkerSeam seam) = Twin(Moves);
            seam.WhenNotReady(choice);
            seam.BeforeWork((point, worker) =>
            {
                if (worker && point >= From && point < until) throw new InvalidOperationException("a design that fails");
            });
            (float[] Left, float[] Right) heard = Empty(twin);
            for (int at = 0; at < Frames; at += Buffer)
            {
                LiveTwinRig.Play(twin, true, Tone, at, Math.Min(Frames, at + Buffer), [Buffer], heard.Left, heard.Right);
                Idle(seam);
            }

            return heard;
        }

        int late = Twin(Moves).Twin.LatencyFrames, end = ((From + Fails - 1) * Grid) + late;
        (float[] Left, float[] Right) some = Heard(From + Fails), all = Heard(long.MaxValue);
        Same("while the filters fail", (all.Left[..end], all.Right[..end]), (some.Left[..end], some.Right[..end]));
        // and the good ones after them are heard again
        Assert.True(LiveTwinRig.Worst((all.Left, all.Right), some.Left, some.Right, end, 0) > 1e-4, "the filters after the failed ones were never heard");
    }

    // What "Go on" promises: the filter of before goes on, and nothing else. The curve stands still in the first bar and moves after it; every filter from there on fails.
    // So the last good one is the filter of the bar that stands still, and the sound must be the one of a curve that never moves, up to the end.
    [Theory]
    [InlineData(LiveNotReady.Dry)]
    [InlineData(LiveNotReady.Inexact)]
    public void With_filters_that_never_come_the_sound_is_the_one_of_the_filter_before(string choice)
    {
        const int Grid = 256, From = (Bar / Grid) + 1;   // low: a filter per 256 frames; the first one after the bar that stands still
        const string Still = "  band 1 { type peak  hz 700  gain auto(1:-9, 4:-9)  q 1.5 }\n", Moving = "  band 1 { type peak  hz 700  gain auto(1:-9, 2:-9, 3:12)  q 1.5 }\n";
        (float[] Left, float[] Right) Heard(string band, bool fails, out long late, out long inline)
        {
            (IStreamingEffect twin, IWorkerSeam seam) = Twin(band);
            seam.WhenNotReady(choice);
            seam.BeforeWork((point, worker) =>
            {
                if (fails && worker && point >= From) throw new InvalidOperationException("a design that fails");
            });
            (float[] Left, float[] Right) heard = Empty(twin);
            for (int at = 0; at < Frames; at += Buffer)
            {
                LiveTwinRig.Play(twin, true, Tone, at, Math.Min(Frames, at + Buffer), [Buffer], heard.Left, heard.Right);
                Idle(seam);
            }

            (late, inline) = (((IOffThreadEffect)twin).LateBlocks, ((IOffThreadEffect)twin).InlineBlocks);
            return heard;
        }

        (float[] Left, float[] Right) still = Heard(Still, false, out _, out _), moved = Heard(Moving, false, out _, out _), heard = Heard(Moving, true, out long late, out long inline);
        Assert.True(LiveTwinRig.Worst(still, moved.Left, moved.Right, 0, 0) > 1e-2, "the curve is not heard: this test proves nothing");
        double worst = LiveTwinRig.Worst(still, heard.Left, heard.Right, 0, 0);
        Assert.True(worst <= Bits, FormattableString.Invariant($"the sound is {worst:0.0E+0} away from the filter of before"));
        Assert.True(late > 0, "a filter that was not ready is counted");
        Assert.Equal(0, inline);   // none was made where it plays
    }

    // After a jump the filter that was heard last is of another place. Dry is then the sound itself, at the delay of the filter, until a filter of the new
    // place is ready; inexact keeps the last filter.
    [Theory]
    [InlineData(LiveNotReady.Dry, true)]
    [InlineData(LiveNotReady.Inexact, false)]
    public async Task After_a_jump_with_a_late_worker_dry_is_the_sound_itself_and_inexact_the_last_filter(string choice, bool plain)
    {
        BlockNode block = Parser.Parse(
            $"composition \"x\" {{ ample 4  tempo 240  master-seed 7 }}\n\npeq b {{\n{Phase.Replace("quality low", "quality medium", StringComparison.Ordinal)}{Moves}}}\n",
            EngineRig.Spec).Blocks.Single(b => b.Name == "b");
        IStreamingEffect twin = LiveTwinRig.Twin(block, Place, Tone) ?? throw new InvalidOperationException("no live form");
        IWorkerSeam seam = (IWorkerSeam)twin;
        seam.WhenNotReady(choice);
        Gate gate = new();
        int held = 0;
        seam.BeforeWork((point, worker) =>
        {
            if (worker && point >= 0 && Volatile.Read(ref held) == 1) gate.Hold();
        });
        (float[] Left, float[] Right) heard = Empty(twin);
        const int Before = 24 * Buffer, After = 24 * Buffer;
        try
        {
            for (int at = 0; at < Before; at += Buffer)
            {
                LiveTwinRig.Play(twin, true, Tone, at, at + Buffer, [Buffer], heard.Left, heard.Right);
                Idle(seam);
            }

            Volatile.Write(ref held, 1);
            twin.Reset();
            Array.Clear(heard.Left);
            Array.Clear(heard.Right);
            await Within(Task.Run(() => LiveTwinRig.Play(twin, true, Tone, 0, After, [Buffer], heard.Left, heard.Right)), "the sound after the jump waits for the worker");
            Assert.False(gate.IsOpen);
        }
        finally
        {
            gate.Open();
        }

        int late = twin.LatencyFrames;
        double far = 0;
        for (int i = late; i < After; i++) far = Math.Max(far, Math.Max(Math.Abs(heard.Left[i] - Tone.Left[i - late]), Math.Abs(heard.Right[i] - Tone.Right[i - late])));
        if (plain) Assert.True(far < 1e-5, FormattableString.Invariant($"dry after a jump is not the sound itself: {far:0.0E+0} away"));
        else Assert.True(far > 1e-3, FormattableString.Invariant($"inexact after a jump is the sound itself ({far:0.0E+0}): the last filter did not go on"));
    }

    // a song cannot say it: the name is no option of the block, so a build (which reads the values of the block) never gets another word than "wait"
    [Fact]
    public void A_song_that_writes_the_choice_in_a_block_is_refused()
    {
        AmpleDocument doc = Parser.Parse(
            $"composition \"x\" {{ ample 4  tempo 240  master-seed 7 }}\n\npeq b {{\n  {LiveNotReady.Name} dry\n{Phase}{Moves}}}\n", EngineRig.Spec);
        Assert.Contains(doc.Diagnostics, d => d.Code == "AMP2003" && d.Severity == Severity.Error);
        // and no block has it as an option with a default, so the values of a block never give it: a build in segments, which makes its effects
        // from those values alone, reads "wait"
        Assert.DoesNotContain(EngineRig.Spec.Templates.Values, t => t.Parameters.ContainsKey(LiveNotReady.Name));
        BlockNode block = doc.Blocks.Single(b => b.Name == "b");
        Assert.Null(StreamingEffects.PresetText(block, LiveNotReady.Name));
    }

    // who reads the choice: only what the host of live play says counts, and a maker that says nothing (a build in segments, a tool) gets the exact sound
    [Theory]
    [InlineData("", LiveNotReady.Wait)]
    [InlineData("wait", LiveNotReady.Wait)]
    [InlineData("dry", LiveNotReady.Dry)]
    [InlineData("inexact", LiveNotReady.Inexact)]
    [InlineData("a word of a newer version", LiveNotReady.Wait)]
    public void An_effect_that_is_told_nothing_waits(string said, string read)
    {
        Assert.Equal(read, LiveNotReady.Of(name => name == LiveNotReady.Name ? said : "x"));
        // the host: a project without the setting, or with a word that is not known, is dry; the other values of the block stay
        Func<string, string> given = LiveNotReady.With(name => "of the block", () => said.Length == 0 ? null : said);
        Assert.Equal(said is "wait" or "inexact" ? said : LiveNotReady.Dry, given(LiveNotReady.Name));
        Assert.Equal("of the block", given("gain"));
    }

    private static LiveTwinRig.Sound Make()
    {
        float[] left = new float[Frames], right = new float[Frames];
        for (int i = 0; i < Frames; i++)
        {
            double loud = i / (Rate / 16) % 3 == 0 ? 0.5 : 0.12, t = 2 * Math.PI * i / Rate;   // sample-math-ok: test input only
            left[i] = (float)(loud * ((0.6 * Math.Sin(220.3 * t)) + (0.3 * Math.Sin(5100.3 * t))));   // sample-math-ok: test input only
            right[i] = (float)(loud * ((0.6 * Math.Sin(331.7 * t)) + (0.3 * Math.Sin(890.1 * t))));   // sample-math-ok: test input only
        }

        return new LiveTwinRig.Sound(left, right);
    }

    private static BlockNode Block(string band) => Parser.Parse(
        $"composition \"x\" {{ ample 4  tempo 240  master-seed 7 }}\n\npeq b {{\n{Phase}{band}}}\n", EngineRig.Spec).Blocks.Single(b => b.Name == "b");

    private static (IStreamingEffect Twin, IWorkerSeam Seam) Twin(string band, LiveTwinRig.Sound? sound = null)
    {
        IStreamingEffect twin = LiveTwinRig.Twin(Block(band), Place, sound ?? Tone) ?? throw new InvalidOperationException("no live form");
        return (twin, Assert.IsAssignableFrom<IWorkerSeam>(twin));
    }

    private static (float[] Left, float[] Right) Empty(IStreamingEffect twin) => (new float[Frames + twin.LatencyFrames], new float[Frames + twin.LatencyFrames]);

    private static (float[] Left, float[] Right) Whole(IStreamingEffect twin)
    {
        (float[] Left, float[] Right) heard = Empty(twin);
        LiveTwinRig.Play(twin, true, Tone, 0, Frames, [Buffer], heard.Left, heard.Right);
        return heard;
    }

    // the sound with a turn of the band after 35 buffers, with the worker in one of three orders
    private static (float[] Left, float[] Right) Turned(string band, string was, string will, Order order)
    {
        const int Turn = 35 * Buffer;   // in a loud stretch of the tone, where the dynamic band works
        (IStreamingEffect twin, IWorkerSeam seam) = Twin(band);
        IStreamingEffect fresh = Twin(band.Replace(was, will, StringComparison.Ordinal)).Twin;
        Gate? gate = order == Order.Held ? new Gate() : null;
        seam.BeforeWork((point, _) =>
        {
            if (point < 0) Volatile.Read(ref gate)?.Hold();
        });
        (float[] Left, float[] Right) heard = Empty(twin);
        try
        {
            for (long at = 0; at < Frames; at += Buffer)
            {
                if (order == Order.Resumed && at == Turn - (2 * Buffer)) Volatile.Write(ref gate, new Gate());
                if (at == Turn)
                {
                    Assert.True(((IRetunableEffect)twin).TryRetune(fresh));
                    if (order == Order.Resumed) Interlocked.Exchange(ref gate, null)!.Open();
                }

                LiveTwinRig.Play(twin, true, Tone, at, Math.Min(Frames, at + Buffer), [Buffer], heard.Left, heard.Right);
                if (Volatile.Read(ref gate) is null) Idle(seam);
            }
        }
        finally
        {
            Volatile.Read(ref gate)?.Open();
        }

        return heard;
    }

    private static void Idle(IWorkerSeam seam) => Assert.True(SpinWait.SpinUntil(() => seam.WorkerIdle, Limit), "the worker never finished");

    private static void Same(string when, (float[] Left, float[] Right) usual, (float[] Left, float[] Right) heard)
    {
        Assert.Equal(usual.Left.Length, heard.Left.Length);
        for (int i = 0; i < usual.Left.Length; i++)
        {
            bool same = BitConverter.SingleToInt32Bits(usual.Left[i]) == BitConverter.SingleToInt32Bits(heard.Left[i])
                && BitConverter.SingleToInt32Bits(usual.Right[i]) == BitConverter.SingleToInt32Bits(heard.Right[i]);
            Assert.True(same, FormattableString.Invariant(
                $"{when} the sound differs from frame {i} on: {usual.Left[i]:R} {usual.Right[i]:R} became {heard.Left[i]:R} {heard.Right[i]:R}"));
        }
    }

    private static async Task Within(Task work, string fault)
    {
        try
        {
            await work.WaitAsync(Limit);
        }
        catch (TimeoutException)
        {
            Assert.Fail($"{fault} (no end within {Limit.TotalSeconds:0} s)");
        }
    }

    private static async Task<T> Within<T>(Task<T> work, string fault)
    {
        await Within((Task)work, fault);
        return await work;
    }

    /// <summary>Holds whoever comes by until it is opened, and tells that someone came.</summary>
    private sealed class Gate
    {
        private readonly TaskCompletionSource reached = new(TaskCreationOptions.RunContinuationsAsynchronously);
        private readonly TaskCompletionSource open = new(TaskCreationOptions.RunContinuationsAsynchronously);

        public Task Reached => reached.Task;

        public bool IsOpen => open.Task.IsCompleted;

        public void Open() => open.TrySetResult();

        public void Hold()
        {
            reached.TrySetResult();
            open.Task.Wait();
        }
    }
}
