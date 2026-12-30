using System.IO;
using Ample.Audio.Engine;
using Ample.Audio.Streaming;
using Ample.Language;
using Ample.Serendipity.Playback;
using NAudio.Wave;

namespace Ample.Serendipity.Tests;

/// <summary>Z99: a live block whose take is longer than its input rings out over silence after the input, up to its own length, and then laps.</summary>
public sealed class TailedInputTests
{
    private const int Rate = 44100;
    private const int Length = 4000;
    private const int Total = 6000;

    /// <summary>An echo: adds what came in 1000 frames ago at half level (its tail is longer than its input).</summary>
    private sealed class Echo : IStreamingEffect
    {
        private readonly int[] line = new int[1000 * 2];
        private int at;

        public string BlockType => "echo";

        public bool Exact => true;

        public int LatencyFrames => 0;

        public void Process(Span<int> interleaved, int frames)
        {
            for (int i = 0; i < frames * 2; i++)
            {
                int old = line[at];
                line[at] = interleaved[i];
                interleaved[i] += old / 2;
                at = (at + 1) % line.Length;
            }
        }

        public void Reset()
        {
            Array.Clear(line);
            at = 0;
        }
    }

    private static TakeStream Take()
    {
        short[] samples = new short[Length];
        for (int i = 0; i < Length; i++) samples[i] = 8000;
        TakeStream take = new(new WaveFileReader(new MemoryStream(Wav.Encode(samples, Rate))), Rate, 2, "take");
        take.SetLoop(0, take.LengthFrames);
        return take;
    }

    private static float[] Play(FuseChainVoice voice, TakeStream take, int frames)
    {
        float[] all = new float[frames * 2];
        float[] buffer = new float[441 * 2];
        for (int at = 0; at < frames; at += 441)
        {
            int n = Math.Min(441, frames - at);
            while (take.Pump())
            {
            }

            Array.Clear(buffer);
            voice.Render(buffer, n);
            Array.Copy(buffer, 0, all, at * 2, n * 2);
        }

        return all;
    }

    [Fact]
    public void An_echo_rings_on_after_its_input_and_the_lap_is_the_targets_length()
    {
        using TakeStream take = Take();
        IFuseInput input = FuseChainHost.Tailed(new TakeInput(take), Total);
        TailedInput tailed = Assert.IsType<TailedInput>(input);
        Assert.Equal(Total, tailed.TotalFrames);
        FuseChainVoice voice = new(input, [("echo", new Echo(), new BlockMeter())]);
        Assert.Equal(Total, voice.LoopFrames);
        float[] heard = Play(voice, take, Total + 2000);
        float input0 = 8000 / 32768f;
        Assert.Equal(input0 * 1.5f, heard[2 * 2500], 3);   // the input and its echo
        Assert.Equal(input0 * 0.5f, heard[2 * 4500], 3);   // after the input: the echo alone rings on (its tail)
        Assert.Equal(0f, heard[2 * 5500], 3);   // the tail is over: silence up to the target's length
        Assert.Equal(input0, heard[2 * (Total + 500)], 3);   // the next lap starts at frame 0 of the input
    }

    // the build renders the last block over the length of its own take, which is longer here, and a block between is as long as what it reads. No list of types says which of them rings
    [Fact]
    public void A_block_between_ends_with_its_input_and_the_last_one_rings_on_whatever_its_type_is()
    {
        using TakeStream take = Take();
        FuseChainVoice voice = new(FuseChainHost.Tailed(new TakeInput(take), Total), [("between", new Echo(), new BlockMeter()), ("last", new Echo(), new BlockMeter())])
        {
            Echoes = new Dictionary<string, long>(),
        };
        float[] heard = Play(voice, take, Total);
        float input0 = 8000 / 32768f;
        Assert.Equal(input0 * 2.25f, heard[2 * 3500], 3);   // the input, twice through the echo
        Assert.Equal(input0 * 0.75f, heard[2 * 4500], 3);   // only the echo of the last one: with that of the one between it would be 1.25
        Assert.Equal(0f, heard[2 * 5500], 3);
    }

    [Fact]
    public void Without_a_longer_target_the_take_plays_as_it_is()
    {
        using TakeStream take = Take();
        TakeInput plain = new(take);
        Assert.Same(plain, FuseChainHost.Tailed(plain, Length));
        Assert.Same(plain, FuseChainHost.Tailed(plain, Length - 10));
    }

