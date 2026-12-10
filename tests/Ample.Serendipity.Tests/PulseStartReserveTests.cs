using Ample.Engine.Segments;
using Ample.Serendipity.Playback;
using Xunit.Abstractions;

namespace Ample.Serendipity.Tests;

// The start rule of Pulse through the output: the reserve of pulse.buffer and the start rule of the input are one criterion that can be reached.
// A fake clock (ms) drives both the input and the voice; a bar is 100 frames and a second is 1000 frames, so the ring of two 4-bar windows holds
// about one second, and pulse.buffer 10000 asks for ten: more than the ring can ever hold (a long song with short bars).
public sealed class PulseStartReserveTests(ITestOutputHelper output)
{
    private const long Bar = 100;
    private const int Rate = 1000;
    private const int Step = 10;   // frames per callback: 10 ms

    private static short Value(long frame, int channel) => unchecked((short)(((frame * 31) + (channel * 7) + 5) | 1));   // never 0: a zero sample is a gap

    private static string Key(long start, long end) => $"seg|{start}|{end}";

    private sealed class Rig
    {
        public Rig(long bars, int reserveMs, bool ringHoldsReserve = false)
        {
            SegmentPriming priming = new(SampleRate: Rate, HorizonSeconds: 10, MaxWaitSeconds: 8);
            long reserve = ringHoldsReserve ? (long)reserveMs * Rate / 1000 : 0;
            Input = new SegmentInput(Store, (a, b, _) => Key(a, b), bars * Bar, windowBars: 4, priming: priming, clock: () => Now / 1000.0, reserveFrames: reserve);
            Voice = new SegmentVoice(Input, Rate, Rate, 2, reserveMs, () => Now);
        }

        public long Now { get; set; }

        public SegmentStore Store { get; } = new(1 << 26, Bar, maxSegmentBars: 1);

        public SegmentInput Input { get; }

        public SegmentVoice Voice { get; }

        public long Published { get; set; }

        public void Publish(long bar)
        {
            long a = bar * Bar, b = a + Bar;
            short[][] samples = [new short[Bar], new short[Bar]];
            for (long f = a; f < b; f++)
            {
                samples[0][f - a] = Value(f, 0);
                samples[1][f - a] = Value(f, 1);
            }

            Store.Publish(Key(a, b), a, b, samples, Bar);
        }
    }

    private sealed record Played(double FirstAudio, double FirstDropout, long ReadyAtStart, string Reason)
    {
        public override string ToString() =>
            $"first audio {FirstAudio:0.00} s, first dropout {(FirstDropout < 0 ? "none" : $"{FirstDropout:0.00} s")}, {ReadyAtStart} frames ready at start, released by {Reason}";
    }

    // plays `seconds` at real time from the clock's now; `due(t)` says up to which bar (exclusive) the producer has published at t seconds since this call
    private static Played Play(Rig rig, double seconds, Func<double, long> due)
    {
        float[] buffer = new float[2 * Step];
        double first = -1, dropout = -1;
        for (int k = 0; k < seconds * 100; k++)
        {
            double t = k * 0.01;
            for (long until = due(t); rig.Published < until; rig.Published++) rig.Publish(rig.Published);
            while (rig.Input.Feed() == SegmentFeed.Filled)
            {
            }

            Array.Clear(buffer);
            rig.Voice.Render(buffer, Step);
            if (first < 0)
            {
                if (buffer.Any(v => v != 0)) first = t;
            }
            else if (dropout < 0 && buffer.Any(v => v == 0) && !rig.Input.Finished)
            {
                dropout = t;
            }

            rig.Now += Step;
        }

        return new Played(first, dropout, rig.Voice.LastStartFrames, rig.Voice.LastStartReason.ToString());
    }

    [Fact]
    public void A_reserve_larger_than_the_ring_starts_when_the_ring_is_full_not_after_the_patience()
    {
        Rig rig = new(bars: 2000, reserveMs: 10_000);   // 200 s of song, ring about 1 s
        rig.Voice.Seek(0);
        Played run = Play(rig, 30, _ => 2000);   // warm: every bar is there
        output.WriteLine("warm, pulse.buffer 10000: " + run);
        Assert.InRange(run.FirstAudio, 0, 0.5);
        Assert.Equal(-1, run.FirstDropout);
        Assert.Equal(nameof(PulseStartReason.Ceiling), run.Reason);
    }

