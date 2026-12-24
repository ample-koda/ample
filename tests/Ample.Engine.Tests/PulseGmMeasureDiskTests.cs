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

        // a planner as a player makes it: the project in a stage folder of its own (a copy of the project), keys that do not name the stage, a guess window or none
        public Planner Staged(string stage, CheckpointDisk disk, bool portable, int guessFrames = 0) =>
            new(EngineRig.Spec, Doc, Notes, Bars, P.FromStart, Start.Checkpoint, new Checkpoints(), null, new StateLedger())
            {
                ProjectRoot = stage,
                Disk = disk,
                PortableKeys = portable,
                TwinGuessFrames = guessFrames,
            };

        // a copy of the project (its font, without the private folder) in a new folder: the next open of a player
        public string NewStage()
        {
            string stage = Directory.CreateTempSubdirectory("ample-stage-").FullName;
            foreach (string file in Directory.GetFiles(Rig.ProjectRoot)) File.Copy(file, Path.Combine(stage, Path.GetFileName(file)));
            return stage;
        }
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
    [Trait("Speed", "Slow")]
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

    // a player opens every song in a new stage folder: the stage's path was in the key of a measure, so no open ever found the measure of the one before and every
    // open of Transcendence ran its dry passes again (5.6 s before the first sound, the second open as slow as the first)
    [Theory]
    [InlineData(true, 0)]
    [InlineData(false, 2)]
    [Trait("Speed", "Slow")]
    public async Task A_measure_written_from_one_stage_is_found_from_the_next_when_the_keys_are_portable(bool portable, int measuredAgain)
    {
        using Made m = await Build();
        string folder = Directory.CreateTempSubdirectory("ample-cache-").FullName;
        string one = m.NewStage(), two = m.NewStage();
        try
        {
            CheckpointDisk disk = new(folder, Budget);
            Planner first = m.Staged(one, disk, portable);
            Assert.Equal(0, Play(first, m));
            Assert.Equal(2, first.TwinMeasured);
            disk.Flush();

            Planner second = m.Staged(two, new CheckpointDisk(folder, Budget), portable);
            Assert.Equal(0, Play(second, m));
            Assert.Equal(measuredAgain, second.TwinMeasured);
            Assert.Equal(2 - measuredAgain, second.TwinMeasuresLoaded);
        }
        finally
        {
            foreach (string dir in new[] { folder, one, two }) Directory.Delete(dir, recursive: true);
        }
    }

    // Quick plays an approximation all the way: a take never measured plays a level guessed from its first frames (no dry pass over the whole take before the
    // first sound), the guess is never stored, and the whole take is measured after the start and stored for the next open
    [Fact]
    [Trait("Speed", "Slow")]
    public async Task A_guessed_level_is_not_stored_and_the_whole_measure_that_follows_is()
    {
        using Made m = await Build();
        string folder = Directory.CreateTempSubdirectory("ample-cache-").FullName;
        string one = m.NewStage(), two = m.NewStage(), three = m.NewStage();
        try
        {
            CheckpointDisk disk = new(folder, Budget);
            Planner guessing = m.Staged(one, disk, portable: true, guessFrames: P.Bar / 4);
            Play(guessing, m);
            disk.Flush();
            CheckpointDisk later = new(folder, Budget);
            Planner guessingAgain = m.Staged(two, later, portable: true, guessFrames: P.Bar / 4);
            Play(guessingAgain, m);
            Assert.Equal(0, guessingAgain.TwinMeasuresLoaded);   // the guesses of the first open were not stored
            Assert.Equal(2, guessingAgain.MeasureTwinsLater(CancellationToken.None));
            later.Flush();
            Planner last = m.Staged(three, new CheckpointDisk(folder, Budget), portable: true, guessFrames: P.Bar / 4);
            Assert.Equal(0, Play(last, m));   // the whole measures were stored: no guess, Build's sound
            Assert.Equal(2, last.TwinMeasuresLoaded);
            Assert.Equal(0, last.MeasureTwinsLater(CancellationToken.None));
        }
        finally
        {
            foreach (string dir in new[] { folder, one, two, three }) Directory.Delete(dir, recursive: true);
        }
    }

    // Dynamic starts on a guessed level while its exact frames measure the whole take: the guess belongs to the approximate run alone, in memory and on the disk
    [Fact]
    [Trait("Speed", "Slow")]
    public async Task A_level_guessed_for_the_approximation_never_reaches_the_exact_frames_or_the_store()
    {
        using Made m = await Build();
        CheckpointDisk disk = new(m.Folder, Budget);
        Planner planner = new(EngineRig.Spec, m.Doc, m.Notes, Bars, P.FromStart, Start.Checkpoint, new Checkpoints(), null, new StateLedger())
        {
            ProjectRoot = m.Rig.ProjectRoot,
            Disk = disk,
            ApproximateGuessFrames = P.Bar / 4,
        };
        Assert.True(planner.MissesMeasures(new HashSet<string>(["a", "b"], StringComparer.Ordinal)));
        planner.Fork().ApproxRange("a", 0, P.Bar, 1, 1, null, CancellationToken.None);
        planner.Fork().ApproxRange("b", 0, P.Bar, 1, 1, null, CancellationToken.None);
        Assert.Equal(2, planner.TwinGuesses);
        Assert.Equal(0, planner.TwinMeasured);   // the start ran no pass over a whole take
        disk.Flush();
        Planner looks = m.Planner(new CheckpointDisk(m.Folder, Budget));
        Assert.True(looks.MissesMeasures(new HashSet<string>(["a"], StringComparer.Ordinal)));   // the guess was not stored as a measure

        Assert.Equal(0, Play(planner, m));   // the exact frames of the same planner are Build's
        Assert.Equal(2, planner.TwinMeasured);
        List<(long Guess, long Whole)> compared = [];
        Assert.Equal(2, planner.MeasureTwinsLater(CancellationToken.None, (guess, whole) => compared.Add((guess, whole))));
        Assert.Equal(2, planner.TwinMeasured);   // the comparison takes the exact measure, it does not run the pass again
        Assert.Equal(2, compared.Count);
        Assert.False(planner.MissesMeasures(new HashSet<string>(["a", "b"], StringComparer.Ordinal)));
        disk.Flush();
        Planner next = m.Planner(new CheckpointDisk(m.Folder, Budget));
        Assert.Equal(0, Play(next, m));
        Assert.Equal(2, next.TwinMeasuresLoaded);
    }

    [Fact]
    [Trait("Speed", "Slow")]
    public async Task A_level_measured_on_one_thread_is_the_level_measured_on_all_of_them()
    {
        using Made m = await Build();
        Planner one = m.Planner(null), all = m.Planner(null);
        one.MeasureOnOneThread = true;
        Assert.Equal(2, one.PrepareInstruments(threads: 1));
        Assert.Equal(2, all.PrepareInstruments());
        Assert.Equal(0, Play(one, m));
        Assert.Equal(0, Play(all, m));
        Assert.Equal(2, one.TwinMeasured);
    }

    [Fact]
    public async Task A_closing_session_stops_a_level_pass_halfway_and_nothing_of_it_is_kept()
    {
        using Made m = await Build();
        Planner planner = m.Planner(null);
        using CancellationTokenSource closing = new();
        planner.MeasureStop = closing.Token;
        planner.MeasureOnOneThread = true;
        closing.Cancel();
        // no token of its own: only the pass itself can see the close
        AggregateException stopped = Assert.Throws<AggregateException>(() => planner.PrepareInstruments(threads: 1));
        Assert.All(stopped.Flatten().InnerExceptions, e => Assert.IsAssignableFrom<OperationCanceledException>(e));

        planner.MeasureOnOneThread = false;   // a pass that plays now is never stopped by it
        Assert.Equal(2, planner.PrepareInstruments());
        Assert.Equal(0, Play(planner, m));
    }

    [Fact]
    [Trait("Speed", "Slow")]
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
    [Trait("Speed", "Slow")]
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
