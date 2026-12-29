using Ample.Engine.Engine;
using Ample.Language;
using Ample.Storage.Projects;
using Xunit.Abstractions;
using P = Ample.Core.Tests.PulseSegmentPlannerTests;

namespace Ample.Core.Tests;

/// <summary>The settings of live play (<c>pulse.mode</c> and the others) and the longer start of an echo in a quick start.</summary>
public sealed class PulseOptionsTests(ITestOutputHelper output)
{
    private static string Song(string settings) => P.Header()
        + settings
        + "midi-clip chords at 1 for 12 {\n  chords Am F C G Am F C G Am F C G\n}\n"
        + "piano lead at 1 for 12 {\n  from chords.notes -> notes\n}\n"
        + "delay fx {\n  time 1500 ms\n  feedback 60 %\n  from lead.audio -> audio\n}\n"
        + "master master {\n  from fx.audio -> audio\n}\n";

    [Fact]
    public void A_late_part_comes_in_on_the_bar_unless_the_project_or_the_song_says_direct_or_fade()
    {
        Assert.Equal(PulseComeIn.Bar, PulseOptions.Resolve(null, null).ComeIn);
        Dictionary<string, string> project = new() { ["come-in"] = "fade" };
        Assert.Equal(PulseComeIn.Fade, PulseOptions.Resolve(project, null).ComeIn);
        Assert.Equal(PulseComeIn.Direct, PulseOptions.Resolve(project, new Dictionary<string, string> { ["pulse.come-in"] = "direct" }).ComeIn);   // the song first
        Assert.Equal(PulseComeIn.Bar, PulseOptions.Resolve(project, new Dictionary<string, string> { ["pulse.come-in"] = "bar" }).ComeIn);
        Assert.Equal(PulseComeIn.Fade, PulseOptions.Resolve(project, new Dictionary<string, string> { ["pulse.come-in"] = "soon" }).ComeIn);   // not a value
        Assert.Equal("pulse.come-in is bar, direct or fade.", PulseOptions.Problem("come-in", "soon"));
        Assert.Null(PulseOptions.SongProblem("come-in", "fade"));   // a song may say it
    }

    [Fact]
    public void The_song_goes_before_the_project_key_by_key_and_jam_holds_when_nothing_is_said()
    {
        Assert.Equal(PulseOptions.Default, PulseOptions.Resolve(null, null));
        Assert.Equal(PulseMode.Jam, PulseOptions.Default.Mode);
        Assert.Null(AdaptiveLiveOptions.From(PulseOptions.Default));
        Assert.Equal(PulseMode.Exact, PulseOptions.Resolve(null, new Dictionary<string, string> { ["pulse.mode"] = "exact" }).Mode);
        Dictionary<string, string> project = new() { ["mode"] = "quick", ["lead"] = "2", ["tail"] = "nonsense" };
        Dictionary<string, string> song = new() { ["pulse.mode"] = "dynamic", ["pulse.keep"] = "on", ["pulse.lead"] = "99" };
        Assert.Equal(new PulseOptions(PulseMode.Dynamic, 2, 4, true, true), PulseOptions.Resolve(project, song));
        Dictionary<string, string> later = new() { ["reverb"] = "delayed" };
        Assert.False(PulseOptions.Resolve(later, null).ReverbDirect);
        Assert.True(PulseOptions.Resolve(later, new Dictionary<string, string> { ["pulse.reverb"] = "direct" }).ReverbDirect);   // the song before the project
        AdaptiveLiveOptions quick = AdaptiveLiveOptions.From(PulseOptions.Resolve(project, null))!;
        Assert.True(quick.StayApproximate);
        Assert.False(quick.Check);
        Assert.Equal(2, quick.PreRollBars);
        Assert.True(quick.KeepPlayedBytes > 0);
        Assert.Equal(0, AdaptiveLiveOptions.From(PulseOptions.Resolve(project, song))!.KeepPlayedBytes);   // dynamic: the exact segments take over
        Assert.Equal(TimeSpan.Zero, quick.Grace);   // nothing exact comes, so a jump does not wait for it
        Assert.Equal(new AdaptiveLiveOptions().Grace, AdaptiveLiveOptions.From(PulseOptions.Resolve(project, song))!.Grace);
    }

