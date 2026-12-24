using Ample.Audio.Engine;
using Ample.Audio.Tracker;
using Ample.Core.Abstractions;
using Ample.Engine.Engine;
using Ample.Language;
using Ample.Testing;
using Ample.Tracker;

namespace Ample.Core.Tests;

/// <summary>What Build makes of a tracker block, against the core on its own and against numbers worked out by hand (TEST-MATRIX-product.md, E and L-22 to L-25).</summary>
[Trait("Category", "Engine")]
public sealed class TrackerBuildTests
{
    private const int Row = TrackerSongs.Row, Bar = TrackerSongs.Bar;

    private const string Lanes = "mixer mix {\n  from t.lane1 -> audio1\n  from t.lane2 -> audio2\n  from t.lane3 -> audio3\n}\nmaster m {\n  from mix.audio -> audio\n}\n";

    private static string WithLanes(string name, string lines, string readers = Lanes) => TrackerSongs.Song(name, lines, more: readers);

    [Fact]
    [Trait("Tracker", "E-01")]
    public async Task A_build_is_the_core_bit_for_bit()
    {
        using TrackerRig rig = await TrackerRig.CreateAsync("tiny");
        BuildReport report = await rig.BuildAsync(TrackerRig.Song("tiny"));
        byte[] take = rig.Bytes(report, "t", "audio")!;
        Assert.True(FloatTake.Is(take));
        float[] core = TrackerRig.Core("tiny", Bar);
        Assert.True(TrackerRig.Peak(core) > 0.01f);
        TrackerRig.Same(core, TrackerRig.Interleaved(take));
    }

    [Fact]
    [Trait("Tracker", "E-02")]
    public async Task A_take_of_16_bits_is_the_same_sound_rounded()
    {
        using TrackerRig rig = await TrackerRig.CreateAsync("tiny");
        byte[] take = rig.Bytes(await rig.BuildAsync(TrackerRig.Song("tiny", "  takes 16\n")), "t", "audio")!;
        Assert.False(FloatTake.Is(take));
        float[] core = TrackerRig.Core("tiny", Bar);
        for (int i = 0; i < core.Length; i++)
        {
            short got = BitConverter.ToInt16(take, 44 + (2 * i));
            if (got != FloatTake.Round(core[i])) Assert.Fail($"sample {i}: {got} and {FloatTake.Round(core[i])}");
        }
    }

    [Fact]
    [Trait("Tracker", "E-03")]
    [Trait("Tracker", "E-04")]
    public async Task The_tempo_moves_the_rows_and_leaves_the_pitch()
    {
        using TrackerRig rig = await TrackerRig.CreateAsync("two");
        // rows of 4,725 frames: the second note of the lead is at row 4
        TrackerPrepared at140 = TrackerPrepared.Of(
            BuildFiles.Of(TrackerSongs.Folder, null), TrackerSongs.Block(("file", "two.ampletracker"), ("tempo", "song")),
                TrackerSongs.ClockOf(140_000, 4), 2, null, TrackerLimits.Default, CancellationToken.None);
        Assert.Equal(18_900, TrackerNotes.Events(at140.Plan, CancellationToken.None).Where(e => e.Channel == 1).Skip(1).First().Frame);
        Assert.Equal("1/1", TrackerSongs.Show(at140.Plan.Options.PitchFactor));

        // the saw of channel 2 alone, one second of it: the same count of crossings at both tempos
        int slow = Crossings(await rig.SoundAsync(TrackerRig.Song("two", "  solo 2\n")));
        int fast = Crossings(await rig.SoundAsync(TrackerRig.Song("two", "  solo 2\n  tempo song\n", tempo: "140")));
        Assert.InRange(fast, slow - 1, slow + 1);
        Assert.True(slow > 20);

        TrackerPrepared tape = TrackerRig.Prepared("two", 1, ("speed", "200 %"), ("varispeed", "on")), plain = TrackerRig.Prepared("two", 1, ("speed", "200 %"));
        Assert.Equal(Bar, tape.Plan.LengthFrames);
        Assert.Equal(Bar, plain.Plan.LengthFrames);
        Assert.Equal("2/1", TrackerSongs.Show(tape.Plan.Options.PitchFactor));
        Assert.Equal("1/1", TrackerSongs.Show(plain.Plan.Options.PitchFactor));
    }

