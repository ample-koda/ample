using System.IO;
using Ample.Language;
using Ample.Serendipity.Playback;
using NAudio.Wave;

namespace Ample.Serendipity.Tests;

/// <summary>
/// Z110 and Z111, the edges of reading ahead: a bare take on the audio thread that has not read far enough keeps its time (it gives silence and skips as
/// many frames when they come); a ring counts only the frames of the place it was asked for last; a ring knows the source of its chain for the hot set.
/// </summary>
public sealed class PulseRingEdgeTests
{
    private const int Rate = 44100;

    [Fact]
    public void A_bare_take_that_has_not_read_ahead_gives_silence_and_keeps_its_time()
    {
        using TakeStream take = Ramp(Rate * 4);
        take.FedByBranch = true;   // the feeder leaves it alone: the test reads ahead for it
        take.Pump();
        TakeInput input = new(take);
        FuseChainVoice voice = new(input, []);
        int ahead = take.Available * TakeStream.ChunkFrames;   // Available counts chunks
        int[] got = new int[ahead * 2];
        Assert.Equal(ahead, voice.Pull(got, ahead));   // what was read ahead
        Assert.Equal(Value(ahead - 1), got[(ahead - 1) * 2]);
        int[] gap = new int[1000 * 2];
        Assert.Equal(1000, voice.Pull(gap, 1000));   // the audio thread does not wait: silence, counted as frames
        Assert.All(gap, s => Assert.Equal(0, s));
        Assert.Equal(1000, input.Padded);
        take.Pump();
        int[] after = new int[500 * 2];
        Assert.Equal(500, voice.Pull(after, 500));
        Assert.Equal(Value(ahead + 1000), after[0]);   // in time: the frames of the gap were skipped
        Assert.Equal(Value(ahead + 1499), after[499 * 2]);
    }

    [Fact]
    public void A_test_that_plays_the_audio_thread_waits_for_the_whole_pull_not_only_for_Ready()
    {
        // FuseTimeTwinTests failed now and then under load: it waited for Ready (one frame there) and pulled 480, which ran into a chunk the feeder had
        // not read yet and got silence (Z110), so the effects heard a gap. ChainWait.Holds waits for the frames of the whole pull.
        using TakeStream take = Ramp(Rate * 4);
        take.FedByBranch = true;
        take.Pump();
        TakeInput input = new(take);
        FuseChainVoice voice = new(input, []);
        int chunks = take.Available;
        int[] got = new int[chunks * TakeStream.ChunkFrames * 2];
        int read = ((chunks - 1) * TakeStream.ChunkFrames) + 500;
        Assert.Equal(read, voice.Pull(got, read));   // 12 frames of the last chunk are left
        Assert.True(voice.Ready());
        Assert.False(ChainWait.Holds(voice, 480));
        Assert.True(ChainWait.Holds(voice, 12));
        int[] pull = new int[480 * 2];
        Assert.Equal(480, voice.Pull(pull, 480));   // what a pull after Ready alone gives: the rest is silence
        Assert.Equal(468, input.Padded);
        take.Pump();
        Assert.True(ChainWait.Holds(voice, 480));
    }

    [Fact]
    public void A_take_after_a_seek_waits_for_its_frames_instead_of_giving_silence()
    {
        using TakeStream take = Ramp(Rate * 4);
        take.FedByBranch = true;
        TakeInput input = new(take);
        FuseChainVoice voice = new(input, []);
        voice.SeekTo(20000);
        int[] got = new int[512 * 2];
        Assert.Equal(0, voice.Pull(got, 512));   // nothing read since the seek: the chain waits (a warm-up needs the real frames)
        Assert.Equal(0, input.Padded);
        take.Pump();
        Assert.Equal(512, voice.Pull(got, 512));
        Assert.Equal(Value(20000), got[0]);
    }