    [Theory]
    [InlineData("exact", null, true)]
    [InlineData("dynamic", null, false)]
    [InlineData("quick", null, true)]
    [InlineData("jam", null, false)]
    [InlineData("dynamic", "on", true)]
    [InlineData("quick", "off", false)]
    [InlineData("exact", "off", false)]
    public void Blocks_render_in_parallel_in_exact_and_quick_and_elsewhere_only_when_asked(string mode, string? said, bool parallel)
    {
        Dictionary<string, string> song = new() { ["pulse.mode"] = mode };
        if (said is not null) song["pulse.parallel"] = said;
        Assert.Equal(parallel, PulseOptions.Resolve(null, song).RendersInParallel);
    }

    [Theory]
    [InlineData(null, null, null, 8)]      // exact, nothing said: the physical cores
    [InlineData("off", null, null, 1)]
    [InlineData("on", "6", null, 6)]
    [InlineData("on", "32", null, 16)]     // never more than the logical processors
    [InlineData("12", null, null, 12)]
    [InlineData("40", null, null, 16)]
    [InlineData("12", "4", "10", 10)]
    [InlineData("on", "12", "10", 10)]
    public void The_threads_are_the_songs_number_or_the_projects_goal_within_its_maximum(string? said, string? goal, string? most, int threads)
    {
        Dictionary<string, string> song = new() { ["pulse.mode"] = "exact" }, project = [];
        if (said is not null) song["pulse.parallel"] = said;
        if (goal is not null) project["threads"] = goal;
        if (most is not null) project["threads-max"] = most;
        (int got, string? warning) = PulseOptions.Resolve(project, song).Threads(8, 16);
        Assert.Equal(threads, got);
        Assert.Equal(int.TryParse(said, out int asked) && asked > threads, warning is not null);
    }

    [Theory]
    [InlineData("quick", null, "4", 4, 4)]     // the maximum also holds when the song says nothing
    [InlineData("quick", null, "1", 1, 2)]     // one thread for the blocks; the rough sound keeps the two it needs
    [InlineData("quick", "on", "1", 1, 2)]
    [InlineData("exact", null, "1", 1, null)]
    [InlineData("dynamic", "on", "3", 3, 3)]
    public void The_maximum_of_the_project_limits_the_threads_of_the_blocks_and_leaves_the_rough_sound_two(string mode, string? said, string most, int blocks, int? rough)
    {
        Dictionary<string, string> song = new() { ["pulse.mode"] = mode }, project = new() { ["threads-max"] = most };
        if (said is not null) song["pulse.parallel"] = said;
        PulseOptions options = PulseOptions.Resolve(project, song);
        int threads = options.Threads(8, 16).Threads;
        Assert.Equal(blocks, threads);
        Assert.Equal(rough, PulseSession.RoughSound(options, threads)?.Parallelism);
    }

    [Theory]
    [InlineData("quick", null, null, 8, 8)]    // nothing said: the physical cores
    [InlineData("quick", null, null, 1, 2)]    // two at least
    [InlineData("quick", null, "4", 8, 4)]     // the project's number of threads
    [InlineData("quick", "off", null, 8, 2)]
    [InlineData("quick", "3", null, 8, 3)]
    [InlineData("dynamic", null, null, 8, 2)]
    [InlineData("dynamic", "on", null, 8, 8)]
    [InlineData("exact", null, null, 8, null)]
    public void The_rough_sound_of_quick_is_made_on_the_physical_cores_unless_something_else_is_said(string mode, string? said, string? goal, int cores, int? threads)
    {
        Dictionary<string, string> song = new() { ["pulse.mode"] = mode }, project = [];
        if (said is not null) song["pulse.parallel"] = said;
        if (goal is not null) project["threads"] = goal;
        PulseOptions options = PulseOptions.Resolve(project, song);
        Assert.Equal(threads, PulseSession.RoughSound(options, options.Threads(cores, 16).Threads)?.Parallelism);
    }

