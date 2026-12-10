using Ample.Engine.Engine;
using Ample.Language;
using Xunit.Abstractions;
using P = Ample.Core.Tests.PulseSegmentPlannerTests;

namespace Ample.Core.Tests;

/// <summary>The check on a quick start (<c>SegmentPlanner.QuickDeviations</c>): silent when the sound is right, and it names the block that is off when it is not.</summary>
public sealed class PulseQuickStartCheckTests(ITestOutputHelper output)
{
    private const int Bars = 8;

    private async Task<IReadOnlyList<Ample.Engine.Segments.QuickDeviation>> Check(string effect, int back, int bar)
    {
        using EngineRig rig = await EngineRig.CreateAsync();
        string song = P.Header()
            + $"midi-clip chords at 1 for {Bars} {{\n  chords Am F C G Am F C G\n}}\n"
            + $"piano lead at 1 for {Bars} {{\n  from chords.notes -> notes\n}}\n"
            + effect
            + "master master {\n  from fx.audio -> audio\n}\n";
        AmpleDocument doc = EngineRig.Parse(song);
        BuildReport report = await rig.Engine.BuildAsync(doc);
        Assert.DoesNotContain(report.Blocks, b => b.Status == "failed");
        Dictionary<string, byte[]> notes = new(StringComparer.Ordinal) { ["chords"] = P.NotesOf(rig, report, "chords") };
        Planner Make(long warm) => new(EngineRig.Spec, doc, notes, Bars, warm, Start.Reconstruct) { ProjectRoot = rig.ProjectRoot };
        IReadOnlyList<Ample.Engine.Segments.QuickDeviation> found =
            Planner.QuickDeviations(Make(back * (long)P.Bar), Make(P.FromStart), "master", bar * (long)P.Bar, (bar + 1) * (long)P.Bar);
        foreach (Ample.Engine.Segments.QuickDeviation d in found) output.WriteLine(d.ToString());
        return found;
    }

    [Fact]
    public async Task An_echo_begun_too_late_is_found_and_named_as_the_cause()
    {
        IReadOnlyList<Ample.Engine.Segments.QuickDeviation> found =
            await Check("delay fx {\n  time 1500 ms\n  feedback 80 %\n  from lead.audio -> audio\n}\n", back: 0, bar: 5);
        Ample.Engine.Segments.QuickDeviation cause = Assert.Single(found, d => d.Cause);
        Assert.Equal("fx", cause.Block);
        Assert.StartsWith("PULSE-QUICK-DIFF cause block=fx type=delay ", cause.ToString(), StringComparison.Ordinal);
        Assert.Contains(found, d => d.Block == "master" && !d.Cause);
    }

    [Fact]
    public async Task A_block_placed_later_in_the_song_is_compared_where_it_is_heard_so_the_mix_is_not_blamed_for_it()
    {
        using EngineRig rig = await EngineRig.CreateAsync();
        string song = P.Header()
            + "midi-clip chords at 1 for 4 {\n  chords Am F C G\n}\n"
            + "piano lead at 5 for 4 {\n  from chords.notes -> notes\n}\n"
            + "delay fx {\n  time 1500 ms\n  feedback 80 %\n  from lead.audio -> audio\n}\n"
            + "mixer mix {\n  from fx.audio -> audio1\n}\n"
            + "master master {\n  from mix.audio -> audio\n}\n";
        AmpleDocument doc = EngineRig.Parse(song);
        BuildReport report = await rig.Engine.BuildAsync(doc);
        Assert.DoesNotContain(report.Blocks, b => b.Status == "failed");
        Dictionary<string, byte[]> notes = new(StringComparer.Ordinal) { ["chords"] = P.NotesOf(rig, report, "chords") };
        Planner Make(long warm) => new(EngineRig.Spec, doc, notes, Bars, warm, Start.Reconstruct) { ProjectRoot = rig.ProjectRoot };
        IReadOnlyList<Ample.Engine.Segments.QuickDeviation> found = Planner.QuickDeviations(Make(0), Make(P.FromStart), "master", 6L * P.Bar, 7L * P.Bar);
        foreach (Ample.Engine.Segments.QuickDeviation d in found) output.WriteLine(d.ToString());
        Assert.Equal("fx", Assert.Single(found, d => d.Cause).Block);
        Assert.Contains(found, d => d.Block == "mix" && !d.Cause);
    }

    [Fact]
    public async Task Nothing_is_reported_when_the_effects_begin_at_the_start_of_the_song() =>
        Assert.Empty(await Check("delay fx {\n  time 1500 ms\n  feedback 80 %\n  from lead.audio -> audio\n}\n", back: Bars, bar: 5));
}
