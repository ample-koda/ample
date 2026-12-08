using System.IO;
using Ample.Audio.Midi;
using Ample.Audio.Streaming;
using Ample.Stairway.Performance;
using Ample.Stairway.Playback;

namespace Ample.Stairway.Tests;

/// <summary>The channel strip of a deck (EQ with kills, one filter knob) and what a transition does with the strips.</summary>
public sealed class DeckMixerTests
{
    private const int Rate = 48000;

    private static double Level(DeckMixer mixer, double hz, double seconds = 1.0)
    {
        int frames = (int)(Rate * seconds);
        int[] buf = new int[frames * 2];
        for (int i = 0; i < frames; i++) buf[i * 2] = buf[(i * 2) + 1] = (int)(100000 * Math.Sin(2 * Math.PI * hz * i / Rate));
        for (int at = 0; at < frames; at += 480) mixer.Process(buf.AsSpan(at * 2, 960), 480);
        double sum = 0;
        int n = 0;
        for (int i = frames / 2; i < frames; i++)
        {
            sum += (double)buf[i * 2] * buf[i * 2];
            n++;
        }

        return Math.Sqrt(sum / n) / (100000 / Math.Sqrt(2));
    }

    [Fact]
    public void Neutral_strip_passes_the_sound_untouched()
    {
        DeckMixer mixer = new(Rate, 2);
        int[] buf = new int[960];
        for (int i = 0; i < 960; i++) buf[i] = (i * 7919) % 20000 - 10000;
        int[] copy = [.. buf];
        mixer.Process(buf, 480);
        Assert.Equal(copy, buf);
    }

    [Fact]
    public void Each_kill_removes_its_band_and_keeps_the_others()
    {
        DeckMixer low = new(Rate, 2) { Low = 0 };
        Assert.True(Level(low, 60) < 0.05, "the low kill removes the bass");
        low = new DeckMixer(Rate, 2) { Low = 0 };
        Assert.InRange(Level(low, 1000), 0.9, 1.1);
        DeckMixer high = new(Rate, 2) { High = 0 };
        Assert.True(Level(high, 10000) < 0.05, "the high kill removes the treble");
        high = new DeckMixer(Rate, 2) { High = 0 };
        Assert.InRange(Level(high, 100), 0.9, 1.1);
        DeckMixer mid = new(Rate, 2) { Mid = 0 };
        Assert.True(Level(mid, 800) < 0.3, "the mid kill removes the middle");
    }

    [Fact]
    public void The_filter_knob_is_a_low_pass_on_the_left_and_a_high_pass_on_the_right()
    {
        DeckMixer left = new(Rate, 2) { Filter = -0.8 };
        Assert.True(Level(left, 8000) < 0.1, "left: the treble goes");
        left = new DeckMixer(Rate, 2) { Filter = -0.8 };
        Assert.InRange(Level(left, 100), 0.8, 1.2);
        DeckMixer right = new(Rate, 2) { Filter = 0.8 };
        Assert.True(Level(right, 60) < 0.1, "right: the bass goes");
        right = new DeckMixer(Rate, 2) { Filter = 0.8 };
        Assert.InRange(Level(right, 8000), 0.8, 1.2);
    }

    [Fact]
    public void A_kill_that_is_switched_on_moves_smoothly_and_never_in_a_step()
    {
        DeckMixer mixer = new(Rate, 2);
        int[] buf = new int[2 * Rate / 2];
        for (int i = 0; i < buf.Length / 2; i++) buf[i * 2] = buf[(i * 2) + 1] = (int)(10000 * Math.Sin(2 * Math.PI * 80 * i / Rate));
        mixer.Process(buf.AsSpan(0, 2 * Rate / 4), Rate / 4);
        mixer.Low = 0;
        int[] after = buf[(2 * Rate / 4)..];
        mixer.Process(after, Rate / 4);
        double biggest = 0;
        for (int i = 1; i < after.Length / 2; i++) biggest = Math.Max(biggest, Math.Abs(after[i * 2] - after[(i - 1) * 2]));
        Assert.True(biggest < 1500, "no click: a step of " + biggest);
        Assert.True(Math.Abs(after[^2]) < 200, "the bass is gone at the end");
    }

