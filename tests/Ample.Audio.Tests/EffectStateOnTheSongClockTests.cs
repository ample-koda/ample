using Ample.Audio.Streaming;
using Xunit.Abstractions;

namespace Ample.Core.Tests;

/// <summary>
/// The twins that follow the song's clock (the filter with a curve, a wobble or a peak, the tremolo, the fade) save and put back their state, so the segment
/// planner can start them at a bar line instead of at frame 0 (plan/pulse/segments-on-demand.md phase 3). A twin made from the same values that gets the saved
/// state makes, bit for bit, the frames the twin that ran on makes. Odd values are used throughout (100.3 Hz, 0.7 %, bars of 77777 samples, a take that
/// starts at bar 3), so that no cycle of a wave or a curve lines up with a bar line or with the buffer size.
/// </summary>
public sealed class EffectStateOnTheSongClockTests(ITestOutputHelper output)
{
    private const int Rate = 44100;
    private const int Channels = 2;
    private const int PerBar = 77777;   // odd: no wave of the song lines up with a bar line
    private const int Frames = 5 * PerBar;   // about 8.8 s
    private const string Curve = "auto(1:100.3, 2.3:4999.7, 3.6:301.1, 5.2:9000)";
    private const string Peak = "auto(1:0.7, 3:90.3, 4.4:12.9)";

    public static TheoryData<string, string, int> Twins => new()
    {
        // the two one-pole stages on a curve, both directions
        { "filter", "type=lowpass;cutoff=" + Curve, 1 },
        { "filter", "type=highpass;cutoff=" + Curve, 3 },
        // the two-pole filter: every shape, a steeper slope, a static and a drawn peak
        { "filter", "type=lowpass;slope=24;resonance=40.7 %;cutoff=100.3 Hz", 1 },
        { "filter", "type=highpass;resonance=0.7;cutoff=" + Curve, 2 },
        { "filter", "type=bandpass;resonance=55.5;cutoff=" + Curve, 3 },
        { "filter", "type=notch;slope=12;resonance=30.1;cutoff=" + Curve, 1 },
        { "filter", "type=lowpass;slope=48;resonance=" + Peak + ";cutoff=" + Curve, 4 },
        // the wobble, every shape, on the one-pole path and on the two-pole path, with an odd depth
        { "filter", "type=lowpass;cutoff=100.3 Hz;lfo_rate=1/8t;lfo_depth=1.7;lfo_shape=sine", 1 },
        { "filter", "type=highpass;cutoff=100.3 Hz;lfo_rate=1/4;lfo_depth=2.3;lfo_shape=triangle", 2 },
        { "filter", "type=lowpass;cutoff=100.3 Hz;lfo_rate=1/16t;lfo_depth=0.7;lfo_shape=saw;resonance=20.3", 3 },
        { "filter", "type=notch;cutoff=100.3 Hz;lfo_rate=1/2;lfo_depth=3.1;lfo_shape=square", 1 },
        { "filter", "type=bandpass;cutoff=" + Curve + ";lfo_rate=1/8;lfo_depth=1.1;resonance=" + Peak, 5 },
        // the filter with a model: a drawn cutoff and peak, a wobble, a comb with its line
        { "filter", "model=ladder;type=lowpass;slope=24;resonance=" + Peak + ";cutoff=" + Curve, 4 },
        { "filter", "model=diode;type=lowpass;cutoff=100.3 Hz;lfo_rate=1/8t;lfo_depth=1.7;drive=40;resonance=55.5", 2 },
        { "filter", "model=clean;type=comb+;cutoff=" + Curve + ";resonance=80", 1 },
        // the tremolo and the auto-pan: a sine, a triangle, a square, a gate pattern, a synced rate; a rate and a phase that no bar divides
        { "tremolo", "rate=0.7;depth=83;phase=33.3", 1 },
        { "tremolo", "rate=5.3;depth=61;shape=triangle;mode=autopan", 3 },
        { "tremolo", "rate=9.1;depth=100;shape=square;phase=71", 2 },
        { "tremolo", "shape=gate;pattern=x.xx..x.;sync=1/8;depth=77", 1 },
        { "tremolo", "sync=1/4t;depth=40;mode=autopan", 4 },
        { "tremolo", "sync=1/8d;depth=93;shape=saw-down;mode=autopan;law=equal-power;width=37", 2 },
        { "tremolo", "rate=2.9;depth=57;shape=saw-up;phase=12.7", 3 },
        // the fade: in and out, with a start and a length inside the take
        { "fade", "direction=in;start=1.3;length=2.1;shape=linear", 1 },
        { "fade", "direction=out;start=2.7;length=3.3;shape=exp", 3 },
    };

    private static StreamTiming Timing(int firstBar) => Ample.Testing.TwinTimings.Sixteen(firstBar, PerBar, Rate, Rate);

    private static IStreamingEffect Make(string type, string values, int firstBar)
    {
        Dictionary<string, string> map = values.Split(';', StringSplitOptions.RemoveEmptyEntries)
            .Select(p => p.Split('=', 2)).ToDictionary(p => p[0], p => p[1], StringComparer.Ordinal);
        return StreamingEffects.Create(type, n => map.GetValueOrDefault(n) ?? string.Empty, Rate, Channels, timing: Timing(firstBar))
            ?? throw new InvalidOperationException("no twin for " + type + " " + values);
    }

