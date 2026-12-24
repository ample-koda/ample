using Ample.Engine.Engine;
using Ample.Language;
using P = Ample.Core.Tests.PulseSegmentPlannerTests;

namespace Ample.Core.Tests;

/// <summary>
/// An effect placed later than the sound it reads (<c>volume fx at 9 for 2</c> on a source that plays from bar 1) processes the
/// bars of its own placement: its take is bars 9 and 10 of its input, not the first two bars of the input's take, and it lasts
/// its own bars (bug 1 of 2026-12-09, plan/findings.md). Pulse's planner plays it the same way.
/// </summary>
[Trait("Category", "Engine")]
public sealed class PlacedEffectInputTests
{
    // a different chord in each of 12 bars, so a read from the wrong bar is another sound; volume at its default changes nothing
    private static string Song(int at) => "composition \"fx\" { ample 1  tempo 120  master-seed 7 }\n"
        + "midi-clip chords at 1 for 12 {\n  chords Am F C G Dm Em Bb E A D Am C\n}\n"
        + "synth lead {\n  from chords.notes -> notes\n}\n"
        + $"volume fx at {at} for 2 {{\n  from lead.audio -> audio\n}}\n";

    [Theory]
    [InlineData(9)]
    [InlineData(5)]
    public async Task A_placed_effect_reads_the_bars_of_its_placement_from_its_input(int at)
    {
        using EngineRig rig = await EngineRig.CreateAsync();
        BuildReport built = await rig.Engine.BuildAsync(EngineRig.Parse(Song(at)));
        short[][] lead = P.Take(rig, built, "lead"), fx = P.Take(rig, built, "fx");
        long from = (long)(at - 1) * P.Bar;
        Assert.True(lead[0].Skip((int)from).Take(2 * P.Bar).Any(v => v != 0), "the source is silent there: the fixture tests nothing");
        Assert.Equal(0, P.Differ(fx, lead, from, from + (2 * P.Bar)));   // also exactly two bars long: no tail of the rest of the input
    }

    [Fact]
    public async Task Moving_a_placed_effect_makes_a_new_take_of_the_bars_it_moved_to()
    {
        using EngineRig rig = await EngineRig.CreateAsync();
        BuildReport first = await rig.Engine.BuildAsync(EngineRig.Parse(Song(9)));
        BuildReport moved = await rig.Engine.BuildAsync(EngineRig.Parse(Song(5)));
        string? before = first.Blocks.Single(b => b.Block == "fx").TakeId, after = moved.Blocks.Single(b => b.Block == "fx").TakeId;
        Assert.NotNull(after);
        Assert.NotEqual(before, after);
        Assert.Equal(0, P.Differ(P.Take(rig, moved, "fx"), P.Take(rig, moved, "lead"), 4L * P.Bar, 6L * P.Bar));
    }

    // the sound starts at bar 9 and runs past the filter's end (bar 12): the filter is placed at 9 for 4, a delay follows it
    // and the master places the chain
    private const string Late = "composition \"fx\" { ample 1  tempo 120  master-seed 7 }\n"
        + "midi-clip phrase {\n  notes \"9:0:4:57:100 10:0:4:60:100 11:0:4:64:100 12:0:4:57:100 13:0:4:60:100 14:0:4:64:100\"\n"
        + "  bars 16\n}\n"
        + "synth lead {\n  from phrase.notes -> notes\n}\n"
        + "filter f at 9 for 4 {\n  type lowpass\n  slope 24\n  resonance 40 %\n  cutoff 900 Hz\n  from lead.audio -> audio\n}\n"
        + "delay echo {\n  time 250 ms\n  feedback 35 %\n  from f.audio -> audio\n}\n"
        + "master master {\n  from echo.audio -> audio\n}\n";

    // a limiter looks ahead: its last frames hear the input after its end, which Build cuts away
    [Theory]
    [InlineData("")]
    [InlineData("limiter")]
    [Trait("Speed", "Slow")]
    public async Task Pulse_plays_a_placed_effect_and_what_follows_it_as_Build_made_them(string other)
    {
        string song = other.Length == 0 ? Late
            : Late.Replace(
                "filter f at 9 for 4 {\n  type lowpass\n  slope 24\n  resonance 40 %\n  cutoff 900 Hz\n",
                "limiter f at 9 for 4 {\n  ceiling -12 dB\n",
                StringComparison.Ordinal);
        Assert.Contains(other.Length == 0 ? "filter f" : other + " f", song, StringComparison.Ordinal);
        using EngineRig rig = await EngineRig.CreateAsync();
        AmpleDocument doc = EngineRig.Parse(song);
        BuildReport report = await rig.Engine.BuildAsync(doc);
        Dictionary<string, byte[]> notes = new(StringComparer.Ordinal) { ["phrase"] = P.NotesOf(rig, report, "phrase") };
        foreach (string block in new[] { "f", "echo", "master" })
        {
            short[][] want = P.Take(rig, report, block);
            long length = new Planner(EngineRig.Spec, doc, notes, 16, P.FromStart).Length(block);
            Assert.Equal(want[0].LongLength, length);
            Assert.True(want[0].Any(v => v != 0), $"{block} is silent in the build: the fixture tests nothing");
            foreach ((long a, long b) in new[] { (0L, length), ((P.Bar * 2L) + 77, (P.Bar * 3L) + 5), (length - P.Bar, length) })
            {
                Assert.Equal(0, P.Differ(new Planner(EngineRig.Spec, doc, notes, 16, P.FromStart).Range(block, a, b), want, a, b));
                // through the segment store, the bar keys and the state passes of the ledger (Pulse's own path)
                Planner local = new(EngineRig.Spec, doc, notes, 16, P.FromStart, Start.Checkpoint, new Checkpoints(),
                    new SegmentStore(1L << 29, P.Bar, maxSegmentBars: 1), new StateLedger());
                Assert.Equal(0, P.Differ(local.Range(block, a, b), want, a, b));
            }
        }
    }

    [Fact]
    public async Task Pulse_refuses_a_placed_keyed_effect_whose_sound_starts_at_another_bar()
    {
        string song = Late.Replace("delay echo {\n  time 250 ms\n  feedback 35 %\n  from f.audio -> audio\n}\n",
            "compressor echo at 9 for 4 {\n  from lead.audio -> audio\n  from f.audio -> key\n}\n", StringComparison.Ordinal);
        using EngineRig rig = await EngineRig.CreateAsync();
        AmpleDocument doc = EngineRig.Parse(song);
        BuildReport report = await rig.Engine.BuildAsync(doc);
        Dictionary<string, byte[]> notes = new(StringComparer.Ordinal) { ["phrase"] = P.NotesOf(rig, report, "phrase") };
        Planner planner = new(EngineRig.Spec, doc, notes, 16, P.FromStart);
        NotSupportedException refused = Assert.Throws<NotSupportedException>(() => planner.Range("echo", 0, P.Bar));
        Assert.Contains("starts at another bar", refused.Message, StringComparison.Ordinal);
    }
}