    // two takes without effects under one sum, and the file of one of them is read later than the other: after a jump, or when they just began to play. That one is silent until it
    // is read, and then it is where the other one is. A track that begins where it was asked stays behind the others until the next jump
    [Theory]
    [InlineData("mixer", 1, 0)]
    [InlineData("mixer", 2, 0)]
    [InlineData("mixer", 2, 20000)]
    [InlineData("mixer", 2, -1)]
    [InlineData("send", 1, 0)]
    [InlineData("send", 2, 0)]
    public void A_take_that_is_read_late_after_a_jump_is_in_time_with_the_others(string kind, int late, long place)
    {
        const int Buffer = 441, Missed = 3 * Buffer;
        using TakeStream first = Ramp(Rate * 4, side: 0), second = Ramp(Rate * 4, side: 1);
        TakeStream[] takes = [first, second];
        foreach (TakeStream take in takes) take.FedByBranch = true;   // the feeder leaves them alone: the test reads ahead for them
        // no workers here, and with them it is the same: a bare take gets no ring of its own
        Dictionary<string, FuseChainVoice> inputs = new() { ["in1"] = new(first, []), ["in2"] = new(second, []) };
        BlockNode node = new() { Type = kind, Name = "sum" };
        node.Parameters.Add(new Parameter("inputs", "2", 0));
        FuseChainVoice voice = new(kind == "send" ? new SendSource(node, inputs, sendOutput: false) : new MixSource(node, inputs), []);
        int[] got = new int[Buffer * 2];
        if (place >= 0)
        {
            foreach (TakeStream take in takes) Read(take);
            Assert.Equal(Buffer, voice.Pull(got, Buffer));
            Assert.Equal((got[0], got[^2]), (got[1], got[^1]));   // both sides sound the same while both are in time
            Assert.True(voice.Prime(place), "the jump was not ready");   // what a jump in the Studio does before the tree is heard
        }

        if (place < 0)
        {
            foreach (TakeStream take in takes) take.Seek(0);   // the feeder can have read one before the test took it over
        }

        Read(takes[2 - late]);
        for (int i = 0; i < Missed / Buffer; i++) Assert.Equal(Buffer, voice.Pull(got, Buffer));
        Assert.Equal(0, got[^(3 - late)]);   // not read yet
        Assert.NotEqual(0, got[^late]);
        Read(takes[late - 1]);
        Assert.Equal(Buffer, voice.Pull(got, Buffer));
        int behind = got[2 - late] - got[late - 1];   // the ramp goes up by one in a frame
        Assert.True(behind == 0, $"input {late} is {behind} frames behind the other one, after {Missed} frames that it was not read");
        Assert.Equal(got[^2], got[^1]);
    }

    // the key of a sidechain is pulled beside the sound it works on: a bare take as key that is read late is in time with that sound once it is there
    [Theory]
    [InlineData(0)]
    [InlineData(20000)]
    public void A_key_that_is_read_late_after_a_jump_is_in_time_with_its_sound(long place)
    {
        const int Buffer = 441, Missed = 3 * Buffer;
        using TakeStream main = Ramp(Rate * 4), side = Ramp(Rate * 4);
        main.FedByBranch = side.FedByBranch = true;
        Dictionary<string, FuseChainVoice> keys = new() { ["duck"] = new(side, []) };
        FuseChainVoice voice = new(main, [("duck", new HearsKey(), new BlockMeter())], keys: keys);
        int[] got = new int[Buffer * 2];
        Assert.True(voice.Prime(place), "the jump was not ready");
        Read(main);
        for (int i = 0; i < Missed / Buffer; i++) Assert.Equal(Buffer, voice.Pull(got, Buffer));
        Assert.All(got, s => Assert.Equal(0, s));   // the key is not read yet
        Read(side);
        Assert.Equal(Buffer, voice.Pull(got, Buffer));
        Assert.Equal(Value(place + Missed), got[0]);
    }