    [Fact]
    public void A_merge_swaps_the_bass_with_the_low_kill_on_one_bar_and_sweeps_a_high_pass_over_the_last_eight_bars()
    {
        (double aLow, double bLow, double aFilter, double aEcho) before = DeckTransitions.MixerAt(TransitionKind.Merge, 16, 3);
        Assert.Equal((1.0, 0.0, 0.0, 0.0), before);
        (double aLow, double bLow, double aFilter, double aEcho) after = DeckTransitions.MixerAt(TransitionKind.Merge, 16, 8);
        Assert.Equal((0.0, 1.0), (after.aLow, after.bLow));   // A's low goes out while B's comes in, on the same bar
        Assert.InRange(DeckTransitions.MixerAt(TransitionKind.Merge, 16, 12).AFilter, 0.4, 0.6);
        Assert.Equal(1.0, DeckTransitions.MixerAt(TransitionKind.Merge, 16, 16).AFilter);
        Assert.Equal((1.0, 1.0, 0.0, 0.0), DeckTransitions.MixerAt(TransitionKind.Cut, 0, 5));
        Assert.Equal(0.0, DeckTransitions.MixerAt(TransitionKind.Fade, 16, 7.9).AFilter);
    }
}

/// <summary>The song choice of the DJ-vibe pass: the pitch the tempo sync moves, and the order of the next song.</summary>
public sealed class DeckPickTests
{
    [Fact]
    public void The_sync_says_when_the_tempo_change_moves_the_pitch()
    {
        Assert.InRange(DeckSync.Semitones(2), 11.99, 12.01);
        Assert.Contains("cents higher", DeckSync.Of(128, 124, 1).Text, StringComparison.Ordinal);
        Assert.DoesNotContain("cents", DeckSync.Of(120, 120, 1).Text, StringComparison.Ordinal);
    }

    [Fact]
    public void The_next_song_that_fits_in_tempo_and_key_comes_first()
    {
        MusicalKey a = new(5, true);   // F minor
        var ranked = DeckSync.Rank(
            128,
            a,
            [("far", 90, new MusicalKey(5, true)), ("clash", 128, new MusicalKey(6, false)), ("fifth", 126, new MusicalKey(0, true)), ("same", 130, new MusicalKey(8, false))]);
        Assert.Equal(["same", "fifth", "clash", "far"], ranked.Select(r => r.Name));
        Assert.True(ranked[0].Good);
        Assert.False(ranked[2].Good);
    }
}

/// <summary>The echo of the last bar and the drop scene of a cued song.</summary>
public sealed class DeckEchoAndDropTests
{
    [Fact]
    public void The_echo_of_the_last_bar_rings_on_after_the_send_is_closed_and_the_last_bar_opens_it()
    {
        DeckMixer mixer = new(48000, 2) { EchoFrames = 6000, Echo = 1 };
        int[] burst = new int[2 * 4800];
        for (int i = 0; i < 4800; i++) burst[i * 2] = burst[(i * 2) + 1] = 20000;
        mixer.Process(burst, 4800);
        mixer.Echo = 0;   // the send is closed, the echo goes on
        int[] quiet = new int[2 * 12000];
        mixer.Process(quiet, 12000);
        Assert.True(quiet.Skip(2 * 1500).Take(2 * 3000).Any(v => Math.Abs(v) > 2000), "the echo comes back after its delay");
        Assert.Equal(1.0, DeckTransitions.MixerAt(TransitionKind.Merge, 16, 15.5).AEcho);
        Assert.Equal(0.0, DeckTransitions.MixerAt(TransitionKind.Merge, 16, 14).AEcho);
        Assert.Equal(0.0, DeckTransitions.MixerAt(TransitionKind.Merge, 16, 16).AEcho);
    }

    [Fact]
    public void Without_a_send_there_is_no_echo()
    {
        DeckMixer mixer = new(48000, 2) { EchoFrames = 6000 };
        int[] buf = new int[2 * 12000];
        for (int i = 0; i < 4800; i++) buf[i * 2] = 20000;
        mixer.Process(buf, 12000);
        Assert.True(buf.Skip(2 * 6000).All(v => v == 0));
    }