    private static int Crossings(float[] sound)
    {
        int crossings = 0;
        for (int i = 1; i < 44_100; i++)
        {
            if (sound[2 * (i - 1)] < 0 && sound[2 * i] >= 0) crossings++;
        }

        return crossings;
    }

    [Fact]
    [Trait("Tracker", "E-05")]
    public async Task A_second_placement_goes_on_or_begins_again()
    {
        using TrackerRig rig = await TrackerRig.CreateAsync("two");
        float[] on = await rig.SoundAsync(TrackerRig.Song("two", place: "at 1 for 1, 3 for 1"));
        float[] again = await rig.SoundAsync(TrackerRig.Song("two", "  placements restart\n", "at 1 for 1, 3 for 1"));
        float[] core = TrackerRig.Core("two", 2 * Bar);
        Assert.Equal(2 * 3 * Bar, on.Length);
        // the last 64 frames of a placement that cuts the module go to nothing
        TrackerRig.Same(core.AsSpan(0, 2 * (Bar - TrackerRun.CutFrames)), on.AsSpan(0, 2 * (Bar - TrackerRun.CutFrames)));
        Assert.True(TrackerRig.Silent(on.AsSpan(2 * Bar)));   // bar 2 has no placement, and in bar 3 the two bars of the module are over
        TrackerRig.Same(again.AsSpan(0, 2 * Bar), again.AsSpan(2 * 2 * Bar, 2 * Bar));
        TrackerRig.Same(core.AsSpan(0, 2 * (Bar - TrackerRun.CutFrames)), again.AsSpan(2 * 2 * Bar, 2 * (Bar - TrackerRun.CutFrames)));
        Assert.True(TrackerRig.Silent(again.AsSpan(2 * Bar, 2 * Bar)));
        for (int i = 0; i < TrackerRun.CutFrames; i++)
        {
            int at = 2 * (Bar - TrackerRun.CutFrames + i);
            Assert.Equal((float)(core[at] * ((TrackerRun.CutFrames - i) / 64.0)), on[at]);
        }
    }

    [Fact]
    [Trait("Tracker", "E-06")]
    public async Task A_repeat_plays_the_module_again()
    {
        using TrackerRig rig = await TrackerRig.CreateAsync("tiny");
        float[] twice = await rig.SoundAsync(TrackerRig.Song("tiny", "  repeats 1\n"));
        Assert.Equal(2 * 169_344, twice.Length);
        TrackerRig.Same(TrackerRig.Core("tiny", 2 * Bar, o => o with { Repeats = 1 }), twice);
        Assert.False(TrackerRig.Silent(twice.AsSpan(2 * Bar, 2 * Row)));
    }

    [Fact]
    [Trait("Tracker", "E-07")]
    [Trait("Speed", "Slow")]
    public async Task A_loop_fills_its_placement()
    {
        using TrackerRig rig = await TrackerRig.CreateAsync("tiny");
        float[] sound = await rig.SoundAsync(TrackerRig.Song("tiny", "  end loop\n", "at 1 for 4"));
        Assert.Equal(2 * 338_688, sound.Length);
        // the pluck of 4,000 frames strikes every four rows, and the saw rings: no row is silent
        for (int row = 0; row < 64; row++) Assert.False(TrackerRig.Silent(sound.AsSpan(2 * row * Row, 2 * Row)), $"row {row}");
    }