    [Fact]
    public void A_cold_start_with_a_producer_faster_than_real_time_waits_for_the_full_ring_and_then_plays_on()
    {
        Rig rig = new(bars: 2000, reserveMs: 10_000);
        rig.Voice.Seek(0);
        Played run = Play(rig, 40, t => t < 0.5 ? 0 : 1 + (long)((t - 0.5) * 15));   // first bar at 0.5 s, then 1.5 x real time
        output.WriteLine("cold, 1.5 x real time, pulse.buffer 10000: " + run);
        Assert.InRange(run.FirstAudio, 0.5, 2);
        Assert.Equal(-1, run.FirstDropout);
    }

    [Fact]
    public void After_a_dropout_the_reserve_is_built_again_up_to_what_the_ring_holds()
    {
        Rig rig = new(bars: 2000, reserveMs: 10_000);
        rig.Voice.Seek(0);
        Played start = Play(rig, 8, _ => 40);   // 4 s of song, then the producer stalls: the ring runs dry
        Assert.True(start.FirstDropout > 0, "the stall gives a dropout: " + start);
        Played back = Play(rig, 30, _ => 2000);   // the producer is back and warm
        output.WriteLine($"start: {start}; after the stall: {back}");
        Assert.InRange(back.FirstAudio, 0, 0.5);
        Assert.Equal(nameof(PulseStartReason.Ceiling), back.Reason);
    }

    [Fact]
    public void Little_play_time_left_starts_with_the_rest_of_the_song()
    {
        Rig rig = new(bars: 2000, reserveMs: 10_000);
        rig.Voice.Seek((2000 - 5) * Bar);   // half a second left
        rig.Published = 2000 - 5;
        Played run = Play(rig, 3, _ => 2000);
        output.WriteLine("half a second left: " + run);
        Assert.InRange(run.FirstAudio, 0, 0.2);
        Assert.Equal(nameof(PulseStartReason.End), run.Reason);
    }

    [Fact]
    public void A_reserve_the_ring_can_hold_is_waited_for_in_full()
    {
        Rig rig = new(bars: 2000, reserveMs: 500);   // half a second fits in the ring
        rig.Voice.Seek(0);
        Played run = Play(rig, 20, t => t < 0.2 ? 0 : 1 + (long)((t - 0.2) * 12));   // 1.2 x real time
        output.WriteLine("cold, pulse.buffer 500: " + run);
        Assert.True(run.ReadyAtStart >= 500, run.ToString());
        Assert.Equal(nameof(PulseStartReason.Reserve), run.Reason);
        Assert.Equal(-1, run.FirstDropout);
    }

    [Fact]
    public void When_the_ring_is_made_for_the_reserve_a_cold_start_waits_for_all_of_it_and_plays_on()
    {
        Rig rig = new(bars: 2000, reserveMs: 10_000, ringHoldsReserve: true);   // as PulseSession makes it from pulse.buffer
        rig.Voice.Seek(0);
        Played run = Play(rig, 60, t => t < 0.5 ? 0 : 1 + (long)((t - 0.5) * 11));   // 1.1 x real time: too slow to start early
        output.WriteLine("cold, 1.1 x real time, pulse.buffer 10000, ring for the reserve: " + run);
        Assert.Equal(nameof(PulseStartReason.Reserve), run.Reason);
        Assert.True(run.ReadyAtStart >= 10_000, run.ToString());
        Assert.InRange(run.FirstAudio, 9, 11);
        Assert.Equal(-1, run.FirstDropout);
    }

    [Fact]
    public void Without_a_reserve_the_start_rule_of_the_input_alone_decides()
    {
        Rig rig = new(bars: 2000, reserveMs: 0);
        rig.Voice.Seek(0);
        Played run = Play(rig, 20, _ => 2000);
        output.WriteLine("warm, pulse.buffer 0: " + run);
        Assert.InRange(run.FirstAudio, 0, 0.1);
        Assert.Equal(-1, run.FirstDropout);
    }
}
