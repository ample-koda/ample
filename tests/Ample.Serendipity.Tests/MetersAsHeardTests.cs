using Ample.Audio.Streaming;
using Ample.Language;
using Ample.Serendipity.Playback;

namespace Ample.Serendipity.Tests;

/// <summary>
/// The meter of a block that is rendered ahead shows what is heard, not what was just rendered: through one ring and through two, for a branch that comes in on
/// a swap and one that several places read. Every tree is pulled here without a sound device; the sound is silent for a second and loud after it.
/// </summary>
[Collection(MeasuredAlone.Name)]
public sealed class MetersAsHeardTests : IDisposable
{
    private const int Rate = 48000;
    private const int Quiet = Rate;   // the frames of silence before the loud part
    private readonly int ringWas = FuseBranch.BackgroundMs;

    public MetersAsHeardTests() => FuseBranch.BackgroundMs = PlaybackSettings.RingMs(PlaybackSettings.DefaultStartBufferMs);

    public void Dispose() => FuseBranch.BackgroundMs = ringWas;

    [Fact]
    public void A_block_behind_a_ring_is_metered_when_it_is_heard()
    {
        using FuseWorkers pool = new(2);
        BlockMeter meter = new();
        FuseChainVoice root = new(Mix(Chain(meter), pool), []);
        Follows(root, meter);
    }

    [Fact]
    public void A_block_behind_two_rings_is_metered_when_it_is_heard()
    {
        using FuseWorkers pool = new(2);
        BlockMeter meter = new();
        FuseChainVoice inner = new(Mix(Chain(meter), pool), [("bus", new Cut(), new BlockMeter())]);
        FuseChainVoice root = new(Mix(inner, pool), []);
        Assert.Equal(2, root.Branches().Count);
        Follows(root, meter);
    }

    [Theory]
    [InlineData(3)]
    [InlineData(4)]
    [InlineData(5)]
    [InlineData(7)]   // as deep as the mixers of Transcendence
    public void A_block_behind_many_rings_is_metered_when_it_is_heard(int rings)
    {
        using FuseWorkers pool = new(2);
        BlockMeter meter = new();
        FuseChainVoice root = Nested(Chain(meter), rings, pool);
        AllFull(root, meter, rings);
        Follows(root, meter);
    }

    [Fact]
    public void A_block_behind_more_rings_than_the_meter_keeps_shows_the_oldest_level_it_has()
    {
        const int rings = 12;   // more than the meter has room for
        using FuseWorkers pool = new(2);
        BlockMeter meter = new();
        FuseChainVoice root = Nested(Chain(meter, quiet: 8 * Rate), rings, pool);
        try
        {
            AllFull(root, meter, rings);
            Play(root, 480);
            Assert.Equal(0f, meter.PeakOut);   // the first seconds are gone, the oldest that is kept is silent too; the loud part was rendered but lies far ahead
        }
        finally
        {
            root.RetireAll();
        }
    }

    [Fact]
    public void A_swap_in_a_branch_that_two_places_read_behind_three_rings_is_metered_when_it_is_heard()
    {
        using FuseWorkers pool = new(2);
        BlockMeter meter = new();
        SwapInput swap = new(Chain(new BlockMeter(), loud: false));
        SharedBranch shared = new(new FuseChainVoice(swap, [("pulse", new Cut(), new BlockMeter())]));
        FuseChainVoice first = shared.Tap("pulse"), second = shared.Tap("pulse");
        FuseChainVoice bus = new(Mix(pool, first, second), [("bus", new Cut(), new BlockMeter())]);
        FuseChainVoice root = Nested(bus, 2, pool);
        Assert.True(Full(root));
        Assert.True(swap.ComeIn(Chain(meter), swap.Frame, 0));
        Follows(root, meter);
    }

    [Fact]
    public void A_branch_that_comes_in_on_a_swap_is_metered_when_it_is_heard()
    {
        using FuseWorkers pool = new(2);
        BlockMeter meter = new();
        SwapInput swap = new(Chain(new BlockMeter(), loud: false));
        FuseChainVoice root = new(Mix(new FuseChainVoice(swap, [("pulse", new Cut(), new BlockMeter())]), pool), []);
        Assert.True(Full(root));
        Assert.True(swap.ComeIn(Chain(meter), swap.Frame, 0));   // the ring above it is full: a second of the stand-in is heard first
        Follows(root, meter);
    }

