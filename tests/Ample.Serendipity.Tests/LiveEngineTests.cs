using Ample.Audio.Live;
using Ample.Audio.Streaming;

namespace Ample.Serendipity.Tests;

/// <summary>M25: the queue to the audio thread, the place of a note in a buffer, the drum kit and the twins of the live keys, with a clock and instruments of the test.</summary>
public sealed class LiveEngineTests
{
    private const int Rate = 48000;

    [Fact]
    public void The_queue_keeps_the_order_and_refuses_what_does_not_fit()
    {
        LiveMessages<int> queue = new(4);
        for (int i = 1; i <= 4; i++) Assert.True(queue.TryWrite(i));
        Assert.False(queue.TryWrite(5));
        Assert.Equal(1, queue.Refused);
        for (int i = 1; i <= 4; i++)
        {
            Assert.True(queue.TryPeek(out int seen));
            Assert.Equal(i, seen);
            queue.Skip();
        }

        Assert.False(queue.TryPeek(out _));
        Assert.True(queue.TryWrite(6));   // the places are used again
        Assert.True(queue.TryPeek(out int again));
        Assert.Equal(6, again);
    }

    [Fact]
    public void Four_writers_at_once_lose_nothing_and_each_keeps_its_order()
    {
        const int Each = 20_000;
        LiveMessages<(int Writer, int Number)> queue = new(256);
        using Barrier together = new(5);
        Thread[] writers = [.. Enumerable.Range(0, 4).Select(w => new Thread(() =>
        {
            together.SignalAndWait();
            for (int n = 0; n < Each; n++)
            {
                SpinWait spin = default;
                while (!queue.TryWrite((w, n))) spin.SpinOnce();
            }
        }))];
        foreach (Thread t in writers) t.Start();
        together.SignalAndWait();
        int[] next = new int[4];
        SpinWait wait = default;
        for (int read = 0; read < 4 * Each;)
        {
            if (!queue.TryPeek(out (int Writer, int Number) item))
            {
                wait.SpinOnce();
                continue;
            }

            queue.Skip();
            Assert.Equal(next[item.Writer]++, item.Number);
            read++;
        }

        foreach (Thread t in writers) t.Join();
        Assert.All(next, n => Assert.Equal(Each, n));
    }

    [Fact]
    public void Movements_leave_the_room_of_the_notes_free()
    {
        LiveMessages<int> queue = new(8);
        for (int i = 0; i < 4; i++) Assert.True(queue.TryWrite(i, 4));
        Assert.False(queue.TryWrite(4, 4));
        for (int i = 0; i < 4; i++) Assert.True(queue.TryWrite(i));
        Assert.False(queue.TryWrite(4));
    }

    [Fact]
    public void The_formulas_of_the_wheel_and_the_pressure()
    {
        Assert.Equal(96, LiveExpression.Bend(120));
        Assert.Equal(-48, LiveExpression.Bend(-48));
        Assert.Equal(0, LiveExpression.Bend(double.NaN));
        Assert.Equal(2, LiveExpression.Ratio(12), 9);
        Assert.Equal(16, LiveExpression.Ratio(48), 9);
        Assert.Equal(0.5, LiveExpression.VibratoDepth(127), 9);
        Assert.Equal(0.5, LiveExpression.Vibrato(0.5, 0.25), 9);   // the top of the wave
        Assert.Equal(2, LiveExpression.PressureGain(127), 9);
        Assert.Equal(1, LiveExpression.PressureGain(0), 9);
        Assert.Equal(2, LiveExpression.PressureBend(127), 9);
        Assert.Equal(64, LiveExpression.PressureBrightness(0));
        Assert.Equal(1, LiveExpression.PressureBrightness(127));
        Assert.Equal(1, LiveExpression.PressureLowPass(0), 9);
        Assert.Equal(0.25, LiveExpression.PressureLowPass(64), 9);   // half open, squared
    }

    // a tick is a frame: the window of a buffer is the time since the one before
    [Fact]
    public void A_moment_falls_at_the_same_place_in_the_next_buffer()
    {
        LivePlacement place = new(Rate, Rate);
        place.Begin(480, 480);
        Assert.Equal(100, place.FrameOf(100));
        Assert.Equal(0, place.FrameOf(-50));   // late: at once
        Assert.Equal(480, place.FrameOf(5000));   // not before now: the next buffer
        place.Begin(960, 480);
        Assert.Equal(220, place.FrameOf(700));
    }