    [Theory]
    [Trait("Tracker", "E-08")]
    [InlineData("")]
    [InlineData("  takes 16\n")]
    [Trait("Speed", "Slow")]
    public async Task The_gain_works_per_frame_on_every_output(string takes)
    {
        using TrackerRig rig = await TrackerRig.CreateAsync("tiny");
        const string Out = "  lanes lane1=1\n";
        string readers = "mixer mix {\n  from t.audio -> audio1\n  from t.lane1 -> audio2\n}\nmaster m {\n  from mix.audio -> audio\n}\n";
        BuildReport fixedGain = await rig.BuildAsync(WithLanes("tiny", Out + takes + "  gain -6 dB\n", readers));
        BuildReport flat = await rig.BuildAsync(WithLanes("tiny", Out + takes + "  gain auto(1: -6, 1.5: -6)\n", readers));
        BuildReport moving = await rig.BuildAsync(WithLanes("tiny", Out + takes + "  gain auto(1: 0, 2: -12)\n", readers));
        BuildReport plain = await rig.BuildAsync(WithLanes("tiny", Out + takes, readers));
        foreach (string output in new[] { "audio", "lane1" })
        {
            Assert.Equal(rig.Bytes(fixedGain, "t", output), rig.Bytes(flat, "t", output));
            float[] full = rig.Sound(plain, output), low = rig.Sound(fixedGain, output), sweep = rig.Sound(moving, output);
            float step = takes.Length == 0 ? 0 : 1f / 32_768;
            double factor = TrackerControls.Factor(-600);
            TrackerCurve curve = TrackerCurve.Of("auto(1: 0, 2: -12)", TrackerSongs.Clock, TrackerSettings.LeastGain, TrackerSettings.MostGain);
            for (int i = 0; i < Bar; i++)
            {
                Assert.InRange(low[2 * i], (float)(full[2 * i] * factor) - step, (float)(full[2 * i] * factor) + step);
                float want = (float)(full[2 * i] * TrackerControls.Factor(curve.At(i)));
                Assert.InRange(sweep[2 * i], want - step, want + step);
            }
        }

        Assert.Equal(0.5011872336272722, TrackerControls.Factor(-600), 12);
    }

    [Fact]
    [Trait("Tracker", "E-08")]
    public async Task A_range_build_reads_the_gain_at_its_own_frames()
    {
        using TrackerRig rig = await TrackerRig.CreateAsync("two");
        string song = TrackerRig.Song("two", "  gain auto(1: 0, 3: -24)\n");
        BuildReport full = await rig.BuildAsync(song), part = await rig.BuildAsync(song, new BuildOptions(Range: new BarRange(2, 1)));
        TrackerRig.Same(rig.Master(full).AsSpan(2 * Bar), rig.Master(part));
    }

    [Fact]
    [Trait("Tracker", "E-09")]
    [Trait("Speed", "Slow")]
    public async Task The_lanes_together_are_the_mix_and_each_is_its_channels_alone()
    {
        using TrackerRig rig = await TrackerRig.CreateAsync("tiny");
        BuildReport report = await rig.BuildAsync(WithLanes("tiny", "  lanes lane1=1 lane2=2 lane3=rest\n"));
        float[] mix = rig.Sound(report), one = rig.Sound(report, "lane1"), two = rig.Sound(report, "lane2"), rest = rig.Sound(report, "lane3"), sum = new float[mix.Length];
        for (int i = 0; i < sum.Length; i++) sum[i] = one[i] + two[i] + rest[i];
        TrackerRig.Same(mix, sum, 1e-6f);
        TrackerRig.Same(await rig.SoundAsync(TrackerRig.Song("tiny", "  mute 2..4\n")), one);
        TrackerRig.Same(await rig.SoundAsync(TrackerRig.Song("tiny", "  mute 1+3..4\n")), two);
        TrackerRig.Same(await rig.SoundAsync(TrackerRig.Song("tiny", "  mute 1..2\n")), rest);
        Assert.True(TrackerRig.Peak(one) > 0 && TrackerRig.Peak(two) > 0 && TrackerRig.Peak(rest) > 0);
    }

