using System.Diagnostics;
using Ample.Audio.Engine;
using Ample.Engine.Engine;
using Ample.Language;
using Xunit.Abstractions;

namespace Ample.Core.Tests;

/// <summary>Pulse over a song whose tempo or meter changes later: every frame is the build's, from the start and after a seek to each side of a change (T-15, T-16).</summary>
[Trait("Category", "Engine")]
public sealed class PulseSongMapTests(ITestOutputHelper output)
{
    // two instruments, a synced delay and a mixer that places the second one at bar 3
    private static string Song(string settings, int bars) => SongMapBuildTests.Head(settings)
        + $"midi-clip chords at 1 for {bars} {{\n  chords Am F\n}}\n"
        + $"synth pad at 1 for {bars} {{\n  from chords.notes -> notes\n}}\n"
        + "midi-clip line at 3 for 2 {\n  notes \"1:0:1:69:100 2:1:0.5:72:100\"\n}\nsynth lead at 3 for 2 {\n  from line.notes -> notes\n}\n"
        + "delay echo {\n  sync 1/8\n  from lead.audio -> audio\n}\n"
        + "mixer mix {\n  from pad.audio -> audio1\n  from echo.audio -> audio2\n}\n"
        + "master master {\n  from mix.audio -> audio\n}\n";

    // the state pass of a float master once ran on its 16-bit side, so after a start at a bar line its limiter had not heard what came before (also in a song of one tempo)
    [Fact]
    public async Task The_master_of_a_song_of_one_tempo_goes_on_from_its_state_after_a_jump()
    {
        string song = Song("tempo 120", 5).Replace("  from mix.audio -> audio\n", "  limiter -18 dB\n  from mix.audio -> audio\n", StringComparison.Ordinal);
        (StereoBuffer take, _) = await BuiltAsync(song);
        using EngineRig rig = await EngineRig.CreateAsync();
        using PulseSession session = await OpenAsync(rig, song, PulseMode.Exact);
        foreach (int start in new[] { 87500, 159387, 0 })
        {
            short[][] frames = session.CheckpointPlanner.Fork().Range("master", start, start + 30000, CancellationToken.None);
            int[] off = [.. Enumerable.Range(0, 30000).Select(i => Math.Abs(take.Left[start + i] - frames[0][i]))];
            output.WriteLine($"one tempo from {start}: {off.Count(o => o > 0)} differ, at most {off.Max()}");
            Assert.Equal(0, off.Max());
        }
    }

    private async Task<PulseSession> OpenAsync(EngineRig rig, string song, PulseMode mode) => await PulseSession.OpenAsync(
        rig.Engine, rig.Bank, EngineRig.Spec, EngineRig.Parse(song), rig.ProjectRoot, PulseOptions.Default with { Mode = mode }, output.WriteLine);

    private static async Task<(StereoBuffer Take, BuildReport Report)> BuiltAsync(string song)
    {
        using EngineRig rig = await EngineRig.CreateAsync();
        BuildReport report = await rig.Engine.BuildAsync(EngineRig.Parse(song));
        Assert.DoesNotContain(report.Blocks, b => b.Status == "failed");
        (StereoBuffer take, _) = ChannelAudio.Decode(rig.Master(report));
        return (take, report);
    }

    // the first frame of a stretch that is not the build's, or -1
    private static async Task<long> DifferAsync(PulseSession session, StereoBuffer take, long from, long to)
    {
        session.Input.Seek(from);
        short[] left = new short[512], right = new short[512];
        long at = from;
        Stopwatch patience = Stopwatch.StartNew();
        while (at < to)
        {
            // test-pattern-ok: a bound that only shows the ring did not hang; the whole pull takes a few seconds
            Assert.True(patience.Elapsed < TimeSpan.FromSeconds(120), $"no sound at frame {at}");
            int n = session.Input.Pull(left, right);
            if (n == 0) await Task.Delay(2);
            for (int i = 0; i < n && at + i < to; i++)
            {
                if (left[i] != take.Left[at + i] || right[i] != take.Right[at + i]) return at + i;
            }

            at += n;
        }

        return -1;
    }