    // asked 160 frames late: the window moves a sixteenth of that, 10 frames, and not the whole of it
    [Fact]
    public void A_buffer_that_is_asked_late_hardly_moves_the_notes()
    {
        LivePlacement place = new(Rate, Rate);
        place.Begin(480, 480);
        place.Begin(1120, 480);
        Assert.Equal(210, place.FrameOf(700));
    }

    [Fact]
    public void After_a_standstill_the_window_starts_anew()
    {
        LivePlacement place = new(Rate, Rate);
        place.Begin(480, 480);
        place.Begin(48000, 480);
        Assert.Equal(80, place.FrameOf(47600));
    }

    private static short[] Flat(int frames, short value) => [.. Enumerable.Repeat(value, frames)];

    private static LiveKit Kit(string choke)
    {
        short[] open = Flat(4800, 8192), hat = Flat(100, 8192), soft = Flat(1000, 4096), loud = Flat(1000, 8192);
        int[] voiceOf = [.. Enumerable.Repeat(-1, 128)];
        (voiceOf[46], voiceOf[42], voiceOf[36]) = (0, 1, 2);
        LiveKitVoice[] voices =
        [
            new("open", [127], [(open, open)]), new("hat", [127], [(hat, hat)]), new("kick", [64, 127], [(soft, soft), (loud, loud)]),
        ];
        return new LiveKit(voices, voiceOf, choke, 10, Rate, Rate);
    }

    private static float[] Play(LiveEngine engine, int frames)
    {
        float[] all = new float[frames * 2];
        for (int at = 0; at < frames; at += 480) engine.Render(all.AsSpan(at * 2, 960), 480, 2, at + 480);
        return all;
    }

    // the fade of the block is 10 ms, 480 frames: the open hat that is cut at 1000 is halfway down at 1240 and over at 1480
    [Fact]
    public void A_closed_hat_cuts_the_open_one_with_the_fade_of_the_block()
    {
        LiveKit kit = Kit("open: hat");
        kit.NoteOn(10, 46, 127, 0);
        kit.NoteOn(10, 42, 127, 1000);
        float[] sound = Play(kit, 4800);
        Assert.Equal(0.25f, sound[500 * 2]);
        Assert.Equal(0.125f, sound[1240 * 2], 3);
        Assert.Equal(0f, sound[1481 * 2]);
    }

    [Fact]
    public void Without_a_rule_the_open_hat_rings_out_also_after_the_pad_goes_up()
    {
        LiveKit kit = Kit(string.Empty);
        kit.NoteOn(10, 46, 127, 0);
        kit.NoteOff(10, 46, 200);
        kit.NoteOn(10, 42, 127, 1000);
        float[] sound = Play(kit, 5760);
        Assert.Equal(0.25f, sound[4799 * 2]);
        Assert.Equal(0f, sound[4800 * 2]);
    }

    // 85 is a third of the way from 64 to 127: a third of the way from 4096 to 8192 is 5461.33, / 32768 = 0.16667; at 32 half of 4096: 0.0625
    [Theory]
    [InlineData(127, 0.25)]
    [InlineData(85, 0.166667)]
    [InlineData(64, 0.125)]
    [InlineData(32, 0.0625)]
    public void A_velocity_between_two_hits_lies_on_the_line_between_them(int velocity, double expected)
    {
        LiveKit kit = Kit(string.Empty);
        kit.NoteOn(10, 36, velocity, 0);
        Assert.Equal(expected, Play(kit, 480)[200], 4);
    }