    [Fact]
    public void A_branch_that_two_places_read_is_metered_when_it_is_heard()
    {
        using FuseWorkers pool = new(2);
        BlockMeter meter = new();
        SharedBranch shared = new(Chain(meter));
        FuseChainVoice first = shared.Tap("comp"), second = shared.Tap("comp");
        FuseChainVoice root = new(Mix(pool, first, second), []);
        Follows(root, meter);
    }

    [Fact]
    public void The_reduction_and_the_spectrum_follow_what_is_heard_too()
    {
        using FuseWorkers pool = new(2);
        BlockMeter meter = new();
        FuseChainVoice root = new(Mix(Chain(meter), pool), []);
        try
        {
            Assert.True(Full(root));
            meter.Recent();   // the panel opens: from now on the output of the frames ahead is kept
            Play(root, Quiet - 4800);
            Assert.Equal(0, meter.ReductionDb!.Value, 2);
            Assert.All(meter.Recent(), s => Assert.Equal(0f, s));
            Play(root, 9600);
            Assert.Equal(6.02, meter.ReductionDb!.Value, 2);
            Play(root, Quiet / 2);   // the frames that were there before the panel opened have gone by
            Assert.All(meter.Recent(), s => Assert.Equal(0.25f, s, 3));
        }
        finally
        {
            root.RetireAll();
        }
    }

    [Fact]
    public void A_block_that_is_not_rendered_ahead_shows_its_last_buffer()
    {
        BlockMeter meter = new();
        FuseChainVoice root = Chain(meter);
        Assert.Equal(0, root.AheadOfHeard());
        Play(root, Quiet);
        Assert.Equal(0f, meter.PeakOut);
        Play(root, 480);
        Assert.Equal(0.25f, meter.PeakOut, 3);
    }

    [Fact]
    public void Every_block_of_a_chain_shows_the_peak_of_what_went_in_and_of_what_came_out()
    {
        // floats after 16-bit samples and the other way round, louder and softer, and the highest sample below zero
        Turn[] turns = [new(true, -1.7f), new(true, 0.3f), new(false, -0.5f), new(true, 3.9f), new(false, 1f), new(false, -0.7f)];
        BlockMeter[] meters = [.. turns.Select(_ => new BlockMeter())];
        FuseChainVoice root = new(new Step(true, 0), [.. turns.Select((t, i) => ("turn" + i, (IStreamingEffect)t, meters[i]))]);
        foreach (int frames in new[] { 480, 477, 1 })
        {
            Assert.Equal(frames, root.Pull(new int[frames * 2], frames));
            for (int i = 0; i < turns.Length; i++) Assert.Equal((i, turns[i].In, turns[i].Out), (i, meters[i].PeakIn, meters[i].PeakOut));
            if (frames > 1) Assert.True(turns[0].Out > turns[1].Out && turns[3].Out > turns[2].Out);   // every block has a level of its own
        }
    }

    // a level that changes from sample to sample, in floats or in 16-bit samples; it measures what it reads and gives in the plain way, in 16-bit steps
    private sealed class Turn(bool floats, float gain) : IFloatStreamingEffect
    {
        public string BlockType => "volume";

        public bool Exact => true;

        public int LatencyFrames => 0;

        public bool GivesFloat => floats;

        public float In { get; private set; }

        public float Out { get; private set; }

        public bool TakesFloat(bool inputIsFloat) => floats;

        public void ProcessFloat(Span<float> interleaved, int frames, long takeFrame)
        {
            In = Top(interleaved);
            for (int i = 0; i < interleaved.Length; i++) interleaved[i] *= gain * ((i % 13) + 1) / 13;
            Out = Top(interleaved);
        }

        public void Process(Span<int> interleaved, int frames)
        {
            In = Top(interleaved);
            for (int i = 0; i < interleaved.Length; i++) interleaved[i] = (int)(interleaved[i] * gain * ((i % 13) + 1) / 13);
            Out = Top(interleaved);
        }

        public void Reset()
        {
        }

        private static float Top(Span<float> samples)
        {
            int top = 0;
            foreach (float s in samples) top = Math.Max(top, Math.Abs((int)Ample.Audio.Engine.FloatTake.Round(s)));
            return Math.Min(1f, top / 32768f);
        }

