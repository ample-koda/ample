using Ample.Audio.Engine;
using Ample.Audio.Streaming;
using Ample.Language;

namespace Ample.Core.Tests;

/// <summary>
/// The effects (width, gate, limiter, de-esser, distortion, bitcrusher, tremolo, duck, compressor,
/// delay, reverb, chorus, flanger, phaser, filter) with values that move play live, sample for sample as the build:
/// one value and several at once, in buffers of any size, from another bar than the first, after a seek and after a saved state is put back.
/// </summary>
public sealed class LiveMovingEffectsTests
{
    private const int Rate = 44100, Bar = Rate, Frames = 3 * Bar;

    // loud and quiet stretches, so a gate closes and a compressor lets go, with highs for the de-esser
    private static float[] Sound(double hz, double phase) => [.. Enumerable.Range(0, Frames).Select(i =>
    {
        double level = i / 5000 % 3 == 2 ? 0.01 : 0.35 + (0.6 * i / Frames);
        double wave = (0.6 * Math.Sin((2 * Math.PI * hz * i / Rate) + phase)) + (0.35 * Math.Sin((2 * Math.PI * 7100.3 * i / Rate) + phase)); // sample-math-ok: test input
        return (float)(Math.Round(level * wave * 32000) / 32768.0);
    })];

    private static readonly float[] Left = Sound(220.3, 0), Right = Sound(331.7, 1);