    // the master plays live, so where its tail ends is worked out after the start, as in a song of one tempo
    private static async Task EndsAsync(PulseSession session, StereoBuffer take)
    {
        for (int i = 0; session.SongEnd is not null && session.TailEnd is null && i < 1500; i++) await Task.Delay(10);
        Assert.Equal(take.Left.LongLength, session.TailEnd ?? session.Length);
        Assert.Equal(take.Left.LongLength, session.Input.Length);
    }

    [Theory]
    [InlineData("limiter -18 dB", "mix.audio", PulseMode.Exact)]
    [InlineData("limiter -18 dB  tail off", "mix.audio", PulseMode.Exact)]
    [InlineData("limiter -18 dB", "mix.audio", PulseMode.Dynamic)]
    [InlineData("limiter -18 dB", "mix.audio", PulseMode.Quick)]
    [InlineData("limiter -6 dB", "lead.audio", PulseMode.Exact)]
    public async Task The_master_plays_live_over_a_change_from_the_middle_after_a_jump_and_in_a_loop(string values, string from, PulseMode mode)
    {
        string song = Song("tempo 120  tempo 151.3 at 2  meter 4/4  meter 7/8 at 3  meter 4/4 at 4  tempo 90 at 4 over 1", 5)
            .Replace("  from mix.audio -> audio\n", $"  {values.Replace("  ", "\n  ", StringComparison.Ordinal)}\n  from {from} -> audio\n", StringComparison.Ordinal);
        AmpleDocument doc = EngineRig.Parse(song);
        Assert.DoesNotContain(doc.Diagnostics, d => d.Severity == Severity.Error);
        SongClock clock = BuildEngine.SongClockOf(doc);
        (StereoBuffer take, _) = await BuiltAsync(song);
        Assert.Contains(take.Left, v => v != 0);
        using EngineRig rig = await EngineRig.CreateAsync();
        List<string> said = [];
        using PulseSession session = await PulseSession.OpenAsync(rig.Engine, rig.Bank, EngineRig.Spec, doc, rig.ProjectRoot, PulseOptions.Default with { Mode = mode }, said.Add);
        Assert.Contains(said, l => l.EndsWith("master plays live", StringComparison.Ordinal));
        Assert.DoesNotContain(said, l => l.Contains("so it is built first", StringComparison.Ordinal));   // no built master: only what it hears

        // quick and dynamic may begin with an approximation; the exact sound is asked for there
        int wrong = 0;
        SegmentPlanner exact = session.CheckpointPlanner.Fork();
        foreach (long start in new[] { clock.BarStart(3) + 1234, clock.BarStart(2) - 700, clock.BarStart(4) - 100, 0 })
        {
            short[][] frames = exact.Range("master", start, start + 30000, CancellationToken.None);
            int most = 0, count = 0;
            for (int i = 0; i < 30000; i++)
            {
                int off = Math.Max(Math.Abs(take.Left[start + i] - frames[0][i]), Math.Abs(take.Right[start + i] - frames[1][i]));
                (most, count) = (Math.Max(most, off), count + (off > 0 ? 1 : 0));
            }

            output.WriteLine($"from {start}: {count} of 30000 frames differ, at most {most}");
            wrong = Math.Max(wrong, most);
        }

        output.WriteLine(string.Join("\n", said));
        Assert.Equal(0, wrong);
        await EndsAsync(session, take);
        // test-pattern-ok: jumps are one more check of exact; every mode was compared from the start above
        if (mode != PulseMode.Exact) return;
        Assert.Equal(-1, await DifferAsync(session, take, clock.BarStart(3) + 1234, clock.BarStart(5)));                                     // a start in the middle
        for (int lap = 0; lap < 2; lap++) Assert.Equal(-1, await DifferAsync(session, take, clock.BarStart(2), clock.BarStart(4)));   // a loop over both changes
        Assert.Equal(-1, await DifferAsync(session, take, 0, take.Left.LongLength));
        Assert.Null(session.Failure);
    }

