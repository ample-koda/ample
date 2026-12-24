using Ample.Audio.Engine;
using Ample.Engine.Engine;
using Ample.Language;
using Ample.Storage.Takes;

namespace Ample.Core.Tests;

/// <summary>
/// The take of the eq, bitcrusher, filter, deesser and width (plan/findings.md, review of #2891). In ample 3 they keep the take of v0.3.0: float only after a float
/// input, a 16-bit take after a 16-bit input (owner, 2026-12-19: float by type alone is a rule of <see cref="AmpleVersions.FloatByTypeFrom"/>, ample 4). Build, the
/// precision table, the live twins and the planner say the same; a song forced to ample 4 gets float by type, a 16-bit input widened (steps divided by 32768).
/// </summary>
public sealed class FloatByInputEffectsTests
{
    private const int Bars = 2;
    private const int Bar = PulseSegmentPlannerTests.Bar;

    // two synths panned hard apart (a stereo input whose sides differ), the effect, the master
    private static string Song(string effect, string settings, string sourceTakes) =>
        "composition \"by input\" { ample 3  tempo 120  master-seed 7 }\n"
        + $"midi-clip low at 1 for {Bars} {{\n  notes 1:0:1:48:110 1:2:1:55:100 2:0:2:43:120\n}}\n"
        + $"midi-clip high at 1 for {Bars} {{\n  notes 1:0.5:0.5:79:90 1:1.5:0.5:76:100 1:3:1:84:110 2:1:1:72:100\n}}\n"
        + $"synth left {{\n  wave saw\n  from low.notes -> notes\n}}\n"
        + $"synth right {{\n  wave square\n  from high.notes -> notes\n}}\n"
        + $"mixer duo {{\n  inputs 2\n  pan l r\n  channels stereo\n  {sourceTakes}\n  from left.audio -> audio1\n  from right.audio -> audio2\n}}\n"
        + $"{effect} fx {{\n  {settings}\n  from duo.audio -> audio\n}}\n"
        + "master final {\n  from fx.audio -> audio\n}\n";

    // the plain filter (no resonance, wobble, curve or steeper slope) is float by type in v0.3.0 already: the input guard is only on the moving path
    public static TheoryData<string, string> Effects() => new()
    {
        { "eq", "low 6\n  high -9" },
        { "bitcrusher", "bits 10\n  mix 35" },
        { "filter", "cutoff 900 Hz" },
        { "filter", "cutoff 900 Hz\n  resonance 40 %" },
        { "deesser", "threshold -40 dB" },
        { "width", "width 150" },
    };

    private static bool OffSteps(float[][] x) => x.SelectMany(c => c).Any(v => Math.Abs((v * 32768f) - MathF.Round(v * 32768f)) > 1e-3f);

    /// <summary>The song as the ample 4 reading of it: the version value is set on the parsed document (the parser does not know ample 4 yet).</summary>
    private static AmpleDocument AsAmple4(AmpleDocument doc) => doc.WithProject(doc.Project! with { Ample = AmpleVersions.FloatByTypeFrom });

    private static bool Guarded(string type, string settings) => !(type == "filter" && !settings.Contains("resonance", StringComparison.Ordinal));

    [Theory]
    [MemberData(nameof(Effects))]
    [Trait("Speed", "Slow")]
    public async Task In_ample_3_the_take_is_16_bit_after_a_16_bit_input_and_float_after_a_float_input_and_the_planner_follows(string type, string settings)
    {
        foreach (bool floatInput in new[] { false, true })
        {
            string sourceTakes = floatInput ? string.Empty : "takes 16";
            string label = $"{type} ({(floatInput ? "float input" : sourceTakes)})";
            using EngineRig rig = await EngineRig.CreateAsync();
            AmpleDocument doc = EngineRig.Parse(Song(type, settings, sourceTakes));
            BuildReport report = await rig.Engine.BuildAsync(doc);
            Assert.Equal(floatInput, ReadsFloat(rig, report, "duo"));   // the input is what the case says
            byte[] take = TakeBytes(rig, report, "fx");
            bool expectFloat = floatInput || !Guarded(type, settings);   // as v0.3.0: the guard is the input
            Assert.Equal(expectFloat, FloatTake.Is(take));
            float[][] build = FloatTake.Is(take) ? Floats(take) : Steps16(take);
            Assert.Equal(expectFloat, OffSteps(build));

            float[][] got = PlannerFloats(rig, doc, report, "fx");
            double worst = Worst(got, build);
            Assert.True(worst < 1e-4, $"{label}: the planner differs from Build by {worst}");
            Assert.Equal(expectFloat, OffSteps(got));   // a 16-bit take is on the steps in the twin too
        }
    }

