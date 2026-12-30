using Ample.Audio.Streaming;
using Ample.Language;

namespace Ample.Core.Tests;

/// <summary>
/// The blocks that <see cref="LiveMovingEffectsTests"/> does not play, live against the build: from the start in buffers of any size, after a jump, and over a
/// loop that rings on into its next lap, with two values that move where the block has them. An exact twin is the build bit for bit; what is not today stands
/// in a list with its reason, and a block that is repaired fails here until its line is taken out.
/// </summary>
public sealed class LiveJumpAndLoopTests
{
    private const int Rate = LiveTwinRig.Rate, Bar = Rate, Frames = 3 * Bar;

    private static float[] Wave(double hz, double phase) => [.. Enumerable.Range(0, Frames).Select(i =>
    {
        double level = i / 5000 % 3 == 2 ? 0.02 : 0.25 + (0.5 * i / Frames);
        double wave = (0.6 * Math.Sin((2 * Math.PI * hz * i / Rate) + phase)) + (0.3 * Math.Sin((2 * Math.PI * 5100.3 * i / Rate) + phase)); // sample-math-ok: test input
        return (float)(Math.Round(level * wave * 32000) / 32768.0);
    })];

    private static readonly LiveTwinRig.Sound Plain = new(Wave(220.3, 0), Wave(331.7, 1)), Keyed = Plain with { KeyLeft = Wave(140.7, 2), KeyRight = Wave(140.7, 3) };

    private static readonly (string Type, string Lines)[] Blocks =
    [
        ("volume", "  gain auto(1:0, 2:-18.5, 4:6)\n"),
        ("volume", "  linked off\n  left_gain auto(1:-20, 4:3)\n  right_gain auto(1:3, 3:-30)\n"),
        ("volume", "  fader auto(1:100, 4:10)\n"),
        ("pan", "  pan auto(1:-32, 4:32)\n"),
        ("fade", "  direction in\n  start 1\n  length 2\n"),
        ("eq", "  low auto(1:-9, 4:9)\n  mid auto(1:6, 3:-6)\n  high auto(1:9, 4:-9)\n"),
        ("eq", "  low 9\n  high -9\n  low_hz auto(1:80, 4:1500)\n  high_hz auto(1:9000, 3:1500)\n"),
        ("peq", "  band2_type peak\n  band2_hz auto(1:200, 4:4000)\n  band2_gain auto(1:-12, 3:12)\n  band2_q auto(1:0.5, 4:6)\n"),
        ("ringmod", "  frequency auto(1:60, 4:900)\n  mix auto(1:20, 3:100)\n"),
        ("ringmod", "  frequency 220 Hz\n  wobble_rate auto(1:1, 4:9)\n  wobble_depth auto(1:0, 4:80)\n"),
        ("galactic", "  mix 60 %\n"),
        ("orbitkick", "  drop 60 %\n"),
        ("basskit", "  drive 70 %\n"),
        ("tape", "  input 70 %\n  dust 20 %\n"),
        ("pitch", "  semitones 3\n"),
        ("pitch", "  semitones auto(1:-3, 4:5)\n"),
        ("pitch", "  method repsycho\n  semitones -5\n"),
        ("stretch", "  speed auto(1:80, 4:120)\n"),
        ("autotune", "  key \"A minor\"\n"),
        ("granular", "  grain 90 ms\n"),
        ("shift", "  seconds 0.31\n"),
        ("shift", "  seconds -0.02\n"),
        ("cut", "  start 0.05\n"),
        ("scratch", "  pattern x...b...f...r...\n  depth 120 ms\n  mix 65 %\n"),
        ("mda-leslie", "  speed fast\n"),
        ("mda-loudness", "  loudness 9.6 dB\n"),
        ("mda-subsynth", "  level 50 %\n"),
        ("normalize", "  mode peak\n  peak -3\n"),
        ("normalize", "  mode loudness\n  loudness -12\n  limit on\n"),
        ("denoise", "  reduction 12 dB\n"),
        ("convolution", "  file \"probe.wav\"\n  mix 40 %\n  length 0.3 s\n"),
        ("vocoder", "  bands 20\n"),
        ("talkbox", "  level raw\n"),
        ("crossfade", "  start 1\n  length 2\n"),
    ];

    /// <summary>The blocks that come near the build after a jump or a lap and do not reach it, with the largest distance allowed (full scale is 1).</summary>
    private static readonly Dictionary<string, double> Settles = new(StringComparer.Ordinal)
    {
        ["basskit"] = 0.003,   // its slow filters remember more than the two seconds that are played before the place
        ["mda-subsynth"] = 0.0001,
        ["vocoder"] = 0.0002,   // the followers of its bands
    };

    /// <summary>The blocks that are another sound than the build after a jump today.</summary>
    private static readonly Dictionary<string, string> NotAfterAJump = new(StringComparer.Ordinal)
    {
        ["galactic"] = "it starts empty at the place and does not come back to the build",
        ["orbitkick"] = "it starts empty at the place and does not come back to the build",
    };

    /// <summary>The blocks that are another sound than the build on the next lap of a loop today.</summary>
    private static readonly Dictionary<string, string> NotOverALoop = new(StringComparer.Ordinal)
    {
    };

    private static string NameOf(int index) => Blocks[index].Type + (Blocks[index].Lines.Contains("repsycho", StringComparison.Ordinal) ? " repsycho" : string.Empty);

