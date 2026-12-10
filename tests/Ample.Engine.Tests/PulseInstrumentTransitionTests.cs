using Ample.Engine.Engine;
using Ample.Language;
using Xunit.Abstractions;
using P = Ample.Core.Tests.PulseSegmentPlannerTests;

namespace Ample.Core.Tests;

/// <summary>
/// The state ledger names a bar's transition by the block, the state it starts from and what the bar reads. An instrument whose sound depends on its place in
/// the take (a noise voice, a held voice) and whose saved state is small (the low pass on the sum) can start two bars from the same state with the same
/// notes: the second bar then reused the first one's end state, which is not its own. Found as 275 differing samples at bar 10 of Transcendence.
/// </summary>
public sealed class PulseInstrumentTransitionTests(ITestOutputHelper output)
{
    private const int Bars = 14;

    private static readonly string Song = P.Header()
        + $"midi-clip wind_n at 1 for {Bars} {{\n  bars {Bars}\n  notes {string.Join(' ', Enumerable.Range(1, Bars).Select(b => $"{b}:0:4:74:90;tie=1"))}\n}}\n"
        + $"synth wind at 1 for {Bars} {{\n  wave noise\n  attack 3000 ms\n  decay 1000 ms\n  sustain 100\n  release 4000 ms\n  gain -8 dB\n  channels mono\n"
        + "  from wind_n.notes -> notes\n}\n"
        + "master master {\n  from wind.audio -> audio\n}\n";

    [Fact]
    public async Task A_held_noise_voice_has_Builds_sound_in_every_bar_and_its_own_state_at_every_bar_line()
    {
        using EngineRig rig = await EngineRig.CreateAsync();
        AmpleDocument doc = EngineRig.Parse(Song);
        foreach (Diagnostic d in doc.Diagnostics) output.WriteLine($"{d.Severity} {d.Code} line {d.Line}: {d.Message}");
        BuildReport report = await rig.Engine.BuildAsync(doc);
        foreach (BlockResult r in report.Blocks) output.WriteLine($"{r.Block}: {r.Status} {r.Message}");
        Dictionary<string, byte[]> notes = new(StringComparer.Ordinal) { ["wind_n"] = P.NotesOf(rig, report, "wind_n") };
        short[][] want = P.Take(rig, report, "master");
        Planner planner = new(EngineRig.Spec, doc, notes, Bars, P.FromStart, Start.Checkpoint, new Checkpoints(), new SegmentStore(1L << 29, P.Bar, maxSegmentBars: 1), new StateLedger());
        int total = 0;
        for (int bar = 0; bar < Bars; bar++)
        {
            long a = (long)bar * P.Bar, b = a + P.Bar;
            int differ = P.Differ(planner.Range("master", a, b), want, a, b);
            output.WriteLine($"bar {bar}: {differ} differ");
            total += differ;
        }

        Assert.Equal(0, total);
    }
}