    [Fact]
    public void The_drop_is_the_scene_named_drop_or_the_biggest_jump_in_clips_that_start()
    {
        SceneEntry S(string lane) => new(lane, SceneIntent.Start, "c");
        PerformanceScene intro = new("scene-1", "Intro", [S("a")]);
        PerformanceScene build = new("scene-2", "Build", [S("a"), S("b")]);
        PerformanceScene big = new("scene-3", "Part 3", [S("a"), S("b"), S("c"), S("d")]);
        PerformanceScene named = new("scene-4", "The Drop", [S("a")]);
        PerformanceLayout layout = new([new PerformanceLane("a", LaneMode.Loop, [new PerformanceClip("c", "c")])], [intro, build, big]);
        Assert.Equal(big.Entries, DeckPresets.DropEntries(layout));
        Assert.Equal(named.Entries, DeckPresets.DropEntries(layout with { Scenes = [intro, build, big, named] }));
        Assert.Null(DeckPresets.DropEntries(layout with { Scenes = [intro] }));
    }
}

/// <summary>A strip or a lane that is told a number that is not one must not go silent for good: .NET turns a NaN sample into 0.</summary>
public sealed class DeckFiniteTests
{
    [Fact]
    public void A_value_that_is_not_a_number_is_refused_and_counted_and_the_old_one_stays()
    {
        DeckMixer mixer = new(48000, 2) { Low = 0.5, Mid = 0.6, High = 0.7, Filter = 0.2, Echo = 0.3 };
        mixer.Low = double.NaN;
        mixer.Mid = double.PositiveInfinity;
        mixer.High = double.NaN;
        mixer.Filter = double.NaN;
        mixer.Echo = double.NaN;
        Assert.Equal((0.5, 0.6, 0.7, 0.2, 0.3), (mixer.Low, mixer.Mid, mixer.High, mixer.Filter, mixer.Echo));
        Assert.Equal(5, mixer.Faults);
    }

    [Fact]
    public void A_strip_whose_state_went_wrong_starts_again_and_passes_the_sound_instead_of_going_silent()
    {
        DeckMixer mixer = new(48000, 2) { Low = 0.5 };
        mixer.PoisonForTest();
        int[] buf = new int[2 * 4800];
        for (int i = 0; i < 4800; i++) buf[i * 2] = buf[(i * 2) + 1] = (int)(20000 * Math.Sin(2 * Math.PI * 440 * i / 48000));
        mixer.Process(buf, 4800);
        Assert.True(mixer.Faults >= 1);
        Assert.True(buf.Skip(2 * 2400).Any(v => Math.Abs(v) > 1000), "the sound is still there after the fault");
    }

    [Fact]
    public void A_lane_gain_and_a_transition_with_a_progress_that_is_not_a_number_keep_the_sound_of_A()
    {
        LaneGain gain = new();
        gain.Set(0.5);
        gain.Set(double.NaN);
        Assert.Equal(LaneGain.Unity / 2, gain.Target);
        Assert.Equal((1.0, 0.0), DeckTransitions.GainsAt(TransitionKind.Merge, 16, double.NaN, PerformanceRole.Bass));
        Assert.Equal((1.0, 0.0, 0.0, 0.0), DeckTransitions.MixerAt(TransitionKind.Merge, 16, double.NaN));
    }
}

/// <summary>The cue bar of a cued song (the first hot cue): where its music is full, and the clips that start from there.</summary>
public sealed class DeckCueTests
{
    private static byte[] Notes(params long[] ticks)
    {
        List<SmfEvent> events = [.. ticks.Select(t => new SmfEvent(t, SmfEventKind.NoteOn, 0, 60, 100, null, []))];
        events.Add(new SmfEvent(ticks.Max() + 10, SmfEventKind.NoteOff, 0, 60, 0, null, []));
        events.Add(new SmfEvent(ticks.Max() + 10, SmfEventKind.Meta, 0, 0, 0, 0x2F, []));
        return SmfWriter.Write(new SmfFile(0, 480, [new SmfTrack(events)]), SmfLimits.Standard);
    }

    [Fact]
    public void The_first_note_gives_its_bar()
    {
        Assert.Equal(1, NoteStarts.FirstBar(Notes(0, 480), 4));
        Assert.Equal(17, NoteStarts.FirstBar(Notes(16 * 4 * 480, 17 * 4 * 480), 4));
        Assert.Equal(33, NoteStarts.FirstBar(Notes((32 * 4 * 480) + 960), 4));
        Assert.Equal(17, NoteStarts.FirstBar(System.Text.Encoding.UTF8.GetBytes("{\"ppq\":1000000,\"notes\":[{\"bar\":33,\"pitch\":60},{\"bar\":17,\"pitch\":62}]}"), 4));   // what the pass hands on
        Assert.Null(NoteStarts.FirstBar(System.Text.Encoding.UTF8.GetBytes("{\"ppq\":1000000,\"notes\":[]}"), 4));
        Assert.Null(NoteStarts.FirstBar(null, 4));
        Assert.Null(NoteStarts.FirstBar([1, 2, 3], 4));
    }

