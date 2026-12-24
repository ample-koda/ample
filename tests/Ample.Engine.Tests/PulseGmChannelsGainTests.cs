using Ample.Core.Tests.Instruments;
using Ample.Engine.Engine;
using Ample.Language;
using Xunit.Abstractions;
using P = Ample.Core.Tests.PulseSegmentPlannerTests;

namespace Ample.Core.Tests;

/// <summary>
/// Pulse T16: the twin of a gm block with <c>channels mono</c> and a <c>gain</c> is Build's take. The font has a left panned zone, so the take is stereo
/// before Build sums it to mono (ChannelMode: (left + right) / 2).
/// </summary>
public sealed class PulseGmChannelsGainTests(ITestOutputHelper output)
{
    private const int Bars = 4;

    // the take is stereo before the fold: Build sums it with (left + right) / 2, the twin must do the same (this was left and right, 705,000 samples apart)
    private static string Song(string extra) => P.Header()
        + $"midi-clip chords at 1 for {Bars} {{\n  chords Am F C G\n}}\n"
        + $"gm lead at 1 for {Bars} {{\n  file \"font.sf2\"\n  program 5\n{extra}  from chords.notes -> notes\n}}\n";

    [Theory]
    [InlineData("")]
    [InlineData("  gain -8 dB\n")]
    [InlineData("  channels mono\n")]
    [InlineData("  channels stereo\n")]
    [InlineData("  channels mono\n  gain -8 dB\n")]
    [Trait("Speed", "Slow")]
    public async Task The_twin_of_a_gm_block_is_Builds_take_for_these_channels_and_gain(string extra)
    {
        using EngineRig rig = await EngineRig.CreateAsync();
        await File.WriteAllBytesAsync(Path.Combine(rig.ProjectRoot, "font.sf2"), Sf2Songs.Rich());
        AmpleDocument doc = EngineRig.Parse(Song(extra));
        BuildReport report = await rig.Engine.BuildAsync(doc);
        Assert.True(report.Blocks.All(b => b.Status != "failed"), string.Join("; ", report.Blocks.Where(b => b.Status == "failed").Select(b => b.Block + ": " + b.Message)));
        short[][] take = P.Take(rig, report, "lead");
        Dictionary<string, byte[]> notes = new(StringComparer.Ordinal) { ["chords"] = P.NotesOf(rig, report, "chords") };
        long length = (long)Bars * P.Bar;
        Planner planner = new(EngineRig.Spec, doc, notes, Bars, P.FromStart, Start.Sequential) { ProjectRoot = rig.ProjectRoot };
        int differ = P.Differ(planner.Range("lead", 0, length), take, 0, length);
        int mono = take[0].AsSpan().SequenceEqual(take[1]) ? 1 : 0;
        output.WriteLine($"[{extra.Replace("\n", "|")}] differ={differ} takeMono={mono}");
        Assert.Equal(0, differ);
        foreach (long a in new long[] { P.Bar + 12345, (2L * P.Bar) + 7 })   // from the middle: the folded twin still starts inside its take
        {
            Planner jump = new(EngineRig.Spec, doc, notes, Bars, P.FromStart, Start.Reconstruct) { ProjectRoot = rig.ProjectRoot };
            Assert.Equal(0, P.Differ(jump.Range("lead", a, a + P.Bar), take, a, a + P.Bar));
        }
    }
}
