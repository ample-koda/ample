using Ample.Audio.Engine;
using Ample.Audio.Streaming;
using Ample.Engine.Engine;
using Ample.Engine.Pulse;
using Ample.Language;
using P = Ample.Core.Tests.PulseSegmentPlannerTests;

namespace Ample.Core.Tests;

/// <summary>
/// The law path of the compressor (mode nectar, reduction db or a knee) plays live, sample for sample as the build: from the sound and from a key, with and
/// without a key filter and a threshold curve, on 16-bit and on float takes. Until 2026-12-29 it played its take, so a song with such a compressor on its
/// master was silent until nearly the whole song was built.
/// </summary>
public sealed class CompressorLawLiveTests
{
    private const int Rate = 44100, Frames = 2 * Rate, KeyFrames = Rate + 777;

    // a tone that swells, with bursts, different on both channels; on whole 16-bit steps
    private static float[] Sound(double hz, double phase, int frames = Frames) => [.. Enumerable.Range(0, frames).Select(i =>
        (float)(Math.Round(26000.0 * ((i / 9000 % 2) + 0.15) / 1.15 * Math.Sin((2 * Math.PI * hz * i / Rate) + phase)) / 32768.0))]; // sample-math-ok: test input

    private static BlockNode Block(string lines) =>
        Parser.Parse("composition \"x\" { ample 1  tempo 120  master-seed 7 }\n\ncompressor c {\n" + lines + "}\n", EngineRig.Spec).Blocks.Single(b => b.Name == "c");

    private static Func<string, string> Reader(BlockNode block) => name => CompressorKnee.NotWritten(block, name) ? string.Empty
        : block.Parameters.LastOrDefault(p => p.Name == name)?.Value ?? EngineRig.Spec.Templates["compressor"].Parameters.GetValueOrDefault(name) ?? string.Empty;

    public static TheoryData<string, bool, bool> Cases()
    {
        string[] laws =
        [
            "  mode nectar\n",
            "  mode nectar\n  knee 0 dB\n",
            "  mode nectar\n  knee 12 dB\n  makeup 7.78 dB\n  attack 1 ms\n  release 200 ms\n",
            "  reduction db\n",
            "  reduction db\n  knee 6 dB\n  makeup 3 dB\n",
            "  knee 6 dB\n",
            "  mode nectar\n  keyFilter 500 Hz\n",
            "  reduction db\n  keyFilter 500 Hz\n",
            "  mode nectar\n  threshold auto(1:-40, 2:-10)\n",
            "  reduction db\n  threshold auto(1:-40, 2:-10)\n",
            "  knee 6 dB\n  threshold auto(1:-40, 2:-10)\n",
        ];
        TheoryData<string, bool, bool> data = [];
        foreach (string law in laws)
        {
            foreach (bool keyed in new[] { false, true })
            {
                foreach (bool floats in new[] { false, true }) data.Add((law.Contains("threshold", StringComparison.Ordinal) ? "" : "  threshold -24 dB\n") + law, keyed, floats);
            }
        }

        return data;
    }

