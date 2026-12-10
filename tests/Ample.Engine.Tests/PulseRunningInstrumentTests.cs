using Ample.Engine.Engine;
using Ample.Language;
using P = Ample.Core.Tests.PulseSegmentPlannerTests;

namespace Ample.Core.Tests;

/// <summary>An instrument that goes on from one range to the next gives Build's samples, and one that is asked for another place is not used there.</summary>
public sealed class PulseRunningInstrumentTests
{
    [Theory]
    [InlineData("piano lead at 1 for 8 {\n  from chords.notes -> notes\n}\n")]
    [InlineData("synth lead at 1 for 8 {\n  cutoff 900\n  from chords.notes -> notes\n}\n")]
    [InlineData("bass lead at 1 for 8 {\n  from chords.notes -> notes\n}\n")]
    public async Task Ranges_in_order_and_out_of_order_are_Builds_frames(string instrument)
    {
        using EngineRig rig = await EngineRig.CreateAsync();
        AmpleDocument doc = EngineRig.Parse(P.Header() + "midi-clip chords at 1 for 8 {\n  chords Am F C G Am F C G\n}\n" + instrument);
        BuildReport report = await rig.Engine.BuildAsync(doc);
        Assert.DoesNotContain(report.Blocks, b => b.Status == "failed");
        Dictionary<string, byte[]> notes = new(StringComparer.Ordinal) { ["chords"] = P.NotesOf(rig, report, "chords") };
        short[][] take = P.Take(rig, report, "lead");
        Planner planner = new(EngineRig.Spec, doc, notes, 8, P.FromStart, Start.Checkpoint, new Checkpoints(), null, new StateLedger()) { ProjectRoot = rig.ProjectRoot };
        long half = P.Bar / 2;
        foreach (long a in new[] { 0, half, 2 * half, 3 * half, 4 * half, 10 * half, 11 * half, 2 * half, 3 * half, 12 * half })
        {
            Assert.Equal(0, P.Differ(planner.Range("lead", a, a + half), take, a, a + half));
        }

        Assert.True(planner.ReusedInstruments >= 5, "reused " + planner.ReusedInstruments);
    }
}
