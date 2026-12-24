using Ample.Engine.Engine;
using Ample.Language;
using P = Ample.Core.Tests.PulseSegmentPlannerTests;

namespace Ample.Core.Tests;

/// <summary>
/// Pulse with the 2.0 effects (plan instrument-depth ID15): their twins save their state at the checkpoints of the walk, and a seek that starts from one gives
/// Build's take, with no effect warmed up instead.
/// </summary>
public sealed class PulseSectionTwinTests
{
    private const int Bars = 12, Spacing = 4;
    private static readonly TimeSpan Patience = TimeSpan.FromSeconds(120);

    private static readonly string Song = P.Header()
        + $"midi-clip chords at 1 for {Bars} {{\n  chords Am F C G\n}}\n"
        + $"synth pad at 1 for {Bars} {{\n  from chords.notes -> notes\n}}\n"
        + "delay d0 {\n  time 250 ms\n  feedback 45 %\n  echo { mode pingpong }\n  wobble { rate 1.3 Hz  depth 1 ms }\n  from pad.audio -> audio\n}\n"
        + "compressor c0 {\n  threshold -24 dB\n  ratio 4\n  detector { lookahead 2 ms }\n  from d0.audio -> audio\n}\n"
        + "peq q0 {\n  band 2 { hz 700 Hz  gain 4 dB  dynamic above  threshold -30 dB }\n  band 7 { type highshelf  hz 6000 Hz  gain -5 dB  stereo side }\n"
        + "  from c0.audio -> audio\n}\n"
        + "reverb r0 {\n  room { type hall  time 1.5 s }\n  modulation { rate 0.5 Hz  depth 1 ms }\n  from q0.audio -> audio\n}\n"
        + "master master {\n  from r0.audio -> audio\n}\n";

    [Fact]
    [Trait("Speed", "Slow")]
    public async Task A_seek_after_the_walk_starts_the_2_0_effects_from_their_saved_state_and_is_Builds_take()
    {
        using EngineRig rig = await EngineRig.CreateAsync();
        AmpleDocument doc;
        using (SyntaxGate.Use(SyntaxGate.Implemented)) doc = EngineRig.Parse(Song);
        Assert.DoesNotContain(doc.Diagnostics, d => d.Severity == Severity.Error);
        BuildReport report = await rig.Engine.BuildAsync(doc);
        Dictionary<string, byte[]> notes = new(StringComparer.Ordinal) { ["chords"] = P.NotesOf(rig, report, "chords") };
        short[][] want = P.Take(rig, report, "master");
        StateLedger ledger = new() { Spacing = Spacing };
        Planner Make(SegmentStore? store = null) =>
            new(EngineRig.Spec, doc, notes, Bars, P.FromStart, Start.Checkpoint, new Checkpoints(), store ?? new SegmentStore(1L << 29, P.Bar, maxSegmentBars: 1), ledger);

        SegmentStore walkStore = new(1L << 29, P.Bar, maxSegmentBars: 1);
        Planner walker = Make(walkStore);
        using (SegmentScheduler scheduler = new(1))
        using (SegmentJobs jobs = new(scheduler, walkStore, walker, (b, f, t, o) => walker.SegKey(b, f, t, o)))
        {
            SegmentWalk walk = jobs.StartCheckpointWalk(TimeSpan.Zero);
            Assert.True(walk.Ticket.Wait(Patience), "the walk did not end");
        }

        string[] effects = ["d0", "c0", "q0", "r0"];
        Assert.All(effects, e => Assert.Contains(walker.AdvancedBars, x => x.Block == e));

        Planner seek = Make();
        long a = (7L * P.Bar) + 4321, b = (8L * P.Bar) + 99;
        Assert.Equal(0, P.Differ(seek.Range("master", a, b), want, a, b));
        Assert.Equal(0, seek.EffectsApproximate);
        Assert.True(seek.EffectsRestored >= 1);
    }
}