    [Fact]
    [Trait("Tracker", "E-10")]
    [Trait("Tracker", "L-22")]
    [Trait("Speed", "Slow")]
    public async Task A_lane_of_an_instrument_has_its_notes_of_every_channel()
    {
        using TrackerRig rig = await TrackerRig.CreateAsync("tiny");
        // instrument 1 plays on channel 1, and here also on channel 4
        string file = Path.Combine(rig.Root, "trackers", "tiny.ampletracker");
        File.WriteAllText(file, File.ReadAllText(file).Replace("  12  1 C-5 01 v64", "  12  1 C-5 01 v64 | 4 E-5 01 v64", StringComparison.Ordinal));
        BuildReport report = await rig.BuildAsync(WithLanes("tiny", "  lanes lane1=ins:1 lane2=ins:2 lane3=rest\n"));
        TrackerRig.Same(await rig.SoundAsync(TrackerRig.Song("tiny", "  mute 2+3\n")), rig.Sound(report, "lane1"));
        TrackerRig.Same(await rig.SoundAsync(TrackerRig.Song("tiny", "  solo 2\n")), rig.Sound(report, "lane2"));
    }

    [Fact]
    [Trait("Tracker", "E-11")]
    public async Task A_channel_section_changes_its_own_channel_only()
    {
        using TrackerRig rig = await TrackerRig.CreateAsync("tiny");
        const string LaneLines = "  lanes lane1=1 lane2=2 lane3=rest\n";
        BuildReport plain = await rig.BuildAsync(WithLanes("tiny", LaneLines));
        BuildReport changed = await rig.BuildAsync(WithLanes("tiny", LaneLines + "  channel 1 { gain auto(1: -6, 2: -6)  pan 100  pitch 1200  cutoff 40 }\n"));
        TrackerRig.Same(rig.Sound(plain, "lane2"), rig.Sound(changed, "lane2"));
        TrackerRig.Same(rig.Sound(plain, "lane3"), rig.Sound(changed, "lane3"));
        float[] before = rig.Sound(plain, "lane1"), after = rig.Sound(changed, "lane1");
        Assert.False(before.AsSpan().SequenceEqual(after));
        float left = 0, right = 0;
        for (int i = 0; i < after.Length; i += 2) (left, right) = (Math.Max(left, Math.Abs(after[i])), Math.Max(right, Math.Abs(after[i + 1])));
        Assert.True(right > 100 * left, $"left {left}, right {right}");
    }

    [Theory]
    [Trait("Tracker", "E-12")]
    [InlineData("two")]
    [InlineData("nna")]
    public async Task A_range_is_those_bars_of_the_whole(string name)
    {
        using TrackerRig rig = await TrackerRig.CreateAsync(name);
        // the take of an instrument begins at bar 1 also for a range; what the build gives for the range is the take of its master
        BuildReport full = await rig.BuildAsync(TrackerRig.Song(name));
        BuildReport part = await rig.BuildAsync(TrackerRig.Song(name), new BuildOptions(Range: new BarRange(2, 1)));
        TrackerRig.Same(rig.Master(full).AsSpan(2 * Bar, 2 * Bar), rig.Master(part));
    }

