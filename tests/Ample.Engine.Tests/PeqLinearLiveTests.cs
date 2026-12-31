using Ample.Audio.Engine;
using Ample.Audio.Streaming;
using Ample.Language;
using Xunit.Abstractions;

namespace Ample.Core.Tests;

/// <summary>
/// The live linear phase of the peq 2.0 against the build, with fixed bands and with bands that move, in ample 2 (steps of 16 bits), 3 and 4: from the first frame
/// in buffers of any size, after a jump, and over a loop that rings on. The live filter is the build's in smaller pieces, so a float may differ in its last bits.
/// </summary>
public sealed class PeqLinearLiveTests(ITestOutputHelper output)
{
    // a second of sound: the build of a band that moves works out a filter every 256 frames; the long filter needs more past than that before a jump
    private const int Rate = LiveTwinRig.Rate, Bar = 14700, LongBar = 44100;

    // the last bits of a float near full scale
    private const double Bits = 2.5e-7;

    private const string Two = "  band 1 { type lowcut  slope 24  hz 90 Hz }\n  band 2 { type peak  hz 900 Hz  gain 7 dB  q 2 }\n";

    private const string Moves = "  band 1 { type peak  hz auto(1:300, 4:5000)  gain auto(1:-9, 2:9, 4:-3)  q 1.5 }\n";

    private const string Listens = "  band 1 { type peak  hz 700 Hz  gain -12 dB  q 1  dynamic above  threshold -30 dB  ratio 4  attack 2 ms  release 10 ms }\n";

    private static readonly LiveTwinRig.Sound Tone = Make(3 * Bar), LongTone = Make(3 * LongBar);

    private static LiveTwinRig.Sound Make(int frames)
    {
        float[] left = new float[frames], right = new float[frames];
        for (int i = 0; i < frames; i++)
        {
            double loud = i / (Rate / 16) % 3 == 0 ? 0.5 : 0.12, t = 2 * Math.PI * i / Rate;   // sample-math-ok: test input only
            left[i] = (float)(loud * ((0.6 * Math.Sin(220.3 * t)) + (0.3 * Math.Sin(5100.3 * t))));   // sample-math-ok: test input only
            right[i] = (float)(loud * ((0.6 * Math.Sin(331.7 * t)) + (0.3 * Math.Sin(890.1 * t))));   // sample-math-ok: test input only
        }

        return new LiveTwinRig.Sound(left, right);
    }

    private static string Phase(string quality, bool follow = false) => $"  phase {{ mode linear  quality {quality}{(follow ? "  follow-curves on" : string.Empty)} }}\n";

    private static BlockNode Block(string lines, int version) => Parser.Parse(
        $"composition \"x\" {{ ample {version}  tempo 240  master-seed 7 }}\n\npeq b {{\n{lines}}}\n", EngineRig.Spec).Blocks.Single(b => b.Name == "b");

    private static LiveTwinRig.Place At(int version, int bar = Bar) => new(version, version >= 3, bar, 3);

    private static int Memory(BlockNode block, int version) =>
        StreamingEffects.MemoryOf("peq", LiveTwinRig.Reader(block, version), Rate, new EffectSections(block.Sections, EngineRig.Spec.Templates["peq"].Sections));

    public static TheoryData<string, int, string> Cases()
    {
        (string Name, string Lines)[] songs =
        [
            ("low", Phase("low") + Two),
            ("medium", Phase("medium") + Two + "  output { gain -3 dB }\n"),
            ("high", Phase("high") + Two),
            ("left and side", Phase("low") + "  band 1 { type highshelf  hz 3000 Hz  gain 6 dB  stereo side }\n  band 2 { type peak  hz 300 Hz  gain -8 dB  stereo left }\n"),
            ("two moving", Phase("low", true) + Moves),
            ("two moving, medium", Phase("medium", true) + Moves + "  band 2 { type lowcut  hz 60 Hz }\n"),
            ("dynamic", Phase("low", true) + Listens),
            ("dynamic with a moving place", Phase("low", true) + Listens.Replace("hz 700 Hz", "hz auto(1:400, 4:1400)", StringComparison.Ordinal)),
            ("dynamic mid, moving side", Phase("low", true) + Listens.Replace("dynamic", "stereo mid  dynamic", StringComparison.Ordinal)
                + "  band 2 { type peak  hz auto(1:300, 4:5000)  gain 6 dB  stereo side }\n"),
        ];
        TheoryData<string, int, string> data = [];
        foreach ((string name, string lines) in songs) foreach (int version in name.StartsWith("dynamic", StringComparison.Ordinal) ? new[] { 2, 4 } : [2, 3, 4]) data.Add(name, version, lines);
        return data;
    }