    [Fact]
    public void A_song_whose_lanes_enter_on_bars_1_17_and_33_is_cued_where_most_of_them_sound_on_a_phrase()
    {
        Assert.Equal(17, NoteStarts.CueBar([1, 17, 33]));
        Assert.Equal(33, NoteStarts.CueBar([1, 33, 33, 41, 49]));   // five lanes: three fifths is the third to enter, bar 33
        Assert.Equal(1, NoteStarts.CueBar([null, null]));
        Assert.Equal(17, NoteStarts.CueBar([null, 20, 19, 21]));   // rounded down to a phrase of 8 bars
        Assert.Equal(1, NoteStarts.CueBar([]));
    }

    [Fact]
    public void A_clip_that_is_cued_plays_from_its_skip_not_from_its_start()
    {
        // a take that is a ramp (its sample grows with its frame): where the lap starts can be read in the first sample it gives
        int Start(long skip)
        {
            using MemoryStream stream = new(Ramp());
            TakeStream take = new(new NAudio.Wave.WaveFileReader(stream), 8000, 2, "ramp");
            take.SetLoop(0, take.LengthFrames);
            FuseChainVoice branch = new(take, []);
            ClipInput input = new(branch, 0, 20000, skip);
            bool waiting = FuseWorkers.BeginWait();   // the test pulls off the audio thread: let the reader wait for the take
            try
            {
                input.SeekTo(0);
                // the take is read ahead by the shared feeder thread: a pull before its first chunk gives nothing, also with BeginWait (only rings wait)
                System.Diagnostics.Stopwatch watch = System.Diagnostics.Stopwatch.StartNew();
                while (!branch.Ready() && watch.Elapsed < TimeSpan.FromSeconds(10)) Thread.Sleep(1);
                Assert.True(branch.Ready(), "the take gave no frames in 10 s");
                int[] got = new int[2 * 64];
                input.Pull(got, 64);
                return got[0];
            }
            finally
            {
                FuseWorkers.EndWait(waiting);
            }
        }

        int plain = Start(0), skipped = Start(3000);
        Assert.True(skipped > 10 * Math.Max(1, plain), $"the lap starts at frame 3000 of the take: {skipped} against {plain}");
    }

    [Fact]
    public void Quick_start_sections_follow_the_first_notes_of_lanes_that_enter_on_bars_1_17_and_33()
    {
        // three blocks placed from bar 1 for 304 bars, the way a song places its midi-clips: only their first notes tell the intro, the build and the drop
        QuickBlock[] blocks = [new("kick", "synth", [(1, 304)]), new("shaker", "gm", [(1, 304)]), new("lead", "synth", [(1, 304)])];
        Dictionary<PerformanceRole, IReadOnlyList<string>> picked = new()
        {
            [PerformanceRole.Drums] = ["kick", "shaker"],
            [PerformanceRole.Lead] = ["lead"],
        };
        Assert.Single(QuickStart.Sections(blocks, picked));   // by their placement alone the song is one big section
        int? First(string name) => name switch { "shaker" => 17, "lead" => 33, _ => 1 };
        IReadOnlyList<QuickSection> sections = QuickStart.Sections(blocks, picked, First);
        Assert.Equal([1, 17, 33], sections.Select(x => x.FirstBar));
        Assert.Equal(["kick"], sections[0].Blocks);
        Assert.Equal(["kick", "lead", "shaker"], sections[2].Blocks);
    }

    private static byte[] Ramp()
    {
        using MemoryStream m = new();
        using (NAudio.Wave.WaveFileWriter w = new(m, new NAudio.Wave.WaveFormat(8000, 16, 2)))
        {
            for (int i = 0; i < 16000; i++)
            {
                short v = (short)(i * 2);
                w.WriteSample(v / 32768f);
                w.WriteSample(v / 32768f);
            }
        }

        return m.ToArray();
    }
}