    private static readonly (string Type, string Lines)[] Blocks =
    [
        ("width", "  width auto(1:0, 2:180, 4:35.5)\n"),
        ("gate", "  threshold auto(1:-50, 3:-12)\n"),
        ("gate", "  threshold -25 dB\n  attack auto(1:1, 4:60)\n  hold auto(1:60, 2:0, 4:40)\n  release auto(1:5, 4:90)\n"),
        ("limiter", "  ceiling -14 dB\n  release auto(1:10, 2:900, 4:60)\n"),
        ("deesser", "  frequency auto(1:3000, 3:11000)\n  threshold -34 dB\n"),
        ("deesser", "  frequency auto(1:9000, 4:2500)\n  threshold auto(1:-50, 3:-20)\n  ratio auto(1:1, 4:16)\n"),
        ("distortion", "  drive auto(1:0, 3:36)\n"),
        ("distortion", "  mode hard\n  drive auto(1:30, 4:3)\n  tone auto(1:600, 3:15000)\n  level auto(1:-20, 2:6, 4:-3)\n"),
        ("distortion", "  drive 14\n  mix auto(1:0, 2:100, 4:20)\n"),
        ("distortion", "  drive 14\n  mix auto(0s:20, 1.7s:80)\n"),
        ("distortion", "  drive auto(1:2, 4:20)\n  mix auto(1:70, 4:10)\n  oversample ample-legacy-v0.2.2\n  tone auto(1:900, 4:9000)\n"),
        ("bitcrusher", "  bits auto(1:16, 3:3)\n"),
        ("bitcrusher", "  bits 6\n  downsample auto(1:1, 2:41, 4:7)\n"),
        ("bitcrusher", "  bits auto(1:3, 4:12)\n  downsample auto(1:30, 4:2)\n  mix auto(1:20, 4:100)\n"),
        ("tremolo", "  shape sine\n  rate auto(1:0.7, 2:17, 4:3)\n"),
        ("tremolo", "  shape triangle\n  rate auto(1:9, 4:1)\n  depth auto(1:10, 4:100)\n  phase auto(1:0, 4:300)\n"),
        ("tremolo", "  mode autopan\n  shape sine\n  rate 3\n  depth auto(1:90, 4:20)\n  width auto(1:100, 4:0)\n  phase auto(1:90, 3:10)\n"),
        ("tremolo", "  shape sine\n  sync 1/8\n  depth auto(1:0, 4:100)\n"),
        ("duck", "  depth auto(1:3, 4:36)\n"),
        ("duck", "  pattern xx.x..xxx...x.x.\n  depth auto(1:30, 4:6)\n  release auto(1:20, 2:1900, 4:90)\n"),
        ("compressor", "  threshold -30 dB\n  ratio auto(1:1, 4:18)\n"),
        ("compressor", "  threshold auto(1:-10, 4:-40)\n  ratio auto(1:2, 3:12)\n  attack auto(1:1, 4:90)\n  release auto(1:300, 4:10)\n  makeup auto(1:0, 4:9)\n"),
        ("compressor", "  threshold -30 dB\n  ratio 6\n  reduction db\n  knee auto(1:0, 4:24)\n  makeup auto(1:6, 4:0)\n"),
        ("compressor", "  threshold -30 dB\n  ratio 6\n  knee auto(1:0, 4:20)\n"),
        ("compressor", "  mode nectar\n  threshold -28 dB\n  ratio auto(1:2, 4:9)\n  attack auto(1:1, 4:70)\n  release auto(1:400, 4:20)\n  knee auto(1:2, 4:16)\n  makeup auto(1:0, 4:4)\n"),
        ("delay", "  time auto(1:20.37, 2:80.03)\n  feedback 40 %\n"),   // from bar 2 the time stands still
        ("delay", "  time auto(1:31, 2:9.4, 4:140)\n  feedback auto(1:0, 4:70)\n  mix auto(1:10, 4:90)\n"),
        ("delay", "  time 63.7 ms\n  feedback auto(1:80, 4:5)\n  curves follow\n"),
        ("delay", "  sync 1/16\n  time auto(1:20, 4:90)\n  feedback auto(1:5, 4:75)\n"),
        ("reverb", "  size auto(1:10, 2:95, 4:40)\n  mix 60 %\n"),
        ("reverb", "  size 70 %\n  decay auto(1:0, 4:90)\n  mix auto(1:20, 4:80)\n"),
        ("reverb", "  size auto(1:80, 4:20)\n  decay auto(1:85, 4:10)\n  curves follow\n"),
        ("chorus", "  depth auto(1:1, 4:15)\n"),
        ("chorus", "  depth auto(1:12, 4:2)\n  period auto(1:300, 3:4000)\n  mix auto(1:20, 4:100)\n"),
        ("flanger", "  depth auto(1:1, 4:3)\n  period auto(1:2500, 4:150)\n  feedback auto(1:0, 2:80, 4:20)\n"),
        ("flanger", "  feedback auto(1:70, 4:0)\n"),
        ("phaser", "  period auto(1:200, 3:6000)\n"),
        ("phaser", "  stages 8\n  period auto(1:3000, 4:140)\n  mix auto(1:0, 4:100)\n"),
        ("filter", "  cutoff 300 Hz\n  lfo_rate 1/8\n  lfo_depth auto(1:0, 4:5)\n"),
        ("filter", "  cutoff auto(1:200, 4:1500)\n  resonance auto(1:0, 4:80)\n  lfo_rate 1/4\n  lfo_shape saw\n  lfo_depth auto(1:3, 4:0.5)\n"),
        ("filter", "  model clean\n  cutoff 300 Hz\n  resonance 40\n  lfo_rate 1/8\n  lfo_depth auto(1:0, 4:5)\n"),
        ("ringmod", "  frequency 113.7 Hz\n  mix auto(1:0, 2:100, 4:35.5)\n"),
        ("ringmod", "  frequency auto(1:40, 3:900.55)\n  shape square\n"),
        ("ringmod", "  frequency auto(1:0, 2:5000)\n  wobble_rate auto(1:0.5, 3:19)\n  wobble_depth auto(1:0, 4:100)\n  mix auto(1:100, 4:40)\n"),
        ("ringmod", "  preset alien\n"),
        ("ringmod", "  preset bell\n  wobble_rate 7 Hz\n  wobble_depth 30 %\n"),

        // the 2.0 effects (with sections)
        ("width", "  image { width auto(1:0, 2:300, 4:55.5) }\n"),
        ("chorus", "  depth auto(1:2, 4:25)\n  mix auto(1:10, 4:100)\n  voices { count 3 }\n"),
        ("chorus", "  period auto(1:300, 3:3000)\n  depth auto(1:20, 4:3)\n  voices { count 2 }\n"),
        ("delay", "  time auto(1:20, 2:180, 4:63.3)\n  feedback auto(1:10, 4:80)\n  mix auto(1:20, 4:90)\n  echo { mode pingpong }\n"),
        ("delay", "  time 90 ms\n  feedback 50 %\n  echo { mode pingpong }\n  loop { freeze auto(1:0, 2:100, 4:0) }\n"),
        ("delay", "  mix auto(1:100, 4:10)\n  taps { count 4  time 23 ms  gain-step -4 dB }\n"),
        ("reverb", "  mix auto(1:10, 4:80)\n  room { type hall  freeze auto(1:0, 2:100, 4:0) }\n"),
        ("gate", "  threshold auto(1:-50, 3:-12)\n  detector { mode rms  window 5 ms  lookahead 2.4 ms }\n  hold 30 ms\n"),
        ("limiter", "  ceiling -6 dB\n  lookahead 2 ms\n  input { gain auto(1:0, 4:20) }\n"),
        ("compressor", "  threshold auto(1:-10, 4:-40)\n  ratio auto(1:1, 4:12)\n  attack auto(1:1, 4:90)\n  release auto(1:300, 4:10)\n  makeup auto(1:0, 4:9)\n"
            + "  detector { lookahead 2 ms }\n  output { mix auto(1:100, 4:30) }\n"),
    ];