    [Theory]
    [MemberData(nameof(Cases))]
    public async Task Linear_phase_is_the_build_from_the_start_after_a_jump_and_over_a_loop(string name, int version, string lines)
    {
        (int bar, LiveTwinRig.Sound tone) = name == "high" ? (LongBar, LongTone) : (Bar, Tone);
        int frames = 3 * bar;
        BlockNode block = Block(lines, version);
        LiveTwinRig.Place place = At(version, bar);
        IStreamingEffect twin = LiveTwinRig.Twin(block, place, tone) ?? throw new InvalidOperationException(name + " has no live form");
        Assert.True(twin.Exact);
        (float[] Left, float[] Right) built = await LiveTwinRig.BuildAsync(block, place, tone);
        Assert.Contains(Enumerable.Range(0, frames), i => Math.Abs(built.Left[i] - tone.Left[i]) > 0.01);   // sample-math-ok: a check that the block does something
        int late = twin.LatencyFrames, memory = Memory(block, version);
        double limit = version >= 3 ? Bits : 0;
        List<string> wrong = [];

        void Compare(string when, long from, params (long From, long To, int[] Sizes)[] parts)
        {
            twin.Reset();
            float[] left = new float[frames + late], right = new float[frames + late];
            foreach ((long a, long b, int[] sizes) in parts) LiveTwinRig.Play(twin, place.Floats, tone, a, b, sizes, left, right);
            // the build ends its last filters at the last frame of the take, which a live chain does not know: half a filter before the end is compared
            (float[] Left, float[] Right) heard = (built.Left[..^late], built.Right[..^late]);
            double worst = LiveTwinRig.Worst(heard, left, right, from, late);
            output.WriteLine($"{name}, ample {version}, {when}: largest distance {worst:0.0E+0}, late {late}, memory {memory}");
            if (worst > limit) wrong.Add($"{when} ({worst:0.0E+0}): {LiveTwinRig.Differs(heard, left, right, from, late)}");
        }

        Compare("from the start", 0, (0, frames, [441, 1, 64, 1024, 7, 480]));
        Compare("over a loop", bar + memory, (0, (2 * bar) + 4321, [512]), (bar, frames, [512]));
        foreach (long to in new[] { bar + 777L, bar + 7345L }) Compare("after a jump to " + to, to, (Math.Max(0, to - memory), frames, [512]));
        Assert.True(wrong.Count == 0, $"{name}, ample {version}: " + string.Join("; ", wrong));
    }

    [Theory]
    [InlineData("low", 44100)]
    [InlineData("medium", 48000)]
    [InlineData("high", 44100)]
    public void The_quick_filter_is_the_filter_of_the_build(string quality, int rate)
    {
        PeqRenderer.BandTwo Band(string type, int slope, double hz, double gain, double q) => new(type, slope, "stereo", "off", 0, 1, 0, 0, null, hz, null, gain, null, q);
        PeqRenderer.BandTwo[][] sets = [[], [Band("peak", 12, 731.3, 6.7, 1.9)], [Band("lowcut", 48, 90, 0, 0.7), Band("tilt", 12, 1000, -5, 1), Band("highshelf", 12, 7000, 9, 0.7)]];
        foreach (PeqRenderer.BandTwo[] bands in sets)
        {
            Assert.Equal(
                PeqLinear.Kernel(bands, quality, rate).Select(BitConverter.DoubleToInt64Bits),
                StreamingEffects.PeqKernels.Of(quality, rate).Kernel(bands, rate).Select(BitConverter.DoubleToInt64Bits));
        }
    }

