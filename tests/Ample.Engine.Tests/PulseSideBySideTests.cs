using Ample.Engine.Engine;
using Ample.Language;
using P = Ample.Core.Tests.PulseSegmentPlannerTests;

namespace Ample.Core.Tests;

/// <summary>The inputs of a mixer worked out side by side (SegmentPlanner.EachInput): the frames and the keys are those one input after the other gives.</summary>
public sealed class PulseSideBySideTests
{
    private const int Bars = 8;

    // two mixers under a third, each input a chain of its own (an instrument with an effect that keeps state), one placed later than bar 1
    private static string Song(string third = "Am") => P.Header2()
        + $"midi-clip chords at 1 for {Bars} {{\n  chords Am F C G Am F C G\n}}\n"
        + $"synth saw at 1 for {Bars} {{\n  wave saw\n  from chords.notes -> notes\n}}\n"
        + $"synth sq at 1 for {Bars} {{\n  wave square\n  from chords.notes -> notes\n}}\n"
        + $"synth tri at 1 for {Bars} {{\n  wave triangle\n  from chords.notes -> notes\n}}\n"
        + $"midi-clip late_n at 3 for 4 {{\n  chords Dm G {third} F\n}}\n"
        + "synth late at 3 for 4 {\n  wave saw\n  from late_n.notes -> notes\n}\n"
        + "filter saw_f {\n  type lowpass\n  cutoff 900 Hz\n  resonance 30 %\n  from saw.audio -> audio\n}\n"
        + "filter sq_f {\n  type highpass\n  cutoff 300 Hz\n  from sq.audio -> audio\n}\n"
        + "mixer low {\n  gains -3 -6\n  pan l r\n  from saw_f.audio -> audio1\n  from sq_f.audio -> audio2\n}\n"
        + "limiter low_safe {\n  ceiling -6 dB\n  lookahead 5 ms\n  release 100 ms\n  from low.audio -> audio\n}\n"
        + "mixer high {\n  gains 0 -4\n  from tri.audio -> audio1\n  from late.audio -> audio2\n}\n"
        + "mixer all {\n  gains -2 -3\n  from low_safe.audio -> audio1\n  from high.audio -> audio2\n}\n"
        + "master master {\n  from all.audio -> audio\n}\n";

    private static Planner Local(AmpleDocument doc, Dictionary<string, byte[]> notes, int bars, int threads, Action<string>? probe = null) =>
        new(EngineRig.Spec, doc, notes, bars, P.FromStart, Start.Checkpoint, new Checkpoints(), new SegmentStore(1L << 29, P.Bar, maxSegmentBars: 1), new StateLedger())
        {
            AheadThreads = threads,
            Probe = probe,
        };

    [Fact]
    [Trait("Speed", "Slow")]
    public async Task Inputs_side_by_side_are_the_build_and_key_as_one_after_the_other()
    {
        using EngineRig rig = await EngineRig.CreateAsync();
        AmpleDocument doc = EngineRig.Parse(Song());
        BuildReport built = await rig.Engine.BuildAsync(doc);
        foreach (BlockResult bad in built.Blocks.Where(b => b.TakeId is null)) Assert.Fail($"{bad.Block}: {bad.Status} {bad.Message}");
        Dictionary<string, byte[]> notes = new(StringComparer.Ordinal) { ["chords"] = P.NotesOf(rig, built, "chords"), ["late_n"] = P.NotesOf(rig, built, "late_n") };
        short[][] want = P.Take(rig, built, "master");
        long length = want[0].LongLength;
        int bars = (int)((length + P.Bar - 1) / P.Bar);
        Assert.True(want[0].Any(v => v != 0), "silent: the fixture tests nothing");
        int[] beside = [0];
        foreach ((long a, long b) in new[] { (0L, length), ((3L * P.Bar) - 77, (5L * P.Bar) + 5) })
        {
            Planner sideBySide = Local(doc, notes, bars, 4, point =>
            {
                if (point == "side by side") Interlocked.Increment(ref beside[0]);
            });
            Planner oneByOne = Local(doc, notes, bars, 0);
            Assert.Equal(0, P.Differ(sideBySide.Range("master", a, b), want, a, b));
            Assert.Equal(oneByOne.SegKey("master", a, b), sideBySide.SegKey("master", a, b));
            Assert.Equal(0, P.Differ(oneByOne.Range("master", a, b), want, a, b));
        }

        Assert.True(beside[0] > 0, "no input was worked out side by side: the test runs the old path only");

        // the key reads every input: other notes in one bar of the second input of a mixer under a mixer (song bar 5; the chain is the same) are another key of the
        // master over that bar (both planners above share this code, so their agreement alone proves nothing)
        BuildReport changed = await rig.Engine.BuildAsync(EngineRig.Parse(Song("Em")));
        Dictionary<string, byte[]> otherNotes = new(notes, StringComparer.Ordinal) { ["late_n"] = P.NotesOf(rig, changed, "late_n") };
        Assert.NotEqual(Local(doc, notes, bars, 4).SegKey("master", 4L * P.Bar, 5L * P.Bar), Local(doc, otherNotes, bars, 4).SegKey("master", 4L * P.Bar, 5L * P.Bar));
    }
}