    // what the changes of December 2026 do together, each of which has tests of its own: a tempo and a meter that change, overlapping placements that flow into each other, a file with an
    // offset to each side, a clip that loops a pipeline, an echo that rings out past its clip, and a mixer with more than 16 inputs, of which one is muted and one moves
    private const string Moving = "tempo 120  tempo 151.3 at 2  meter 4/4  meter 7/8 at 3  meter 4/4 at 4  tempo 90 at 4 over 1";

    private static string Together(string settings) => SongMapBuildTests.Head(settings)
        + "import-audio late at 1 for 3, 3 for 2 {\n  file steps-24.wav\n  offset 0.2 s\n  placements restart\n}\n"
        + "import-audio early at 2 for 2, 3 for 2 {\n  file steps-24.wav\n  offset -0.13 s\n  placements restart\n}\n"
        + "midi-clip riff at 1 for 1 {\n  notes 1:0:1:69:100 1:2:0.5:72:100\n}\n"
        + "midi-clip line at 2 for 2 {\n  notes riff.notes |> transpose(5)\n  loop 2\n}\nsynth lead at 2 for 2 {\n  from line.notes -> notes\n}\n"
        + "delay echo {\n  sync 1/8\n  from lead.audio -> audio\n}\n"
        + "synth hidden at 1 for 4 {\n  from line.notes -> notes\n}\n"
        + "mixer mix {\n  inputs 18\n  mutes off off off off off off off off off off off off off off off off off on\n  gain17 auto(1:-12, 4:0)\n  pan2 -20\n"
        + "  from late.audio -> audio1\n  from early.audio -> audio2\n  from echo.audio -> audio17\n  from hidden.audio -> audio18\n}\n"
        + "master master {\n  limiter -6 dB\n  from mix.audio -> audio\n}\n";

    [Theory]
    [InlineData(Moving, false)]   // the blocks play from their takes there and the master follows the clock
    [InlineData("takes 16  " + Moving, false)]
    [InlineData("tempo 120  meter 7/8", false)]                  // exact plays a float mixer from its take
    [InlineData("takes 16  tempo 120  meter 7/8", true)]         // the mixer plays live too
    public async Task What_a_song_can_combine_plays_live_as_it_builds_from_every_place_and_in_a_loop(string settings, bool mixer)
    {
        string song = Together(settings), steps = Path.Combine(global::Ample.Testing.RepoRoot.Folder, "spec-tests", "old-songs", "files", "steps-24.wav");
        using EngineRig built = await EngineRig.CreateAsync();
        File.Copy(steps, Path.Combine(built.ProjectRoot, "steps-24.wav"));
        AmpleDocument Read() => Parser.Parse(song, EngineRig.Spec, new ParseOptions { ApplyNoteFlow = true });
        AmpleDocument doc = Read();
        Assert.DoesNotContain(doc.Diagnostics, d => d.Severity == Severity.Error);
        SongClock clock = BuildEngine.SongClockOf(doc);
        BuildReport report = await built.Engine.BuildAsync(doc);
        foreach (BlockResult bad in report.Blocks.Where(b => b.TakeId is null)) Assert.Fail($"{bad.Block}: {bad.Status} {bad.Message}");
        (StereoBuffer take, _) = ChannelAudio.Decode(built.Master(report));
        Assert.Contains(take.Left, v => Math.Abs((int)v) > 1000);

        using EngineRig rig = await EngineRig.CreateAsync();
        File.Copy(steps, Path.Combine(rig.ProjectRoot, "steps-24.wav"));
        List<string> said = [];
        using PulseSession session = await PulseSession.OpenAsync(rig.Engine, rig.Bank, EngineRig.Spec, Read(), rig.ProjectRoot, PulseOptions.Default with { Mode = PulseMode.Exact }, said.Add);
        output.WriteLine(string.Join("\n", said));
        Assert.Equal(mixer, !said.Any(l => l.Contains("mix plays from its take", StringComparison.Ordinal)));
        foreach (long start in new[] { clock.BarStart(3) + 1234, clock.BarStart(2) - 700, clock.BarStart(4) - 100 })
            Assert.Equal(-1, await DifferAsync(session, take, start, start + 30000));
        for (int lap = 0; lap < 2; lap++) Assert.Equal(-1, await DifferAsync(session, take, clock.BarStart(2), clock.BarStart(4)));   // a loop over the changes and both crossfades
        Assert.Equal(-1, await DifferAsync(session, take, 0, take.Left.LongLength));
        Assert.Null(session.Failure);
    }