    [Fact]
    [Trait("Tracker", "E-13")]
    public async Task Only_the_outputs_that_are_read_are_made_and_a_take_without_one_is_no_answer_for_a_song_that_reads_it()
    {
        using TrackerRig rig = await TrackerRig.CreateAsync("tiny");
        const string LaneLines = "  lanes lane1=1 lane2=2 lane3=rest\n";
        string two = "mixer mix {\n  from t.lane1 -> audio1\n  from t.lane2 -> audio2\n}\nmaster m {\n  from mix.audio -> audio\n}\n";
        BuildReport first = await rig.BuildAsync(WithLanes("tiny", LaneLines, two));
        Assert.Equal(["lane1", "lane2", "mix"], rig.Roles(first, "t"));
        BuildReport second = await rig.BuildAsync(WithLanes("tiny", LaneLines));
        Assert.Equal("rendered", second.Blocks.Single(b => b.Block == "t").Status);
        Assert.Equal(["lane1", "lane2", "lane3", "mix"], rig.Roles(second, "t"));
        BuildReport third = await rig.BuildAsync(WithLanes("tiny", LaneLines, two));
        Assert.Equal("cached", third.Blocks.Single(b => b.Block == "t").Status);
    }

    [Fact]
    [Trait("Tracker", "E-14")]
    public async Task Blocks_that_play_one_file_read_it_once()
    {
        using TrackerRig rig = await TrackerRig.CreateAsync("tiny");
        string song = "composition \"t\" { ample 4  tempo 125  master-seed 1 }\n"
            + string.Concat(Enumerable.Range(1, 3).Select(i => $"tracker t{i} {{\n  file trackers/tiny.ampletracker\n  solo {i}\n}}\n"))
            + "mixer mix {\n  from t1.audio -> audio1\n  from t2.audio -> audio2\n  from t3.audio -> audio3\n}\nmaster m {\n  from mix.audio -> audio\n}\n";
        BuildReport report = await rig.BuildAsync(song);
        Assert.Equal(3, report.Blocks.Where(b => b.Block is "t1" or "t2" or "t3").Select(b => b.TakeId).Distinct().Count());
        BuildFiles files = BuildFiles.Of(rig.Root, null);
        AmpleDocument doc = TrackerRig.Parse(song);
        TrackerModule[] modules = [.. doc.Blocks.Where(b => b.Type == "tracker").Select(b => TrackerFiles.Load(files, b, TrackerLimits.Default, CancellationToken.None).Module)];
        Assert.All(modules, m => Assert.Same(modules[0], m));
    }

    [Fact]
    [Trait("Tracker", "E-15")]
    public async Task A_frozen_block_keeps_its_take_when_the_module_changes()
    {
        using TrackerRig rig = await TrackerRig.CreateAsync("tiny");
        BuildReport first = await rig.BuildAsync(TrackerRig.Song("tiny"));
        string take = first.Blocks.Single(b => b.Block == "t").TakeId!;
        string file = Path.Combine(rig.Root, "trackers", "tiny.ampletracker");
        File.WriteAllText(file, File.ReadAllText(file).Replace("   4  1 C-5", "   4  1 G-5", StringComparison.Ordinal));
        string frozen = TrackerRig.Song("tiny").Replace("tracker t {", "tracker t bake {", StringComparison.Ordinal);
        BuildReport held = await rig.BuildAsync(frozen, new BuildOptions(Control: new Selected("t", take)));
        Assert.Equal("frozen", held.Blocks.Single(x => x.Block == "t").Status);
        Assert.Equal(take, held.Blocks.Single(x => x.Block == "t").TakeId);

        BuildReport free = await rig.BuildAsync(TrackerRig.Song("tiny"));
        Assert.NotEqual(take, free.Blocks.Single(b => b.Block == "t").TakeId);
    }

    private sealed class Selected(string block, string take) : IBuildControl
    {
        public ulong? SeedFor(string block) => null;

        public string? SelectedTake(string name) => name == block ? take : null;

        public string? PinnedMelodyDataId(string block) => null;
    }

