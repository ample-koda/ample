using System.IO;
using System.Text.Json.Nodes;
using Ample.Docs;
using Ample.Language;
using Ample.Stairway.Performance;

namespace Ample.Stairway.Tests;

/// <summary>
/// L3, the Performance workspace (plan/native-studio-performance.md): the quantize grid, the launch model, the capture and its one change of the song,
/// and the set's JSON as the web keeps it. Pure: no audio, no project.
/// </summary>
public sealed class PerformanceModelTests
{
    private const long Bar = 88200;   // two seconds at 44.1 kHz: a bar of 4 beats at 120

    private static readonly SpecData Spec = LoadSpec();

    private static SpecData LoadSpec()
    {
        string? dir = AppContext.BaseDirectory;
        while (dir is not null && !Directory.Exists(Path.Combine(dir, "spec"))) dir = Path.GetDirectoryName(dir);
        return SpecRoot.At(dir ?? throw new DirectoryNotFoundException("spec")).LoadSpecData();
    }

    [Theory]
    [InlineData(0, 0)]
    [InlineData(-5, 0)]
    [InlineData(1, Bar)]
    [InlineData(Bar, Bar)]
    [InlineData(Bar + 1, 2 * Bar)]
    public void A_bar_launch_waits_for_the_first_bar_line_at_or_after_the_frame(long from, long expected) =>
        Assert.Equal(expected, new LaunchGrid(Bar, 4).Next(from, Quantize.Bar));

    [Fact]
    public void A_beat_launch_lands_on_the_beats_of_the_bar_also_when_a_beat_is_not_a_whole_frame()
    {
        LaunchGrid four = new(Bar, 4);
        Assert.Equal(22050, four.Next(1, Quantize.Beat));
        Assert.Equal(22050, four.Next(22050, Quantize.Beat));
        Assert.Equal(44100, four.Next(22051, Quantize.Beat));
        LaunchGrid seven = new(100, 7);   // a beat of 14.28 frames: beat n at n * 100 / 7, rounded down
        Assert.Equal(14, seven.Next(1, Quantize.Beat));
        Assert.Equal(28, seven.Next(15, Quantize.Beat));
        Assert.Equal(100, seven.Next(86, Quantize.Beat));   // beat 7 is the next bar line exactly
        Assert.Equal(100, seven.Next(100, Quantize.Bar));
    }

    private sealed class FakePlayer : IClipPlayer
    {
        public HashSet<string> NotReady { get; } = [];

        public long Passed { get; set; } = -1;   // frames up to this one can no longer be had

        public List<string> Calls { get; } = [];

        public bool IsReady(string lane, string clip) => !NotReady.Contains(clip);

        public long LengthOf(string lane, string clip) => Bar;

        public bool Start(string lane, string clip, long at)
        {
            if (at <= Passed) return false;
            Calls.Add($"start {lane} {clip} {at}");
            return true;
        }

        public bool Stop(string lane, long at)
        {
            if (at <= Passed) return false;
            Calls.Add($"stop {lane} {at}");
            return true;
        }

        public void Withdraw(string lane) => Calls.Add($"withdraw {lane}");
    }

    private static (PerformanceEngine Engine, FakePlayer Player, Func<long, long> SetHeard) Engine(params string[] lanes)
    {
        long heard = 0, horizon = 100;
        FakePlayer player = new();
        PerformanceEngine engine = new(new LaunchGrid(Bar, 4), () => horizon, () => heard, player);
        foreach (string l in lanes) engine.AddLane(l, LaneMode.Loop);
        return (engine, player, f =>
        {
            heard = f;
            horizon = f + 100;
            return f;
        }
        );
    }

    [Fact]
    public void A_launch_comes_in_on_the_next_bar_and_replaces_the_clip_of_its_lane_on_that_frame()
    {
        (PerformanceEngine e, FakePlayer p, Func<long, long> at) = Engine("drums");
        Assert.Equal(Bar, e.Launch("drums", "a"));
        Assert.Equal(ClipStatus.Queued, e.StatusOf("drums", "a"));
        Assert.Equal(Bar, e.Launch("drums", "a"));   // a double launch: still the same frame
        at(Bar);
        IReadOnlyList<LaneEvent> heard = e.Tick();
        Assert.Equal([new LaneEvent(LaneEventKind.Start, "drums", "a", Bar)], heard);
        Assert.Equal(ClipStatus.Playing, e.StatusOf("drums", "a"));
        Assert.Null(e.Launch("drums", "a"));   // launching what plays does nothing
        Assert.Equal(2 * Bar, e.Launch("drums", "b"));
        at(2 * Bar);
        Assert.Equal(
            [new LaneEvent(LaneEventKind.Stop, "drums", "a", 2 * Bar), new LaneEvent(LaneEventKind.Start, "drums", "b", 2 * Bar)],
            e.Tick());
        Assert.Equal(["start drums a 88200", "start drums b 176400"], p.Calls.Where(c => c.StartsWith("start", StringComparison.Ordinal)));
    }