    private static BlockNode Parse(int index, int version) => Parser.Parse(
        $"composition \"x\" {{ ample {version}  tempo 240  master-seed 7 }}\n\n{Blocks[index].Type} b {{\n{Blocks[index].Lines}}}\n", EngineRig.Spec).Blocks.Single(b => b.Name == "b");

    // the largest distance in level (dB) over windows of a quarter of a second, both sides together, where the build is heard
    private static double Level((float[] Left, float[] Right) built, float[] left, float[] right, long from, int late)
    {
        const int Window = Rate / 4;
        double worst = 0;
        for (long at = from; at + Window <= Math.Min(built.Left.Length, left.Length - late); at += Window)
        {
            double want = 1e-9, got = 1e-9;
            for (long i = at; i < at + Window; i++)
            {
                want += (built.Left[i] * (double)built.Left[i]) + (built.Right[i] * (double)built.Right[i]);
                got += (left[i + late] * (double)left[i + late]) + (right[i + late] * (double)right[i + late]);
            }

            if (want / Window > 1e-6) worst = Math.Max(worst, Math.Abs(10 * Math.Log10(got / want))); // sample-math-ok: a measure in a test
        }

        return worst;
    }

    public static TheoryData<int, int, string> Cases()
    {
        TheoryData<int, int, string> data = [];
        for (int i = 0; i < Blocks.Length; i++)
        {
            foreach (int version in new[] { 1, 4 }) data.Add(i, version, NameOf(i));
        }

        return data;
    }

    [Theory]
    [MemberData(nameof(Cases))]
    public async Task A_block_is_the_build_from_the_start_after_a_jump_and_over_a_loop(int index, int version, string name)
    {
        using IDisposable gate = SyntaxGate.Use(SyntaxGate.Implemented);
        BlockNode block = Parse(index, version);
        LiveTwinRig.Sound sound = StreamingEffects.SecondInput(block.Type) is null ? Plain : Keyed;
        LiveTwinRig.Place place = new(version, version >= 3, Bar, 3);
        IStreamingEffect? twin = LiveTwinRig.Twin(block, place, sound);
        Assert.True(twin is not null, name + " plays its take");
        (float[] Left, float[] Right) built = await LiveTwinRig.BuildAsync(block, place, sound);
        int late = twin.LatencyFrames, memory = StreamingEffects.MemoryOf(block.Type, LiveTwinRig.Reader(block, version), Rate);

        (float[] left, float[] right) = Played(twin, place, sound, late, (0, Frames + late, [441, 1, 64, 1024, 7, 480]));
        Compare("from the start", 0, left, right, 0, null);
        int changed = Enumerable.Range(0, Frames).Count(i => built.Left[i] != sound.Left[i]);
        Assert.True(changed > Frames / 100, name + " does something to the sound in this case");

        // the lap runs from bar 2 to a place in bar 3 and goes on from bar 2 without a reset, as the Studio plays a loop
        twin.Reset();
        (left, right) = Played(twin, place, sound, late, (0, (2 * Bar) + 4321, [512]), (Bar, Frames + late, [512]));
        Compare("over a loop", Bar + memory, left, right, Settles.GetValueOrDefault(name), NotOverALoop.GetValueOrDefault(name));

        // a jump far into the song, then one back
        string? wrong = NotAfterAJump.GetValueOrDefault(name);
        foreach (long to in new[] { (2L * Bar) + 4321, Bar + 777 })
        {
            twin.Reset();
            long from = Math.Max(0, to - memory);
            (left, right) = Played(twin, place, sound, late, (from, Frames + late, [512]));
            Compare("after a jump to frame " + to, to, left, right, Settles.GetValueOrDefault(name), from == 0 ? null : wrong);
        }

        void Compare(string when, long at, float[] l, float[] r, double limit, string? known)
        {
            double level = Level(built, l, r, at + (Rate / 10), late);
            Assert.True(level < (twin.Exact ? 1.5 : 6), $"{name} {when} is {level:0.0} dB louder or softer than the build");
            if (!twin.Exact) return;   // test-pattern-ok: an approximation has other samples; its level is what can be held to the build
            string? differs = LiveTwinRig.Differs(built, l, r, at, late);
            if (known is not null)
            {
                Assert.True(differs is not null, $"{name} {when} is the build now: take it out of the list ({known})");
                return;
            }

            if (limit == 0) Assert.True(differs is null, $"{name} {when} is not the build: {differs}");
            else Assert.InRange(LiveTwinRig.Worst(built, l, r, at, late), 0, limit);
        }
    }

    private static (float[] Left, float[] Right) Played(
        IStreamingEffect twin, LiveTwinRig.Place place, LiveTwinRig.Sound sound, int late, params (long From, long To, int[] Sizes)[] parts)
    {
        float[] left = new float[Frames + late], right = new float[Frames + late];
        foreach ((long from, long to, int[] sizes) in parts) LiveTwinRig.Play(twin, place.Floats, sound, from, to, sizes, left, right);
        return (left, right);
    }

    [Fact]
    public void The_lists_name_only_blocks_that_are_played()
    {
        HashSet<string> played = [.. Enumerable.Range(0, Blocks.Length).Select(NameOf)];
        Assert.All(Settles.Keys.Concat(NotAfterAJump.Keys).Concat(NotOverALoop.Keys), name => Assert.Contains(name, played));
    }
}
