using Ample.Audio.Streaming;
using Ample.Language;
using Ample.Serendipity.Playback;

namespace Ample.Serendipity.Tests;

/// <summary>
/// A start that runs out of time (<see cref="FuseChainVoice.Prime"/>): the input stops giving frames at a chosen one, so the time is always up at that point, on every computer.
/// It must not count as done, the place that is shown stays the place that will be heard, and what is left is made in bounded parts.
/// </summary>
public sealed class FusePrimeTests
{
    private const int Slice = 480, Speed = 4, Ahead = 9600;

    // Pins: the time was up after the warm-up and before the end of the look-ahead, and Prime said true; the first buffer then made all the rest at once
    [Theory]
    [InlineData(20000, 1000, 1000, 3000)]   // the warm-up is done, a part of the look-ahead is there
    [InlineData(20000, 1000, 1000, 0)]   // nothing of it
    [InlineData(20000, 1000, 400, 0)]   // stopped in the warm-up: it starts cold
    [InlineData(0, 1000, 0, 3000)]   // bar 1 has no warm-up
    [InlineData(0, 1000, 0, 0)]
    public void A_look_ahead_that_is_not_full_is_no_success_and_the_rest_comes_in_parts(int place, int warm, int warmed, int filled)
    {
        Stalling input = new() { Gives = warmed + filled };
        FuseChainVoice voice = new(input, [("look", new Late(Ahead), new BlockMeter())]) { WarmUpFrames = warm, WarmUpSpeed = Speed };
        Assert.False(voice.Prime(place, 60));
        Assert.Equal(place, voice.Position);

        input.Gives = long.MaxValue;
        AssertStartsAt(voice, [input], place);
    }

    [Theory]
    [InlineData(0)]
    [InlineData(20000)]
    public void A_look_ahead_that_is_full_leaves_nothing_for_the_first_buffer(int place)
    {
        Stalling input = new();
        FuseChainVoice voice = new(input, [("look", new Late(Ahead), new BlockMeter())]) { WarmUpFrames = 1000 };
        Assert.True(voice.Prime(place, 20000));
        Assert.Equal(place, voice.Position);
        long before = input.Pulled;
        int[] first = Play(voice, Slice);
        Assert.Equal(Slice, input.Pulled - before);
        Assert.Equal(Stalling.At(place), first[0]);
        Assert.Equal(place + Slice, voice.Position);
    }

    // Pins: a block that reads ahead in one input of a mixer was not filled at bar 1, nor after a start that ran out of time: its whole look-ahead went into one buffer
    [Theory]
    [InlineData(0, 0, false)]
    [InlineData(0, 3000, false)]
    [InlineData(20000, 400, false)]
    [InlineData(0, long.MaxValue, true)]
    [InlineData(20000, long.MaxValue, true)]
    public void A_look_ahead_under_a_mixer_is_part_of_the_start(int place, long gives, bool full)
    {
        Stalling early = new() { Gives = gives }, plain = new() { Silent = true };
        BlockNode mixer = new() { Type = "mixer", Name = "mix" };
        mixer.Parameters.Add(new Parameter("gains", "0 0", 0));
        MixSource mix = new(
            mixer,
            new Dictionary<string, FuseChainVoice> { ["in1"] = new(early, [("look", new Late(Ahead), new BlockMeter())]), ["in2"] = new(plain, []) });
        FuseChainVoice voice = new(mix, []) { WarmUpFrames = 1000, WarmUpSpeed = Speed };
        Assert.Equal(full, voice.Prime(place, full ? 20000 : 60));
        Assert.Equal(place, voice.Position);

        early.Gives = long.MaxValue;
        AssertStartsAt(voice, [early, plain], place);
        Assert.Equal(Ahead, early.Next - plain.Next);   // the two inputs are still at one place
    }

    // plays a second: silence first, then the song from the place, without a gap; no buffer costs more than its part and the place never leaves what is heard
    private static void AssertStartsAt(FuseChainVoice voice, Stalling[] inputs, int place)
    {
        long heard = 0;
        for (int buffer = 0; buffer < 100; buffer++)
        {
            long[] before = [.. inputs.Select(i => i.Pulled)];
            int[] got = Play(voice, Slice);
            for (int i = 0; i < inputs.Length; i++) Assert.InRange(inputs[i].Pulled - before[i], 0, (Speed + 2) * Slice);
            for (int f = 0; f < Slice; f++)
            {
                if (heard == 0 && got[2 * f] == 0) continue;
                Assert.Equal(Stalling.At(place + heard), got[2 * f]);
                heard++;
            }

            Assert.Equal(place + heard, voice.Position);
        }

        Assert.InRange(heard, 70 * Slice, 100 * Slice);
    }

    private static int[] Play(FuseChainVoice voice, int frames)
    {
        float[] buffer = new float[frames * 2];
        voice.Render(buffer, frames);
        return [.. buffer.Select(x => (int)Math.Round(x * 32768f))];
    }

    // a ramp that stops giving frames after so many
    private sealed class Stalling : IFuseInput
    {
        public long Gives { get; set; } = long.MaxValue;

        public bool Silent { get; init; }

        public long Pulled { get; private set; }

        public long Next { get; private set; }

        public int Channels => 2;

        public TakeStream? FirstTake => null;

        public int SampleRate => 48000;

        public static int At(long frame) => (int)(frame % 9000) + 1;

        public int Contiguous() => (int)Math.Min(1024, Math.Max(0, Gives - Pulled));

        public long NextFrame() => Contiguous() > 0 ? Next : -1;

        public int Pull(Span<int> into, int frames)
        {
            int n = Math.Min(frames, Contiguous());
            for (int f = 0; f < n; f++) into[2 * f] = into[(2 * f) + 1] = Silent ? 0 : At(Next + f);
            Next += n;
            Pulled += n;
            return n;
        }

        public void ReadyNow()
        {
        }

        public void RetireAll()
        {
        }

        public void SeekTo(long frame) => Next = frame;
    }

    // the sound comes out so many frames later, as the limiter's twin
    private sealed class Late(int frames) : IStreamingEffect
    {
        private readonly FrameDelay line = new(frames, 2);

        public string BlockType => "late";

        public bool Exact => true;

        public int LatencyFrames => frames;

        public void Process(Span<int> interleaved, int n) => line.Process(interleaved, n, frames);

        public void Reset() => line.Clear();
    }
}