        private static float Top(Span<int> samples)
        {
            int top = 0;
            foreach (int s in samples) top = Math.Max(top, Math.Abs(s));
            return Math.Min(1f, top / 32768f);
        }
    }

    // issue 3309: the strips of a mixer while a song plays live
    [Theory]
    [InlineData(1, false)]
    [InlineData(3, false)]
    [InlineData(1, true)]
    public void A_strip_of_a_mixer_is_metered_when_it_is_heard(int rings, bool floats)
    {
        using FuseWorkers pool = new(2);
        MixSource inner = new(Mixer(), Inputs(Chain(new BlockMeter())), workers: pool, floatTakes: floats);
        FuseChainVoice root = Nested(new FuseChainVoice(inner, [("bus", new Same(), new BlockMeter())]), rings, pool);
        Follows(root, Assert.Single(inner.Lanes).Meter);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void A_strip_shows_its_level_after_the_fader_and_nothing_when_it_is_muted(bool floats)
    {
        BlockNode mixer = Mixer(("gains", "0 -6 0"), ("pan", "c r c"), ("mutes", "off off on"));
        FuseChainVoice[] voices = [Chain(new BlockMeter(), quiet: 0), Chain(new BlockMeter(), quiet: 0), Chain(new BlockMeter(), quiet: 0)];
        MixSource mix = new(mixer, Inputs(voices), floatTakes: floats);
        Assert.Equal(["mix -> 0", "mix -> 1", "mix -> 2"], mix.Lanes.Select(l => l.Key));
        Play(new FuseChainVoice(mix, []), 480);
        Assert.Equal(0.25f, mix.Lanes[0].Meter.PeakOut, 3);
        Assert.InRange(mix.Lanes[1].Meter.PeakOut, 0.124f, 0.127f);   // 6 dB down; its pan is not in it, as in the strip of a song that was built
        Assert.Equal(0f, mix.Lanes[2].Meter.PeakOut);
        mix.Turn(Mixer(("gains", "-6 -6 0"), ("pan", "c r c"), ("mutes", "off off off")));
        Play(new FuseChainVoice(mix, []), 960);   // the turn is a ramp over the first buffer
        Assert.InRange(mix.Lanes[0].Meter.PeakOut, 0.124f, 0.127f);
        Assert.Equal(0.25f, mix.Lanes[2].Meter.PeakOut, 3);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void The_meters_of_the_strips_make_nothing_on_the_audio_thread(bool floats)
    {
        MixSource mix = new(Mixer(), Inputs(Chain(new BlockMeter(), quiet: 0), Chain(new BlockMeter(), quiet: 0)), floatTakes: floats);
        FuseChainVoice root = new(mix, []);
        int[] buffer = new int[480 * 2];
        for (int i = 0; i < 200; i++) root.Pull(buffer, 480);
        string? allocated = Ample.Testing.AudioThreadBytes.Steady(200, _ => root.Pull(buffer, 480));
        Assert.True(allocated is null, allocated);
        Assert.Equal(0.25f, mix.Lanes[1].Meter.PeakOut, 3);
    }

    private static BlockNode Mixer(params (string Name, string Value)[] values)
    {
        BlockNode node = new() { Type = "mixer", Name = "mix" };
        foreach ((string name, string value) in values) node.Parameters.Add(new Parameter(name, value, 0));
        return node;
    }

    private static Dictionary<string, FuseChainVoice> Inputs(params FuseChainVoice[] voices) =>
        voices.Select((v, i) => (v, i)).ToDictionary(x => "in" + (x.i + 1), x => x.v);

    // changes nothing: the output of the tree is the level of the strip
    private sealed class Same : IStreamingEffect
    {
        public string BlockType => "volume";

        public bool Exact => true;

        public int LatencyFrames => 0;

        public void Process(Span<int> interleaved, int frames)
        {
        }

        public void Reset()
        {
        }
    }

    // a chain behind so many rings, each a bus with a block of its own
    private static FuseChainVoice Nested(FuseChainVoice inner, int rings, FuseWorkers pool)
    {
        for (int i = 1; i < rings; i++) inner = new(Mix(inner, pool), [("bus" + i, new Cut(), new BlockMeter())]);
        return new(Mix(inner, pool), []);
    }

    // every ring down to the block is full, as after a while of playing: a second each
    private static void AllFull(FuseChainVoice root, BlockMeter meter, int rings)
    {
        Assert.True(Full(root));
        long wanted = rings * (long)Rate * 98 / 100;
        Assert.True(SpinWait.SpinUntil(() => meter.Chain!.AheadOfHeard() >= wanted, 20_000), $"only {meter.Chain!.AheadOfHeard()} of {wanted} frames are rendered ahead");
    }

    // plays the tree in buffers of 10 ms: the output and the meter become loud within a few buffers of each other
    private static void Follows(FuseChainVoice root, BlockMeter meter)
    {
        (int heardAt, int shownAt) = Loud(root, meter, 9 * Rate);
        // early by at most a chunk per ring (one that a worker is moving is in no ring) and the slot the level lies in; late by a buffer or two
        Assert.InRange(shownAt - heardAt, -(root.Branches(throughSwaps: true).Count + 1) * 512, 2 * 512);
    }

    // the frames at which the output and the meter became loud
    private static (int HeardAt, int ShownAt) Loud(FuseChainVoice root, BlockMeter meter, int most)
    {
        try
        {
            Assert.True(Full(root));
            int? heardAt = null, shownAt = null;
            int[] buffer = new int[480 * 2];
            for (int at = 0; at < most && (heardAt is null || shownAt is null); at += 480)
            {
                Pull(root, buffer);
                if (buffer.Any(s => s != 0)) heardAt ??= at;
                if (meter.PeakOut > 0.01f) shownAt ??= at;
            }

            Assert.NotNull(heardAt);
            Assert.NotNull(shownAt);
            Assert.Equal(0.25f, meter.PeakOut, 3);
            return (heardAt.Value, shownAt.Value);
        }
        finally
        {
            root.RetireAll();
        }
    }

    private static void Play(FuseChainVoice root, int frames)
    {
        int[] buffer = new int[480 * 2];
        for (int at = 0; at < frames; at += 480) Pull(root, buffer);
    }

    // off the audio thread: an empty ring is waited for
    private static void Pull(FuseChainVoice root, int[] buffer)
    {
        bool was = FuseWorkers.BeginWait();
        try
        {
            Assert.Equal(480, root.Pull(buffer, 480));
        }
        finally
        {
            FuseWorkers.EndWait(was);
        }
    }

    private static bool Full(FuseChainVoice root) => root.FillAhead(10_000);

    private static FuseChainVoice Chain(BlockMeter meter, bool loud = true, int quiet = Quiet) => new(new Step(loud, quiet), [("comp", new Cut(), meter)]);

    private static MixSource Mix(FuseChainVoice voice, FuseWorkers pool) => Mix(pool, voice);

    private static MixSource Mix(FuseWorkers pool, params FuseChainVoice[] voices) =>
        new(new BlockNode { Type = "mixer", Name = "mix" }, voices.Select((v, i) => (v, i)).ToDictionary(x => "in" + (x.i + 1), x => x.v), workers: pool);

    // half the level of what comes in, and it says so: 0 dB of reduction in silence, 6 dB in sound
    private sealed class Cut : IStreamingEffect, IGainReductionMeter
    {
        public string BlockType => "compressor";

        public bool Exact => true;

        public int LatencyFrames => 0;

        public int LastGainQ15 { get; private set; } = 32768;

        public void Process(Span<int> interleaved, int frames)
        {
            bool sound = false;
            foreach (ref int s in interleaved)
            {
                sound |= s != 0;
                s /= 2;
            }

            LastGainQ15 = sound ? 16384 : 32768;
        }

        public void Reset()
        {
        }
    }

    // a second of silence (or as long as it is told), then half of full scale
    private sealed class Step(bool loud, int quiet) : IFuseInput
    {
        private long at;

        public int Channels => 2;

        public TakeStream? FirstTake => null;

        public int SampleRate => Rate;

        public int Contiguous() => at < quiet ? (int)Math.Min(4096, quiet - at) : 4096;

        public long NextFrame() => at;

        public int Pull(Span<int> into, int frames)
        {
            into[..(frames * 2)].Fill(loud && at >= quiet ? 16384 : 0);
            at += frames;
            return frames;
        }

        public void ReadyNow()
        {
        }

        public void RetireAll()
        {
        }

        public void SeekTo(long to) => at = to;
    }
}
