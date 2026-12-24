using Ample.Engine.Engine;
using Ample.Language;
using Xunit.Abstractions;
using P = Ample.Core.Tests.PulseSegmentPlannerTests;

namespace Ample.Core.Tests;

/// <summary>
/// Pulse phase 4: the streaming twin of the synth plays a curve on the gain and on the cutoff as Build does (one rule, <c>LiveCurve</c> over the points of
/// <c>Automation</c>), bit for bit, from the start of the take and from the middle of it, and the segment keys follow the curve. Odd values on purpose: curve points
/// at half bars and with decimals, so no change of the curve lines up with a bar line.
/// </summary>
public sealed class PulseSynthCurveTests(ITestOutputHelper output)
{
    private const int Bars = 12;

    private static readonly string[] Cycle = ["Am", "F", "C", "G"];

    private const string Gain = "gain auto(1.5:-14.3, 5.25:-1.1, 9:-9.7)";

    private const string Cutoff = "cutoff auto(1:420.5, 4.5:6100, 7.75:333.3, 11:2500)";

    private static string Song(string extra, int at = 1, int clipBars = Bars) => P.Header()
        + $"midi-clip chords at {at} for {clipBars} {{\n  chords " + string.Join(' ', Enumerable.Range(0, clipBars).Select(i => Cycle[i % 4])) + "\n}\n"
        + $"synth lead at {at} for {clipBars} {{\n  release 900 ms\n{extra}  from chords.notes -> notes\n}}\n";

    public static TheoryData<string, string> Curves => new()
    {
        { "gain", "  " + Gain + "\n" },
        { "cutoff", "  " + Cutoff + "\n" },
        { "both", "  " + Gain + "\n  " + Cutoff + "\n" },
    };

    private static async Task<(EngineRig Rig, AmpleDocument Doc, Dictionary<string, byte[]> Notes, short[][] Take)> Built(string song)
    {
        EngineRig rig = await EngineRig.CreateAsync();
        AmpleDocument doc = EngineRig.Parse(song);
        BuildReport report = await rig.Engine.BuildAsync(doc);
        Dictionary<string, byte[]> notes = new(StringComparer.Ordinal) { ["chords"] = P.NotesOf(rig, report, "chords") };
        return (rig, doc, notes, P.Take(rig, report, "lead"));
    }

    [Theory]
    [MemberData(nameof(Curves))]
    [Trait("Speed", "Slow")]
    public async Task The_twin_plays_a_curve_as_Build_does_over_the_whole_take(string label, string extra)
    {
        (EngineRig rig, AmpleDocument doc, Dictionary<string, byte[]> notes, short[][] take) = await Built(Song(extra));
        using (rig)
        {
            long length = (long)Bars * P.Bar;
            Assert.Contains(take[0], s => s != 0);
            int differ = P.Differ(new Planner(EngineRig.Spec, doc, notes, Bars, P.FromStart).Range("lead", 0, length), take, 0, length);
            output.WriteLine($"{label}: {differ} samples differ over {length} frames");
            Assert.Equal(0, differ);
        }
    }

    [Fact]
    [Trait("Speed", "Slow")]
    public async Task A_curve_changes_the_sound_so_the_test_can_tell()
    {
        (EngineRig plain, _, _, short[][] flat) = await Built(Song(string.Empty));
        using (plain)
        {
            foreach (string extra in new[] { "  " + Gain + "\n", "  " + Cutoff + "\n" })
            {
                (EngineRig rig, _, _, short[][] curved) = await Built(Song(extra));
                using (rig) Assert.False(flat[0].AsSpan().SequenceEqual(curved[0]), extra);
            }
        }
    }

