using Ample.Audio.Engine;
using Ample.Engine.Engine;
using Ample.Language;
using Ample.Storage.Takes;

namespace Ample.Core.Tests;

/// <summary>The join block in the segment planner: its inputs one after the other with a gap, 16-bit and float, against the take Build makes, and what the planner still refuses.</summary>
public sealed class PulseJoinTests
{
    private const int Bars = 4;
    private const int Bar = PulseSegmentPlannerTests.Bar;

    // 0.25 s and one beat at 120 BPM, 44100 Hz: 11025 + 22050 frames between two parts (not a bar line)
    private const long Gap = 33075;

    // three synths of 2, 3 and 1 bars, joined in the order of their ports; `ports` says which of the join's inputs they go into
    private static string Song(int ample, string takes, string ports, string joinExtra = "", string channels = "", string gap = "seconds 0.25s\n  beats 1") =>
        $"composition \"join\" {{ ample {ample}  tempo 120  master-seed 7 }}\n"
        + $"midi-clip low at 1 for {Bars} {{\n  notes 1:0:1:48:110 1:2:1:55:100 2:0:2:43:120 3:1:2:50:110\n}}\n"
        + $"midi-clip high at 1 for {Bars} {{\n  notes 1:0.5:0.5:79:90 1:1.5:0.5:76:100 1:3:1:84:110 2:1:1:72:100 4:0:3:67:100\n}}\n"
        + $"synth one at 1 for 2 {{\n  wave saw\n  {takes}\n  from low.notes -> notes\n}}\n"
        + $"synth two at 1 for 3 {{\n  wave square\n  from high.notes -> notes\n}}\n"
        + $"synth three at 1 for 1 {{\n  wave triangle\n  from low.notes -> notes\n}}\n"
        + $"join sequence {{\n  {gap}\n  {joinExtra}\n  {channels}\n{ports}}}\n"
        + "master final {\n  from sequence.audio -> audio\n}\n";

    private const string Two = "  from one.audio -> audio1\n  from two.audio -> audio2\n";
    private const string Three = "  from one.audio -> audio1\n  from two.audio -> audio2\n  from three.audio -> audio3\n";
    private const string Skipped = "  from one.audio -> audio2\n  from three.audio -> audio5\n";

    private static async Task<(EngineRig Rig, BuildReport Report, Planner Planner)> MadeAsync(string song)
    {
        EngineRig rig = await EngineRig.CreateAsync();
        AmpleDocument doc = EngineRig.Parse(song);
        BuildReport report = await rig.Engine.BuildAsync(doc);
        Dictionary<string, byte[]> notes = new(StringComparer.Ordinal)
        {
            ["low"] = PulseSegmentPlannerTests.NotesOf(rig, report, "low"),
            ["high"] = PulseSegmentPlannerTests.NotesOf(rig, report, "high"),
        };
        return (rig, report, new Planner(EngineRig.Spec, doc, notes, Bars, PulseSegmentPlannerTests.FromStart));
    }

    private static float[][] FloatTakeOf(EngineRig rig, BuildReport report, string block)
    {
        BlockResult result = report.Blocks.Single(b => b.Block == block);
        Assert.True(result.TakeId is not null, $"{block}: {result.Status} {result.Message}");
        TakeRecord take = rig.Bank.GetTake(result.TakeId!);
        using Stream data = rig.Bank.OpenData(take.Data.First(d => d.Role is "audio" or "mix" or "out").DataId);
        using MemoryStream ms = new();
        data.CopyTo(ms);
        byte[] bytes = ms.ToArray();
        Assert.True(FloatTake.Is(bytes), block + " is not a float take");
        (float[] left, float[] right, bool _, int _) = FloatTake.Decode(bytes);
        return [left, right];
    }

    // ranges that start before, inside and after a part, cross a gap and a part border, and end at the end of the take
    private static IEnumerable<(long A, long B)> Ranges(long length)
    {
        (long A, long B)[] all =
        [
            (0, 1000), (0, length), (Bar, Bar + 5000), ((2 * Bar) - 700, (2 * Bar) + Gap + 700), ((2 * Bar) + 10, (2 * Bar) + 20), (2 * Bar, (2 * Bar) + Gap),
            ((2 * Bar) + Gap, (5 * Bar) + Gap), (length - 30001, length), (length - 1, length),
        ];
        return all.Where(r => r.B <= length);
    }

    [Theory]
    [InlineData(Two, "")]
    [InlineData(Three, "")]
    [InlineData(Skipped, "")]   // in2 and in5: the ports decide the order, not their numbers
    [InlineData(Three, "channels mono")]
    public async Task A_16_bit_join_is_Builds_take_in_every_range(string ports, string channels)
    {
        (EngineRig rig, BuildReport report, Planner planner) = await MadeAsync(Song(2, string.Empty, ports, channels: channels));
        using (rig)
        {
            short[][] want = PulseSegmentPlannerTests.Take(rig, report, "sequence");
            Assert.True(want[0].Length > 3 * Bar, "the join is longer than the song");
            Assert.Equal(want[0].Length, planner.Length("sequence"));
            Assert.Contains(want[0], v => Math.Abs(v) > 300);
            foreach ((long a, long b) in Ranges(want[0].Length)) Assert.Equal(0, PulseSegmentPlannerTests.Differ(planner.Range("sequence", a, b), want, a, b));
            long end = Bars * (long)Bar;
            Assert.Equal(0, PulseSegmentPlannerTests.Differ(planner.Range("final", 0, end), PulseSegmentPlannerTests.Take(rig, report, "final"), 0, end));   // read through the master
        }
    }

    [Theory]
    [InlineData(Two, "", "")]
    [InlineData(Three, "", "")]
    [InlineData(Skipped, "", "")]
    [InlineData(Three, "takes 16", "")]   // a 16-bit input of a float join: its steps / 32768, as Build decodes them
    [InlineData(Three, "", "channels mono")]
    public async Task An_ample_3_join_gives_Builds_floats_in_every_range(string ports, string takes, string channels)
    {
        (EngineRig rig, BuildReport report, Planner planner) = await MadeAsync(Song(3, takes, ports, channels: channels));
        using (rig)
        {
            float[][] want = FloatTakeOf(rig, report, "sequence");
            Assert.True(want[0].Length > 3 * Bar, "the join is longer than the song");
            Assert.Contains(want[0], v => Math.Abs(v) > 0.01f);
            foreach ((long a, long b) in Ranges(want[0].Length))
            {
                float[][] got = planner.RangeFloat("sequence", a, b);
                for (int c = 0; c < 2; c++)
                {
                    for (long i = a; i < b; i++) Assert.True(BitConverter.SingleToInt32Bits(got[c][i - a]) == BitConverter.SingleToInt32Bits(want[c][i]), $"sequence {c} at {i}");
                }
            }
        }
    }

    [Theory]
    [InlineData("enabled off", "seconds 0.25s", "passes its first input")]
    [InlineData("bars 2", "seconds 0.25s", "placed join")]
    [InlineData("", "seconds ctl:x", "control")]
    public async Task A_join_shape_the_planner_does_not_play_is_refused_not_guessed(string extra, string gap, string why)
    {
        (EngineRig rig, _, Planner planner) = await MadeAsync(Song(3, string.Empty, Two, extra, gap: gap));
        using (rig)
        {
            NotSupportedException refused = Assert.Throws<NotSupportedException>(() => planner.RangeFloat("sequence", 0, 1000));
            Assert.Contains(why, refused.Message, StringComparison.OrdinalIgnoreCase);
        }
    }
}
