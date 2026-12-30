using Ample.Audio.Engine;
using Ample.Audio.Streaming;
using Ample.Engine.Engine;
using Ample.Language;
using P = Ample.Core.Tests.PulseSegmentPlannerTests;

namespace Ample.Core.Tests;

/// <summary>
/// The peq, the eq and the volume with values that move, and a shift to an earlier place, play live, sample for sample as the build. Until 2026-12-29 each
/// of them played its take, so a part of a song with one was silent in Live until that part was built.
/// </summary>
public sealed class LiveMovingBlocksTests
{
    private const int Rate = 44100, Bar = Rate, Frames = 3 * Bar;

    private static float[] Sound(double hz, double phase) => [.. Enumerable.Range(0, Frames).Select(i =>
        (float)(Math.Round((9000 * Math.Sin((2 * Math.PI * hz * i / Rate) + phase)) + (3000 * Math.Sin((2 * Math.PI * 4100.3 * i / Rate) + phase))) / 32768.0))]; // sample-math-ok: test input

    public static TheoryData<string, string, int> Cases()
    {
        (string Type, string Lines)[] blocks =
        [
            ("peq", "  band1_type highshelf\n  band1_hz 1300 Hz\n  band1_gain auto(1:0, 2:6, 2.5:-17, 3:1)\n  band2_type peak\n  band2_hz 380 Hz\n  band2_gain 5 dB\n"),
            ("peq", "  band3_type peak\n  band3_hz auto(1:650, 2:2000, 3:300)\n  band3_gain auto(1:0, 2:12, 3:3)\n  band3_q auto(1:0.5, 3:4)\n"),
            ("peq", "  band1_type lowcut\n  band1_hz auto(1:80, 3:900)\n  band2_type notch\n  band2_hz 500 Hz\n  band2_q auto(1:1, 3:8)\n"),
            ("peq", "  band 1 { type tilt  gain auto(1:-6, 2:9, 3:0)  hz 800 Hz }\n  band 7 { type peak  hz auto(1:300, 3:5000)  gain 6 dB  stereo side }\n"),
            ("peq", "  band 2 { hz 700 Hz  gain auto(1:4, 3:12)  dynamic above  threshold -30 dB }\n"),
            ("eq", "  mid { gain auto(1:0, 1.99:0, 2:-3, 3:5)  hz 160  q 2 }\n"),
            ("eq", "  low { gain 3 dB  hz auto(1:80, 3:600) }\n  mid { gain 2 dB  hz 900 }\n"),
            ("eq", "  low auto(1:-12, 3:12)\n  mid 3 dB\n  high_hz auto(1:1000, 2:12000, 3:2000)\n"),
            ("eq", "  high -6 dB\n  low 4 dB\n  low_hz auto(1:2000, 3:40)\n  high_hz auto(1:1000, 3:1500)\n"),
            ("volume", "  linked off\n  left_gain auto(1:6.1, 2:-4.3, 3:-45)\n  right_gain auto(1:1.2, 3:0)\n"),
            ("volume", "  linked off\n  left_gain auto(1:-3, 3:3)\n  gain auto(1:0, 2:-6, 3:0)\n  fader 60 %\n"),
            ("volume", "  linked off\n  right_gain -4 dB\n  left_gain 2 dB\n  fader auto(1:20, 3:90)\n"),
            ("shift", "  seconds -0.001814059\n"),
            ("shift", "  beats -0.1\n"),
        ];
        TheoryData<string, string, int> data = [];
        foreach ((string type, string lines) in blocks)
        {
            foreach (int version in new[] { 1, 4 }) data.Add(type, lines, version);
        }

        return data;
    }

    [Theory]
    [MemberData(nameof(Cases))]
    public async Task A_block_that_moves_is_the_build(string type, string lines, int version)
    {
        bool floats = version == 4;
        using IDisposable gate = SyntaxGate.Use(SyntaxGate.Implemented);
        BlockNode block = Parser.Parse($"composition \"x\" {{ ample {version}  tempo 240  master-seed 7 }}\n\n{type} b {{\n{lines}}}\n", EngineRig.Spec).Blocks.Single(b => b.Name == "b");
        TemplateSpec template = EngineRig.Spec.Templates[type];
        float[] left = Sound(220.3, 0), right = Sound(331.7, 1);
        byte[] input = floats ? FloatTake.Encode(left, right, Rate)
            : StereoWav.Encode(new StereoBuffer([.. left.Select(v => (short)(v * 32768))], [.. right.Select(v => (short)(v * 32768))]), Rate);
        RenderRequest request = new(block, template, Rate, Bar, 1, 3, new HashSet<int> { 1, 2, 3 }, new Dictionary<string, byte[]> { ["in"] = input }, 7, Path.GetTempPath())
        {
            AmpleVersion = version,
            FloatTakes = floats,
            FloatAll = floats,
        };
        byte[] built = (await BuiltInRenderers.All.Single(r => r.BlockType == type).RenderAsync(request, CancellationToken.None)).First(o => o.Role == "out").Data;
        (float[] wantLeft, float[] wantRight, _, _) = FloatTake.Decode(built);

        string Text(string name) => block.Parameters.LastOrDefault(p => p.Name == name)?.Value ?? template.Parameters.GetValueOrDefault(name) ?? string.Empty;
        EffectSections? sections = block.Sections.Count > 0 ? new EffectSections(block.Sections, template.Sections) : null;
        IStreamingEffect? twin = StreamingEffects.Create(type, Text, Rate, 2, timing: new StreamTiming(1, Bar, Rate, Rate, 4, version, floats, floats), sections: sections);
        Assert.NotNull(twin);
        Assert.True(twin.Exact);
        int late = twin.LatencyFrames, changed = 0;
        for (int at = 0; at < Frames; at += 441)
        {
            int n = Math.Min(441, Frames - at);
            float[] sound = new float[n * 2];
            for (int i = 0; i < n; i++) (sound[2 * i], sound[(2 * i) + 1]) = (left[at + i], right[at + i]);
            if (twin is IFloatStreamingEffect f && f.TakesFloat(floats)) f.ProcessFloat(sound, n, at);
            else
            {
                int[] whole = [.. sound.Select(v => (int)Math.Round(v * 32768))];
                twin.Process(whole, n, at);
                sound = [.. whole.Select(v => v / 32768f)];
            }

            for (int i = 0; i < n; i++)
            {
                int place = at + i - late;   // a block that reads ahead gives its frames that much later
                if (place < 0) continue;
                Assert.True(wantLeft[place] == sound[2 * i] && wantRight[place] == sound[(2 * i) + 1],
                    $"frame {place}: build {wantLeft[place]:R} {wantRight[place]:R}, live {sound[2 * i]:R} {sound[(2 * i) + 1]:R}");
                if (wantLeft[place] != left[place]) changed++;
            }
        }

        Assert.True(changed > Frames / 2, "the block does something to the sound in this case");
    }