/// <summary>The Prepared strip (PF21): the bookkeeping of the virtual decks.</summary>
public sealed class PreparedSlotsTests
{
    [Fact]
    public void A_slot_warms_up_to_ready_and_its_percent_only_goes_forward()
    {
        PreparedSlots slots = new();
        slots.Begin(0, "b.amplet", "b", 1);
        Assert.Equal("b: queued", slots.Slots[0].Text);   // songs are warmed one at a time
        slots.Started(0);
        Assert.Equal("b: warming 0 %", slots.Slots[0].Text);
        slots.SetPercent(0, 40);
        slots.SetPercent(0, 20);
        Assert.Equal(40, slots.Slots[0].Percent);
        slots.MarkReady(0);
        Assert.Equal("b: READY", slots.Slots[0].Text);
        Assert.Same(slots.Slots[0], slots.FindReady("B.AMPLET"));
        Assert.Equal(50, PreparedSlots.PercentOf(10, 20));
    }

    [Fact]
    public void The_least_recently_used_ready_slot_goes_first_when_the_memory_cap_is_full_and_a_warming_one_never()
    {
        PreparedSlots slots = new(4, 2);
        for (int i = 0; i < 3; i++)
        {
            slots.Begin(i, $"s{i}.amplet", $"s{i}", i + 1);
            slots.MarkReady(i);
        }

        slots.Touch(0, 100);   // slot 0 was used last: slot 1 is the oldest
        slots.Begin(3, "s3.amplet", "s3", 5);   // still warming: held, never chosen
        Assert.Equal([1], slots.Overflow().Select(s => s.Index));   // three ready against a cap of two: the oldest goes; the warming one counts when it is ready
        slots.MaxWarm = 4;
        Assert.Empty(slots.Overflow());
    }

    [Fact]
    public void The_same_song_is_found_and_a_cleared_slot_is_empty()
    {
        PreparedSlots slots = new();
        slots.Begin(2, "x.amplet", "x", 1);
        Assert.Equal(2, slots.Find("x.amplet")?.Index);
        slots.Clear(2);
        Assert.Null(slots.Find("x.amplet"));
        Assert.Equal("drop a song here", slots.Slots[2].Text);
        slots.Begin(1, "y.amplet", "y", 1);
        slots.Fail(1, "no blocks");
        Assert.Equal("y: no blocks", slots.Slots[1].Text);
    }
}

/// <summary>A second seek to the same place is skipped only while nothing moved or changed the voice in between.</summary>
public sealed class SeekMemoTests
{
    private sealed class CountingInput : IFuseInput
    {
        public int Seeks { get; private set; }

        public int Channels => 2;

        public TakeStream? FirstTake => null;

        public int SampleRate => 48000;

        public int Contiguous() => 4096;

        public long NextFrame() => 0;

        public int Pull(Span<int> into, int frames)
        {
            into[..(frames * 2)].Clear();
            return frames;
        }

        public void ReadyNow()
        {
        }

        public void RetireAll()
        {
        }

        public void SeekTo(long frame) => Seeks++;
    }

    [Fact]
    public void A_seek_to_the_same_place_is_skipped_but_any_change_of_the_voice_makes_the_next_one_real()
    {
        CountingInput input = new();
        FuseChainVoice voice = new(input, [("volume", StreamingEffects.Create("volume", n => n == "gain" ? "-2" : string.Empty, 48000, 2)!, new BlockMeter())]);
        voice.SeekTo(1000);
        voice.SeekTo(1000);
        Assert.Equal(1, input.Seeks);   // nothing happened between the two: the second has nothing to do
        voice.SeekTo(2000);
        Assert.Equal(2, input.Seeks);

        Assert.True(voice.Replace("volume", StreamingEffects.Create("volume", n => n == "gain" ? "-3" : string.Empty, 48000, 2)!));
        voice.SeekTo(2000);
        Assert.Equal(3, input.Seeks);   // an effect was replaced: seek again

        voice.SetOutputRate(44100);
        voice.SeekTo(2000);
        Assert.Equal(4, input.Seeks);   // a new output rate

        voice.RetireAll();
        voice.SeekTo(2000);
        Assert.Equal(5, input.Seeks);   // retired

        voice.SeekTo(2000);
        Assert.Equal(5, input.Seeks);   // and skipped again while nothing changes
        float[] buffer = new float[480 * 2];
        voice.Render(buffer, 480);   // a pull moves the voice
        voice.SeekTo(2000);
        Assert.Equal(6, input.Seeks);
    }
}