    // a stroke every 6000 frames, on the piece of 32 frames its time is in: 6000 is in the piece that ends at 6016, 12000 is a border itself. A tick is a frame here
    [Fact]
    public void The_strokes_of_a_roll_are_told_with_their_moment()
    {
        LiveKit kit = Kit(string.Empty);
        List<(int, int, int, long)> told = [];
        kit.Struck = (channel, pitch, velocity, ticks) => told.Add((channel, pitch, velocity, ticks));
        kit.Pressure = LivePressure.Roll;
        kit.RollEvery(0.125);
        kit.NoteOn(10, 36, 100, 0);
        kit.Press(10, 36, 90, 0);
        Play(kit, 14_400);
        Assert.Equal([(10, 36, 90, 6016L), (10, 36, 90, 12_000L)], told);
    }

    [Fact]
    public void A_pad_without_a_voice_is_silent_and_a_kit_allocates_nothing()
    {
        LiveKit kit = Kit("open: hat");
        float[] buffer = new float[960];
        kit.NoteOn(10, 1, 127, 0);
        kit.Render(buffer, 480, 2, 480);
        Assert.All(buffer, v => Assert.Equal(0f, v));
        long time = 480;
        void Round()
        {
            kit.NoteOn(10, 46, 100, time);
            kit.NoteOn(10, 42, 100, time);
            kit.Press(10, 46, 90, time);
            time += 480;
            kit.Render(buffer, 480, 2, time);
        }

        for (int i = 0; i < 100; i++) Round();
        long before = GC.GetAllocatedBytesForCurrentThread();
        for (int i = 0; i < 100; i++) Round();
        Assert.Equal(0, GC.GetAllocatedBytesForCurrentThread() - before);
    }

    /// <summary>An instrument that writes down what it is told.</summary>
    private sealed class Told(long length) : IStreamingInstrument
    {
        public List<string> Notes { get; } = [];

        public int Restarts { get; private set; }

        public string BlockType => "told";

        public int Channels => 1;

        public long LengthFrames => length;

        public long Position { get; private set; }

        public void Render(Span<int> interleaved, int frames, int channels)
        {
            Assert.True(Position + frames <= LengthFrames, "past the end of the take");
            for (int i = 0; i < frames; i++, Position++) interleaved[i] = (int)(Position * 8 % 16_000_000);
        }

        public void Restart()
        {
            Restarts++;
            Position = 0;
        }

        public bool NoteOn(int pitch, int velocity)
        {
            Notes.Add($"{Position} on {pitch}");
            return true;
        }

        public void NoteOff(int pitch) => Notes.Add($"{Position} off {pitch}");
    }

    // a twin can be a whole plugin: two more are made only to try a take-over, so not of one that never takes over
    [Fact]
    public void An_instrument_that_cannot_take_over_is_not_made_again_to_find_that_out()
    {
        int made = 0;
        LiveTwin Counted() => new(
            () =>
            {
                made++;
                return new Told(1000);
            },
            Rate, ownThread: false, ticksPerSecond: Rate);
        using LiveTwin now = Counted(), next = Counted();
        Assert.Equal(2, made);
        Assert.False(now.CanBecome(next));
        Assert.False(now.Become(next));
        Assert.Equal(2, made);
    }

    // a tick is a frame here too: the notes are made by the test (MakeNotes) before the buffer that plays them
    private static (LiveTwin Twin, Told Told) Twin(long length = 1_000_000)
    {
        List<Told> made = [];
        LiveTwin twin = new(
            () =>
            {
                made.Add(new Told(length));
                return made[^1];
            },
            Rate, ownThread: false, ticksPerSecond: Rate);
        return (twin, made[0]);
    }

    private static float[] Hear(LiveTwin twin, int frames, long from = 0)
    {
        float[] all = new float[frames * 2];
        for (int at = 0; at < frames; at += 480)
        {
            twin.MakeNotes(from + at);
            twin.Render(all.AsSpan(at * 2, 960), 480, 2, from + at + 480);
        }

        return all;
    }

    [Fact]
    public void A_hit_that_starts_at_full_level_is_there_on_the_frame_of_its_key()
    {
        LiveKit kit = Kit(string.Empty);
        kit.NoteOn(10, 46, 127, 1000);
        float[] sound = Play(kit, 1440);
        Assert.Equal(0f, sound[999 * 2]);
        Assert.Equal(0.25f, sound[1000 * 2]);
    }