    // a sum with one input has nothing to stay in time with: its take waits for its frames as one that plays alone, and loses none of them
    [Theory]
    [InlineData("mixer")]
    [InlineData("send")]
    public void The_only_input_of_a_sum_waits_for_its_frames_after_a_jump(string kind)
    {
        const int Buffer = 441;
        int[] First(bool late)
        {
            using TakeStream take = Ramp(Rate * 4);
            take.FedByBranch = true;
            Dictionary<string, FuseChainVoice> inputs = new() { ["in1"] = new(take, []) };
            BlockNode node = new() { Type = kind, Name = "sum" };
            node.Parameters.Add(new Parameter("inputs", "1", 0));
            FuseChainVoice voice = new(kind == "send" ? new SendSource(node, inputs, sendOutput: false) : new MixSource(node, inputs), []);
            int[] got = new int[Buffer * 2];
            Assert.True(voice.Prime(20000), "the jump was not ready");
            if (late) Assert.Equal(Buffer, voice.Pull(got, Buffer));   // not read yet
            Read(take);
            Assert.Equal(Buffer, voice.Pull(got, Buffer));
            return got;
        }

        int[] inTime = First(late: false);
        Assert.Contains(inTime, s => s != 0);
        Assert.Equal(inTime, First(late: true));
    }

    // a jump while takes without effects play: their rings are full of the old place, and nobody drops that before the first pull. The feeder is left to do its work here
    [Theory]
    [InlineData(1, 0)]
    [InlineData(1, 20000)]
    [InlineData(2, 0)]
    [InlineData(2, 20000)]
    public void The_first_buffer_after_a_jump_is_not_silent(int tracks, long place)
    {
        const int Buffer = 441;
        List<TakeStream> takes = [.. Enumerable.Range(0, tracks).Select(k => Ramp(Rate * 4, side: tracks == 1 ? null : k))];
        try
        {
            FuseChainVoice voice = Playing(takes);
            Assert.True(voice.Prime(place), "the jump was not ready");
            int[] got = new int[Buffer * 2];
            Assert.Equal(Buffer, voice.Pull(got, Buffer));
            if (tracks == 1) Assert.Equal(Value(place), got[0]);
            Assert.True(got[0] != 0 && got[1] != 0, $"silent after the jump: {got[0]}, {got[1]}");
        }
        finally
        {
            foreach (TakeStream take in takes) take.Dispose();
        }
    }

    // the same for a tree that comes in on a bar line: until then nothing pulls it
    [Theory]
    [InlineData(1)]
    [InlineData(2)]
    public void A_tree_that_waits_for_its_bar_line_is_not_silent_when_it_comes_in(int tracks)
    {
        const int Buffer = 441, Line = 10 * Buffer;
        List<TakeStream> takes = [.. Enumerable.Range(0, tracks).Select(k => Ramp(Rate * 4, side: tracks == 1 ? null : k))];
        try
        {
            FuseChainVoice voice = Playing(takes);
            Assert.True(voice.Prime(20000), "the jump was not ready");
            voice.Playing = true;
            QuantizedStart waits = new(voice, Line, 2);
            float[] got = new float[Buffer * 2];
            for (int at = 0; at <= Line; at += Buffer)
            {
                Array.Clear(got);
                waits.BufferStartsAt(at);
                waits.Render(got, Buffer);
                if (at < Line) Assert.All(got, s => Assert.Equal(0, s));
            }

            Assert.True(got[0] != 0 && got[1] != 0, $"silent on its bar line: {got[0]}, {got[1]}");
        }
        finally
        {
            foreach (TakeStream take in takes) take.Dispose();
        }
    }

    // a take, or a mixer of takes, that has played a buffer and whose takes are read far ahead, as while a song plays
    private static FuseChainVoice Playing(List<TakeStream> takes)
    {
        FuseChainVoice voice;
        if (takes.Count == 1) voice = new(takes[0], []);
        else
        {
            BlockNode node = new() { Type = "mixer", Name = "sum" };
            node.Parameters.Add(new Parameter("inputs", "2", 0));
            voice = new(new MixSource(node, new Dictionary<string, FuseChainVoice> { ["in1"] = new(takes[0], []), ["in2"] = new(takes[1], []) }), []);
        }

        System.Diagnostics.Stopwatch clock = System.Diagnostics.Stopwatch.StartNew();
        while (takes.Any(t => t.Available < 40))
        {
            Assert.True(clock.ElapsedMilliseconds < 5000, "the takes were not read");   // test-pattern-ok: a generous liveness bound
            Thread.Sleep(1);   // test-pattern-ok: the feeder reads on a thread of its own
        }

        int[] got = new int[441 * 2];
        Assert.Equal(441, voice.Pull(got, 441));
        return voice;
    }