    [Theory]
    [InlineData("eq", "  low_hz auto(1:80, 3:600)\n  mid { gain 3 dB }\n")]
    [InlineData("shift", "  seconds -0.5\n")]
    [InlineData("volume", "  left_gain fadein(4)\n")]
    public void What_is_not_read_live_still_plays_its_take(string type, string lines)
    {
        using IDisposable gate = SyntaxGate.Use(SyntaxGate.Implemented);
        BlockNode block = Parser.Parse($"composition \"x\" {{ ample 4  tempo 240  master-seed 7 }}\n\n{type} b {{\n{lines}}}\n", EngineRig.Spec).Blocks.Single(b => b.Name == "b");
        TemplateSpec template = EngineRig.Spec.Templates[type];
        string Text(string name) => block.Parameters.LastOrDefault(p => p.Name == name)?.Value ?? template.Parameters.GetValueOrDefault(name) ?? string.Empty;
        EffectSections? sections = block.Sections.Count > 0 ? new EffectSections(block.Sections, template.Sections) : null;
        Assert.Null(StreamingEffects.Create(type, Text, Rate, 2, timing: new StreamTiming(1, Bar, Rate, Rate, 4, 4, true, true), sections: sections));
    }

    // the shape of the song it was found on: moving bands and sides, and a compressor whose key hears one part a little earlier than the sound
    private static readonly string Song = P.Header()
        + "midi-clip chords at 1 for 6 {\n  chords Am F C G Am F\n}\n"
        + "synth pad at 1 for 6 {\n  from chords.notes -> notes\n}\n"
        + "bass low at 1 for 6 {\n  from chords.notes -> notes\n}\n"
        + "peq tone {\n  band6_type highshelf\n  band6_hz 1300 Hz\n  band6_gain auto(1:0, 3:6, 5.3:-12, 7:0)\n  from pad.audio -> audio\n}\n"
        + "eq dip {\n  mid { gain auto(1:0, 4:-6, 6:5)  hz 160  q 2 }\n  from tone.audio -> audio\n}\n"
        + "volume sides {\n  linked off\n  left_gain auto(1:1.2, 6:-6)\n  right_gain auto(1:-6, 6:1.2)\n  from dip.audio -> audio\n}\n"
        + "shift early {\n  seconds -0.001814059\n  from low.audio -> audio\n}\n"
        + "compressor duck {\n  mode nectar\n  threshold -40 dB\n  ratio 8\n  release 200 ms\n  from sides.audio -> audio\n  from early.audio -> key\n}\n"
        + "master master {\n  from duck.audio -> audio\n}\n";

    [Fact]
    public async Task A_range_that_starts_inside_a_block_of_coefficients_is_the_build()
    {
        using EngineRig rig = await EngineRig.CreateAsync();
        using IDisposable gate = SyntaxGate.Use(SyntaxGate.Implemented);
        AmpleDocument doc = EngineRig.Parse(Song);
        BuildReport report = await rig.Engine.BuildAsync(doc);
        Dictionary<string, byte[]> notes = new(StringComparer.Ordinal) { ["chords"] = P.NotesOf(rig, report, "chords") };
        long a = (3L * P.Bar) + 4321, b = (4L * P.Bar) + 99;
        foreach (string block in new[] { "tone", "dip", "sides", "early", "duck", "master" })
        {
            Planner planner = new(EngineRig.Spec, doc, notes, 6, P.FromStart, Start.Checkpoint, new Checkpoints(), new SegmentStore(1L << 29, P.Bar), new StateLedger());
            Assert.Equal((block, 0), (block, P.Differ(planner.Range(block, a, b), P.Take(rig, report, block), a, b)));
            Assert.Equal(0, planner.EffectsApproximate);
        }
    }
}
