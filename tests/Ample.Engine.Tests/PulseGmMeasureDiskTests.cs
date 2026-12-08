using Ample.Core.Tests.Instruments;
using Ample.Engine.Engine;
using Ample.Language;
using Xunit.Abstractions;
using P = Ample.Core.Tests.PulseSegmentPlannerTests;

namespace Ample.Core.Tests;

/// <summary>
/// A cold planner made a SoundFont twin and ran its dry pass (the whole take through the voices, about a second a block on a real song) for every gm block, although the
/// level it learns is a function of the take. The measure is written next to the checkpoints (a record of the store), a later planner takes it instead of measuring, and the
/// sound stays Build's bit for bit; a record that does not read back as a measure is measured again.
/// </summary>
public sealed class PulseGmMeasureDiskTests(ITestOutputHelper output)
{
    private const int Bars = 6;
    private const long Budget = 64L << 20;

    private static string Song() => P.Header()
        + $"midi-clip chords at 1 for {Bars} {{\n  chords Am F C G Am F\n}}\n"
        + $"gm a at 1 for {Bars} {{\n  file \"font.sf2\"\n  program 0\n  from chords.notes -> notes\n}}\n"
        + $"gm b at 1 for {Bars} {{\n  file \"font.sf2\"\n  program 5\n  from chords.notes -> notes\n}}\n";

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

        public string Folder => Path.Combine(Rig.ProjectRoot, ".ample", "measure-test");

        public Planner Planner(CheckpointDisk? disk) =>
            new(EngineRig.Spec, Doc, Notes, Bars, P.FromStart, Start.Checkpoint, new Checkpoints(), null, new StateLedger()) { ProjectRoot = Rig.ProjectRoot, Disk = disk };
    }

    private static async Task<Made> Build()
    {
        EngineRig rig = await EngineRig.CreateAsync();
        await File.WriteAllBytesAsync(Path.Combine(rig.ProjectRoot, "font.sf2"), TwoPresets());
        AmpleDocument doc = EngineRig.Parse(Song());
        BuildReport report = await rig.Engine.BuildAsync(doc);
        Assert.True(report.Blocks.All(b => b.Status != "failed"));
        return new Made(rig, doc, new Dictionary<string, byte[]>(StringComparer.Ordinal) { ["chords"] = P.NotesOf(rig, report, "chords") }, P.Take(rig, report, "a"), P.Take(rig, report, "b"));
    }

    private static int Play(Planner planner, Made m)
    {
        long length = (long)Bars * P.Bar;
        int differ = 0;
        foreach (int bar in new[] { 3, 0, 5, 2 })
        {
            long a = ((long)bar * P.Bar) + 17, b = Math.Min(length, a + (P.Bar / 2) + 5);
            differ += P.Differ(planner.Range("a", a, b), m.A, a, b) + P.Differ(planner.Range("b", a, b), m.B, a, b);
        }

        return differ;
    }

    [Fact]
    public async Task A_later_planner_takes_the_measure_a_planner_wrote_and_plays_Builds_sound()
    {
        using Made m = await Build();
        Assert.NotEqual(0, P.Differ(m.A, m.B, 0, (long)Bars * P.Bar));   // the control: the two presets do sound different
        CheckpointDisk disk = new(m.Folder, Budget);
        Planner first = m.Planner(disk);
        Assert.Equal(0, Play(first, m));
        Assert.Equal(2, first.TwinMeasured);   // one dry pass per take, as before
        disk.Flush();

        Planner second = m.Planner(new CheckpointDisk(m.Folder, Budget));   // another planner and another store object over the same folder: nothing in memory
        int differ = Play(second, m);
        output.WriteLine($"{differ} differ; dry passes: {first.TwinMeasured} then {second.TwinMeasured}, loaded {second.TwinMeasuresLoaded}");
        Assert.Equal(0, differ);
        Assert.Equal(0, second.TwinMeasured);   // the dry pass did not run
        Assert.Equal(2, second.TwinMeasuresLoaded);
    }

    [Fact]
    public async Task A_measure_of_another_font_or_another_engine_is_not_taken()
    {
        using Made m = await Build();
        CheckpointDisk disk = new(m.Folder, Budget);
        Assert.Equal(0, Play(m.Planner(disk), m));
        disk.Flush();

        string path = Path.Combine(m.Rig.ProjectRoot, "font.sf2");
        File.SetLastWriteTimeUtc(path, File.GetLastWriteTimeUtc(path).AddHours(1));   // the same bytes, a newer file: another take key
        Planner newer = m.Planner(new CheckpointDisk(m.Folder, Budget));
        Assert.Equal(0, Play(newer, m));
        Assert.Equal(2, newer.TwinMeasured);

        Planner.EngineStampOverride = "another engine";   // the assemblies are part of the scope
        try
        {
            Planner other = m.Planner(new CheckpointDisk(m.Folder, Budget));
            Assert.Equal(0, Play(other, m));
            Assert.Equal(2, other.TwinMeasured);
        }
        finally
        {
            Planner.EngineStampOverride = null;
        }
    }

    [Fact]
    public async Task A_record_that_is_not_a_measure_is_measured_again_and_the_sound_is_still_Builds()
    {
        using Made m = await Build();
        CheckpointDisk disk = new(m.Folder, Budget);
        Planner first = m.Planner(disk);
        Assert.Equal(0, Play(first, m));
        disk.Flush();

        // every record of the measures is overwritten with 16 bytes that are no measure (the tag is 0, a measure's is 1)
        Assert.Equal(2, first.TwinMeasureIds.Count);
        CheckpointDisk lying = new(m.Folder, Budget);
        foreach (string id in first.TwinMeasureIds) lying.RecordTransition(first.DiskScope, id, "measure", Convert.ToHexString(new byte[16]));
        lying.Flush();
        Planner second = m.Planner(new CheckpointDisk(m.Folder, Budget));
        Assert.Equal(0, Play(second, m));
        Assert.Equal(2, second.TwinMeasured);
        Assert.Equal(0, second.TwinMeasuresLoaded);
    }
}