    [Fact]
    [Trait("Tracker", "E-16")]
    public void The_rows_of_seven_fall_on_the_eighths_of_a_bar_of_seven()
    {
        // 14 rows of a sixteenth are a bar of 7/8; at tempo song the row is a sixteenth of the song's tempo
        BlockClock clock = TrackerSongs.ClockOf(120_000, 3.5);
        TrackerPrepared p = TrackerPrepared.Of(
            BuildFiles.Of(TrackerSongs.Folder, null), TrackerSongs.Block(("file", "seven.ampletracker"), ("tempo", "song")), clock, 2, null, TrackerLimits.Default, CancellationToken.None);
        long[] notes = [.. TrackerNotes.Events(p.Plan, CancellationToken.None).Where(e => e.Channel == 1).Select(e => e.Frame)];
        Assert.Equal(14, notes.Length);
        for (int i = 0; i < notes.Length; i++) Assert.InRange(notes[i], (long)(i * clock.SamplesPerBar / 7.0) - 1, (long)(i * clock.SamplesPerBar / 7.0) + 1);
    }

    [Fact]
    [Trait("Tracker", "E-17")]
    public void Outputs_that_do_not_fit_are_refused_before_anything_is_made()
    {
        RenderLimits.CheckOutputs(29_826_161, 9, 8);
        AmpleException refused = Assert.Throws<AmpleException>(() => RenderLimits.CheckOutputs(29_826_162, 9, 8));
        Assert.Equal("AMP5815", refused.DiagnosticCode);
        Assert.Contains("fewer lanes", refused.Message, StringComparison.Ordinal);
        Assert.Throws<AmpleException>(() => RenderLimits.CheckOutputs(1L << 40, 1, 8));   // a product of two numbers of the song, worked out in long
        RenderLimits.CheckOutputs(1L << 28, 1, 4);
    }

    [Fact]
    [Trait("Tracker", "E-17")]
    [Trait("Speed", "Slow")]
    public async Task A_cancel_ends_the_build_and_leaves_no_take()
    {
        using TrackerRig rig = await TrackerRig.CreateAsync("tiny");
        using CancellationTokenSource stop = new();
        AmpleDocument doc = TrackerRig.Parse(TrackerRig.Song("tiny", "  end loop\n", "at 1 for 64"));
        BuildOptions options = new(Detail: p =>
        {
            if (p.Block == "t") stop.Cancel();
        });
        try
        {
            BuildReport report = await rig.Rig.Engine.BuildAsync(doc, options, stop.Token).WaitAsync(TimeSpan.FromSeconds(60));
            Assert.Null(report.Blocks.Single(b => b.Block == "t").TakeId);
        }
        catch (OperationCanceledException)
        {
            Assert.True(stop.IsCancellationRequested);
        }

        BuildReport again = await rig.BuildAsync(TrackerRig.Song("tiny", "  end loop\n", "at 1 for 64"));
        Assert.Equal("rendered", again.Blocks.Single(b => b.Block == "t").Status);
    }

    [Fact]
    [Trait("Tracker", "L-24")]
    public async Task The_example_of_the_template_and_an_empty_block_say_what_to_do()
    {
        using TrackerRig rig = await TrackerRig.CreateAsync("tiny");
        BuildReport report = await rig.Rig.Engine.BuildAsync(EngineRig.Parse(
            "composition \"t\" { ample 4  tempo 125  master-seed 1 }\ntracker t {\n  file trackers/nothing.xm\n}\nmaster m {\n  from t.audio -> audio\n}\n"));
        BlockResult failed = report.Blocks.Single(b => b.Block == "t");
        Assert.Equal("failed", failed.Status);
        Assert.Contains("nothing.xm", failed.Message, StringComparison.Ordinal);
    }

