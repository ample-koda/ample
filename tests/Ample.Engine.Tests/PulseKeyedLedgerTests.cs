using Ample.Engine.Engine;
using Ample.Language;
using Xunit.Abstractions;
using P = Ample.Core.Tests.PulseSegmentPlannerTests;

namespace Ample.Core.Tests;

/// <summary>
/// The state ledger advances a keyed effect (a sidechain compressor) bar by bar. The key is a second input: a state that was advanced without it is not the state of Build's
/// keyed render, so a segment that starts from that state sounds different from Build's take (found on Transcendence: atmos_duck, keyed by the kick bus).
/// </summary>
public sealed class PulseKeyedLedgerTests(ITestOutputHelper output)
{
    private const int Bars = 8;

    private static readonly string Song = P.Header()
        + "midi-clip chords at 1 for 8 {\n  chords Am F C G Am F C G\n}\n"
        + "midi-clip beat at 1 for 8 {\n  chords Dm G C Am Dm G C Am\n}\n"
        + "synth pad at 1 for 8 {\n  from chords.notes -> notes\n}\n"
        + "bass kick at 1 for 8 {\n  from beat.notes -> notes\n}\n"
        + "compressor duck {\n  threshold -50 dB\n  ratio 3\n  attack 5 ms\n  release 180 ms\n  from pad.audio -> audio\n  from kick.audio -> key\n}\n"
        + "master master {\n  from duck.audio -> audio\n}\n";

    [Theory]
    [InlineData(2)]
    [InlineData(3)]
    [InlineData(5)]
    public async Task A_keyed_compressor_segment_that_starts_from_the_ledger_is_Builds_take(int bar)
    {
        using EngineRig rig = await EngineRig.CreateAsync();
        AmpleDocument doc = EngineRig.Parse(Song);
        BuildReport report = await rig.Engine.BuildAsync(doc);
        Dictionary<string, byte[]> notes = new(StringComparer.Ordinal) { ["chords"] = P.NotesOf(rig, report, "chords"), ["beat"] = P.NotesOf(rig, report, "beat") };
        short[][] want = P.Take(rig, report, "duck");
        long a = (bar * (long)P.Bar) + 4321, b = ((bar + 1) * (long)P.Bar) + 99;
        SegmentStore store = new(1L << 29, P.Bar);
        Planner planner = new(EngineRig.Spec, doc, notes, Bars, P.FromStart, Start.Checkpoint, new Checkpoints(), store, new StateLedger());
        int differ = P.Differ(planner.Range("duck", a, b), want, a, b);
        output.WriteLine($"bar {bar}: {differ} differ, {planner.EffectsRestored} restored, {planner.EffectsApproximate} from a warm-up");
        Assert.Equal(0, planner.EffectsApproximate);
        Assert.True(planner.EffectsRestored >= 1, "the segment started from the saved state of its bar line");
        Assert.Equal(0, differ);
    }

    [Fact]
    [Trait("Speed", "Slow")]
    public async Task The_key_of_a_bar_of_a_keyed_compressor_changes_when_its_sidechain_changes_the_sound()
    {
        using EngineRig rig = await EngineRig.CreateAsync();
        StateLedger ledger = new();
        async Task<(AmpleDocument Doc, Dictionary<string, byte[]> Notes)> Make(int keyBars)
        {
            AmpleDocument doc = EngineRig.Parse(Song.Replace("bass kick at 1 for 8", $"bass kick at 1 for {keyBars}", StringComparison.Ordinal));
            BuildReport report = await rig.Engine.BuildAsync(doc);
            return (doc, new Dictionary<string, byte[]>(StringComparer.Ordinal) { ["chords"] = P.NotesOf(rig, report, "chords"), ["beat"] = P.NotesOf(rig, report, "beat") });
        }

        (AmpleDocument bd, Dictionary<string, byte[]> bn) = await Make(8);
        (AmpleDocument vd, Dictionary<string, byte[]> vn) = await Make(4);   // the key ends after bar 4: from bar 5 on it is silence, and the keyed sound is not
        short[][] baseAudio = new Planner(EngineRig.Spec, bd, bn, Bars, P.FromStart).Range("duck", 0, (long)Bars * P.Bar);
        short[][] changed = new Planner(EngineRig.Spec, vd, vn, Bars, P.FromStart).Range("duck", 0, (long)Bars * P.Bar);
        Planner baseKeys = new(EngineRig.Spec, bd, bn, Bars, P.FromStart, Start.Checkpoint, new Checkpoints(), null, ledger);
        Planner variantKeys = new(EngineRig.Spec, vd, vn, Bars, P.FromStart, Start.Checkpoint, new Checkpoints(), null, ledger);
        int soundDiffers = 0;
        for (int m = 0; m < Bars; m++)
        {
            long a = (long)m * P.Bar, b = a + P.Bar;
            bool soundEqual = baseAudio[0].AsSpan((int)a, P.Bar).SequenceEqual(changed[0].AsSpan((int)a, P.Bar))
                && baseAudio[1].AsSpan((int)a, P.Bar).SequenceEqual(changed[1].AsSpan((int)a, P.Bar));
            bool keyEqual = baseKeys.SegKey("duck", a, b) == variantKeys.SegKey("duck", a, b);
            output.WriteLine($"bar {m + 1}: sound {(soundEqual ? "same" : "differs")}, key {(keyEqual ? "same" : "differs")}");
            if (!soundEqual) soundDiffers++;
            Assert.True(soundEqual || !keyEqual, $"bar {m + 1} sounds different but its key is the same");   // soundness
        }

        Assert.True(soundDiffers > 0, "the changed sidechain must change the sound somewhere, or the test proves nothing");
    }
}