    // buffers of 377 frames (the planner's size, odd), with the take frame or without it
    private static void Run(IStreamingEffect fx, int[] buffer, int from, int to, bool takeFrame)
    {
        for (int at = from; at < to; at += 377)
        {
            int n = Math.Min(377, to - at);
            if (takeFrame) fx.Process(buffer.AsSpan(at * Channels, n * Channels), n, at);
            else fx.Process(buffer.AsSpan(at * Channels, n * Channels), n);
        }
    }

    [Theory]
    [MemberData(nameof(Twins))]
    [Trait("Speed", "Slow")]
    public void A_twin_made_again_that_gets_the_saved_state_makes_the_frames_of_the_one_that_ran_on(string type, string values, int firstBar)
    {
        // far from the start: the curves have moved, the memories are full, the wave is somewhere in its fourth lap
        int[] input = RetuneTests.Signal(Frames, 17);
        foreach (int cut in new[] { 5 * 377, (3 * PerBar) + 4321, (4 * PerBar) + 77 })
        {
            foreach (bool takeFrame in new[] { true, false })
            {
                int[] ran = (int[])input.Clone();
                IStreamingEffect a = Make(type, values, firstBar);
                IStatefulEffect sa = Assert.IsAssignableFrom<IStatefulEffect>(a);
                Run(a, ran, 0, cut, takeFrame);
                long[] saved = sa.SaveState();
                Run(a, ran, cut, Frames, takeFrame);

                IStreamingEffect b = Make(type, values, firstBar);
                ((IStatefulEffect)b).RestoreState(saved);
                int[] restored = (int[])input.Clone();
                Run(b, restored, cut, Frames, takeFrame);
                Assert.Equal(ran[(cut * Channels)..], restored[(cut * Channels)..]);
                if (cut == (3 * PerBar) + 4321 && takeFrame) output.WriteLine($"{type} ({values}): {saved.Length} longs");

                // the test can fail: a twin made again without the state does not make the same frames (a twin with no memory and the take frame given has none)
                bool memory = !takeFrame || type is "filter";
                if (!memory || cut == 5 * 377) continue;
                int[] cold = (int[])input.Clone();
                Run(Make(type, values, firstBar), cold, cut, Frames, takeFrame);
                Assert.NotEqual(ran[(cut * Channels)..], cold[(cut * Channels)..]);
            }
        }
    }

    [Theory]
    [MemberData(nameof(Twins))]
    public void A_twin_that_goes_on_from_a_saved_state_equals_one_that_ran_from_the_first_frame(string type, string values, int firstBar)
    {
        // the planner's own use: the state after bar N, then the frames of bar N+1 in its buffers, against the same frames rendered from frame 0
        int[] input = RetuneTests.Signal(Frames, 5);
        int bar = 3;
        int[] fromZero = (int[])input.Clone();
        Run(Make(type, values, firstBar), fromZero, 0, (bar + 1) * PerBar, true);

        IStreamingEffect warm = Make(type, values, firstBar);
        int[] scratch = (int[])input.Clone();
        Run(warm, scratch, 0, bar * PerBar, true);
        long[] state = ((IStatefulEffect)warm).SaveState();

        IStreamingEffect b = Make(type, values, firstBar);
        ((IStatefulEffect)b).RestoreState(state);
        int[] got = (int[])input.Clone();
        Run(b, got, bar * PerBar, (bar + 1) * PerBar, true);
        Assert.Equal(fromZero[(bar * PerBar * Channels)..((bar + 1) * PerBar * Channels)], got[(bar * PerBar * Channels)..((bar + 1) * PerBar * Channels)]);
    }

    [Theory]
    [InlineData("filter", "type=lowpass;slope=24;resonance=40.7 %;cutoff=100.3 Hz")]
    [InlineData("filter", "type=lowpass;cutoff=" + Curve)]
    [InlineData("tremolo", "rate=0.7;depth=83")]
    [InlineData("fade", "direction=in;start=1.3;length=2.1;shape=linear")]
    public void A_state_of_another_shape_is_refused_and_changes_nothing(string type, string values)
    {
        IStatefulEffect fx = (IStatefulEffect)Make(type, values, 1);
        long[] own = fx.SaveState();
        Assert.Throws<ArgumentException>(() => fx.RestoreState(new long[own.Length + 1]));
        Assert.Throws<ArgumentException>(() => fx.RestoreState(own[..^1]));
        Assert.Equal(own, fx.SaveState());
    }

    [Fact]
    public void The_saved_state_is_a_copy_and_the_derived_values_are_not_in_it()
    {
        // a cutoff that changes every buffer: the cached coefficient is asked for again after a restore, not saved
        int[] input = RetuneTests.Signal(Frames, 3);
        IStreamingEffect a = Make("filter", "type=lowpass;cutoff=" + Curve, 1);
        Run(a, input, 0, PerBar, true);
        long[] saved = ((IStatefulEffect)a).SaveState();
        long[] copy = [.. saved];
        Run(a, input, PerBar, 2 * PerBar, true);
        Assert.Equal(copy, saved);
        Assert.NotEqual(saved, ((IStatefulEffect)a).SaveState());
    }
}