    [Theory]
    [MemberData(nameof(Cases))]
    public async Task The_live_law_is_the_build(string lines, bool keyed, bool floats)
    {
        BlockNode block = Block(lines);
        int version = floats ? 4 : 1;
        float[] left = Sound(220.3, 0), right = Sound(331.7, 1), keyLeft = Sound(90, 0.5, KeyFrames), keyRight = Sound(1210, 0, KeyFrames);
        byte[] Take(float[] l, float[] r) => floats ? FloatTake.Encode(l, r, Rate)
            : StereoWav.Encode(new StereoBuffer([.. l.Select(v => (short)(v * 32768))], [.. r.Select(v => (short)(v * 32768))]), Rate);
        Dictionary<string, byte[]> inputs = new() { ["in"] = Take(left, right) };
        if (keyed) inputs["key"] = Take(keyLeft, keyRight);
        RenderRequest request = new(block, EngineRig.Spec.Templates["compressor"], Rate, Frames, 1, 1, new HashSet<int> { 1 }, inputs, 7, Path.GetTempPath())
        {
            AmpleVersion = version,
            FloatTakes = floats,
            FloatAll = floats,
        };
        byte[] built = (await BuiltInRenderers.All.Single(r => r.BlockType == "compressor").RenderAsync(request, CancellationToken.None)).Single(o => o.Role == "out").Data;
        Assert.Equal(floats, FloatTake.Is(built));
        (float[] wantLeft, float[] wantRight, _, _) = FloatTake.Decode(built);

        StreamTiming timing = new(1, Frames, Rate, Rate, 4, version, floats, floats);
        IStreamingEffect twin = StreamingEffects.Create("compressor", Reader(block), Rate, 2, timing: timing, keyed: keyed)!;
        Assert.NotNull(twin);
        Assert.True(twin.Exact);
        if (keyed) ((IKeyedStreamingEffect)twin).KeyFrames = KeyFrames;
        double reduced = 1;
        for (int at = 0; at < Frames; at += 441)
        {
            int n = Math.Min(441, Frames - at);
            float[] sound = new float[n * 2], key = new float[n * 2];
            for (int i = 0; i < n; i++)
            {
                (sound[2 * i], sound[(2 * i) + 1]) = (left[at + i], right[at + i]);
                if (at + i < KeyFrames) (key[2 * i], key[(2 * i) + 1]) = (keyLeft[at + i], keyRight[at + i]);
            }

            if (floats)
            {
                if (keyed) ((IFloatKeyedStreamingEffect)twin).ProcessFloat(sound, key, n, at);
                else ((IFloatStreamingEffect)twin).ProcessFloat(sound, n, at);
            }
            else
            {
                int[] whole = [.. sound.Select(v => (int)(v * 32768))], wholeKey = [.. key.Select(v => (int)(v * 32768))];
                if (keyed) ((IKeyedStreamingEffect)twin).Process(whole, wholeKey, n, at);
                else twin.Process(whole, n, at);
                sound = [.. whole.Select(v => v / 32768f)];
            }

            reduced = Math.Min(reduced, ((IGainReductionMeter)twin).LastGainQ15 / 32768.0);
            for (int i = 0; i < n; i++)
            {
                Assert.True(wantLeft[at + i] == sound[2 * i] && wantRight[at + i] == sound[(2 * i) + 1],
                    $"frame {at + i}: build {wantLeft[at + i]:R} {wantRight[at + i]:R}, live {sound[2 * i]:R} {sound[(2 * i) + 1]:R}");
            }
        }

        Assert.True(reduced < 0.7, "the compressor works in this case: the lowest gain is " + reduced);
    }

    // a sidechain and a master compressor of the measured mode, neither with a knee written (each has its own of 5.5 dB)
    private static readonly string Song = P.Header()
        + "midi-clip chords at 1 for 6 {\n  chords Am F C G Am F\n}\n"
        + "synth pad at 1 for 6 {\n  from chords.notes -> notes\n}\n"
        + "bass low at 1 for 6 {\n  from chords.notes -> notes\n}\n"
        + "compressor duck {\n  mode nectar\n  threshold -40 dB\n  ratio 8\n  release 200 ms\n  from pad.audio -> audio\n  from low.audio -> key\n}\n"
        + "compressor glue {\n  mode nectar\n  threshold -40 dB\n  ratio 2\n  release 60 ms\n  makeup 3 dB\n  from duck.audio -> audio\n}\n"
        + "master master {\n  from glue.audio -> audio\n}\n";

    [Fact]
    public async Task A_song_with_mode_nectar_on_its_way_out_plays_live_as_the_build()
    {
        using EngineRig rig = await EngineRig.CreateAsync();
        AmpleDocument doc = EngineRig.Parse(Song);
        StreamingBlockFacts facts = new();
        foreach (string name in new[] { "duck", "glue" })
        {
            TwinFact fact = facts.TwinOf(doc.Blocks.Single(b => b.Name == name), EngineRig.Spec.Templates["compressor"])!;
            Assert.True(fact is { Exists: true, Exact: true }, name + ": " + fact.Why);
        }

        BuildReport report = await rig.Engine.BuildAsync(doc);
        Dictionary<string, byte[]> notes = new(StringComparer.Ordinal) { ["chords"] = P.NotesOf(rig, report, "chords") };
        long a = (3L * P.Bar) + 4321, b = (4L * P.Bar) + 99;
        Planner planner = new(EngineRig.Spec, doc, notes, 6, P.FromStart, Start.Checkpoint, new Checkpoints(), new SegmentStore(1L << 29, P.Bar), new StateLedger());
        Assert.Equal(0, P.Differ(planner.Range("glue", a, b), P.Take(rig, report, "glue"), a, b));
        Assert.Equal(0, planner.EffectsApproximate);
    }
}
