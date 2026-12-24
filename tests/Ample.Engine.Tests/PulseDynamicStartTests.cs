using System.Collections.Concurrent;
using System.Diagnostics;
using Ample.Core.Tests.Instruments;
using Ample.Engine.Engine;
using Ample.Language;
using Xunit.Abstractions;
using P = Ample.Core.Tests.PulseSegmentPlannerTests;

namespace Ample.Core.Tests;

/// <summary>
/// Dynamic starts on an estimate (owner, 2026-12-22): a song never measured plays a gm level guessed from its first seconds and an estimated follow at once, the whole
/// take is measured behind it, and then the exact frames take over. The exact side is Build's, bit for bit, and a song that was measured before does not wait.
/// </summary>
public sealed class PulseDynamicStartTests(ITestOutputHelper output)
{
    private const int Bars = 12;
    private const string Started = "the approximation started after";
    private const string Measured = "measured behind the approximation in";

    // the last bars are louder than the seconds the guess hears
    private static readonly string Song = P.Header()
        + $"midi-clip chords at 1 for {Bars} {{\n  chords C C C C C C C C C C Cmaj9 Cmaj9\n}}\n"
        + $"gm keys at 1 for {Bars} {{\n  file \"font.sf2\"\n  program 0\n  from chords.notes -> notes\n}}\n"
        + "follow env {\n  from keys.audio -> audio\n}\n"
        + "filter tone {\n  cutoff 400 Hz + 4000 * env.level\n  from keys.audio -> audio\n}\n"
        + "master master {\n  from tone.audio -> audio\n}\n";

    private static async Task<EngineRig> ProjectAsync()
    {
        EngineRig rig = await EngineRig.CreateAsync();
        Sf2Fixture.Zone zone = new((Sf2Fixture.SampleModes, 1), (Sf2Fixture.SampleId, 0));
        await File.WriteAllBytesAsync(Path.Combine(rig.ProjectRoot, "font.sf2"), Sf2Fixture.Build(
            [("tone", 512, (32u, 480u), 60)], [("loud", [zone])], [("A", 0, 0, [new Sf2Fixture.Zone((Sf2Fixture.Instrument, 0))])]));
        return rig;
    }

    [Fact]
    [Trait("Speed", "Slow")]
    public async Task An_unmeasured_song_starts_on_the_estimate_and_the_exact_frames_that_follow_are_Builds()
    {
        using EngineRig built = await ProjectAsync();
        BuildReport report = await built.Engine.BuildAsync(EngineRig.Parse(Song));
        Assert.DoesNotContain(report.Blocks, b => b.Status == "failed");
        short[][] want = P.Take(built, report, "master");

        using EngineRig fresh = await ProjectAsync();
        ConcurrentQueue<string> log = new();
        using (PulseSession session = await OpenAsync(fresh, log))
        {
            session.Input.Seek(0);
            await UntilAsync(() => log.Any(l => l.Contains(Measured, StringComparison.Ordinal)) && session.Input.HandOvers > 0, session);
            Assert.Contains(log, l => l.Contains(Started, StringComparison.Ordinal));
            Assert.True(session.CheckpointPlanner.TwinGuesses > 0, "the start did not guess the level");
            Assert.Equal(1, session.CheckpointPlanner.TwinMeasured);
            long a = 9L * P.Bar, b = a + (2L * P.Bar);
            Assert.Equal(0, P.Differ(session.CheckpointPlanner.Fork().Range("master", a, b), want, a, b));
        }

        // the next open finds what the first one measured: nothing is guessed and the exact path does not stand aside
        ConcurrentQueue<string> again = new();
        using PulseSession second = await OpenAsync(fresh, again);
        second.Input.Seek(0);
        await UntilAsync(() => second.Input.FirstPrimed.IsCompleted, second);
        Assert.DoesNotContain(again, l => l.Contains(Started, StringComparison.Ordinal));
        Assert.Equal(0, second.CheckpointPlanner.TwinGuesses);
    }

    // the approximation of a second open asks before the exact path has read the disk: it takes the kept measure and does not render the follow's input for a guess
    [Fact]
    [Trait("Speed", "Slow")]
    public async Task A_follow_an_earlier_session_measured_is_not_estimated_again()
    {
        using EngineRig rig = await ProjectAsync();
        AmpleDocument doc = EngineRig.Parse(Song);
        BuildReport report = await rig.Engine.BuildAsync(doc);
        Dictionary<string, byte[]> notes = new(StringComparer.Ordinal) { ["chords"] = P.NotesOf(rig, report, "chords") };
        CheckpointDisk disk = new(Path.Combine(rig.ProjectRoot, ".ample", "follow-test"), 1L << 28);
        SegmentPlanner Open() => new(EngineRig.Spec, doc, notes, Bars, P.FromStart, Start.Checkpoint, new Checkpoints(), null, new StateLedger())
        {
            ProjectRoot = rig.ProjectRoot,
            Disk = disk,
            MeasureMissingFollows = true,
        };

        SegmentPlanner first = Open();
        Assert.Contains("env", first.ApproxRange("master", 0, P.Bar, 1, 1, null, CancellationToken.None).Estimated);
        first.MeasureFollows(CancellationToken.None);

        ApproximateResult again = Open().ApproxRange("master", 0, P.Bar, 1, 1, null, CancellationToken.None);
        Assert.Empty(again.Estimated);
        Assert.Equal(0, P.Differ(again.Frames, P.Take(rig, report, "master"), 0, P.Bar));   // from the song's start with the measured level it is Build's
    }

