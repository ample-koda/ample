#pragma warning disable CA1859 // the tests are about the interface
using Ample.Engine.Engine;
using Ample.Language;

namespace Ample.Core.Tests;

public sealed class SegmentPlannerInterfaceTests
{
    private const int Bars = 8;
    private const int Bar = PulseSegmentPlannerTests.Bar;

    private static async Task<(AmpleDocument Doc, Dictionary<string, byte[]> Notes, short[][] Master)> BuildAsync()
    {
        string song = PulseSegmentPlannerTests.Header()
            + $"midi-clip chords at 1 for {Bars} {{\n  chords Am F C G\n}}\n"
            + $"bass synth at 1 for {Bars} {{\n  from chords.notes -> notes\n}}\n"
            + "delay echo {\n  time 250 ms\n  feedback 35 %\n  from synth.audio -> audio\n}\n"
            + "master master {\n  from echo.audio -> audio\n}\n";
        using EngineRig rig = await EngineRig.CreateAsync();
        AmpleDocument doc = EngineRig.Parse(song);
        BuildReport report = await rig.Engine.BuildAsync(doc);
        Dictionary<string, byte[]> notes = new(StringComparer.Ordinal) { ["chords"] = PulseSegmentPlannerTests.NotesOf(rig, report, "chords") };
        return (doc, notes, PulseSegmentPlannerTests.Take(rig, report, "master"));
    }

    [Fact]
    public async Task A_range_through_the_interface_is_exact_and_says_so()
    {
        (AmpleDocument doc, Dictionary<string, byte[]> notes, short[][] master) = await BuildAsync();
        ISegmentPlanner planner = new Planner(EngineRig.Spec, doc, notes, Bars, PulseSegmentPlannerTests.FromStart);
        SegmentResult result = planner.Range(new SegmentRequest("master", Bar * 3, Bar * 4), CancellationToken.None);
        Assert.True(result.Exact);
        Assert.Equal(0, PulseSegmentPlannerTests.Differ(result.Frames, master, Bar * 3, Bar * 4));
        Assert.Equal((long)Bars * Bar, planner.Length("master"));
    }

    [Fact]
    public async Task A_warm_up_stand_in_is_refused_when_exact_is_required_and_flagged_when_it_is_not()
    {
        (AmpleDocument doc, Dictionary<string, byte[]> notes, _) = await BuildAsync();
        ISegmentPlanner planner = new Planner(EngineRig.Spec, doc, notes, Bars, Bar / 4, Start.Reconstruct);
        SegmentRequest request = new("master", Bar * 5, Bar * 6);
        SegmentResult loose = planner.Range(request with { RequireExact = false }, CancellationToken.None);
        Assert.False(loose.Exact);
        Assert.Throws<NotSupportedException>(() => planner.Range(request, CancellationToken.None));
    }

    [Fact]
    public async Task A_cancelled_request_throws_and_leaves_the_planner_usable()
    {
        (AmpleDocument doc, Dictionary<string, byte[]> notes, short[][] master) = await BuildAsync();
        ISegmentPlanner planner = new Planner(EngineRig.Spec, doc, notes, Bars, PulseSegmentPlannerTests.FromStart);
        using CancellationTokenSource cancelled = new();
        cancelled.Cancel();
        Assert.Throws<OperationCanceledException>(() => planner.Range(new SegmentRequest("master", Bar, Bar * 2), cancelled.Token));
        SegmentResult again = planner.Range(new SegmentRequest("master", Bar, Bar * 2), CancellationToken.None);
        Assert.Equal(0, PulseSegmentPlannerTests.Differ(again.Frames, master, Bar, Bar * 2));
    }
}