    [Fact]
    public void A_twin_gets_its_note_on_the_frame_of_the_key_and_the_pedal_holds_its_channel()
    {
        (LiveTwin twin, Told told) = Twin();
        using (twin)
        {
            twin.Control(1, 64, 127, 0);
            twin.NoteOn(1, 60, 100, 100);
            twin.NoteOn(2, 62, 100, 333);
            Assert.Empty(told.Notes);   // the thread of the key only leaves a message
            twin.NoteOff(1, 60, 400);
            twin.NoteOff(2, 62, 500);
            Hear(twin, 960);
            Assert.Equal(["100 on 60", "333 on 62", "500 off 62"], told.Notes);
            Assert.Equal(1, twin.Held);
            twin.Control(1, 64, 0, 1000);
            Hear(twin, 480, 960);
            Assert.Equal("1000 off 60", told.Notes[^1]);
            Assert.Equal(0, twin.Held);
        }
    }

    [Fact]
    public void A_twin_that_lost_a_message_lets_every_note_go()
    {
        (LiveTwin twin, Told told) = Twin();
        using (twin)
        {
            twin.NoteOn(1, 60, 100, 0);
            Hear(twin, 480);
            for (int i = 0; i < 2000; i++) twin.NoteOff(3, 5, 480);
            twin.NoteOff(1, 60, 480);
            Hear(twin, 480, 480);
            Assert.Equal(["0 on 60", "480 off 60"], told.Notes);
            Assert.Equal(0, twin.Held);
        }
    }

    [Fact]
    public void A_twin_does_not_play_a_key_of_long_ago()
    {
        (LiveTwin twin, Told told) = Twin();
        using (twin)
        {
            twin.NoteOn(1, 60, 100, 0);
            twin.MakeNotes(Rate);
            twin.Render(new float[960], 480, 2, Rate + 480);
            Assert.Empty(told.Notes);
        }
    }

    // the test twin gives a rising line, 8 steps a frame: read an octave up it rises twice as fast
    [Fact]
    public void The_wheel_reads_any_twin_faster_and_pressure_makes_it_louder()
    {
        (LiveTwin twin, _) = Twin();
        using (twin)
        {
            twin.NoteOn(1, 60, 100, 0);
            twin.Bend(1, 12, 0);
            Hear(twin, Rate / 2);   // the wheel has reached its place
            float[] bent = Hear(twin, 480, Rate / 2);
            Assert.InRange((bent[200] - bent[198]) * 32768, 15.7, 16.3);
            twin.Bend(1, 0, Rate);
            Hear(twin, Rate / 2, Rate);
            float[] plain = Hear(twin, 480, Rate * 3 / 2);
            Assert.InRange((plain[200] - plain[198]) * 32768, 7.7, 8.3);
            twin.Pressure = LivePressure.Volume;
            twin.Press(1, 60, 127, Rate * 2);
            Hear(twin, 480, Rate * 2);
            float[] pressed = Hear(twin, 480, (Rate * 2) + 480);
            Assert.InRange((pressed[200] - pressed[198]) * 32768, 15.4, 16.6);
        }
    }

    [Fact]
    public void A_worn_twin_is_replaced_when_no_key_is_down_and_nothing_is_allocated_on_the_way()
    {
        (LiveTwin twin, Told told) = Twin(length: 20_000);
        using (twin)
        {
            float[] buffer = new float[960];
            long time = 0;
            void Next()
            {
                time += 480;
                twin.Render(buffer, 480, 2, time);
            }

            twin.NoteOn(1, 60, 100, 0);
            twin.MakeNotes(0);
            Next();
            twin.Bend(1, 1, time);
            Next();
            long before = GC.GetAllocatedBytesForCurrentThread();
            for (int i = 0; i < 25; i++) Next();   // past the half of the take: a new twin is asked for
            Assert.Equal(0, GC.GetAllocatedBytesForCurrentThread() - before);
            twin.MakeNotes(time);   // the thread makes it
            Next();
            Assert.Equal(0, told.Restarts);
            long worn = told.Position;
            Next();
            Assert.True(told.Position > worn, "a key is down: the old twin plays on");
            twin.Bend(1, 0, time);
            twin.NoteOff(1, 60, time);
            twin.MakeNotes(time);
            Next();
            Next();
            worn = told.Position;
            before = GC.GetAllocatedBytesForCurrentThread();
            Next();
            Assert.Equal(0, GC.GetAllocatedBytesForCurrentThread() - before);
            Assert.Equal(worn, told.Position);   // the new one plays now
        }
    }