    public static TheoryData<int, int> Cases()
    {
        TheoryData<int, int> data = [];
        for (int i = 0; i < Blocks.Length; i++)
        {
            foreach (int version in new[] { 1, 3, 4 }) data.Add(i, version);
        }

        return data;
    }

    private static BlockNode Parse(int block, int version, string? lines = null) => Parser.Parse(
        $"composition \"x\" {{ ample {version}  tempo 240  master-seed 7 }}\n\n{Blocks[block].Type} b {{\n{lines ?? Blocks[block].Lines}}}\n", EngineRig.Spec)
        .Blocks.Single(b => b.Name == "b");

    private static async Task<(float[] Left, float[] Right)> BuildAsync(BlockNode block, int version, int firstBar)
    {
        bool floats = version >= 3;
        byte[] input = floats ? FloatTake.Encode(Left, Right, Rate)
            : StereoWav.Encode(new StereoBuffer([.. Left.Select(v => (short)(v * 32768))], [.. Right.Select(v => (short)(v * 32768))]), Rate);
        HashSet<int> bars = [.. Enumerable.Range(firstBar, 3)];
        RenderRequest request = new(block, EngineRig.Spec.Templates[block.Type], Rate, Bar, firstBar, 3, bars, new Dictionary<string, byte[]> { ["in"] = input }, 7, Path.GetTempPath())
        {
            AmpleVersion = version,
            FloatTakes = floats,
            FloatAll = floats,
        };
        byte[] built = (await BuiltInRenderers.All.Single(r => r.BlockType == block.Type).RenderAsync(request, CancellationToken.None)).First(o => o.Role == "out").Data;
        (float[] left, float[] right, _, _) = FloatTake.Decode(built);
        return (left, right);
    }

    // the values as the readers of the program give them (FuseParameters, SegmentPlanner)
    private static Func<string, string> Reader(BlockNode block, int version) => name =>
        name == "curves" && RoomCurves.Types.Contains(block.Type) ? RoomCurves.WordOf(block, version)
        : name == "oversample" && block.Type == "distortion" ? DistortionVersions.OversampleOf(block, version)
        : name == "math" ? MathReading.WordOf(block, version)
        : CompressorKnee.NotWritten(block, name) ? string.Empty
        : block.Parameters.LastOrDefault(p => p.Name == name)?.Value ?? StreamingEffects.PresetText(block, name)
            ?? EngineRig.Spec.Templates[block.Type].Parameters.GetValueOrDefault(name) ?? string.Empty;

    private static IStreamingEffect? Twin(BlockNode block, int version, int firstBar = 1) => StreamingEffects.Create(
        block.Type, Reader(block, version), Rate, 2, timing: new StreamTiming(firstBar, Bar, Rate, Rate, 4, version, version >= 3, version >= 3),
        sections: block.Sections.Count == 0 ? null : new EffectSections(block.Sections, EngineRig.Spec.Templates[block.Type].Sections));

