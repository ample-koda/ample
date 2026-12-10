using Ample.Engine.Engine;
using Ample.Language;
using P = Ample.Core.Tests.PulseSegmentPlannerTests;

namespace Ample.Core.Tests;

/// <summary>A bar rendered exactly also writes down the state at its end, so no state pass renders it again; the sound stays Build's.</summary>
public sealed class PulseOneRenderTests
{
    [Fact]
    public async Task Blocks_made_ahead_on_several_threads_give_Builds_bytes()
    {
        using EngineRig rig = await EngineRig.CreateAsync();
        AmpleDocument doc = EngineRig.Parse(P.Header()
            + "midi-clip chords at 1 for 6 {\n  chords Am F C G Am F\n}\n"
            + "synth lead at 1 for 6 {\n  from chords.notes -> notes\n}\n"
            + "piano keys at 2 for 4 {\n  from chords.notes -> notes\n}\n"
            + "filter low {\n  from lead.audio -> audio\n}\n"
            + "delay echo {\n  time 700 ms\n  feedback 60 %\n  from keys.audio -> audio\n}\n"
            + "mixer mix {\n  from low.audio -> audio1\n  from echo.audio -> audio2\n}\n"
            + "master out {\n  from mix.audio -> audio\n}\n");
        BuildReport report = await rig.Engine.BuildAsync(doc);
        Assert.DoesNotContain(report.Blocks, b => b.Status == "failed");
        Dictionary<string, byte[]> notes = new(StringComparer.Ordinal) { ["chords"] = P.NotesOf(rig, report, "chords") };
        short[][] take = P.Take(rig, report, "out");
        Planner planner = new(EngineRig.Spec, doc, notes, 6, P.FromStart, Start.Checkpoint, new Checkpoints(), new Ample.Engine.Segments.SegmentStore(1L << 28, P.Bar, maxSegmentBars: 1), new StateLedger())
        {
            ProjectRoot = rig.ProjectRoot,
            LearnStates = true,
            AheadThreads = 4,
        };

        foreach (int bar in new[] { 0, 1, 2, 5, 3, 4 })
        {
            long from = (long)bar * P.Bar, to = Math.Min(take[0].Length, from + P.Bar);
            Ample.Engine.Segments.SegmentResult made = planner.Range(new Ample.Engine.Segments.SegmentRequest("out", from, to, true), CancellationToken.None);
            Assert.Equal(0, P.Differ(made.Frames, take, from, to));
        }
    }

    [Fact]
    public async Task Bars_played_in_order_learn_their_states_and_equal_Build()
    {
        using EngineRig rig = await EngineRig.CreateAsync();
        AmpleDocument doc = EngineRig.Parse(P.Header()
            + "midi-clip chords at 1 for 6 {\n  chords Am F C G Am F\n}\n"
            + "synth lead at 1 for 6 {\n  from chords.notes -> notes\n}\n"
            + "filter low {\n  from lead.audio -> audio\n}\n"
            + "delay echo {\n  time 700 ms\n  feedback 60 %\n  from low.audio -> audio\n}\n"
            + "master out {\n  from echo.audio -> audio\n}\n");
        BuildReport report = await rig.Engine.BuildAsync(doc);
        Assert.DoesNotContain(report.Blocks, b => b.Status == "failed");
        Dictionary<string, byte[]> notes = new(StringComparer.Ordinal) { ["chords"] = P.NotesOf(rig, report, "chords") };
        short[][] take = P.Take(rig, report, "out");
        StateLedger ledger = new();
        Planner planner = new(EngineRig.Spec, doc, notes, 6, P.FromStart, Start.Checkpoint, new Checkpoints(), new SegmentStore(1L << 28, P.Bar, maxSegmentBars: 1), ledger)
        {
            ProjectRoot = rig.ProjectRoot,
            LearnStates = true,
        };

        for (int bar = 0; bar < 6; bar++)
        {
            long from = (long)bar * P.Bar, to = Math.Min(take[0].Length, from + P.Bar);
            Assert.Equal(0, P.Differ(planner.Range("out", from, to), take, from, to));
        }

        Assert.True(ledger.Learned >= 8, $"learned {ledger.Learned}");
    }
}
