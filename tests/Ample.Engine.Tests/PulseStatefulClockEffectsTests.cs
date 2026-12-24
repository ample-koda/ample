using Ample.Engine.Engine;
using Ample.Language;
using Xunit.Abstractions;
using P = Ample.Core.Tests.PulseSegmentPlannerTests;

namespace Ample.Core.Tests;

/// <summary>
/// The filter on a curve or a wobble, the tremolo and the fade save their state (<c>IStatefulEffect</c>), so the segment planner starts a segment from the state at its
/// bar line and not from frame 0 (the cold seek of Transcendence grew with the square of the bar). The sound stays Build's take, bit for bit.
/// </summary>
public sealed class PulseStatefulClockEffectsTests(ITestOutputHelper output)
{
    private const int Bars = 12;

    // odd values on purpose: 100.3 Hz, 0.7 %, a curve with points at 2.3 and 7.5, a wobble of 1.7 octaves, a rate of 0.7 Hz and a phase of 33.3 degrees
    private static readonly string Song = P.Header()
        + "midi-clip chords at 1 for 12 {\n  chords Am F C G Am F C G Dm G C Am\n}\n"
        + "synth lead at 1 for 12 {\n  from chords.notes -> notes\n}\n"
        + "filter sweep {\n  type lowpass\n  slope 24\n  resonance 0.7 %\n  cutoff auto(1:100.3, 2.3:4999.7, 7.5:301.1, 11:9000)\n  from lead.audio -> audio\n}\n"
        + "filter wobble {\n  type highpass\n  cutoff 100.3 Hz\n  lfo_rate 1/8t\n  lfo_depth 1.7\n  lfo_shape triangle\n  from sweep.audio -> audio\n}\n"
        + "filter plain {\n  type lowpass\n  cutoff auto(1:20000, 6.3:700.7, 12:20000)\n  from wobble.audio -> audio\n}\n"
        + "tremolo flutter {\n  rate 0.7\n  depth 83\n  phase 33.3\n  from plain.audio -> audio\n}\n"
        + "fade out {\n  direction out\n  start 8.3\n  length 3.1\n  shape exp\n  from flutter.audio -> audio\n}\n"
        + "master master {\n  from out.audio -> audio\n}\n";

    private static readonly string[] Chain = ["sweep", "wobble", "plain", "flutter", "out", "master"];

    [Theory]
    [InlineData(5)]
    [InlineData(9)]
    [Trait("Speed", "Slow")]
    public async Task A_segment_of_the_chain_at_bar_N_starts_from_the_saved_state_and_is_Builds_take(int bar)
    {
        using EngineRig rig = await EngineRig.CreateAsync();
        AmpleDocument doc = EngineRig.Parse(Song);
        BuildReport report = await rig.Engine.BuildAsync(doc);
        Dictionary<string, byte[]> notes = new(StringComparer.Ordinal) { ["chords"] = P.NotesOf(rig, report, "chords") };
        long a = (bar * (long)P.Bar) + 4321, b = ((bar + 1) * (long)P.Bar) + 99;   // the middle of a bar, to the middle of the next
        foreach (string block in Chain)
        {
            short[][] want = P.Take(rig, report, block);
            SegmentStore store = new(1L << 29, P.Bar);
            Planner planner = new(EngineRig.Spec, doc, notes, Bars, P.FromStart, Start.Checkpoint, new Checkpoints(), store, new StateLedger());
            int differ = P.Differ(planner.Range(block, a, b), want, a, b);
            output.WriteLine($"bar {bar} {block}: {differ} differ, {planner.EffectFrames} effect frames ({planner.EffectFrames / (double)P.Bar:0.0} bars), "
                + $"{planner.EffectsRestored} restored, {planner.EffectsApproximate} from a warm-up");
            Assert.Equal(0, differ);
            Assert.Equal(0, planner.EffectsApproximate);
            if (block != "master") Assert.True(planner.EffectsRestored >= 1, block + ": the segment started from the saved state of its bar line");
        }
    }

    [Fact]
    [Trait("Speed", "Slow")]
    public async Task The_work_of_the_chain_at_bar_N_grows_with_N_and_not_with_the_square_of_N()
    {
        using EngineRig rig = await EngineRig.CreateAsync();
        AmpleDocument doc = EngineRig.Parse(Song);
        BuildReport report = await rig.Engine.BuildAsync(doc);
        Dictionary<string, byte[]> notes = new(StringComparer.Ordinal) { ["chords"] = P.NotesOf(rig, report, "chords") };
        short[][] want = P.Take(rig, report, "out");
        SegmentStore store = new(1L << 29, P.Bar);
        Planner planner = new(EngineRig.Spec, doc, notes, Bars, P.FromStart, Start.Checkpoint, new Checkpoints(), store, new StateLedger());
        long before = 0;
        for (int bar = 2; bar < Bars - 1; bar++)
        {
            long a = bar * (long)P.Bar, b = a + P.Bar;
            Assert.Equal(0, P.Differ(planner.Range("out", a, b), want, a, b));
            long cost = planner.EffectFrames - before;
            before = planner.EffectFrames;
            output.WriteLine($"bar {bar}: {cost / (double)P.Bar:0.0} bars of effect audio for the next segment");
            // five effects after the synth: each advances one bar and renders its own segment, never the bars from the start
            // the first segment pays for the states of the bars before it (once); after that each bar costs the same
            if (bar > 2) Assert.True(cost <= 5L * 4 * P.Bar, $"bar {bar} cost {cost / (double)P.Bar:0.0} bars of effect audio, more than a segment's own share");
        }
    }
}