    // the take of a note: a rising line while it is held, then half of it for 480 frames, then silence
    private sealed class NoteTake(long held) : ISeekableInstrument
    {
        public string BlockType => "take";

        public int Channels => 1;

        public long LengthFrames => (held < 0 ? 100_000 : held) + 10_000;

        public long Position { get; private set; }

        public bool HasNoState => true;

        public void Render(Span<int> interleaved, int frames, int channels)
        {
            for (int i = 0; i < frames; i++, Position++)
            {
                long end = held < 0 ? long.MaxValue : held;
                interleaved[i] = Position < end ? 1000 + (int)(Position % 1000) : Position < end + 480 ? 500 : 0;
            }
        }

        public void Restart() => Position = 0;

        public bool SkipTo(long frame)
        {
            Position = frame;
            return true;
        }

        public long[] SaveState() => [];

        public void RestoreState(long[] values)
        {
        }

        public bool NoteOn(int pitch, int velocity) => false;

        public void NoteOff(int pitch)
        {
        }
    }

    // the key goes up at 4800; the release is made 30 ms (1440 frames) ahead, so the note ends at 6240 and its release at 6720
    [Fact]
    public void A_block_without_live_notes_gets_the_take_of_each_key_and_its_real_release()
    {
        List<long> asked = [];
        using LiveTakes takes = new(
            (_, _, held) =>
            {
                asked.Add(held);
                return new NoteTake(held);
            },
            Rate, mono: true, ownThread: false, ticksPerSecond: Rate);
        takes.NoteOn(1, 60, 100, 0);
        takes.NoteOff(1, 60, 4800);
        float[] sound = new float[9600 * 2];
        for (int at = 0; at < 9600; at += 480)
        {
            takes.MakeNotes(at);
            takes.Render(sound.AsSpan(at * 2, 960), 480, 2, at + 480);
        }

        Assert.Equal([-1, 6240], asked);
        for (int f = 0; f < 6240; f++) Assert.Equal((1000 + (f % 1000)) / 32768f, sound[f * 2], 6);
        Assert.Equal(500 / 32768f, sound[6240 * 2], 6);
        Assert.Equal(500 / 32768f, sound[6719 * 2], 6);
        Assert.Equal(0f, sound[6720 * 2]);
    }

    // the note that sounds keeps its own take, with the release of the values it was struck with, at the level of now; the next key has the new take
    [Fact]
    public void A_note_with_a_take_of_its_own_glides_to_another_level_and_keeps_its_release()
    {
        List<string> asked = [];
        LiveTakes Takes(string name, double level) => new(
            (_, _, held) =>
            {
                asked.Add(name + " " + (held < 0 ? "long" : "release"));
                return new NoteTake(held);
            },
            Rate, mono: true, ownThread: false, ticksPerSecond: Rate, level: level);
        using LiveTakes takes = Takes("old", 1), next = Takes("new", 0.25), unknown = Takes("unknown", 0);
        Assert.False(takes.Become(unknown));
        float[] sound = new float[14400 * 2];
        for (int at = 0; at < 14400; at += 480)
        {
            if (at == 0) takes.NoteOn(1, 60, 100, 0);
            if (at == 2400) Assert.True(takes.Become(next));
            if (at == 4800) takes.NoteOff(1, 60, at);
            if (at == 9600) takes.NoteOn(1, 60, 100, at);
            takes.MakeNotes(at);
            takes.Render(sound.AsSpan(at * 2, 960), 480, 2, at + 480);
        }

        Assert.Equal(["old long", "old release", "new long"], asked);
        int glide = Rate / 50;
        for (int f = 0; f < 6240; f++)
        {
            double level = 1 - (0.75 * Math.Clamp((f - 2400) / (double)glide, 0, 1));
            Assert.InRange(sound[f * 2] - ((1000 + (f % 1000)) / 32768.0 * level), -0.0002, 0.0002);   // the level moves a frame early
        }

        Assert.Equal(125 / 32768f, sound[6400 * 2], 6);   // its release
        Assert.Equal(0f, sound[9000 * 2]);
        Assert.Equal(1100 / 32768f, sound[(9600 + 100) * 2], 6);   // the take has its own level already
    }