    [Fact]
    public void A_ring_does_not_count_the_frames_of_before_a_seek_as_filled()
    {
        using FuseWorkers pool = new(0);
        Counting source = new();
        FuseChainVoice chain = new(source, [("pass", new Keep(), new BlockMeter())]);
        FuseBranch ring = new(chain, pool, 512);
        try
        {
            source.During = () => ring.SeekTo(5000);   // the reader asks for another place while the writer pulls the old one
            Assert.True(ring.TryFill());   // a chunk of the old place is written after the seek
            source.During = null;
            Assert.True(ring.TryFill());   // the worker moves the chain; the ring holds only the stale chunk
            Assert.True(ring.Filling, "a ring that holds only frames of before the seek is still filling");
            Assert.True(ring.FillUp(2000, reads: true), "the ring did not fill at the new place");
            int[] got = new int[100 * 2];
            Assert.Equal(100, ring.Read(got, 100));
            Assert.Equal(5000, got[0]);   // the new place
        }
        finally
        {
            ring.RetireAll();
        }
    }

    [Fact]
    public void A_ring_is_hot_when_the_source_of_its_chain_is_being_edited()
    {
        using FuseWorkers pool = new(0);
        FuseChainVoice chain = new(new Counting(), [("tone", new Keep(), new BlockMeter())]) { SourceBlock = "lead" };
        FuseBranch ring = new(chain, pool, 4096);
        try
        {
            Assert.Contains("lead", ring.Blocks);
            Assert.Equal(1, FuseBranch.MarkHot([ring], ["lead"]));
            Assert.True(ring.Hot);
        }
        finally
        {
            ring.RetireAll();
        }
    }

    // a branch that is not made in time has a silent stand-in without names; the ring above it was made then
    [Fact]
    public void A_ring_is_hot_for_what_came_in_after_it_was_made()
    {
        using FuseWorkers pool = new(0);
        SwapInput swap = new(new FuseChainVoice(new Counting(), []));
        FuseBranch ring = new(PulseProject.Outer("level", swap, mono: false), pool, 4096);
        try
        {
            Assert.Equal(0, FuseBranch.MarkHot([ring], ["lead"]));
            FuseChainVoice made = new(new Counting(), [("tone", new Keep(), new BlockMeter())]) { SourceBlock = "lead" };
            Assert.True(swap.ComeIn(made, 0, 0));
            swap.TakeIn();
            Assert.Same(made, swap.Current);
            Assert.Equal(1, FuseBranch.MarkHot([ring], ["lead"]));
            Assert.True(ring.Interactive);
            Assert.Equal(1, FuseBranch.MarkHot([ring], ["tone"]));
        }
        finally
        {
            ring.RetireAll();
        }
    }

    // a value that is turned before the branch is made, and one that is turned before it is heard
    [Fact]
    public void A_branch_takes_what_was_turned_before_it_came_in()
    {
        AmpleDocument Doc(int gain) => Parser.Parse($"composition \"t\" {{ ample 4 }}\n\nvolume level {{\n  gain {gain}\n}}\n", PortsFakes.Spec.Value, new ParseOptions());
        List<string> asked = [];
        FuseChainVoice made = new(new Counting(), [("level", new Keep(), new BlockMeter())]);
        made.Makers["level"] = (_, values, _) =>
        {
            asked.Add(values("gain"));
            return new Keep();
        };
        bool told = false;
        made.Heard = () => told = true;
        TreeTurns turns = new();
        void Turn(int gain) => turns.Keep(Doc(gain).Blocks.Single(b => b.Name == "level"), _ => gain.ToString(System.Globalization.CultureInfo.InvariantCulture), "stereo");
        Turn(-12);
        Turn(-20);
        turns.Follow(made);
        Assert.Equal("-20", Assert.Single(asked));
        Turn(-30);
        made.Heard!();
        Assert.True(told);
        Assert.Equal("-20 -30", string.Join(' ', asked));
        made.Heard!();
        Assert.Equal(3, asked.Count);
    }

