using Ample.Audio.Engine;
using Ample.Engine.Engine;
using Ample.Language;
using Ample.Storage.Takes;

namespace Ample.Core.Tests;

/// <summary>
/// One rule for the eq, bitcrusher, filter, deesser and width in ample 3 (plan/findings.md, review of #2891): the take is float for the block type alone, whatever
/// the input holds. A 16-bit input (a <c>takes 16</c> block before it) is widened (steps divided by 32768), so Build, the precision table, the live twins and the
/// planner say the same.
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

    [Theory]
    [MemberData(nameof(Effects))]
    public async Task The_take_the_twin_and_the_planner_are_float_after_a_16_bit_input_and_after_a_float_input(string type, string settings)
    {
        float[][]? widened = null;
        foreach (string sourceTakes in new[] { "takes 16", string.Empty })
        {
            string song = Song(type, settings, sourceTakes);
            using EngineRig rig = await EngineRig.CreateAsync();
            AmpleDocument doc = EngineRig.Parse(song);
            BuildReport report = await rig.Engine.BuildAsync(doc);
            Assert.Equal(sourceTakes.Length == 0, ReadsFloat(rig, report, "duo"));   // the input is what the case says
            byte[] take = TakeBytes(rig, report, "fx");
            Assert.True(FloatTake.Is(take), $"{type} ({sourceTakes}): Build wrote a 16-bit take");
            (float[] tl, float[] tr, _, _) = FloatTake.Decode(take);
            float[][] build = [tl, tr];
            Assert.True(OffSteps(build), $"{type} ({sourceTakes}): the float take lies on 16-bit steps");

            Dictionary<string, byte[]> notes = new(StringComparer.Ordinal)
            {
                ["low"] = PulseSegmentPlannerTests.NotesOf(rig, report, "low"),
                ["high"] = PulseSegmentPlannerTests.NotesOf(rig, report, "high"),
            };
            Planner planner = new(EngineRig.Spec, doc, notes, Bars, PulseSegmentPlannerTests.FromStart);
            float[][] got = planner.RangeFloat("fx", Bar, Bar * 2);   // the live twin on the planner's floats of the input
            double worst = 0;
            for (int c = 0; c < 2; c++)
            {
                for (int i = 0; i < got[c].Length; i++) worst = Math.Max(worst, Math.Abs(got[c][i] - build[c][Bar + i]));
            }

            Assert.True(worst < 1e-4, $"{type} ({sourceTakes}): the planner differs from Build by {worst}");
            Assert.True(OffSteps(got), $"{type} ({sourceTakes}): the planner gives 16-bit steps");
            widened = build;
        }

        Assert.NotNull(widened);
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
