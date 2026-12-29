using System.Diagnostics;
using Ample.Audio.Streaming;
using Ample.Audio.Tracker;
using Ample.Engine.Engine;
using Ample.Language;
using Ample.Testing;
using Ample.Tracker;
using P = Ample.Core.Tests.PulseSegmentPlannerTests;

namespace Ample.Core.Tests;

[CollectionDefinition("Tracker plugins (process-wide host)", DisableParallelization = true)]
public sealed class TrackerPluginsRunAlone;

/// <summary>
/// A tracker whose plugins play live (TEST-MATRIX-product.md section 9): close to the take and said so, one running plugin whatever is made with it, and nothing of it under an
/// exact key.
/// </summary>
[Collection("Tracker plugins (process-wide host)")]
public sealed class TrackerLivePluginTests : IDisposable
{
    private const int Rate = 44_100, Row = TrackerSongs.Row, Bar = TrackerSongs.Bar;
    private const string Lanes = "  lanes lane1=1 lane2=2\n";
    private readonly FakeTrackerPlugins fake = new();

    public void Dispose() => fake.Dispose();

    private static IStreamingInstrument? Make(TrackerRig rig, string song, TrackerTileTable? table, string output = "audio")
    {
        AmpleDocument doc = TrackerRig.Parse(song);
        BlockNode node = doc.Blocks.Single(b => b.Name == "t");
        StreamTiming timing = new(1, Bar, Rate, Rate, 4, AmpleVersions.Of(doc), doc.Project!.FloatTakes, doc.Project.FloatAll) { TempoMilli = 125_000 };
        return StreamingInstruments.Create(
            node, EngineRig.Spec.Templates[node.Type], null, timing, 1, BuildEngine.RenderSeed(doc, node), rig.Root, output: output, trackers: table);
    }

    private static TrackerStream Twin(TrackerRig rig, string song, TrackerTileTable table, string output = "audio") => Assert.IsType<TrackerStream>(Make(rig, song, table, output));

    private static float[] Play(TrackerStream twin, int frames, int piece = 441)
    {
        float[] got = new float[2 * frames];
        for (int at = 0; at < frames;)
        {
            int n = Math.Min(piece, frames - at);
            twin.RenderFloat(got.AsSpan(2 * at, 2 * n), n, 2);
            at += n;
        }

        return got;
    }

    private static int Notes(FakeTrackerPlugins.Rack rack, TrackerPluginEventKind kind, int note) => rack.Sent.Count(e => e.Kind == kind && e.A == note);

    // the module of the project with one line changed, as an editor writes it
    private static void Edit(TrackerRig rig, string line, string by)
    {
        string path = Path.Combine(rig.Root, "trackers", "plug.ampletracker"), text = File.ReadAllText(path).ReplaceLineEndings("\n");
        Assert.Contains(line, text, StringComparison.Ordinal);
        File.WriteAllText(path, text.Replace(line, by, StringComparison.Ordinal));
    }

    private static TrackerEditOutcome Hand(TrackerRig rig, string song, TrackerLiveRacks racks, TrackerStream playing)
    {
        TrackerStream after = Twin(rig, song, new TrackerTileTable { Racks = racks, Drafts = true });
        return TrackerLiveEdit.Take(playing, after, CancellationToken.None).Outcome;
    }