    [Theory]
    [InlineData("low", false)]
    [InlineData("medium", false)]
    [InlineData("low", true)]
    public async Task A_band_that_is_turned_while_it_plays_moves_without_a_click_to_the_new_sound(string quality, bool moving)
    {
        const int Turned = Bar, Frames = 3 * Bar;
        string lines = moving ? Phase(quality, true) + Moves : Phase(quality) + Two;
        BlockNode before = Block(lines, 4), after = Block(moving ? lines.Replace("2:9", "2:-9", StringComparison.Ordinal) : lines.Replace("gain 7 dB", "gain -9 dB", StringComparison.Ordinal), 4);
        float[] sine = [.. Enumerable.Range(0, Frames).Select(i => (float)(0.4 * Math.Sin(2 * Math.PI * 900 * i / Rate)))];   // sample-math-ok: test input only
        LiveTwinRig.Sound sound = new(sine, sine);
        IStreamingEffect twin = LiveTwinRig.Twin(before, At(4), sound)!, fresh = LiveTwinRig.Twin(after, At(4), sound)!;
        (float[] Left, float[] Right) was = await LiveTwinRig.BuildAsync(before, At(4), sound), will = await LiveTwinRig.BuildAsync(after, At(4), sound);
        int late = twin.LatencyFrames;
        float[] left = new float[Frames + late], right = new float[Frames + late];
        LiveTwinRig.Play(twin, true, sound, 0, Turned, [512], left, right);
        // the old sound goes on until the new filter is worked out, and this test plays faster than a song: wait for the filter, which is shared
        ((IFloatStreamingEffect)LiveTwinRig.Twin(after, At(4), sound)!).ProcessFloat(new float[1024], 512, 0);
        Assert.True(((IRetunableEffect)twin).TryRetune(fresh));
        LiveTwinRig.Play(twin, true, sound, Turned, Frames, [512], left, right);

        // the old sound up to the turn, the new one soon after it
        Assert.InRange(LiveTwinRig.Worst((was.Left[..(Turned - late)], was.Right[..(Turned - late)]), left, right, 0, late), 0, Bits);
        Assert.InRange(LiveTwinRig.Worst((will.Left[..^late], will.Right[..^late]), left, right, Turned + (Rate / 6), late), 0, Bits);
        // no step in between larger than those of the louder of the two sounds
        double Step(float[] x, int from, int to) => Enumerable.Range(from, to - from).Max(i => Math.Abs((double)x[i + 1] - x[i]));   // sample-math-ok: a distance
        double allowed = Math.Max(Step(was.Left, Rate / 6, Turned + (Rate / 6)), Step(will.Left, Rate / 6, Turned + (Rate / 6)));   // sample-math-ok: a distance
        Assert.InRange(Step(left, Turned - 512, Turned + (Rate / 6) + late), 0, allowed * 1.05);
    }

    [Fact]
    public void A_band_that_stands_still_takes_no_memory_while_it_plays_or_is_turned()
    {
        BlockNode block = Block(Phase("low") + Two, 4), other = Block(Phase("low") + Two.Replace("7 dB", "3 dB", StringComparison.Ordinal), 4);
        IStreamingEffect twin = LiveTwinRig.Twin(block, At(4), Tone)!, fresh = LiveTwinRig.Twin(other, At(4), Tone)!;
        float[] sound = new float[1024];
        IFloatStreamingEffect plays = (IFloatStreamingEffect)twin;
        long at = 0;
        void Play(int times)
        {
            for (int i = 0; i < times; i++, at += 512) plays.ProcessFloat(sound, 512, at);
        }

        Play(50);
        // a twin that starts waits for its filter, and the filter is shared: after this it is there for the turn
        ((IFloatStreamingEffect)LiveTwinRig.Twin(other, At(4), Tone)!).ProcessFloat(new float[1024], 512, 0);
        ((IRetunableEffect)twin).TryRetune(fresh);
        Play(50);
        // the least of a few turns: what playing takes, it takes at every turn; what the runtime takes once on this thread is not that
        long least = long.MaxValue;
        for (int turn = 0; turn < 4 && least > 0; turn++)
        {
            ((IRetunableEffect)twin).TryRetune(LiveTwinRig.Twin(turn % 2 == 0 ? block : other, At(4), Tone)!);
            long before = GC.GetAllocatedBytesForCurrentThread();
            Play(50);
            least = Math.Min(least, GC.GetAllocatedBytesForCurrentThread() - before);
        }

        Assert.Equal(0, least);
    }

    [Fact]
    public void A_moving_band_without_follow_curves_has_no_live_form_as_the_build_refuses_it() =>
        Assert.Null(StreamingEffects.Create(
            "peq", LiveTwinRig.Reader(Block(Phase("low") + Moves, 4), 4), Rate, 2, timing: At(4).Timing,
            sections: new EffectSections(Block(Phase("low") + Moves, 4).Sections, EngineRig.Spec.Templates["peq"].Sections)));
}