    [Fact]
    public void The_buffer_is_1500_ms_unless_the_song_or_the_project_says_otherwise()
    {
        Assert.Equal(1500, PulseOptions.Resolve(null, null).BufferMilliseconds);
        Dictionary<string, string> project = new() { ["buffer"] = "800" };
        Assert.Equal(800, PulseOptions.Resolve(project, null).BufferMilliseconds);
        Assert.Equal(0, PulseOptions.Resolve(project, new Dictionary<string, string> { ["pulse.buffer"] = "0" }).BufferMilliseconds);
        Assert.NotNull(PulseOptions.SongProblem("buffer", "20000"));
        Assert.Null(PulseOptions.SongProblem("buffer", "3000"));
    }

    [Fact]
    public void A_song_cannot_set_the_threads_of_the_project()
    {
        Assert.Contains("project", PulseOptions.SongProblem("threads", "4"), StringComparison.Ordinal);
        Assert.Null(PulseOptions.SongProblem("parallel", "4"));
        Assert.Null(PulseOptions.Problem("threads", "4"));
        Assert.NotNull(PulseOptions.Problem("threads", "0"));
    }

    [Fact]
    public void A_wrong_value_in_a_song_is_told_and_a_right_one_is_not()
    {
        Assert.DoesNotContain(EngineRig.Parse(Song("settings { pulse.mode dynamic pulse.tail 8 }\n")).Diagnostics, d => d.Severity == Severity.Error);
        Assert.Contains(EngineRig.Parse(Song("settings { pulse.mode fast }\n")).Diagnostics, d => d.Message.StartsWith("pulse.mode is", StringComparison.Ordinal));
    }

    [Fact]
    public void Completion_and_hover_of_a_settings_line_say_what_pulse_does()
    {
        AmpleDocument doc = EngineRig.Parse(Song("settings { pulse.mode jam }\n"));
        int line = doc.Lines.ToList().FindIndex(l => l.StartsWith("settings", StringComparison.Ordinal)) + 1;
        string raw = doc.Lines[line - 1];
        Assert.Contains("Default: `jam`", Queries.HoverAt(doc, EngineRig.Spec, line, raw.IndexOf("pulse.mode", StringComparison.Ordinal) + 3), StringComparison.Ordinal);
        Assert.Contains("keeps running", Queries.HoverAt(doc, EngineRig.Spec, line, raw.IndexOf(" jam", StringComparison.Ordinal) + 3), StringComparison.Ordinal);
        AmpleDocument typing = EngineRig.Parse(Song("settings { pulse.mode \n"));
        IReadOnlyList<CompletionItem> values = Queries.CompletionAt(typing, EngineRig.Spec, line, "settings { pulse.mode ".Length + 1);
        Assert.Equal(["jam", "exact", "dynamic", "quick"], values.Select(v => v.Label));
    }

    [Fact]
    public void The_project_defaults_stay_in_the_project_file()
    {
        ProjectManifest made = new(
            Guid.Empty, "p", DateTimeOffset.UnixEpoch, 1, 1,
            ProjectSettings.Default with { Pulse = new Dictionary<string, string> { ["mode"] = "dynamic", ["tail"] = "8" } });
        ProjectManifest read = ProjectFile.Parse(ProjectFile.Serialize(made));
        Assert.Equal("dynamic", read.Settings.Pulse["mode"]);
        Assert.Equal("8", read.Settings.Pulse["tail"]);
    }

    [Fact]
    public async Task The_settings_of_pulse_change_nothing_that_Build_makes()
    {
        using EngineRig rig = await EngineRig.CreateAsync();
        BuildReport plain = await rig.Engine.BuildAsync(EngineRig.Parse(Song(string.Empty)));
        BuildReport with = await rig.Engine.BuildAsync(EngineRig.Parse(Song("settings { pulse.mode quick pulse.lead 3 }\n")));
        Assert.Equal(0, with.Misses);
        Assert.Equal(plain.Blocks.Select(b => b.TakeId), with.Blocks.Select(b => b.TakeId));
    }

