using Ample.Core.Tests.Instruments;
using Ample.Engine.Engine;
using Ample.Language;
using Xunit.Abstractions;
using P = Ample.Core.Tests.PulseSegmentPlannerTests;

namespace Ample.Core.Tests;

/// <summary>
/// The planner makes a <c>gm</c> twin on every use (fingerprint, state, each bar of an advance, a jump), and every twin of a take measured the whole take first
/// (about a second on a real song). The planner now keeps what the dry passes learned, by the take's key; the sound must stay Build's, bit for bit.
/// </summary>
public sealed class PulseGmInstrumentCacheTests(ITestOutputHelper output)
{
    private const int Bars = 6;
    private const string Chords = "Am F C G Am F";

    private static string Song(string programA = "0", string programB = "5") => P.Header()
        + $"midi-clip chords at 1 for {Bars} {{\n  chords {Chords}\n}}\n"
        + $"gm a at 1 for {Bars} {{\n  file \"font.sf2\"\n  program {programA}\n  from chords.notes -> notes\n}}\n"
        + $"gm b at 1 for {Bars} {{\n  file \"font.sf2\"\n  program {programB}\n  from chords.notes -> notes\n}}\n";

    // one font, two presets that differ in level (the samples are ramps of other heights): a key that ignored the preset would give the second one the first one's level
    private static byte[] TwoPresets()
    {
        Sf2Fixture.Zone loud = new((Sf2Fixture.SampleModes, 1), (Sf2Fixture.SampleId, 0));
        Sf2Fixture.Zone quiet = new((Sf2Fixture.SampleModes, 1), (Sf2Fixture.SampleId, 1));
        return Sf2Fixture.Build(
            [("tone", 512, (32u, 480u), 60), ("soft", 512, (32u, 480u), 17)], [("loud", [loud]), ("quiet", [quiet])],
            [("A", 0, 0, [new Sf2Fixture.Zone((Sf2Fixture.Instrument, 0))]), ("B", 5, 0, [new Sf2Fixture.Zone((Sf2Fixture.Instrument, 1))])]);
    }

    private sealed record Made(EngineRig Rig, AmpleDocument Doc, Dictionary<string, byte[]> Notes, short[][] A, short[][] B) : IDisposable
    {
        public void Dispose() => Rig.Dispose();

        public BlockNode Block(string name) => Doc.Blocks.Single(b => b.Name == name);

        public Planner Planner(StateLedger? ledger = null) =>
            ledger is null
                ? new Planner(EngineRig.Spec, Doc, Notes, Bars, P.FromStart, Start.Reconstruct) { ProjectRoot = Rig.ProjectRoot }
                : new Planner(EngineRig.Spec, Doc, Notes, Bars, P.FromStart, Start.Checkpoint, new Checkpoints(), null, ledger) { ProjectRoot = Rig.ProjectRoot };
    }

    private static async Task<Made> Build(string song, byte[] font, EngineRig? shared = null)
    {
        EngineRig rig = shared ?? await EngineRig.CreateAsync();
        await File.WriteAllBytesAsync(Path.Combine(rig.ProjectRoot, "font.sf2"), font);
        AmpleDocument doc = EngineRig.Parse(song);
        BuildReport report = await rig.Engine.BuildAsync(doc);
        Assert.True(report.Blocks.All(b => b.Status != "failed"), string.Join("; ", report.Blocks.Where(b => b.Status == "failed").Select(b => b.Block + ": " + b.Message)));
        return new Made(rig, doc, new Dictionary<string, byte[]>(StringComparer.Ordinal) { ["chords"] = P.NotesOf(rig, report, "chords") }, P.Take(rig, report, "a"), P.Take(rig, report, "b"));
    }