    [Fact]
    public void What_was_heard_before_a_launch_still_reaches_the_capture()
    {
        // every call moves the engine on first; the events it saw then wait for the timer's Tick, else the capture would lose them
        (PerformanceEngine e, _, Func<long, long> at) = Engine("drums");
        e.Launch("drums", "a");
        at(Bar);
        Assert.Null(e.Launch("drums", "a"));   // it plays already (this call saw it come in)
        Assert.Equal([new LaneEvent(LaneEventKind.Start, "drums", "a", Bar)], e.Tick());
    }

    [Fact]
    public void A_queued_replacement_that_is_taken_back_leaves_the_clip_that_plays()
    {
        (PerformanceEngine e, FakePlayer p, Func<long, long> at) = Engine("bass");
        e.Launch("bass", "a");
        at(Bar);
        e.Tick();
        e.Launch("bass", "b");
        Assert.Null(e.Launch("bass", "a"));   // launching what plays takes the queued one back
        Assert.Contains("withdraw bass", p.Calls);
        at(3 * Bar);
        Assert.Empty(e.Tick());
        Assert.Equal(ClipStatus.Playing, e.StatusOf("bass", "a"));
        Assert.Equal(ClipStatus.Ready, e.StatusOf("bass", "b"));
    }

    [Fact]
    public void A_scene_of_three_lanes_lands_on_one_bar_line_and_moves_whole_when_one_lane_missed_it()
    {
        (PerformanceEngine e, FakePlayer p, Func<long, long> at) = Engine("drums", "bass", "keys");
        SceneEntry[] scene = [new("drums", SceneIntent.Start, "d"), new("bass", SceneIntent.Start, "b"), new("keys", SceneIntent.Start, "k")];
        Assert.Equal(Bar, e.LaunchScene(scene));
        Assert.Equal(["start drums d 88200", "start bass b 88200", "start keys k 88200"], p.Calls);
        at(Bar);
        Assert.All(e.Tick(), ev => Assert.Equal(Bar, ev.Frame));

        p.Calls.Clear();
        p.Passed = 2 * Bar;   // the next bar line can no longer be had: the whole scene goes one bar later
        SceneEntry[] stop = [new("drums", SceneIntent.Stop, null), new("bass", SceneIntent.Keep, null), new("keys", SceneIntent.Stop, null)];
        Assert.Equal(3 * Bar, e.LaunchScene(stop));
        Assert.Equal(["stop drums 264600", "stop keys 264600"], p.Calls.Where(c => !c.StartsWith("withdraw", StringComparison.Ordinal)));
    }

    [Fact]
    public void A_scene_with_a_lane_that_is_not_there_changes_nothing()
    {
        (PerformanceEngine e, FakePlayer p, _) = Engine("drums");
        Assert.Throws<ArgumentException>(() => e.LaunchScene([new("drums", SceneIntent.Start, "d"), new("gone", SceneIntent.Start, "x")]));
        Assert.Empty(p.Calls);
        Assert.False(e.Busy);
    }

    [Fact]
    public void A_clip_without_its_sound_waits_and_comes_in_on_the_first_point_after_it_is_ready()
    {
        (PerformanceEngine e, FakePlayer p, Func<long, long> at) = Engine("pads");
        p.NotReady.Add("slow");
        Assert.Null(e.Launch("pads", "slow"));
        Assert.Equal(ClipStatus.Pending, e.StatusOf("pads", "slow"));
        at(5 * Bar + 7);
        e.Tick();
        Assert.Empty(p.Calls);   // still building
        p.NotReady.Clear();
        e.Tick();
        Assert.Equal(["start pads slow 529200"], p.Calls);   // the first bar line after it was ready
    }

    [Fact]
    public void A_stop_is_quantized_and_stop_all_is_at_once()
    {
        (PerformanceEngine e, FakePlayer p, Func<long, long> at) = Engine("a", "b");
        e.LaunchScene([new("a", SceneIntent.Start, "x"), new("b", SceneIntent.Start, "y")]);
        at(Bar + 10);
        e.Tick();
        Assert.Equal(2 * Bar, e.Stop("a"));
        p.Calls.Clear();
        e.StopAll();
        Assert.Contains($"stop b {Bar + 110}", p.Calls);   // the horizon, not a bar line
        Assert.Contains($"stop a {Bar + 110}", p.Calls);
    }