    [Fact]
    public async Task An_echo_begun_as_early_as_it_rings_is_closer_to_Build_than_one_begun_with_the_rest()
    {
        using EngineRig rig = await EngineRig.CreateAsync();
        AmpleDocument doc = EngineRig.Parse(Song(string.Empty));
        BuildReport report = await rig.Engine.BuildAsync(doc);
        Dictionary<string, byte[]> notes = new(StringComparer.Ordinal) { ["chords"] = P.NotesOf(rig, report, "chords") };
        Planner Make() => new(EngineRig.Spec, doc, notes, 12, P.FromStart, Start.Reconstruct) { ProjectRoot = rig.ProjectRoot };
        long from = 9L * P.Bar, to = 10L * P.Bar;
        short[][] exact = Make().Range("master", from, to);
        long Off(int tailBars)
        {
            Planner quick = Make();
            quick.QuickTailBars = tailBars;
            ApproximateResult made = quick.ApproxRange("master", from, to, 0, 1, null, CancellationToken.None);
            long sum = 0;
            for (int c = 0; c < 2; c++)
            {
                for (int i = 0; i < to - from; i++) sum += Math.Abs(made.Frames[c][i] - exact[c][i]);
            }

            return sum;
        }

        long without = Off(0), with = Off(8);
        output.WriteLine($"difference summed: no extra start {without}, up to 8 bars {with}");
        Assert.True(with * 4 < without, $"{with} against {without}");
    }

    [Fact]
    [Trait("Speed", "Slow")]
    public async Task What_KeepExact_made_is_read_back_by_the_next_opening_of_the_song_and_is_Builds()
    {
        using EngineRig rig = await EngineRig.CreateAsync();
        AmpleDocument doc = EngineRig.Parse(Song(string.Empty));
        BuildReport report = await rig.Engine.BuildAsync(doc);
        Dictionary<string, byte[]> notes = new(StringComparer.Ordinal) { ["chords"] = P.NotesOf(rig, report, "chords") };
        string states = Path.Combine(rig.ProjectRoot, "kept-states");

        // one opening of the song: its own store, planner and jobs, over the same two folders
        async Task<(short[][] Heard, int Frames, long Computed)> Open()
        {
            await Task.CompletedTask;
            SegmentStore store = new(1L << 30, P.Bar, maxSegmentBars: 1, disk: new TakebankSegmentDisk(rig.Bank, 44100, 1L << 30));
            CheckpointDisk disk = new(states, 1L << 30);
            Planner planner = new(EngineRig.Spec, doc, notes, 12, P.FromStart, Start.Checkpoint, new Checkpoints(), store, new StateLedger())
            {
                ProjectRoot = rig.ProjectRoot,
                Disk = disk,
            };
            using SegmentScheduler scheduler = new(2);
            using SegmentJobs jobs = new(scheduler, store, planner, (b, f, t, o) => planner.SegKey(b, f, t, o), workers: 1);
            long length = planner.Length("master");
            jobs.KeepExact("master", length, CancellationToken.None);   // the way playing goes: the input, the jobs, the store and its disk
            disk.Flush();
            short[][] heard = [new short[length], new short[length]];
            int there = 0;
            for (long at = 0; at < length; at += P.Bar)
            {
                long end = Math.Min(length, at + P.Bar);
                short[][] part = [new short[end - at], new short[end - at]];
                if (!store.TryRead(jobs.KeyOf("master", at, end), at, end, part)) continue;
                there++;
                for (int c = 0; c < 2; c++) part[c].CopyTo(heard[c], at);
            }

            return (heard, there, planner.InstrumentFrames + planner.EffectFrames);
        }

        (short[][] first, int made, long cost) = await Open();
        (short[][] second, int found, long again) = await Open();
        output.WriteLine($"segments there: {made} then {found}; frames computed: {cost} then {again}");
        Assert.Equal(12, made);
        Assert.Equal(12, found);
        Assert.True(cost > 0);
        Assert.Equal(0, again);
        short[][] exact = new Planner(EngineRig.Spec, doc, notes, 12, P.FromStart, Start.Reconstruct) { ProjectRoot = rig.ProjectRoot }.Range("master", 0, first[0].Length);
        Assert.Equal(exact[0], second[0]);
        Assert.Equal(exact[1], second[1]);
    }
}