    [Theory]
    [MemberData(nameof(Effects))]
    [Trait("Speed", "Slow")]
    public async Task From_ample_4_the_take_is_float_by_type_after_a_16_bit_input_and_the_planner_follows(string type, string settings)
    {
        using EngineRig rig = await EngineRig.CreateAsync();
        AmpleDocument doc = AsAmple4(EngineRig.Parse(Song(type, settings, "takes 16")));
        BuildReport report = await rig.Engine.BuildAsync(doc);
        Assert.False(ReadsFloat(rig, report, "duo"));
        byte[] take = TakeBytes(rig, report, "fx");
        Assert.True(FloatTake.Is(take), $"{type}: Build wrote a 16-bit take");
        float[][] build = Floats(take);
        Assert.True(OffSteps(build), $"{type}: the float take lies on 16-bit steps");
        float[][] got = PlannerFloats(rig, doc, report, "fx");
        double worst = Worst(got, build);
        Assert.True(worst < 1e-4, $"{type}: the planner differs from Build by {worst}");
        Assert.True(OffSteps(got), $"{type}: the planner gives 16-bit steps");
    }

    [Fact]
    public void The_input_guard_is_a_rule_of_the_version()
    {
        Assert.Equal(4, AmpleVersions.FloatByTypeFrom);
        Assert.True(AmpleVersions.Current >= AmpleVersions.FloatByTypeFrom);   // ample 4 ships the rule; an ample 3 song keeps the guard
        foreach (string type in new[] { "eq", "bitcrusher", "filter", "deesser", "width", "duck" })
        {
            Assert.False(TakePrecision.MakesFrom(type, false, FloatMode.All, false, 3), type);
            Assert.True(TakePrecision.MakesFrom(type, false, FloatMode.All, true, 3), type);
            Assert.True(TakePrecision.MakesFrom(type, false, FloatMode.All, false, AmpleVersions.FloatByTypeFrom), type);
        }

        Assert.True(TakePrecision.MakesFrom("compressor", false, FloatMode.All, false, 3));   // every other type is float by type already
    }

    private static float[][] PlannerFloats(EngineRig rig, AmpleDocument doc, BuildReport report, string block)
    {
        Dictionary<string, byte[]> notes = new(StringComparer.Ordinal)
        {
            ["low"] = PulseSegmentPlannerTests.NotesOf(rig, report, "low"),
            ["high"] = PulseSegmentPlannerTests.NotesOf(rig, report, "high"),
        };
        Planner planner = new(EngineRig.Spec, doc, notes, Bars, PulseSegmentPlannerTests.FromStart);
        return planner.RangeFloat(block, Bar, Bar * 2);   // the live twin on the planner's input
    }

    private static double Worst(float[][] got, float[][] build)
    {
        double worst = 0;
        for (int c = 0; c < 2; c++)
        {
            for (int i = 0; i < got[c].Length; i++) worst = Math.Max(worst, Math.Abs(got[c][i] - build[c][Bar + i]));
        }

        return worst;
    }

    private static float[][] Floats(byte[] take)
    {
        (float[] l, float[] r, _, _) = FloatTake.Decode(take);
        return [l, r];
    }

    // a 16-bit take as floats (steps divided by 32768)
    private static float[][] Steps16(byte[] take)
    {
        (StereoBuffer both, _) = Ample.Audio.Engine.ChannelAudio.Decode(take);
        return [[.. both.Left.Select(v => v / 32768f)], [.. both.Right.Select(v => v / 32768f)]];
    }

    private static bool ReadsFloat(EngineRig rig, BuildReport report, string block) => FloatTake.Is(TakeBytes(rig, report, block));

    private static byte[] TakeBytes(EngineRig rig, BuildReport report, string block)
    {
        BlockResult result = report.Blocks.Single(b => b.Block == block);
        TakeRecord take = rig.Bank.GetTake(result.TakeId!);
        using Stream data = rig.Bank.OpenData(take.Data.First(d => d.Role is "mix" or "audio" or "out" or "master").DataId);
        using MemoryStream ms = new();
        data.CopyTo(ms);
        return ms.ToArray();
    }
}