    private sealed class Line : IStreamingInstrument
    {
        public string BlockType => "line";

        public int Channels => 1;

        public long LengthFrames => 1_000_000;

        public long Position { get; private set; }

        public void Render(Span<int> interleaved, int frames, int channels)
        {
            for (int i = 0; i < frames; i++, Position++) interleaved[i] = (int)(Position * 8);
        }

        public void Restart() => Position = 0;

        public bool NoteOn(int pitch, int velocity) => false;

        public void NoteOff(int pitch)
        {
        }
    }

    // each key has a take that rises 8 steps a frame: an octave up it rises twice as fast, and only on the channel of the wheel
    [Theory]
    [InlineData(1, 16)]
    [InlineData(2, 8)]
    public void The_wheel_bends_the_take_of_a_key_on_its_own_channel(int wheel, double steps)
    {
        using LiveTakes takes = new((_, _, _) => new Line(), Rate, mono: true, ownThread: false, ticksPerSecond: Rate);
        takes.NoteOn(1, 60, 100, 0);
        takes.Bend(wheel, 12, 0);
        float[] sound = new float[Rate / 2];
        long time = 0;
        for (int at = 0; at < 50; at++, time += 480)
        {
            takes.MakeNotes(time);
            Array.Clear(sound);   // a live sound is added to what is in the buffer
            takes.Render(sound.AsSpan(0, 960), 480, 2, time + 480);
        }

        Assert.InRange((sound[200] - sound[198]) * 32768, steps - 0.3, steps + 0.3);
    }

    [Fact]
    public void An_sfz_kit_cuts_by_the_groups_of_its_regions()
    {
        short[] ring = Flat(4800, 8192), tick = Flat(100, 8192);
        int[] voiceOf = [.. Enumerable.Repeat(-1, 128)];
        (voiceOf[46], voiceOf[42], voiceOf[49]) = (0, 1, 2);
        LiveKitVoice[] voices =
        [
            new("open", [64, 127], [(ring, ring), (ring, ring)]) { Regions = [(0, 0), (1, 0)] },   // the soft articulation is in no group
            new("hat", [127], [(tick, tick)]) { Regions = [(0, 1)] },
            new("crash", [127], [(ring, ring)]) { Regions = [(2, 0)] },
        ];
        bool Rings(int pitch, int velocity)
        {
            LiveKit kit = new(voices, voiceOf, string.Empty, 10, Rate, Rate);
            kit.NoteOn(10, pitch, velocity, 0);
            kit.NoteOn(10, 42, 127, 1000);
            return Play(kit, 4800)[2000 * 2] != 0;
        }

        Assert.False(Rings(46, 127));
        Assert.True(Rings(46, 64));
        Assert.True(Rings(49, 127));
    }

    [Fact]
    public void The_choke_groups_of_the_song_cut_and_a_voice_can_cut_itself()
    {
        short[] ring = Flat(4800, 8192), tick = Flat(100, 8192);
        int[] voiceOf = [.. Enumerable.Repeat(-1, 128)];
        (voiceOf[46], voiceOf[42]) = (0, 1);
        LiveKitVoice[] voices =
        [
            new("open", [127], [(ring, ring)]) { Group = "hats", Self = true }, new("hat", [127], [(tick, tick)]) { Cuts = "hats" },
        ];
        LiveKit kit = new(voices, voiceOf, string.Empty, 10, Rate, Rate);
        kit.NoteOn(10, 46, 127, 0);
        kit.NoteOn(10, 42, 127, 1000);
        Assert.Equal(0f, Play(kit, 4800)[2000 * 2]);
        LiveKit twice = new(voices, voiceOf, string.Empty, 10, Rate, Rate);
        twice.NoteOn(10, 46, 127, 0);
        twice.NoteOn(10, 46, 127, 1000);
        Assert.Equal(0.25f, Play(twice, 4800)[2000 * 2]);   // one of them, not two
    }
}
