using Ample.Audio.Streaming;

namespace Ample.Serendipity.Tests;

/// <summary>Z94: the channel mode of a block (A01) in a live chain: mono folds as the build does, the other modes change nothing.</summary>
public sealed class ChannelFoldTests
{
    private sealed class Probe(bool keyed = false) : IKeyedStreamingEffect
    {
        public int Calls;
        public int KeyedCalls;

        public string BlockType => "probe";

        public bool Exact => true;

        public int LatencyFrames => 7;

        public void Process(Span<int> interleaved, int frames) => Calls++;

        public void Process(Span<int> interleaved, ReadOnlySpan<int> key, int frames, long takeFrame) => KeyedCalls++;

        public void Reset() => Calls = -100;

        public bool Keyed => keyed;
    }

    private sealed class Metered : IStreamingEffect, IGainReductionMeter
    {
        public string BlockType => "metered";

        public bool Exact => true;

        public int LatencyFrames => 0;

        public int LastGainQ15 => 1234;

        public void Process(Span<int> interleaved, int frames)
        {
        }

        public void Reset()
        {
        }
    }

    [Theory]
    [InlineData(1000, 3001, 2000)]
    [InlineData(-1000, 3001, 1000)]
    [InlineData(-5, -6, -5)]   // whole numbers truncate toward zero, as the build's (left + right) / 2
    [InlineData(32767, 32767, 32767)]
    public void A_frame_is_folded_to_the_sum_the_build_writes_on_both_channels(int left, int right, int expected)
    {
        int[] frame = [left, right];
        ChannelFold.Fold(frame, 1);
        Assert.Equal([expected, expected], frame);
    }

    [Fact]
    public void Only_the_mono_mode_of_a_two_channel_chain_wraps_the_twin()
    {
        Probe probe = new();
        Assert.Same(probe, ChannelFold.Wrap(probe, "auto", 2));
        Assert.Same(probe, ChannelFold.Wrap(probe, "stereo", 2));
        Assert.Same(probe, ChannelFold.Wrap(probe, "mono", 1));
        Assert.NotSame(probe, ChannelFold.Wrap(probe, "mono", 2));
    }

    [Fact]
    public void The_wrapper_folds_the_output_and_keeps_what_the_chain_asks_of_the_twin()
    {
        Probe probe = new();
        IStreamingEffect folded = ChannelFold.Wrap(probe, "mono", 2);
        Assert.Equal((7, true, "probe"), (folded.LatencyFrames, folded.Exact, folded.BlockType));
        int[] frame = [100, 300];
        folded.Process(frame, 1, 0);
        Assert.Equal([200, 200], frame);
        int[] second = [10, 30];
        ((IKeyedStreamingEffect)folded).Process(second, [0, 0], 1, 0);
        Assert.Equal(1, probe.KeyedCalls);
        Assert.Equal([20, 20], second);
        folded.Reset();
        Assert.Equal(-100, probe.Calls);
        Assert.IsNotAssignableFrom<IGainReductionMeter>(folded);   // a twin without a meter does not get one
    }

    [Fact]
    public void A_twin_with_a_meter_keeps_it_when_folded() =>
        Assert.Equal(1234, Assert.IsAssignableFrom<IGainReductionMeter>(ChannelFold.Wrap(new Metered(), "mono", 2)).LastGainQ15);

    [Theory]
    [InlineData("volume", false, "mono", true)]
    [InlineData("volume", true, "stereo", false)]
    [InlineData("eq", true, "auto", true)]
    [InlineData("volume", true, "auto", false)]   // the engine writes a volume as stereo (W25, OT)
    [InlineData("volume", false, "auto", false)]
    [InlineData("splitter", false, "stereo", false)]
    public void The_channel_mode_decides_whether_the_next_block_sees_mono(string type, bool monoIn, string mode, bool expected) =>
        Assert.Equal(expected, StreamingEffects.MonoAfter(type, _ => string.Empty, null, monoIn, mode));

    private sealed class Pair(int channels) : IStreamingInstrument
    {
        public string BlockType => "pair";

        public int Channels => channels;

        public long LengthFrames => 10;

        public long Position => 0;

        public void Render(Span<int> interleaved, int frames, int channels)
        {
            for (int i = 0; i < frames; i++) { interleaved[i * 2] = 100; interleaved[(i * 2) + 1] = 51; }
        }

        public void Restart() { }

        public bool NoteOn(int pitch, int velocity) => true;

        public void NoteOff(int pitch) { }
    }

    [Fact]
    public void A_stereo_instrument_twin_folds_to_mono_in_mono_mode_and_reports_one_channel()
    {
        IStreamingInstrument twin = ChannelFold.Wrap(new Pair(2), "mono");
        Assert.Equal(1, twin.Channels);
        int[] buffer = new int[4];
        twin.Render(buffer, 2, 2);
        Assert.Equal([75, 75, 75, 75], buffer);   // (100 + 51) / 2 = 75, as the build folds
    }

    [Theory]
    [InlineData("auto", 2)]
    [InlineData("stereo", 2)]
    [InlineData("mono", 1)]
    public void The_other_modes_and_a_mono_twin_are_left_alone(string mode, int channels)
    {
        IStreamingInstrument inner = new Pair(channels);
        Assert.Same(mode == "mono" && channels == 2 ? null : inner, mode == "mono" && channels == 2 ? null : ChannelFold.Wrap(inner, mode));
    }
}