    [Theory]
    [InlineData(0)]
    [InlineData(700)]
    [Trait("Tracker", "G-09")]
    public async Task From_the_start_the_plugin_plays_live_as_in_the_take_and_the_twin_says_that_it_is_close(int latency)
    {
        fake.Latency = latency;
        using TrackerRig rig = await TrackerRig.CreateAsync("plug");
        string song = TrackerRig.Song("plug");
        float[] want = await rig.SoundAsync(song);
        using TrackerLiveRacks racks = new();
        TrackerStream twin = Twin(rig, song, new TrackerTileTable { Racks = racks });
        Assert.True(twin.Approximate);
        Assert.True(TrackerLive.IsApproximate(twin));
        Assert.Contains("approximate", TrackerLive.ApproximateNote, StringComparison.Ordinal);
        TrackerRig.Same(want, Play(twin, want.Length / 2), 1e-6f);
        FakeTrackerPlugins.Rack rack = Assert.Single(fake.Live);
        Assert.Equal((1, 1), (Notes(rack, TrackerPluginEventKind.NoteOn, 60), Notes(rack, TrackerPluginEventKind.NoteOff, 60)));
        Assert.Equal(0, rack.Together);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    [InlineData(null)]
    [Trait("Tracker", "G-09")]
    public async Task What_the_plugin_says_it_is_reaches_the_core_in_the_take_and_live(bool? instrument)
    {
        // another profile, where a plugin that is an instrument is not as loud as one that is an effect
        fake.Instrument = instrument;
        using TrackerRig rig = await TrackerRig.CreateAsync("plug");
        Edit(rig, "format it\n", "format it\nprofile impulse-tracker-2.14\n");
        string song = TrackerRig.Song("plug");
        float[] want = await rig.SoundAsync(song);
        using TrackerLiveRacks racks = new();
        TrackerRig.Same(want, Play(Twin(rig, song, new TrackerTileTable { Racks = racks }), want.Length / 2), 1e-6f);

        // an effect gives its level as it is; one that says nothing is an instrument here, because the module plays it
        fake.Instrument = true;
        using TrackerRig other = await TrackerRig.CreateAsync("plug");
        Edit(other, "format it\n", "format it\nprofile impulse-tracker-2.14\n");
        float[] loud = await other.SoundAsync(song);
        ReadOnlySpan<float> held = want.AsSpan(2 * (Row + 1_000), 2 * 1_000), full = loud.AsSpan(2 * (Row + 1_000), 2 * 1_000);
        Assert.Equal(instrument != false, held.SequenceEqual(full));
    }

    [Theory]
    [InlineData(2)]
    [InlineData(3)]
    [InlineData(9)]
    [Trait("Tracker", "G-10")]
    public async Task A_jump_gives_the_plugin_the_values_that_the_rows_before_it_set(int row)
    {
        using TrackerRig rig = await TrackerRig.CreateAsync("plug");
        string song = TrackerRig.Song("plug");
        using TrackerLiveRacks racks = new();
        TrackerStream there = Twin(rig, song, new TrackerTileTable { Racks = racks });
        Assert.True(there.StartNear(row * Row));
        Play(there, 1_000);
        FakeTrackerPlugins.Rack rack = Assert.Single(fake.Live);

        // the macro of row 2 moves the parameter: at that row itself, or before the first block of a later one; never twice
        if (rack.Sent.Count(e => e.Kind == TrackerPluginEventKind.Parameter) != 1) Assert.Fail($"{rack.Sent.Count} events, {rack.Resets} resets: {string.Join("; ", rack.Sent)}");
        TrackerPluginEvent moved = Assert.Single(rack.Sent, e => e.Kind == TrackerPluginEventKind.Parameter);
        Assert.Equal((0, 0, 64 / 127f), (moved.Frame, moved.A, moved.Value));

        // before that row nothing was moved: the plugin begins again as it was started
        int resets = rack.Resets, sent = rack.Sent.Count;
        TrackerStream back = Twin(rig, song, new TrackerTileTable { Racks = racks });
        Assert.True(back.StartNear(Row));
        Play(back, 1_000);
        Assert.True(rack.Resets > resets);
        Assert.NotEqual(TrackerPluginEventKind.Parameter, rack.Sent[sent].Kind);
        Assert.Contains(rack.Sent.Skip(sent).TakeWhile(e => e.Kind != TrackerPluginEventKind.Parameter), e => e.Kind == TrackerPluginEventKind.NoteOn);
        Assert.Single(fake.Live);
    }

    [Fact]
    [Trait("Tracker", "G-10")]
    public async Task A_jump_keeps_the_plugin_and_starts_it_at_the_row_there_without_what_sounded_before()
    {
        using TrackerRig rig = await TrackerRig.CreateAsync("plug");
        string song = TrackerRig.Song("plug");
        float[] want = await rig.SoundAsync(song);
        using TrackerLiveRacks racks = new();
        TrackerStream first = Twin(rig, song, new TrackerTileTable { Racks = racks });
        Play(first, Row + 2_000);
        FakeTrackerPlugins.Rack rack = Assert.Single(fake.Live);

        // a jump makes a new tree with the plugins of the play: the note of row 1 is held over row 2 in the take, and is missing now
        const int place = (2 * Row) + 100;
        TrackerStream there = Twin(rig, song, new TrackerTileTable { Racks = racks });
        int resets = rack.Resets;
        Assert.True(there.StartNear(place));
        Assert.Equal(place, there.Position);
        float[] missing = Play(there, 2_000);
        Assert.False(TrackerRig.Silent(want.AsSpan(2 * place, 2 * 2_000)));
        Assert.True(TrackerRig.Peak(missing) < TrackerRig.Peak(want.AsSpan(2 * place, 2 * 2_000)) / 2);
        Assert.True(rack.Resets > resets);

        // at the row of the note itself it is struck there
        TrackerStream row = Twin(rig, song, new TrackerTileTable { Racks = racks });
        Assert.True(row.StartNear(Row));
        Assert.True(TrackerRig.Peak(Play(row, 2_000)) > 0.01f);
        Assert.Equal(2, Notes(rack, TrackerPluginEventKind.NoteOn, 60));
        Assert.Single(fake.Live);
        Assert.Equal((0, 0), (rack.Together, rack.Released));
    }

    [Fact]
    [Trait("Tracker", "G-11")]
    public async Task An_edit_while_it_plays_keeps_the_plugin_and_the_note_it_holds()
    {
        using TrackerRig rig = await TrackerRig.CreateAsync("plug");
        string song = TrackerRig.Song("plug");
        using TrackerLiveRacks racks = new();
        TrackerStream twin = Twin(rig, song, new TrackerTileTable { Racks = racks });
        Play(twin, Row + 500);
        FakeTrackerPlugins.Rack rack = Assert.Single(fake.Live);
        int resets = rack.Resets;
        Edit(rig, "   3  2 ===\n", "   3  2 ===\n   8  2 E-5 02 v64\n");
        Assert.Equal(TrackerEditOutcome.Taken, Hand(rig, song, racks, twin));
        float[] rest = Play(twin, Bar - Row - 500);

        // the held note was not struck again and not cut: it ends at its own row; the new note comes at its row
        Assert.Equal((1, 1), (Notes(rack, TrackerPluginEventKind.NoteOn, 60), Notes(rack, TrackerPluginEventKind.NoteOff, 60)));
        Assert.Equal(1, Notes(rack, TrackerPluginEventKind.NoteOn, 64));
        Assert.True(TrackerRig.Peak(rest.AsSpan(2 * ((8 * Row) - Row - 500 + 1_000), 2 * 1_000)) > 0.01f);
        Assert.Equal(resets, rack.Resets);
        Assert.Single(fake.Live);
        Assert.Equal((0, 0), (rack.Together, rack.Released));
    }

    [Fact]
    [Trait("Tracker", "G-11")]
    public async Task A_held_note_that_an_edit_takes_away_ends_at_the_hand_over()
    {
        using TrackerRig rig = await TrackerRig.CreateAsync("plug");
        string song = TrackerRig.Song("plug");
        using TrackerLiveRacks racks = new();
        TrackerStream twin = Twin(rig, song, new TrackerTileTable { Racks = racks });
        Play(twin, Row + 500);
        FakeTrackerPlugins.Rack rack = Assert.Single(fake.Live);
        Edit(rig, "   1  2 C-5 02 v64\n", string.Empty);
        Edit(rig, "   3  2 ===\n", string.Empty);
        Assert.Equal(TrackerEditOutcome.Taken, Hand(rig, song, racks, twin));
        Play(twin, Row);
        Assert.Equal(1, Notes(rack, TrackerPluginEventKind.NoteOff, 60));
        Assert.True(TrackerRig.Peak(Play(twin, Row)) < 0.001f);
        Assert.Single(fake.Live);
    }

    [Fact]
    [Trait("Tracker", "G-12")]
    public async Task Two_lanes_that_are_read_at_the_same_time_have_one_plugin_that_is_never_called_twice_at_once()
    {
        using TrackerRig rig = await TrackerRig.CreateAsync("plug");
        string song = TrackerRig.Song("plug", Lanes);
        using TrackerLiveRacks racks = new();
        TrackerTileTable table = new() { Racks = racks };
        TrackerStream[] lanes = [Twin(rig, song, table, "lane1"), Twin(rig, song, table, "lane2")];
        using Barrier together = new(lanes.Length);
        float[][] got = new float[lanes.Length][];
        Thread[] readers = [.. lanes.Select((lane, i) => new Thread(() =>
        {
            together.SignalAndWait();
            got[i] = Play(lane, 2 * Row);
        }))];
        foreach (Thread t in readers) t.Start();
        foreach (Thread t in readers) t.Join();
        Assert.Equal(1, table.Players);
        Assert.Equal(1, racks.Count);
        FakeTrackerPlugins.Rack rack = Assert.Single(fake.Live);
        Assert.Equal((1, 0), (Notes(rack, TrackerPluginEventKind.NoteOn, 60), rack.Together));
        Assert.Contains(got, sound => TrackerRig.Peak(sound) > 0.01f);

        // an edit goes to both lanes at once and asks for no other plugin
        Edit(rig, "   3  2 ===\n", "   4  2 ===\n");
        TrackerStream after = Twin(rig, song, new TrackerTileTable { Racks = racks, Drafts = true }, "lane1");
        Assert.Equal(TrackerEditOutcome.Taken, TrackerLiveEdit.Take(lanes[0], after, CancellationToken.None).Outcome);
        Assert.Single(fake.Live);
    }

    [Fact]
    [Trait("Tracker", "G-13")]
    public async Task A_plugin_that_is_missing_or_not_approved_is_not_started_and_the_block_says_why_it_plays_its_take()
    {
        using TrackerRig rig = await TrackerRig.CreateAsync("plug");
        string song = TrackerRig.Song("plug");
        BlockNode block = TrackerRig.Parse(song).Blocks.Single(b => b.Name == "t");
        fake.Missing = ["Slot 1 wants the plugin \"Test tone\"; Approve it in the Studio."];
        using (TrackerLiveRacks racks = new())
        {
            Assert.Null(Make(rig, song, new TrackerTileTable { Racks = racks }));
            Assert.Equal(0, racks.Count);
            Assert.Contains("Approve it", TrackerLive.WhyNotLive(block, rig.Root), StringComparison.Ordinal);
        }

        fake.Missing = [];
        Assert.Null(TrackerLive.WhyNotLive(block, rig.Root));
        using TrackerLiveRacks closed = new() { Allows = static _ => false };   // approximations are off for the block
        Assert.Null(Make(rig, song, new TrackerTileTable { Racks = closed }));
        Assert.Null(Make(rig, song, new TrackerTileTable()));   // a pad, the playback host
        Assert.Null(Make(rig, song, null));
        Assert.Empty(fake.Live);
        Assert.NotNull(TrackerLive.TakeReason(block, rig.Root));
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    [Trait("Tracker", "G-13")]
    public async Task A_plugin_that_does_not_start_or_stops_is_told_once_and_the_next_tree_plays_the_take(bool starts)
    {
        fake.Refuses = !starts;
        fake.DiesAt = 5;
        using TrackerRig rig = await TrackerRig.CreateAsync("plug");
        string song = TrackerRig.Song("plug");
        using TrackerLiveRacks racks = new();
        List<(string Block, string Why)> told = [];
        racks.Stopped += (block, why) =>
        {
            lock (told) told.Add((block, why));
        };
        TrackerStream twin = Twin(rig, song, new TrackerTileTable { Racks = racks });
        float[] sound = Play(twin, Bar);   // it goes on: the samples of the module are still heard
        Assert.False(TrackerRig.Silent(sound));
        Assert.True(SpinWait.SpinUntil(() => racks.WhyTake("t") is not null, 10_000));
        lock (told) Assert.Equal("t", Assert.Single(told).Block);
        Assert.Contains("Slot 1", racks.WhyTake("t"), StringComparison.Ordinal);
        Assert.Null(Make(rig, song, new TrackerTileTable { Racks = racks }));
        Assert.Equal(starts ? 1 : 0, fake.Live.Count);

        // the next play tries again
        fake.Refuses = false;
        using TrackerLiveRacks next = new();
        Assert.NotNull(Make(rig, song, new TrackerTileTable { Racks = next }));
    }

    [Fact]
    [Trait("Tracker", "G-14")]
    public async Task Exact_ranges_and_keys_are_refused_and_a_quick_start_is_counted_as_close()
    {
        using TrackerRig rig = await TrackerRig.CreateAsync("plug");
        AmpleDocument doc = TrackerRig.Parse(TrackerRig.Song("plug", "  takes 16\n").Replace("ample 4 ", "ample 4  takes 16 ", StringComparison.Ordinal));
        using TrackerLiveRacks racks = new();
        SegmentStore store = new(1L << 30, Bar, maxSegmentBars: 1);
        SegmentPlanner planner = new(EngineRig.Spec, doc, new Dictionary<string, byte[]>(StringComparer.Ordinal), 1, P.FromStart, PlannerStart.Checkpoint, new Checkpoints(), store,
            new StateLedger())
        {
            ProjectRoot = rig.Root,
            LivePlugins = (new HashSet<string>(["t"], StringComparer.Ordinal), racks),
        };
        foreach (string block in new[] { "t", "m" })
        {
            Assert.Throws<NotSupportedException>(() => planner.Range(block, 0, Bar));
            Assert.True(fake.Live.Count == 0, $"a range of {block} started a plugin");
            Assert.Throws<NotSupportedException>(() => planner.SegKey(block, 0, Bar, null));
        }

        Assert.Empty(fake.Live);
        ApproximateResult near = planner.ApproxRange("m", 0, Bar, 0, 1, null, CancellationToken.None);
        Assert.True(near.ApproximateStarts > 0);
        Assert.Contains(near.Frames[0], v => v != 0);
        Assert.Single(fake.Live);
        Assert.Equal(0, store.Stats().FramesPublished);
        Assert.Throws<NotSupportedException>(() => planner.Range("t", 0, Bar));   // what was played did not make it exact
    }

    [Fact]
    [Trait("Tracker", "G-14")]
    public async Task A_player_with_plugins_gives_no_state_and_build_and_exact_pulse_keep_the_take()
    {
        using TrackerRig rig = await TrackerRig.CreateAsync("plug");
        string song = TrackerRig.Song("plug");
        using TrackerLiveRacks racks = new();
        TrackerStream twin = Twin(rig, song, new TrackerTileTable(keepStates: true) { Racks = racks });
        Play(twin, 2 * Row);
        Assert.Throws<NotSupportedException>(() => twin.SaveState());

        BuildReport built = await rig.BuildAsync(song);
        BuildReport again = await rig.BuildAsync(song);
        Assert.Equal("cached", again.Blocks.Single(b => b.Block == "t").Status);
        Assert.Equal(built.Blocks.Single(b => b.Block == "t").TakeId, again.Blocks.Single(b => b.Block == "t").TakeId);
        int live = fake.Live.Count;
        using TrackerLiveRacks mine = new();
        using PulseSession session = await PulseSession.OpenAsync(
            rig.Rig.Engine, rig.Rig.Bank, EngineRig.Spec, TrackerRig.Parse(song), rig.Root, PulseOptions.Default with { Mode = PulseMode.Exact, Keep = false }, null, null,
            CancellationToken.None, mine);
        await PullAsync(session, Row);
        Assert.Equal(0, mine.Count);
        Assert.Equal(live, fake.Live.Count);
    }

    [Fact]
    [Trait("Tracker", "G-15")]
    public async Task The_end_of_the_play_stops_the_plugin_once_and_another_setting_stops_the_one_before_it()
    {
        using TrackerRig rig = await TrackerRig.CreateAsync("plug");
        string song = TrackerRig.Song("plug"), mixed = TrackerRig.Song("plug", "  plugin 1 {\n    mix 50 %\n  }\n");
        TrackerLiveRacks racks = new();
        TrackerStream twin = Twin(rig, song, new TrackerTileTable { Racks = racks });
        Play(twin, Row);
        FakeTrackerPlugins.Rack old = Assert.Single(fake.Live);

        // the plugin has other settings: the player cannot go on with it, so the tree is made again, and the plugin before it stops when the new one is heard
        TrackerStream draft = Twin(rig, mixed, new TrackerTileTable { Racks = racks, Drafts = true });
        Assert.Equal(TrackerEditOutcome.Other, TrackerLiveEdit.Take(twin, draft, CancellationToken.None).Outcome);
        Assert.Single(fake.Live);
        TrackerStream next = Twin(rig, mixed, new TrackerTileTable { Racks = racks });
        Assert.Equal(0, old.Released);
        Play(next, Row);
        Assert.Equal(2, fake.Live.Count);
        Assert.Equal((1, 0), (old.Released, fake.Live[1].Released));

        racks.Dispose();
        racks.Dispose();
        SpinWait.SpinUntil(() => fake.Live.All(r => r.Released > 0), TimeSpan.FromSeconds(20));   // they end in the background
        Assert.All(fake.Live, r => Assert.Equal(1, r.Released));
        Play(next, Row);   // a buffer that was on its way: it does not throw
        Assert.Null(Make(rig, mixed, new TrackerTileTable { Racks = racks }));
        Assert.Equal(2, fake.Live.Count);
    }

    [Fact]
    public async Task Stop_does_not_wait_for_a_plugin_that_does_not_end()
    {
        using TrackerRig rig = await TrackerRig.CreateAsync("plug");
        string song = TrackerRig.Song("plug");
        TrackerLiveRacks racks = new();
        using ManualResetEventSlim ends = new(false);
        fake.Ends = ends;
        TrackerStream twin = Twin(rig, song, new TrackerTileTable { Racks = racks });
        Play(twin, Row);

        Task stopped = Task.Run(racks.Dispose);
        bool waited = await Task.WhenAny(stopped, Task.Delay(TimeSpan.FromSeconds(10))) != stopped;
        Assert.Equal(0, Assert.Single(fake.Live).Released);
        ends.Set();
        await stopped;
        Assert.False(waited, "Stop waited for the plugin");
        Assert.True(SpinWait.SpinUntil(() => fake.Live[0].Released == 1, TimeSpan.FromSeconds(20)), "the plugin stayed open");
    }

    [Theory]
    [InlineData(PulseMode.Dynamic)]
    [InlineData(PulseMode.Quick)]
    [Trait("Tracker", "G-16")]
    public async Task Dynamic_and_quick_play_the_plugin_live_say_so_and_keep_nothing(PulseMode mode)
    {
        using TrackerRig rig = await TrackerRig.CreateAsync("plug");
        string song = TrackerRig.Song("plug");
        using TrackerLiveRacks racks = new();
        List<string> said = [];
        void Say(string line)
        {
            lock (said) said.Add(line);
        }

        using (PulseSession session = await PulseSession.OpenAsync(
            rig.Rig.Engine, rig.Rig.Bank, EngineRig.Spec, TrackerRig.Parse(song), rig.Root, PulseOptions.Default with { Mode = mode, Keep = true }, null, Say,
            CancellationToken.None, racks))
        {
            Assert.True(await PullAsync(session, 2 * Row) > 300);
        }

        lock (said) Assert.Contains(said, l => l.Contains("t: approximate", StringComparison.Ordinal));
        Assert.Single(fake.Live);
        Assert.Equal(0, fake.Live[0].Released);   // the session does not own it: the next one after an edit goes on with it
        string kept = Path.Combine(rig.Root, ".ample", "pulse-float");
        Assert.True(!Directory.Exists(kept) || !Directory.EnumerateFiles(kept, "*.amfs", SearchOption.AllDirectories).Any(), "a segment was kept");
    }

    private static async Task<int> PullAsync(PulseSession session, int frames)
    {
        short[] left = new short[2048], right = new short[2048];
        long got = 0;
        int peak = 0;
        for (Stopwatch watch = Stopwatch.StartNew(); got < frames && watch.Elapsed < TimeSpan.FromSeconds(60);)
        {
            int n = session.Input.Pull(left, right);
            if (n == 0) await Task.Delay(5);
            for (int i = 0; i < n; i++) peak = Math.Max(peak, Math.Abs((int)left[i]));
            got += n;
        }

        Assert.True(got >= frames, $"{got} frames");
        return peak;
    }
}
