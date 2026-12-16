using Ample.Audio.Streaming;

namespace Ample.Audio.Tests;

/// <summary>
/// A normalize whose input has no take yet (Pulse, Neural Eclipse): it never measures a stand-in, plays at 0 dB, and moves to the measured gain in
/// <see cref="StreamingEffects.NormalizeStream.RampMs"/> from the next bar line once the measurement lands, without garbage on the audio thread.
/// </summary>
public sealed class NormalizeLaterTests
{
    private const int Rate = 44100;
    private const int Bar = 10_000;   // samples of a bar
    private static readonly StreamTiming Timing = Ample.Testing.TwinTimings.Sixteen(1, Bar, Rate, Rate);

    private static int[] Constant(int frames, int value) => [.. Enumerable.Repeat(value, frames * 2)];

    [Fact]
    public void A_provisional_normalize_plays_at_0_dB_and_moves_to_the_measured_gain_on_the_next_bar_line()
    {
        StreamingEffects.NormalizeStream stream = new(1, 2, Timing, provisional: true);
        Assert.False(stream.Exact);
        int[] first = Constant(4_000, 1000);
        stream.Process(first, 4_000);
        Assert.All(first, s => Assert.Equal(1000, s));   // 0 dB until it is measured

        stream.Retarget(2);   // the take landed in the middle of bar 1
        Assert.True(stream.Exact);
        int[] rest = Constant(6_000 + Rate, 1000);
        stream.Process(rest, 6_000 + Rate);
        Assert.Equal(1000, rest[2 * 5_999]);   // up to the bar line (frame 10000) nothing moves
        int ramp = Rate * StreamingEffects.NormalizeStream.RampMs / 1000;
        int half = 6_000 + (ramp / 2);
        Assert.InRange(rest[2 * half], 1400, 1600);   // halfway through the move
        Assert.Equal(2000, rest[2 * (6_000 + ramp)]);   // the measured gain after 50 ms
        Assert.Equal(2000, rest[^1]);
        for (int f = 6_001; f <= 6_000 + ramp; f++) Assert.True(rest[2 * f] >= rest[2 * (f - 1)], $"the move goes one way (frame {f})");
    }

    [Fact]
    public void A_jump_while_the_move_waits_plays_the_measured_gain_at_once()
    {
        StreamingEffects.NormalizeStream stream = new(1, 2, Timing, provisional: true);
        stream.Retarget(0.5);
        int[] some = Constant(100, 1000);
        stream.Process(some, 100);   // the move waits for the bar line
        stream.Reset();
        int[] after = Constant(10, 1000);
        stream.Process(after, 10);
        Assert.All(after, s => Assert.Equal(500, s));
    }

    [Fact]
    public void The_move_makes_no_garbage_on_the_audio_thread()
    {
        StreamingEffects.NormalizeStream stream = new(1, 2, Timing, provisional: true);
        int[] buffer = new int[512 * 2];
        stream.Process(buffer, 512);
        stream.Retarget(3);
        long before = GC.GetAllocatedBytesForCurrentThread();
        for (int i = 0; i < 200; i++) stream.Process(buffer, 512);
        Assert.Equal(before, GC.GetAllocatedBytesForCurrentThread());
    }

    [Fact]
    public void A_measurement_that_lands_reaches_every_stream_made_from_the_provisional_analysis_also_one_made_after()
    {
        NormalizeLater later = new();
        NormalizeAnalysis provisional = NormalizeAnalysis.Provisional(later);
        string Values(string name) => name == "peak" ? "-6" : string.Empty;
        IStreamingEffect early = StreamingEffects.Normalize(Values, provisional, 2);
        short[] loud = [.. Enumerable.Repeat((short)8000, 1000)];
        later.Land(StreamingEffects.Analyse([loud, loud], Rate, Ample.Audio.Engine.SampleMath.Legacy));
        later.Land(StreamingEffects.Analyse([new short[1000], new short[1000]], Rate, Ample.Audio.Engine.SampleMath.Legacy));   // a second one is ignored
        IStreamingEffect late = StreamingEffects.Normalize(Values, provisional, 2);
        foreach (IStreamingEffect effect in new[] { early, late })
        {
            int[] samples = Constant(10, 8000);
            effect.Process(samples, 10);   // no timing: the move starts at once
            effect.Process(samples = Constant(Rate, 8000), Rate);
            Assert.InRange(samples[^1], 16_000, 16_500);   // -6 dB peak of 8000: about twice
        }
    }
}