    [Fact]
    [Trait("Speed", "Slow")]
    public async Task One_planner_measures_each_take_once_however_often_it_makes_the_twin_and_the_sound_is_Builds()
    {
        using Made m = await Build(Song(), TwoPresets());
        Assert.NotEqual(0, P.Differ(m.A, m.B, 0, (long)Bars * P.Bar));   // the control: the two presets do sound different
        StateLedger ledger = new();
        Planner planner = m.Planner(ledger);
        int differ = 0;
        foreach (int bar in new[] { 3, 0, 5, 1, 4, 2, 3 })   // a jump forward, back, and the same bar again
        {
            long a = ((long)bar * P.Bar) + 17, b = a + (P.Bar / 2) + 5;
            differ += P.Differ(planner.Range("a", a, b), m.A, a, b) + P.Differ(planner.Range("b", a, b), m.B, a, b);
        }

        output.WriteLine($"{differ} samples differ; {planner.TwinMeasured} dry passes for 2 takes");
        Assert.Equal(0, differ);
        Assert.Equal(2, planner.TwinMeasured);
        // the block as the planner holds it: the planner plays the song stepped to the current version (an ample 1 gm block gets math ample-legacy-v0.2.2,
        // #2515), and the key of a measure is everything the plan is made from, so the raw block of the unstepped song is another take
        _ = planner.Make(planner.Block("a"));
        _ = planner.Make(planner.Block("a"));
        Assert.Equal(2, planner.TwinMeasured);   // another twin of a measured take measures nothing
    }

    [Fact]
    [Trait("Speed", "Slow")]
    public async Task Two_blocks_of_one_font_with_different_presets_keep_their_own_measures()
    {
        using Made m = await Build(Song(), TwoPresets());
        Planner planner = m.Planner(new StateLedger());
        long length = (long)Bars * P.Bar;
        Assert.Equal(0, P.Differ(planner.Range("a", 0, length), m.A, 0, length));
        Assert.Equal(0, P.Differ(planner.Range("b", 0, length), m.B, 0, length));   // b after a: a shared measure of the font would give b the level of a
        Assert.Equal(0, P.Differ(planner.Range("a", P.Bar, 2 * P.Bar), m.A, P.Bar, 2 * P.Bar));
        Assert.Equal(2, planner.TwinMeasured);
        Assert.NotEqual(planner.SegKey("a", 0, P.Bar), planner.SegKey("b", 0, P.Bar));
    }

    [Fact]
    [Trait("Speed", "Slow")]
    public async Task A_font_that_changes_on_disk_under_the_same_path_is_measured_again()
    {
        using Made m = await Build(Song("5", "5"), TwoPresets());
        Planner planner = m.Planner();
        BlockNode a = m.Block("a");
        _ = planner.Make(a);
        _ = planner.Make(a);
        Assert.Equal(1, planner.TwinMeasured);
        string path = Path.Combine(m.Rig.ProjectRoot, "font.sf2");
        File.SetLastWriteTimeUtc(path, File.GetLastWriteTimeUtc(path).AddHours(1));
        _ = planner.Make(a);
        Assert.Equal(2, planner.TwinMeasured);   // the same bytes, a newer file: a new key
        await File.WriteAllBytesAsync(path, Sf2Songs.Plain());
        _ = planner.Make(a);
        Assert.Equal(3, planner.TwinMeasured);   // another file under the same path

        // and what a planner made after the change plays is the Build of the new file
        Made after = await Build(Song("5", "5"), Sf2Songs.Plain(), m.Rig);   // the rig is m's: it is disposed once, by m
        long length = (long)Bars * P.Bar;
        Assert.Equal(0, P.Differ(after.Planner().Range("a", 0, length), after.A, 0, length));
    }

    [Fact]
    [Trait("Speed", "Slow")]
    public async Task Two_planners_of_two_projects_with_the_same_file_name_and_different_fonts_run_in_parallel_without_mixing()
    {
        using Made one = await Build(Song(), TwoPresets());
        using Made two = await Build(Song("5", "5"), Sf2Songs.Plain());
        Assert.NotEqual(0, P.Differ(one.B, two.B, 0, (long)Bars * P.Bar));   // the control: the two fonts sound different
        long length = (long)Bars * P.Bar;
        int Run(Made m)
        {
            Planner planner = m.Planner(new StateLedger());
            int differ = 0;
            for (int round = 0; round < 3; round++)
            {
                foreach (int bar in new[] { 4, 1, 5, 0, 2, 3 })
                {
                    long a = (long)bar * P.Bar, b = a + P.Bar;
                    differ += P.Differ(planner.Range("a", a, b), m.A, a, b) + P.Differ(planner.Range("b", a, b), m.B, a, b);
                }
            }

            Assert.Equal(2, planner.TwinMeasured);
            return differ;
        }

        int[] results = await Task.WhenAll(Task.Run(() => Run(one)), Task.Run(() => Run(two)));
        output.WriteLine($"differ {results[0]} and {results[1]} of {length} frames");
        Assert.Equal([0, 0], results);
    }
}