    // the window turns the same knob while an older value of it is given to the branch: the branch ends with the newest one
    [Fact]
    public void A_value_that_is_turned_while_an_older_one_is_given_is_the_one_that_stays()
    {
        BlockNode node = Parser.Parse("composition \"t\" { ample 4 }\n\nvolume level {\n  gain 0\n}\n", PortsFakes.Spec.Value, new ParseOptions()).Blocks.Single(b => b.Name == "level");
        List<string> asked = [];
        FuseChainVoice made = new(new Counting(), [("level", new Keep(), new BlockMeter())]);
        made.Makers["level"] = (_, values, _) =>
        {
            string value = values("gain");
            asked.Add(value);
            return new Keep();
        };
        TreeTurns turns = new();
        bool between = false;
        string Older(string name)
        {
            if (!between)
            {
                between = true;
                turns.Keep(node, Newer, "stereo");
                made.Turn(node, Newer, "stereo");
            }

            return "-12";
        }

        turns.Keep(node, Older, "stereo");
        turns.Follow(made);
        Assert.Equal("-30 -12", string.Join(' ', asked));   // one look: a knob that goes on turning does not keep the branch out
        made.Heard!();   // the newer one was given first, by the window: without another look the older one would be the last
        Assert.Equal("-30 -12 -30", string.Join(' ', asked));

        static string Newer(string name) => "-30";
    }

    // reads ahead for a take the feeder leaves alone: the pieces of before a jump go first, or they fill the ring
    private static void Read(TakeStream take)
    {
        take.ReadyNow();
        take.Pump();
    }

    private static int Value(long frame) => (int)(frame % 20000) - 10000;

    // a take whose frame f carries Value(f) in both channels, or in one with silence in the other, looping over its length
    private static TakeStream Ramp(int frames, int? side = null)
    {
        using MemoryStream bytes = new();
        using (WaveFileWriter writer = new(bytes, new WaveFormat(Rate, 16, 2)))
        {
            short[] pcm = new short[frames * 2];
            for (int f = 0; f < frames; f++)
            {
                if (side is null or 0) pcm[2 * f] = (short)Value(f);
                if (side is null or 1) pcm[(2 * f) + 1] = (short)Value(f);
            }

            writer.WriteSamples(pcm, 0, pcm.Length);
        }

        TakeStream take = new(new WaveFileReader(new MemoryStream(bytes.ToArray())), Rate, 2, "ramp");
        take.SetLoop(0, take.LengthFrames);
        return take;
    }

    // an input whose frame f carries f in both channels; it can run something while it is pulled
    private sealed class Counting : IFuseInput
    {
        private long frame;

        public Action? During { get; set; }

        public int Channels => 2;

        public TakeStream? FirstTake => null;

        public int SampleRate => Rate;

        public int Contiguous() => 4096;

        public long NextFrame() => frame;

        public int Pull(Span<int> into, int frames)
        {
            During?.Invoke();
            for (int f = 0; f < frames; f++) into[2 * f] = into[(2 * f) + 1] = (int)(frame + f);
            frame += frames;
            return frames;
        }

        public void ReadyNow()
        {
        }

        public void RetireAll()
        {
        }

        public void SeekTo(long to) => frame = to;
    }

    // a keyed block that gives its key
    private sealed class HearsKey : Ample.Audio.Streaming.IKeyedStreamingEffect
    {
        public string BlockType => "compressor";

        public bool Exact => true;

        public int LatencyFrames => 0;

        public void Process(Span<int> interleaved, int frames) => interleaved[..(frames * 2)].Clear();

        public void Process(Span<int> interleaved, ReadOnlySpan<int> key, int frames, long takeFrame) => key[..(frames * 2)].CopyTo(interleaved);

        public void Reset()
        {
        }
    }

    private sealed class Keep : Ample.Audio.Streaming.IStreamingEffect
    {
        public string BlockType => "keep";

        public bool Exact => true;

        public int LatencyFrames => 0;

        public void Process(Span<int> interleaved, int frames)
        {
        }

        public void Reset()
        {
        }
    }
}