    [Fact]
    public async Task Quick_measures_an_unmeasured_song_only_once_its_approximation_plays()
    {
        const string Guess = "a gm level guessed from the first";
        using EngineRig fresh = await ProjectAsync();
        ConcurrentQueue<string> log = new();
        // no follow: its measure would write the whole level down, and then nothing tells how far the guess was
        using PulseSession session = await OpenAsync(fresh, log, PulseMode.Quick, Song.Split("follow env")[0] + "master master {\n  from keys.audio -> audio\n}\n");
        session.Input.Seek(0);
        await UntilAsync(() => log.Any(l => l.Contains(Guess, StringComparison.Ordinal)), session);
        string[] lines = [.. log];
        int started = Array.FindIndex(lines, l => l.Contains(Started, StringComparison.Ordinal));
        Assert.InRange(started, 0, Array.FindIndex(lines, l => l.Contains(Guess, StringComparison.Ordinal)));   // the exact path was held until the start
    }

    [Fact]
    public async Task Closing_during_the_start_does_not_wait_for_the_measures()
    {
        using EngineRig fresh = await ProjectAsync();
        PulseSession session = await OpenAsync(fresh, new ConcurrentQueue<string>());
        Stopwatch watch = Stopwatch.StartNew();
        await Task.Run(session.Dispose).WaitAsync(TimeSpan.FromSeconds(60));   // far more than a close takes: it only shows a hang
        output.WriteLine($"closed in {watch.Elapsed.TotalSeconds:0.00} s");
    }

    [Theory]
    [InlineData(PulseMode.Dynamic)]
    [InlineData(PulseMode.Quick)]
    [InlineData(PulseMode.Exact)]
    [Trait("Speed", "Slow")]
    public async Task A_seek_while_the_song_is_measured_plays_the_new_place_and_the_exact_frames_are_still_Builds(PulseMode mode)
    {
        using EngineRig built = await ProjectAsync();
        BuildReport report = await built.Engine.BuildAsync(EngineRig.Parse(Song));
        short[][] want = P.Take(built, report, "master");
        using EngineRig fresh = await ProjectAsync();
        using PulseSession session = await OpenAsync(fresh, new ConcurrentQueue<string>(), mode);
        for (int bar = 0; bar < 6; bar++) session.Input.Seek(bar * (long)P.Bar);   // each one makes the wait of the place before it obsolete
        short[] left = new short[441], right = new short[441];
        int pulled = 0;
        await UntilAsync(() => (pulled += session.Input.Pull(left, right)) > 0, null);
        Assert.Null(session.Failure);
        long a = 9L * P.Bar, b = a + (2L * P.Bar);
        Assert.Equal(0, P.Differ(session.CheckpointPlanner.Fork().Range("master", a, b), want, a, b));
    }

    [Fact]
    [Trait("Speed", "Slow")]
    public async Task Sessions_that_open_at_once_measure_for_themselves_and_give_Builds_frames()
    {
        using EngineRig built = await ProjectAsync();
        BuildReport report = await built.Engine.BuildAsync(EngineRig.Parse(Song));
        short[][] want = P.Take(built, report, "master");
        PulseMode[] modes = [PulseMode.Dynamic, PulseMode.Exact, PulseMode.Quick];
        await Task.WhenAll(modes.Select(mode => Task.Run(async () =>
        {
            using EngineRig fresh = await ProjectAsync();
            using PulseSession session = await OpenAsync(fresh, new ConcurrentQueue<string>(), mode);
            session.Input.Seek(0);
            await UntilAsync(() => session.Input.FirstPrimed.IsCompleted, session);
            long a = 9L * P.Bar, b = a + (2L * P.Bar);
            Assert.Equal(0, P.Differ(session.CheckpointPlanner.Fork().Range("master", a, b), want, a, b));
        })));
    }

    [Theory]
    [InlineData(PulseMode.Dynamic)]
    [InlineData(PulseMode.Quick)]
    [InlineData(PulseMode.Exact)]
    public async Task A_song_whose_measures_fail_does_not_hold_the_start_or_the_close(PulseMode mode)
    {
        using EngineRig fresh = await ProjectAsync();
        ConcurrentQueue<string> log = new();
        await File.WriteAllBytesAsync(Path.Combine(fresh.ProjectRoot, "font.sf2"), [1, 2, 3]);
        PulseSession session = await OpenAsync(fresh, log, mode);
        session.Input.Seek(0);
        // no level can be measured: the exact path is let go all the same and tells why it cannot play; quick has no exact frames and plays what it can (silence here)
        await UntilAsync(() => mode == PulseMode.Quick ? session.Input.FirstPrimed.IsCompleted : log.Any(l => l.Contains("cannot be", StringComparison.Ordinal)), session);
        await Task.Run(session.Dispose).WaitAsync(TimeSpan.FromSeconds(60));   // it only shows a hang
    }

    private async Task<PulseSession> OpenAsync(EngineRig rig, ConcurrentQueue<string> log, PulseMode mode = PulseMode.Dynamic, string? song = null) =>
        await PulseSession.OpenAsync(
        rig.Engine, rig.Bank, EngineRig.Spec, EngineRig.Parse(song ?? Song), rig.ProjectRoot, PulseOptions.Default with { Mode = mode },
        line =>
        {
            log.Enqueue(line);
            output.WriteLine(line);
        });

    // plays on while it waits, as a player does
    private static async Task UntilAsync(Func<bool> done, PulseSession? session)
    {
        short[] left = new short[441], right = new short[441];
        for (int i = 0; i < 6000 && !done(); i++)
        {
            session?.Input.Pull(left, right);
            await Task.Delay(10);
        }

        Assert.True(done(), "it did not happen within a minute");
    }
}