    // plays the frames from..to of the input into the arrays, in buffers of the given sizes in turn
    private static void Play(IStreamingEffect twin, bool floats, long from, long to, int[] sizes, float[] outLeft, float[] outRight)
    {
        int turn = 0;
        for (long at = from; at < to;)
        {
            int n = (int)Math.Min(sizes[turn++ % sizes.Length], to - at);
            float[] sound = new float[n * 2];
            for (int i = 0; i < n; i++) (sound[2 * i], sound[(2 * i) + 1]) = (Left[at + i], Right[at + i]);
            if (twin is IFloatStreamingEffect f && f.TakesFloat(floats))
            {
                f.ProcessFloat(sound, n, at);
            }
            else
            {
                int[] whole = [.. sound.Select(v => (int)Math.Round(v * 32768))];
                twin.Process(whole, n, at);
                sound = [.. whole.Select(v => v / 32768f)];
            }

            for (int i = 0; i < n; i++) (outLeft[at + i], outRight[at + i]) = (sound[2 * i], sound[(2 * i) + 1]);
            at += n;
        }
    }

    private static string? Differs((float[] Left, float[] Right) built, float[] left, float[] right, long from, int late)
    {
        for (long i = from; i + late < Frames; i++)
        {
            if (built.Left[i] == left[i + late] && built.Right[i] == right[i + late]) continue;
            return $"frame {i}: build {built.Left[i]:R} {built.Right[i]:R}, live {left[i + late]:R} {right[i + late]:R}";
        }

        return null;
    }

    [Theory]
    [MemberData(nameof(Cases))]
    public async Task An_effect_that_moves_is_the_build(int index, int version)
    {
        using IDisposable gate = SyntaxGate.Use(SyntaxGate.Implemented);
        BlockNode block = Parse(index, version);
        foreach (int firstBar in new[] { 1, 2 })
        {
            (float[] Left, float[] Right) built = await BuildAsync(block, version, firstBar);
            IStreamingEffect? twin = Twin(block, version, firstBar);
            Assert.NotNull(twin);
            Assert.True(twin.Exact);
            float[] left = new float[Frames], right = new float[Frames];
            Play(twin, version >= 3, 0, Frames, [441, 1, 64, 1024, 7, 480], left, right);
            Assert.True(Differs(built, left, right, 0, twin.LatencyFrames) is null,
                $"{block.Type} from bar {firstBar}: {Differs(built, left, right, 0, twin.LatencyFrames)}\n{Blocks[index].Lines}");
            int changed = Enumerable.Range(0, Frames).Count(i => built.Left[i] != Left[i]);
            Assert.True(changed > Frames / 100, "the block does something to the sound in this case");
        }
    }

    [Theory]
    [MemberData(nameof(Cases))]
    public async Task A_saved_state_goes_on_as_the_build(int index, int version)
    {
        using IDisposable gate = SyntaxGate.Use(SyntaxGate.Implemented);
        BlockNode block = Parse(index, version);
        IStreamingEffect first = Twin(block, version)!, second = Twin(block, version)!;
        if (first is not IStatefulEffect saved) return;   // test-pattern-ok: the duck and the ring mod keep nothing but their place, the seek test plays it
        (float[] Left, float[] Right) built = await BuildAsync(block, version, 1);
        float[] left = new float[Frames], right = new float[Frames];
        const long Place = Bar + 12345;   // inside a block of 32 and of 512 samples, and inside a held sample
        Play(first, version >= 3, 0, Place, [512], left, right);
        ((IStatefulEffect)second).RestoreState(saved.SaveState());
        Play(second, version >= 3, Place, Frames, [512], left, right);
        Assert.Null(Differs(built, left, right, 0, first.LatencyFrames));
    }

