using System.IO;
using Ample.Audio.Engine;
using Ample.Audio.Streaming;
using Ample.Stairway.Playback;
using NAudio.Wave;

namespace Ample.Stairway.Tests;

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

    [Fact]
    public void Without_a_longer_target_the_take_plays_as_it_is()
    {
        using TakeStream take = Take();
        TakeInput plain = new(take);
        Assert.Same(plain, FuseChainHost.Tailed(plain, Length));
        Assert.Same(plain, FuseChainHost.Tailed(plain, Length - 10));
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