    [Fact]
    public void A_restart_on_a_new_transport_launches_the_clips_that_played_again_on_one_frame()
    {
        // H4 (owner, 2026-11-26, "maybe"): a play of the song restarts the set; what was heard comes in again on the new bar 1, the rest is silent
        (PerformanceEngine e, FakePlayer p, Func<long, long> at) = Engine("drums", "bass", "keys");
        e.LaunchScene([new("drums", SceneIntent.Start, "d"), new("keys", SceneIntent.Start, "k")]);
        at(Bar);
        e.Tick();
        e.Launch("bass", "b");   // queued, not heard: it does not come back
        Assert.Equal(2 * Bar, e.Stop("keys"));   // on its way out: it does not come back either
        IReadOnlyList<(string Lane, string Clip)> playing = e.PlayingClips();
        Assert.Equal([("drums", "d")], playing);
        p.Calls.Clear();
        e.Restart(10 * Bar, playing);
        Assert.Contains("start drums d 882000", p.Calls);
        Assert.Contains("stop bass 882000", p.Calls);
        Assert.Contains("stop keys 882000", p.Calls);
        Assert.Equal(ClipStatus.Queued, e.StatusOf("drums", "d"));
        Assert.Equal(ClipStatus.Ready, e.StatusOf("bass", "b"));
        Assert.Empty(e.Tick());   // nothing of before is reported: the capture was finished first
        at(10 * Bar);
        Assert.Equal([new LaneEvent(LaneEventKind.Start, "drums", "d", 10 * Bar)], e.Tick());
    }

    [Fact]
    public void The_capture_keeps_what_was_heard_and_a_start_ends_the_lane_s_clip_before()
    {
        RunRecorder r = new();
        r.Start(8);
        Assert.True(r.Confirm(LaneEventKind.Start, "drums-a", "drums", 8));
        Assert.True(r.Confirm(LaneEventKind.Start, "bass", "bass", 12));
        Assert.True(r.Confirm(LaneEventKind.Start, "drums-b", "drums", 16));
        Assert.False(r.Confirm(LaneEventKind.Stop, "drums-a", "drums", 18));   // it does not play any more
        IReadOnlyList<CapturedRun> runs = r.Finish(24);
        Assert.Equal(
            [new CapturedRun("drums-a", "drums", 0, 8), new CapturedRun("bass", "bass", 4, 16), new CapturedRun("drums-b", "drums", 8, 16)],
            runs);
        Assert.False(r.Recording);
    }

    [Fact]
    public void Captured_runs_become_parts_on_the_nearest_bars_merged_per_block()
    {
        CapturedRun[] runs =
        [
            new("a", "l1", 0, 8), new("a", "l2", 6, 12),   // bars 1-2 and 3 after snapping: next to each other, not overlapping
            new("a", "l3", 16, 28), new("a", "l4", 20, 24),   // bars 5-7 and 6: overlapping, merged
            new("b", "l5", 3, 4.5),   // a beat launch inside a bar: moved to bar 2, one bar long
        ];
        (IReadOnlyDictionary<string, IReadOnlyList<Part>> parts, IReadOnlyList<CapturedRun> moved) = RunRecorder.PartsOf(runs, 4);
        Assert.Equal([new Part(1, 2, string.Empty), new Part(3, 1, string.Empty), new Part(5, 3, string.Empty)], parts["a"]);
        Assert.Equal([new Part(2, 1, string.Empty)], parts["b"]);
        Assert.Equal(2, moved.Count);   // 6 beats and 3 beats are not on a bar line
    }

    private static string Song() =>
        "composition \"t\" { ample 1 tempo 120 master-seed 1 }\n\n"
        + "midi-clip a at 1 for 4 {\n  notes 1:0:1:60:96\n}\n\n"
        + "midi-clip b at 9 for 2 {\n  notes 1:0:1:64:96\n}\n\n"
        + "midi-clip c at 3 for 2 {\n  notes 1:0:1:67:96\n}\n\n"
        + "midi-clip feed at 1 for 4 {\n  notes 1:0:1:48:96\n}\n\n"
        + "synth lead at 1 for 4 {\n  from feed.notes -> notes\n}\n";

    [Fact]
    public void The_capture_is_a_new_song_with_the_runs_of_the_played_blocks_and_the_others_emptied()
    {
        // owner, 2026-11-26: "empty them, I think; the idea is that you record your performance (into a 'new song')"
        string text = Song();
        string before = new(text);
        AmpleDocument doc = Parser.Parse(text, Spec, new ParseOptions { RequireProjectLine = false });
        Dictionary<string, IReadOnlyList<Part>> parts = new(StringComparer.Ordinal)
        {
            ["a"] = [new Part(1, 2, string.Empty), new Part(5, 1, string.Empty)],
            ["chain:b"] = [new Part(3, 2, string.Empty)],
            ["lead"] = [new Part(2, 3, string.Empty)],
        };
        (string? next, IReadOnlyList<string> emptied, string? error) = CaptureEdit.NewSong(doc, text, parts);
        Assert.Null(error);
        string[] lines = next!.Split('\n');
        Assert.Contains("midi-clip a at 1 for 2, 5 for 1 {", lines);   // the played blocks get their runs
        Assert.Contains("midi-clip b at 3 for 2 {", lines);
        Assert.Contains("synth lead at 2 for 3 {", lines);
        Assert.Contains("midi-clip c at 3 for 2 disabled {", lines);   // not played: silent, the block stays
        Assert.Contains("midi-clip feed at 1 for 4 {", lines);   // it feeds a played block: it keeps its parts
        Assert.Equal(["c"], emptied);
        Assert.Equal(before, text);   // the song it comes from is not changed
        AmpleDocument made = Parser.Parse(next, Spec, new ParseOptions { RequireProjectLine = false });
        Assert.DoesNotContain(made.Diagnostics, d => d.Severity == Severity.Error);
    }