    [Fact]
    [Trait("Tracker", "L-24")]
    [Trait("Speed", "Slow")]
    public async Task A_new_block_and_a_new_file_sound_at_once_and_need_no_sample()
    {
        using TrackerRig rig = await TrackerRig.CreateAsync("tiny");
        const string Song = "composition \"t\" { ample 4  tempo 125  master-seed 1 }\n";
        EditResult added = Edits.AddBlock(EngineRig.Parse(Song), EngineRig.Spec, "tracker", "t", starter: true);
        Assert.True(added.Ok, added.Error);
        string block = Edits.Apply(Song, added.Edits) + "master m {\n  from t.audio -> audio\n}\n";
        Assert.True(TrackerRig.Peak(await rig.SoundAsync(block)) > 0.01f);

        Ample.Storage.Projects.NewFile file = Ample.Storage.Projects.NewFileKinds.Build("tracker", "Night train", null);
        string full = Path.Combine(rig.Rig.ProjectRoot, "trackers", "Night train.ampletracker");
        Directory.CreateDirectory(Path.GetDirectoryName(full)!);
        await File.WriteAllBytesAsync(full, file.Bytes!);
        Assert.True(TrackerRig.Peak(await rig.SoundAsync(
            "composition \"t\" { ample 4  tempo 125  master-seed 1 }\ntracker t {\n  file \"trackers/Night train.ampletracker\"\n}\nmaster m {\n  from t.audio -> audio\n}\n")) > 0.01f);

        // a block that code adds without a starter has no music of its own, so a file can be put in it
        Assert.DoesNotContain("source", Edits.Apply(Song, Edits.AddBlock(EngineRig.Parse(Song), EngineRig.Spec, "tracker", "t").Edits), StringComparison.Ordinal);
    }

    [Fact]
    [Trait("Tracker", "L-25")]
    public async Task An_output_that_is_not_there_names_the_ones_that_are()
    {
        using TrackerRig rig = await TrackerRig.CreateAsync("tiny");
        AmpleDocument doc = EngineRig.Parse(TrackerSongs.Song("tiny", "  lanes lane1=1\n", more: "master m {\n  from t.lane4 -> audio\n}\n"));
        BuildReport report = await rig.Rig.Engine.BuildAsync(doc);
        string message = string.Join('\n', report.Blocks.Select(b => b.Message)) + string.Join('\n', doc.Diagnostics.Select(d => d.Message));
        Assert.Contains("lane4", message, StringComparison.Ordinal);
        Assert.Contains("lane1", message, StringComparison.Ordinal);
    }

    [Fact]
    [Trait("Tracker", "E-18")]
    public void The_old_songs_are_compared_with_the_release_in_check_all()
    {
        string all = File.ReadAllText(Path.Combine(RepoRoot.Folder, "tools", "check-all.sh"));
        Assert.Contains("old-songs.mjs", all, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("two")]
    [InlineData("nna")]
    public void The_run_gives_the_same_samples_in_every_block_length_and_from_every_state(string name)
    {
        TrackerPrepared prepared = TrackerRig.Prepared(name, 2, ("lanes", "lane1=1 lane2=rest"));
        float[] whole = Play(new TrackerRun(prepared), 2 * Bar, 2 * Bar, 1);
        foreach (int size in new[] { 1, 64, 441, 4_096 }) TrackerRig.Same(whole, Play(new TrackerRun(prepared), 2 * Bar, size, 1));
        TrackerRun run = new(prepared), other = new(prepared);
        run.Advance(50_001, CancellationToken.None);
        long[] state = run.SaveState();
        Assert.Equal(run.StateWords, state.Length);
        other.RestoreState(state);
        TrackerRig.Same(whole.AsSpan(2 * 50_001, 2 * 10_000), Play(other, 10_000, 333, 1));
        Assert.Equal("AMP5801", Assert.Throws<AmpleException>(() => other.RestoreState([99, 0, 0])).DiagnosticCode);
    }

    private static float[] Play(TrackerRun run, int frames, int size, int output)
    {
        float[] all = new float[2 * frames], part = new float[2 * size];
        float[]?[] outputs = new float[]?[TrackerRun.Outputs];
        outputs[output] = part;
        for (int at = 0; at < frames; at += size)
        {
            int count = Math.Min(size, frames - at);
            run.Render(outputs, count);
            part.AsSpan(0, 2 * count).CopyTo(all.AsSpan(2 * at));
        }

        return all;
    }
}
