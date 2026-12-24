using Ample.Audio.Engine;
using Ample.Engine.Engine;
using Ample.Language;
using Ample.Storage.Takes;

namespace Ample.Core.Tests;

/// <summary>The send block in the segment planner: both outputs, a 16-bit and a float input, an ample 2 song, and what the planner still refuses.</summary>
public sealed class PulseSendTests
{
    private const int Bars = 4;
    private const int Bar = PulseSegmentPlannerTests.Bar;

    // two synths into a send (levels -6 and -14), a mixer that adds one or both outputs of the send
    private static string Song(int ample, string takesA, string takesB, string mixerInputs, string sendExtra = "") =>
        $"composition \"send\" {{ ample {ample}  tempo 120  master-seed 7 }}\n"
        + $"midi-clip low at 1 for {Bars} {{\n  notes 1:0:1:48:110 1:2:1:55:100 2:0:2:43:120 3:1:2:50:110\n}}\n"
        + $"midi-clip high at 1 for {Bars} {{\n  notes 1:0.5:0.5:79:90 1:1.5:0.5:76:100 1:3:1:84:110 2:1:1:72:100 4:0:3:67:100\n}}\n"
        + $"synth left at 1 for {Bars} {{\n  wave saw\n  {takesA}\n  from low.notes -> notes\n}}\n"
        + $"synth right at 1 for {Bars} {{\n  wave square\n  {takesB}\n  from high.notes -> notes\n}}\n"
        + $"send feed {{\n  levels -6 -14\n  {sendExtra}\n  from left.audio -> audio1\n  from right.audio -> audio2\n}}\n"
        + $"mixer sum {{\n{mixerInputs}}}\n"
        + "master final {\n  from sum.audio -> audio\n}\n";

    private const string Both = "  from feed.through -> audio1\n  from feed.send -> audio2\n";
    private const string OnlySend = "  from feed.send -> audio1\n";
    private const string OnlyThrough = "  from feed.through -> audio1\n";

    private static async Task<(EngineRig Rig, AmpleDocument Doc, BuildReport Report, Planner Planner)> MadeAsync(string song)
    {
        EngineRig rig = await EngineRig.CreateAsync();
        AmpleDocument doc = EngineRig.Parse(song);
        BuildReport report = await rig.Engine.BuildAsync(doc);
        Dictionary<string, byte[]> notes = new(StringComparer.Ordinal)
        {
            ["low"] = PulseSegmentPlannerTests.NotesOf(rig, report, "low"),
            ["high"] = PulseSegmentPlannerTests.NotesOf(rig, report, "high"),
        };
        return (rig, doc, report, new Planner(EngineRig.Spec, doc, notes, Bars, PulseSegmentPlannerTests.FromStart));
    }

    private static float[][] FloatTakeOf(EngineRig rig, BuildReport report, string block, string role = "audio")
    {
        BlockResult result = report.Blocks.Single(b => b.Block == block);
        Assert.True(result.TakeId is not null, $"{block}: {result.Status} {result.Message}");
        TakeRecord take = rig.Bank.GetTake(result.TakeId!);
        using Stream data = rig.Bank.OpenData(take.Data.First(d => d.Role == role || (role == "audio" && d.Role is "mix" or "out")).DataId);
        using MemoryStream ms = new();
        data.CopyTo(ms);
        byte[] bytes = ms.ToArray();
        Assert.True(FloatTake.Is(bytes), block + " is not a float take");
        (float[] left, float[] right, bool _, int _) = FloatTake.Decode(bytes);
        return [left, right];
    }

    [Theory]
    [InlineData("", "", Both)]
    [InlineData("", "", OnlySend)]
    [InlineData("", "", OnlyThrough)]
    [InlineData("takes 16", "", Both)]   // a 16-bit input and a float one: Build's send still writes floats
    [InlineData("takes 16", "takes 16", Both)]
    [Trait("Speed", "Slow")]
    public async Task An_ample_3_send_gives_Builds_floats_for_each_output_also_from_16_bit_inputs(string takesA, string takesB, string mixerInputs)
    {
        (EngineRig rig, _, BuildReport report, Planner planner) = await MadeAsync(Song(3, takesA, takesB, mixerInputs));
        using (rig)
        {
            float[][] want = FloatTakeOf(rig, report, "sum");
            Assert.Contains(want[0], v => Math.Abs(v) > 0.01f);
            foreach (long a in new[] { 0L, Bar, (Bar * 2) + 777 })
            {
                float[][] got = planner.RangeFloat("sum", a, a + Bar);
                for (int c = 0; c < 2; c++)
                {
                    for (int i = 0; i < Bar; i++) Assert.True(got[c][i].Equals(want[c][a + i]), $"sum {c} at {a + i}: {got[c][i]} against {want[c][a + i]}");
                }
            }
        }
    }

    [Fact]
    public async Task An_ample_2_send_keeps_its_16_bit_bytes_for_both_outputs()
    {
        (EngineRig rig, _, BuildReport report, Planner planner) = await MadeAsync(Song(2, string.Empty, string.Empty, Both));
        using (rig)
        {
            short[][] want = PulseSegmentPlannerTests.Take(rig, report, "sum");
            Assert.Contains(want[0], v => Math.Abs(v) > 300);
            foreach (long a in new[] { 0L, Bar, (Bar * 2) + 777 })
            {
                Assert.Equal(0, PulseSegmentPlannerTests.Differ(planner.Range("sum", a, a + Bar), want, a, a + Bar));
            }

            Assert.Equal(0, planner.FloatStore.Count);
        }
    }

    [Fact]
    public async Task A_send_block_read_on_its_own_gives_each_output_as_Build_makes_it()
    {
        (EngineRig rig, _, BuildReport report, Planner planner) = await MadeAsync(Song(3, string.Empty, "takes 16", Both));
        using (rig)
        {
            // the two halves the planner makes of the send are named feed~through and feed~send; their sum is the mixer's, both are float
            float[][] want = FloatTakeOf(rig, report, "sum");
            float[][] through = planner.RangeFloat("feed~through", Bar, Bar * 2), send = planner.RangeFloat("feed~send", Bar, Bar * 2);
            Assert.Contains(through[0].Zip(send[0]), p => p.First != p.Second);
            for (int i = 0; i < Bar; i++)
            {
                double sum = (through[0][i] * 1.0) + send[0][i];
                Assert.True((float)sum == want[0][Bar + i], $"at {i}");
            }
        }
    }

    [Theory]
    [InlineData("bars 2", "a placed send")]
    [InlineData("levels ctl:x", "control")]
    public async Task A_send_shape_the_planner_does_not_play_is_refused_not_guessed(string extra, string why)
    {
        (EngineRig rig, _, _, Planner planner) = await MadeAsync(Song(3, string.Empty, string.Empty, OnlySend, extra));
        using (rig)
        {
            NotSupportedException refused = Assert.Throws<NotSupportedException>(() => planner.RangeFloat("sum", 0, 1000));
            Assert.Contains(why.Split(' ')[^1], refused.Message, StringComparison.OrdinalIgnoreCase);
        }
    }
}