    [Theory]
    [MemberData(nameof(Curves))]
    [Trait("Speed", "Slow")]
    public async Task A_range_from_the_middle_of_a_curve_is_the_same_as_the_full_take_from_a_checkpoint_and_from_the_start(string label, string extra)
    {
        (EngineRig rig, AmpleDocument doc, Dictionary<string, byte[]> notes, short[][] take) = await Built(Song(extra));
        using (rig)
        {
            Checkpoints store = new();
            new Planner(EngineRig.Spec, doc, notes, Bars, P.FromStart).MakeCheckpoints("lead", store);
            // odd places: 7 frames after a bar line, inside the curve's half bar points (bar 4.5, 5.25, 7.75), and a range that crosses a curve point
            foreach (long a in new long[] { (3L * P.Bar) + 7, (4L * P.Bar) + (P.Bar / 2) + 1, (5L * P.Bar) + (P.Bar / 4) - 13, (7L * P.Bar) + (3L * P.Bar / 4) + 5, (10L * P.Bar) + 3 })
            {
                long b = a + P.Bar;
                foreach (Start mode in new[] { Start.Sequential, Start.Checkpoint })
                {
                    Planner planner = new(EngineRig.Spec, doc, notes, Bars, P.FromStart, mode, mode == Start.Checkpoint ? store : null);
                    int differ = P.Differ(planner.Range("lead", a, b), take, a, b);
                    output.WriteLine($"{label} {mode} [{a}, {b}): {differ} differ, {planner.Restored} restored, {planner.Approximate} approximate");
                    Assert.Equal(0, differ);
                    if (mode == Start.Checkpoint) Assert.Equal(0, planner.Approximate);
                }
            }
        }
    }

    [Theory]
    [MemberData(nameof(Curves))]
    [Trait("Speed", "Slow")]
    public async Task A_synth_placed_later_plays_its_curve_where_Build_puts_it(string label, string extra)
    {
        (EngineRig rig, AmpleDocument doc, Dictionary<string, byte[]> notes, short[][] take) = await Built(Song(extra, at: 5, clipBars: 8));
        using (rig)
        {
            long length = 8L * P.Bar;
            int differ = P.Differ(new Planner(EngineRig.Spec, doc, notes, 12, P.FromStart).Range("lead", 0, length), take, 0, length);
            output.WriteLine($"{label} placed at bar 5: {differ} samples differ");
            Assert.Equal(0, differ);
        }
    }

    [Theory]
    [MemberData(nameof(Curves))]
    [Trait("Speed", "Slow")]
    public async Task The_planner_with_a_ledger_serves_every_bar_of_a_curve_as_Build_made_it(string label, string extra)
    {
        (EngineRig rig, AmpleDocument doc, Dictionary<string, byte[]> notes, short[][] take) = await Built(Song(extra));
        using (rig)
        {
            // one ledger for the whole run: a state saved at a bar line is found again whenever the same state meets the same notes, so a key that left the bar out serves the wrong bar
            StateLedger ledger = new();
            int differ = 0;
            foreach (int bar in new[] { 8, 4, 0, 10, 3, 6, 1, 7, 11, 2, 9, 5 })
            {
                long a = ((long)bar * P.Bar) + 11, b = a + (P.Bar / 2);
                differ += P.Differ(new Planner(EngineRig.Spec, doc, notes, Bars, P.FromStart, Start.Checkpoint, new Checkpoints(), null, ledger).Range("lead", a, b), take, a, b);
            }

            output.WriteLine($"{label}: {differ} samples differ across the bars through one ledger");
            Assert.Equal(0, differ);
        }
    }

    [Theory]
    [InlineData("gain auto(1.5:-14.3, 5.25:-1.1, 9:-9.7)", "gain auto(1.5:-14.3, 5.25:-1.2, 9:-9.7)")]
    [InlineData("cutoff auto(1:420.5, 4.5:6100, 7.75:333.3, 11:2500)", "cutoff auto(1:420.5, 4.5:6100, 7.75:333.4, 11:2500)")]
    [Trait("Speed", "Slow")]
    public async Task A_changed_curve_point_changes_the_key_of_every_bar_it_reaches(string before, string after)
    {
        (EngineRig a, AmpleDocument docA, Dictionary<string, byte[]> notesA, _) = await Built(Song("  " + before + "\n"));
        (EngineRig b, AmpleDocument docB, Dictionary<string, byte[]> notesB, _) = await Built(Song("  " + after + "\n"));
        using (a)
        using (b)
        {
            StateLedger ledger = new();
            Planner pa = new(EngineRig.Spec, docA, notesA, Bars, P.FromStart, Start.Checkpoint, new Checkpoints(), null, ledger);
            Planner pb = new(EngineRig.Spec, docB, notesB, Bars, P.FromStart, Start.Checkpoint, new Checkpoints(), null, ledger);
            for (int m = 0; m < Bars; m++)
            {
                long from = (long)m * P.Bar;
                Assert.NotEqual(pa.SegKey("lead", from, from + P.Bar), pb.SegKey("lead", from, from + P.Bar));
            }
        }
    }
}