    [Fact]
    public void A_live_sum_under_a_longer_target_rings_out_in_silence_up_to_its_length_and_laps_after()
    {
        // the master's tail (tail on) over a live mixer: the sum is silent after its lap up to the master take's length, the echo after it rings out there
        using TakeStream take = Take();
        BlockNode mixer = new() { Type = "mixer", Name = "mix" };
        MixSource mix = new(mixer, new Dictionary<string, FuseChainVoice> { ["in1"] = new(new TakeInput(take), []) });
        Assert.Equal(Length, mix.LoopFrames);
        Assert.False(mix.RingOn(Length));   // a target that is not longer: no tail
        Assert.Equal(Length, mix.LoopFrames);
        Assert.True(mix.RingOn(Total));
        FuseChainVoice voice = new(mix, [("echo", new Echo(), new BlockMeter())]);
        Assert.Equal(Total, voice.LoopFrames);
        float[] heard = Play(voice, take, Total + 2000);
        float input0 = heard[2 * 500];
        Assert.True(input0 > 0.1f, $"the input is heard ({input0})");
        Assert.Equal(input0 * 1.5f, heard[2 * 2500], 3);   // the input and its echo
        Assert.Equal(input0 * 0.5f, heard[2 * 4500], 3);   // after the lap: the echo alone rings on over the silence of the sum
        Assert.Equal(0f, heard[2 * 5500], 3);   // up to the target's length
        Assert.Equal(input0, heard[2 * (Total + 500)], 3);   // the next lap starts at frame 0 of the input
    }

    [Fact]
    public void The_master_take_with_its_tail_is_cut_where_the_build_cuts_it()
    {
        // a bar of 1 s, a song of 1 bar and 30 tail bars (MasterTail.Bars); the sound rings 0.5 s past the song: the cut is there, not after the tail bars
        int bars = MasterTail.Bars(Rate, Rate);
        long frames = (long)(1 + bars) * Rate;
        short[] left = new short[frames], right = new short[frames];
        for (int i = 0; i < Rate * 3 / 2; i++) left[i] = right[i] = 8000;
        using WaveFileReader reader = new(new MemoryStream(StereoWav.Encode(new StereoBuffer(left, right), Rate)));
        Assert.Equal(Rate * 3 / 2, FuseChainHost.TailCut(reader, frames, Rate));
        Assert.Equal(Rate * 3 / 2, MasterTail.End([left, right], Rate, Rate));   // the build's rule over the whole take
        Assert.Equal(Rate * 10L, FuseChainHost.TailCut(reader, Rate * 10L, Rate));   // shorter than the tail bars: not a take with a tail
    }

    [Fact]
    public void A_seek_into_the_tail_of_a_live_sum_gives_silence_there_and_the_song_frame()
    {
        using TakeStream take = Take();
        BlockNode mixer = new() { Type = "mixer", Name = "mix" };
        MixSource mix = new(mixer, new Dictionary<string, FuseChainVoice> { ["in1"] = new(new TakeInput(take), []) });
        Assert.True(mix.RingOn(Total));
        mix.SeekTo(Total + 5000);   // a frame of the next lap, in its tail
        Assert.Equal(5000, mix.NextFrame());   // the frame of the tail: the master's dither is keyed by it
        int[] buffer = new int[2000 * 2];
        int got = mix.Pull(buffer, 2000);
        Assert.Equal(1000, got);   // up to the end of the tail
        Assert.All(buffer.AsSpan(0, got * 2).ToArray(), v => Assert.Equal(0, v));
    }

    [Fact]
    public void A_seek_into_the_tail_gives_silence_there_and_laps_after()
    {
        using TakeStream take = Take();
        TailedInput input = new(new TakeInput(take), Length, Total);
        input.SeekTo(5000);
        Assert.Equal(5000, input.NextFrame());
        int[] buffer = new int[2000 * 2];
        int got = input.Pull(buffer, 2000);
        Assert.Equal(1000, got);   // up to the end of the tail
        Assert.All(buffer.AsSpan(0, got * 2).ToArray(), v => Assert.Equal(0, v));

        // the take waits at its start for the next lap; its first chunk is read by the stream's feeder thread (or by this Pump), so the frame is known a moment later, not at once:
        // NextFrame is -1 while nothing is buffered (the voice is silent for that moment), and that is not a failure
        Assert.True(SpinWait.SpinUntil(() => { take.Pump(); return input.NextFrame() >= 0; }, TimeSpan.FromSeconds(5)), "the take did not become ready for its next lap");
        Assert.Equal(0, input.NextFrame());
    }
}
