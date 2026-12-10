using Ample.Engine.Engine;
using Ample.Language;
using P = Ample.Core.Tests.PulseSegmentPlannerTests;

namespace Ample.Core.Tests;

/// <summary>A block without <c>at ... for ...</c> is as long as Build makes it (its bars, or what feeds it), and the planner gives Build's samples.</summary>
public sealed class PulseUnplacedBlockTests
{
    private const string Source = "midi-clip chords {\n  bars 4\n  chords Am F C G\n}\npiano lead {\n  from chords.notes -> notes\n}\n";

    [Fact]
    public async Task An_instrument_without_a_placement_is_made_as_Build_makes_it() => await Same(Source, "lead");

    [Fact]
    public async Task A_whole_chain_without_placements_up_to_the_master_is_made_as_Build_makes_it() => await Same(
        Source
        + "delay echo {\n  time 250 ms\n  from lead.audio -> audio\n}\n"
        + "mixer mix {\n  from echo.audio -> audio1\n}\n"
        + "master out {\n  from mix.audio -> audio\n}\n",
        "out");

    private static async Task Same(string blocks, string output)
    {
        using EngineRig rig = await EngineRig.CreateAsync();
        AmpleDocument doc = EngineRig.Parse(P.Header() + blocks);
        BuildReport report = await rig.Engine.BuildAsync(doc);
        Assert.DoesNotContain(report.Blocks, b => b.Status == "failed");
        Dictionary<string, byte[]> notes = new(StringComparer.Ordinal) { ["chords"] = P.NotesOf(rig, report, "chords") };
        short[][] take = P.Take(rig, report, output);
        Planner planner = new(EngineRig.Spec, doc, notes, 4, P.FromStart) { ProjectRoot = rig.ProjectRoot };
        Assert.Equal(take[0].Length, planner.Length(output));
        Assert.Equal(0, P.Differ(planner.Range(output, 0, take[0].Length), take, 0, take[0].Length));
    }
}
