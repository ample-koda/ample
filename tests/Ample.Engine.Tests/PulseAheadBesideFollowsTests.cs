using Ample.Engine.Engine;
using Ample.Language;
using P = Ample.Core.Tests.PulseSegmentPlannerTests;

namespace Ample.Core.Tests;

/// <summary>While the key of a range waits for a follow, the blocks that wait for no follow are made ahead; the range then finds them and is Build's.</summary>
public sealed class PulseAheadBesideFollowsTests
{
    [Fact]
    [Trait("Speed", "Slow")]
    public async Task Blocks_that_wait_for_no_follow_are_made_while_the_follow_is_open_and_the_range_is_Builds()
    {
        const int Bars = 4;
        AmpleDocument doc = EngineRig.Parse(P.Header2()
            + $"midi-clip chords at 1 for {Bars} {{\n  chords Am F C G\n}}\n"
            + $"synth saw at 1 for {Bars} {{\n  wave saw\n  from chords.notes -> notes\n}}\n"
            + "follow env {\n  band full\n  attack 5 ms\n  release 120 ms\n  normalize on\n  from saw.audio -> audio\n}\n"
            + "filter lp {\n  type lowpass\n  cutoff 110 Hz + 1100 * env.level\n  from saw.audio -> audio\n}\n"
            + $"piano keys at 1 for {Bars} {{\n  from chords.notes -> notes\n}}\n"
            + "delay echo {\n  time 300 ms\n  feedback 40 %\n  from keys.audio -> audio\n}\n"
            + "mixer mix {\n  from lp.audio -> audio1\n  from echo.audio -> audio2\n}\n"
            + "master out {\n  from mix.audio -> audio\n}\n");
        using EngineRig rig = await EngineRig.CreateAsync();
        BuildReport report = await rig.Engine.BuildAsync(doc);
        Assert.DoesNotContain(report.Blocks, b => b.Status == "failed");
        Dictionary<string, byte[]> notes = new(StringComparer.Ordinal) { ["chords"] = P.NotesOf(rig, report, "chords") };
        short[][] take = P.Take(rig, report, "out");
        SegmentStore store = new(1L << 28, P.Bar, maxSegmentBars: 1);
        TaskCompletionSource<GivenFollow> follow = new(TaskCreationOptions.RunContinuationsAsynchronously);   // the measure of the bake, still under way
        SegmentPlanner planner = new(EngineRig.Spec, doc, notes, Bars, P.FromStart, Start.Checkpoint, new Checkpoints(), store, new StateLedger())
        {
            ProjectRoot = rig.ProjectRoot,
            LearnStates = true,
            AheadThreads = 4,
            MeasureMissingFollows = true,
            GivenFollows = new Dictionary<string, Task<GivenFollow>>(StringComparer.Ordinal) { ["env"] = follow.Task },
        };

        Task? beside = planner.AheadBesideFollows("out", 0, P.Bar);
        Assert.NotNull(beside);
        Assert.True(await Task.WhenAny(beside, Task.Delay(TimeSpan.FromSeconds(120))) == beside, "the work beside the follow waited for it");
        foreach (string made in new[] { "echo", "keys" }) Assert.True(Has(planner, store, made), $"{made} was not made while the follow was open");
        // echo and keys, bars 0 and 1 (the range and the bar after it); not lp (it reads the follow), nor the saw only lp reads, nor the mixer or the master above lp
        Assert.Equal(4, store.Stats().Segments);
        Assert.Null(planner.AheadBesideFollows("echo", 0, P.Bar));   // nothing under echo waits for a follow

        follow.SetException(new OperationCanceledException("stopped"));   // the planner measures the follow itself
        foreach (int bar in new[] { 0, 1 })
        {
            long from = (long)bar * P.Bar, to = Math.Min(take[0].Length, from + P.Bar);
            SegmentResult range = planner.Range(new SegmentRequest("out", from, to, true), CancellationToken.None);
            Assert.Equal(0, P.Differ(range.Frames, take, from, to));
        }

        planner.StopBeside();
    }

    private static bool Has(SegmentPlanner planner, SegmentStore store, string block) => store.TryGet(planner.SegKey(block, 0, P.Bar), 0, P.Bar, out _);
}
