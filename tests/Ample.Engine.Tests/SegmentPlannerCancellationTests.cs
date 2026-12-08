using Ample.Engine.Engine;
using Ample.Language;

namespace Ample.Core.Tests;

// each chunk loop of the planner checks its token itself: a request that is cancelled while it runs stops there, not at the end of the loop (plan 10.3, "cancelled at chunk boundaries")
public sealed class SegmentPlannerCancellationTests
{
    private const int Bars = 24;
    private const int Bar = PulseSegmentPlannerTests.Bar;

    private static async Task<(AmpleDocument Doc, Dictionary<string, byte[]> Notes)> BuildAsync()
    {
        string song = PulseSegmentPlannerTests.Header()
            + $"midi-clip chords at 1 for {Bars} {{\n  chords Am F C G\n}}\n"
            + $"bass synth at 1 for {Bars} {{\n  from chords.notes -> notes\n}}\n"
            + "delay echo {\n  time 250 ms\n  feedback 35 %\n  from synth.audio -> audio\n}\n"
            + "master master {\n  from echo.audio -> audio\n}\n";
        using EngineRig rig = await EngineRig.CreateAsync();
        AmpleDocument doc = EngineRig.Parse(song);
        BuildReport report = await rig.Engine.BuildAsync(doc);
        return (doc, new Dictionary<string, byte[]>(StringComparer.Ordinal) { ["chords"] = PulseSegmentPlannerTests.NotesOf(rig, report, "chords") });
    }

    // The request's Obsolete function is asked at every check of the planner; it turns true at the fourth ask, so the cancel lands inside the loop under test
    // at a fixed point (no timer: a timer is late on a loaded machine). A check that is missing means the fourth ask never comes, and the request returns.
    private static void CancelledInsideItsLoop(Func<Planner> fresh, Action<ISegmentPlanner>? warm, string block, long from, long to)
    {
        Planner planner = fresh();
        warm?.Invoke(planner);
        int asked = 0;
        SegmentRequest request = new(block, from, to, false, () => Interlocked.Increment(ref asked) > 3);
        Assert.Throws<OperationCanceledException>(() => planner.Range(request, CancellationToken.None));
        Assert.Equal(4, asked);   // stopped at the very next check, not at the end of the loop
    }

    [Fact]
    public async Task An_instrument_played_from_its_start_stops_when_cancelled()
    {
        (AmpleDocument doc, Dictionary<string, byte[]> notes) = await BuildAsync();
        CancelledInsideItsLoop(() => new Planner(EngineRig.Spec, doc, notes, Bars, PulseSegmentPlannerTests.FromStart), null, "synth", 0, (long)Bars * Bar);
    }

    [Fact]
    public async Task An_effect_stops_when_cancelled_while_it_runs_over_a_range()
    {
        (AmpleDocument doc, Dictionary<string, byte[]> notes) = await BuildAsync();
        CancelledInsideItsLoop(
            () => new Planner(EngineRig.Spec, doc, notes, Bars, PulseSegmentPlannerTests.FromStart),
            p => p.Range(new SegmentRequest("synth", 0, (long)Bars * Bar, false), CancellationToken.None),   // the input is played already: only the effect's loop is left
            "echo",
            0,
            (long)Bars * Bar);
    }

    [Fact]
    public async Task An_instrument_rebuilt_from_its_notes_stops_when_cancelled()
    {
        (AmpleDocument doc, Dictionary<string, byte[]> notes) = await BuildAsync();
        CancelledInsideItsLoop(() => new Planner(EngineRig.Spec, doc, notes, Bars, Bar / 4, Start.Reconstruct), null, "synth", 0, (long)Bars * Bar);
    }

    [Fact]
    public async Task A_request_that_has_no_loop_to_run_is_still_refused_when_cancelled_before_it_starts()
    {
        (AmpleDocument doc, Dictionary<string, byte[]> notes) = await BuildAsync();
        Planner planner = new(EngineRig.Spec, doc, notes, Bars, PulseSegmentPlannerTests.FromStart);
        using CancellationTokenSource cancelled = new();
        cancelled.Cancel();
        // before the take there is only silence to make: no chunk loop runs, so only the check at the entry of a block's range can stop it
        Assert.Throws<OperationCanceledException>(() => planner.Range(new SegmentRequest("echo", -Bar, 0, false), cancelled.Token));
    }
}