    // a jump to the middle, back to an earlier place and forward again, with the frames before each place played first (the warm-up the block asks for)
    [Theory]
    [MemberData(nameof(Cases))]
    public async Task After_a_seek_the_values_are_those_of_the_place(int index, int version)
    {
        using IDisposable gate = SyntaxGate.Use(SyntaxGate.Implemented);
        if (Blocks[index].Lines.Contains("freeze", StringComparison.Ordinal)) return;   // test-pattern-ok: a frozen tail holds the sound of any time ago, no warm-up brings it back
        BlockNode block = Parse(index, version);
        (float[] Left, float[] Right) built = await BuildAsync(block, version, 1);
        IStreamingEffect twin = Twin(block, version)!;
        int memory = StreamingEffects.MemoryOf(block.Type, Reader(block, version), Rate), late = twin.LatencyFrames;
        bool settles = block.Type is "gate" or "limiter" or "deesser" or "compressor" or "distortion"
            or "delay" or "reverb" or "flanger" or "phaser" or "filter";   // a follower comes near its value, it does not reach it
        foreach (long place in new[] { (2L * Bar) + 4321, Bar + 777, (2L * Bar) + 30001 })
        {
            float[] left = new float[Frames], right = new float[Frames];
            twin.Reset();
            Play(twin, version >= 3, Math.Max(0, place - memory), Frames, [512], left, right);
            if (!settles)
            {
                Assert.Null(Differs(built, left, right, place, late));
                continue;
            }

            // -50 dB of full scale: the follower of the build remembers all of the take, the warm-up only what is still heard
            for (long i = place + (Rate / 10); i + late < Frames; i++) Assert.InRange(left[i + late] - built.Left[i], -0.003f, 0.003f);
        }
    }

    [Fact]
    public void A_tremolo_deep_in_a_song_counts_its_turns_as_from_the_start()
    {
        // the count of a rate curve is walked from known places: 90 seconds in, both ways of getting there are the same number, bit for bit
        const string Curve = "auto(1:0.7, 40:13.1, 90:2)";
        string Text(string name) => name switch { "rate" => Curve, "depth" => "80", "shape" => "sine", _ => string.Empty };
        StreamTiming timing = new(1, Bar, Rate, Rate, 4, 4, true, true);
        const long Place = 90L * Rate;
        double[] rates = CurveReader.PerSample(Curve, Bar, Rate, 1, (int)Place + 10, 0.05, 40)!;
        double turns = 0;
        for (long i = 0; i < Place; i++) turns += rates[i] / Rate;
        float[] sound = [0.5f, 0.5f];
        ((IFloatStreamingEffect)StreamingEffects.Create("tremolo", Text, Rate, 2, timing: timing)!).ProcessFloat(sound, 1, Place);
        double up = 1 - (0.8 * (1 - TremoloMath.Wave("sine", turns - Math.Floor(turns))) / 2);
        Assert.Equal((float)(0.5 * 32768.0 * up / 32768.0), sound[0]);
    }

    [Fact]
    public void The_memory_of_a_block_is_that_of_its_longest_value()
    {
        int Of(string type, string name, string value) => StreamingEffects.MemoryOf(type, n => n == name ? value : string.Empty, Rate);
        Assert.True(Of("compressor", "release", "auto(1:20, 3:1500)") >= Of("compressor", "release", "1500 ms"));
        Assert.True(Of("gate", "hold", "auto(1:900, 3:0)") >= Of("gate", "hold", "900 ms"));
        Assert.True(Of("limiter", "release", "auto(1:10, 3:400)") >= Of("limiter", "release", "400 ms"));
        Assert.Equal(64, Of("bitcrusher", "downsample", "auto(1:1, 3:9)"));
        Assert.Equal(0, Of("bitcrusher", "bits", "auto(1:4, 3:9)"));
    }

    [Theory]
    [InlineData(0, "  width fadein(4)\n")]
    [InlineData(3, "  ceiling auto(1:-3, 3:-9)\n")]
    [InlineData(6, "  drive fadein(4)\n")]
    public void What_the_build_does_not_follow_still_plays_its_take(int index, string lines)
    {
        using IDisposable gate = SyntaxGate.Use(SyntaxGate.Implemented);
        Assert.Null(Twin(Parse(index, 4, lines), 4));
    }
}