    [Theory]
    [Trait("Tracker", "T-15")]
    [InlineData(SongMapBuildTests.TempoAt3, 5, PulseMode.Exact)]
    [InlineData(SongMapBuildTests.Ramp, 5, PulseMode.Exact)]
    [InlineData(SongMapBuildTests.MeterAt9, 11, PulseMode.Exact)]
    [InlineData(SongMapBuildTests.TempoAt3, 5, PulseMode.Quick)]
    [InlineData(SongMapBuildTests.MeterAt9, 11, PulseMode.Dynamic)]
    [Trait("Speed", "Slow")]
    public async Task Every_frame_is_the_builds_also_after_a_seek_to_each_bar(string settings, int bars, PulseMode mode)
    {
        string song = Song(settings, bars);
        SongClock clock = BuildEngine.SongClockOf(EngineRig.Parse(song));
        (StereoBuffer take, _) = await BuiltAsync(song);
        using EngineRig rig = await EngineRig.CreateAsync();
        using PulseSession session = await OpenAsync(rig, song, mode);
        await EndsAsync(session, take);
        Assert.True(take.Left.LongLength >= clock.BarStart(bars + 1));
        Assert.Equal(-1, await DifferAsync(session, take, 0, take.Left.LongLength));
        for (int bar = bars; bar >= 1; bar -= 2)
        {
            long start = clock.BarStart(bar);
            Assert.Equal(-1, await DifferAsync(session, take, Math.Max(0, start - 300), Math.Min(take.Left.LongLength, start + 3000)));
        }

        Assert.Null(session.Failure);
    }

    [Fact]
    [Trait("Tracker", "T-16")]
    [Trait("Speed", "Slow")]
    public async Task A_loop_over_a_bar_of_seven_eighths_and_one_of_four_quarters_is_as_long_as_both()
    {
        string song = Song("tempo 120  meter 4/4  meter 7/8 at 2  meter 4/4 at 3", 5);
        SongClock clock = BuildEngine.SongClockOf(EngineRig.Parse(song));
        long from = clock.BarStart(2), to = clock.BarStart(4);
        Assert.Equal(77175 + 88200, to - from);
        (StereoBuffer take, _) = await BuiltAsync(song);
        using EngineRig rig = await EngineRig.CreateAsync();
        using PulseSession session = await OpenAsync(rig, song, PulseMode.Exact);
        for (int lap = 0; lap < 2; lap++) Assert.Equal(-1, await DifferAsync(session, take, from, to));
    }

    [Fact]
    [Trait("Tracker", "T-15")]
    public async Task Opening_again_after_a_change_builds_only_what_changed()
    {
        string song = Song(SongMapBuildTests.TempoAt3, 5);
        using EngineRig rig = await EngineRig.CreateAsync();
        using (PulseSession first = await OpenAsync(rig, song, PulseMode.Exact)) Assert.True(first.Length > 0);
        string louder = song.Replace("  from mix.audio -> audio\n", "  gain -3 dB\n  from mix.audio -> audio\n", StringComparison.Ordinal);
        BuildReport again = await rig.Engine.BuildAsync(EngineRig.Parse(louder));
        Assert.All(again.Blocks.Where(b => b.Block != "master"), b => Assert.Equal("cached", b.Status));
    }

    [Fact]
    public void A_song_with_one_tempo_is_not_mapped()
    {
        Assert.False(PulseSession.IsMapped(EngineRig.Parse(Song("tempo 120", 4))));
        Assert.True(PulseSession.IsMapped(EngineRig.Parse(Song(SongMapBuildTests.TempoAt3, 4))));
    }
}