    [Fact]
    public void The_new_song_gets_the_first_free_name_next_to_the_one_it_comes_from()
    {
        HashSet<string> taken = new(StringComparer.Ordinal) { "songs/live-performance-1.amplet", "songs/live-performance-2.amplet" };
        Assert.Equal("songs/live-performance-3.amplet", CaptureEdit.FreeName("songs/live.amplet", taken.Contains));
        Assert.Equal("song-performance-1.amplet", CaptureEdit.FreeName("song.amplet", _ => false));
        Assert.Equal("a/b-performance-1.amplet", CaptureEdit.FreeName("a\\b.amplet", _ => false));
    }

    [Fact]
    public void A_capture_with_a_part_past_bar_256_changes_nothing()
    {
        string text = Song();
        AmpleDocument doc = Parser.Parse(text, Spec, new ParseOptions { RequireProjectLine = false });
        Dictionary<string, IReadOnlyList<Part>> parts = new(StringComparer.Ordinal)
        {
            ["a"] = [new Part(1, 2, string.Empty)],
            ["b"] = [new Part(255, 4, string.Empty)],
        };
        (string? next, _, string? error) = CaptureEdit.NewSong(doc, text, parts);
        Assert.Null(next);
        Assert.NotNull(error);
    }

    [Fact]
    public void The_set_reads_and_writes_the_web_s_shape_and_keeps_the_lane_mix()
    {
        JsonNode web = JsonNode.Parse("""
            {"version":1,"lanes":[
              {"name":"Drums","mode":"loop","mix":{"gain":-3},"clips":[{"id":"beat","label":"Beat"},{"id":"beat","label":"twice"}]},
              {"name":"drums","clips":[]},
              {"name":"Hits","mode":"oneshot","clips":[{"id":"chain:crash","label":"Crash"}]}],
             "scenes":[{"id":"scene-4","name":"Drop","lanes":[{"lane":"Drums","intent":"start","clip":"beat"},
               {"lane":"Hits","intent":"start","clip":"nope"},{"lane":"Gone","intent":"stop"}]}]}
            """)!;
        PerformanceLayout set = PerformanceLayout.Parse(web, JsonNode.Parse("""{"Drums":"A","Hits":"x"}"""));
        Assert.Equal(["Drums", "Hits"], set.Lanes.Select(l => l.Name));   // "drums" is the same name in another case
        Assert.Single(set.Lanes[0].Clips);   // the same block twice on one lane
        Assert.Equal(LaneMode.OneShot, set.Lanes[1].Mode);
        Assert.Equal("crash", set.Lanes[1].Clips[0].Block);
        Assert.Equal("scene-4", set.Scenes[0].Id);
        Assert.Equal([new SceneEntry("Drums", SceneIntent.Start, "beat")], set.Scenes[0].Entries);   // a clip or lane that is not there is left out
        Assert.Equal('A', set.Decks["Drums"]);
        Assert.False(set.Decks.ContainsKey("Hits"));
        JsonObject back = set.ToJson();
        Assert.Equal(-3, back["lanes"]![0]!["mix"]!["gain"]!.GetValue<int>());
        Assert.Equal("oneshot", back["lanes"]![1]!["mode"]!.GetValue<string>());
        PerformanceLayout again = PerformanceLayout.Parse(back, set.DecksJson());
        Assert.Equal(set.ToJson().ToJsonString(), again.ToJson().ToJsonString());
    }

    [Fact]
    public void The_set_keeps_its_limits()
    {
        PerformanceLayout set = PerformanceLayout.Empty;
        for (int i = 0; i < PerformanceLayout.MaxLanes; i++) set = set.AddLane("lane " + i).Layout!;
        Assert.Null(set.AddLane("one more").Layout);
        Assert.Null(set.AddLane("  ").Layout);
        Assert.Null(set.AddLane(new string('x', PerformanceLayout.MaxName + 1)).Layout);
        Assert.Equal("a b", PerformanceLayout.Clean("  a \t b "));
    }
}
