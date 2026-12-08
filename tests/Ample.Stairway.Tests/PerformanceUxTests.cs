using System.IO;
using System.Text.Json.Nodes;
using Ample.Stairway.Performance;

namespace Ample.Stairway.Tests;

/// <summary>PF1 to PF7: the pure parts of the Perform screen: roles, quick start, the look of the pads, the pad state, the clock, the ribbon, the keys, moving pads and the pad pictures.</summary>
public sealed class PerformanceUxTests
{
    [Theory]
    [InlineData("kick-loop", "sequencer", null, null, PerformanceRole.Drums)]
    [InlineData("bass-sub", "synth", null, null, PerformanceRole.Bass)]
    [InlineData("acid-303", "synth", null, null, PerformanceRole.Bass)]
    [InlineData("lead-hook", "synth", null, null, PerformanceRole.Lead)]
    [InlineData("pad-warm", "synth", null, null, PerformanceRole.Pads)]
    [InlineData("riser", "synth", null, null, PerformanceRole.Fx)]
    [InlineData("x", "synth", 40, 52, PerformanceRole.Bass)]        // notes low down: bass
    [InlineData("x", "piano", 74, 90, PerformanceRole.Lead)]        // notes above C5: lead
    [InlineData("x", "piano", 40, 90, PerformanceRole.Pads)]        // a wide spread: a bed
    [InlineData("anything", "drums", null, null, PerformanceRole.Drums)]
    public void A_role_is_guessed_from_the_name_the_type_and_the_notes(string name, string type, int? low, int? high, PerformanceRole expected) =>
        Assert.Equal(expected, PerformanceRoles.Guess(name, type, low, high));

    [Theory]
    [InlineData("reverb")]
    [InlineData("master")]
    [InlineData("mixer")]
    [InlineData("midi-clip")]
    public void An_effect_a_mixer_and_a_note_clip_are_no_pads(string type) => Assert.Null(PerformanceRoles.Guess("anything", type));

    [Fact]
    public void Quick_start_makes_lanes_decks_scenes_and_a_look_and_shuffle_picks_other_blocks()
    {
        List<QuickBlock> blocks = [];
        for (int i = 1; i <= 6; i++) blocks.Add(new QuickBlock("kick-" + i, "sequencer", i == 1 ? [(1, 8)] : [(i * 8, 8)]));
        blocks.Add(new QuickBlock("bass-sub", "synth", [(1, 16)]));
        blocks.Add(new QuickBlock("lead-hook", "synth", [(9, 8)]));
        blocks.Add(new QuickBlock("master", "master", []));
        QuickPlan plan = QuickStart.Make(blocks);

        Assert.Equal(["Drums", "Bass", "Lead"], plan.Layout.Lanes.Select(l => l.Name));
        Assert.Equal(QuickStart.PerRole, plan.Layout.Lane("Drums")!.Clips.Count);
        Assert.Equal('A', plan.Layout.Decks["Drums"]);
        Assert.Equal('B', plan.Layout.Decks["Lead"]);
        Assert.Equal("Kick 1", plan.Layout.Lane("Drums")!.Clips[0].Label);
        Assert.Equal("#FF4FB8", plan.Style.Lanes["Drums"]);
        Assert.Equal("drum", plan.Style.Of("Drums", "kick-1").Icon);
        Assert.NotEmpty(plan.Layout.Scenes);
        Assert.Equal("Intro", plan.Layout.Scenes[0].Name);
        Assert.Contains(plan.Layout.Scenes[0].Entries, e => e.Lane == "Drums" && e.Intent == SceneIntent.Start && e.Clip == "kick-1");
        Assert.DoesNotContain(plan.Layout.Lanes, l => l.Name == "FX");   // a role without blocks makes no lane

        QuickPlan other = QuickStart.Make(blocks, 1);
        Assert.NotEqual(plan.Layout.Lane("Drums")!.Clips.Select(c => c.Id), other.Layout.Lane("Drums")!.Clips.Select(c => c.Id));
    }

    [Fact]
    public void Sections_join_neighbours_that_play_the_same_and_there_are_at_most_eight()
    {
        List<QuickBlock> blocks = [new("a", "drums", [(1, 4), (5, 4)]), new("b", "bass", [(5, 4)])];
        IReadOnlyList<QuickSection> sections = QuickStart.Sections(blocks, new Dictionary<PerformanceRole, IReadOnlyList<string>> { [PerformanceRole.Drums] = ["a"], [PerformanceRole.Bass] = ["b"] });
        Assert.Equal([(1, 4), (5, 8)], sections.Select(s => (s.FirstBar, s.LastBar)));   // bars 1-4 and 5-8: the two parts of a are one stretch only where b is the same

        List<QuickBlock> many = [.. Enumerable.Range(0, 20).Select(i => new QuickBlock("k" + i, "drums", [(i * 2 + 1, 2)]))];
        IReadOnlyList<QuickSection> capped = QuickStart.Sections(many, new Dictionary<PerformanceRole, IReadOnlyList<string>> { [PerformanceRole.Drums] = [.. many.Select(b => b.Name)] });
        Assert.True(capped.Count <= QuickStart.MaxSections);
        Assert.Equal("Intro", capped[0].Name);
    }

    [Fact]
    public void The_look_of_a_pad_keeps_only_valid_values_follows_moves_and_is_pruned()
    {
        PerformanceStyle style = PerformanceStyle.Empty.WithPad("Drums", "k", new PadStyle("#ff4fb8", "star", "images/a.png", "  Big   one "));
        PadStyle pad = style.Of("Drums", "k");
        Assert.Equal(("#FF4FB8", "star", "images/a.png", "Big one"), (pad.Tint, pad.Icon, pad.Image, pad.Caption));

        PadStyle bad = PerformanceStyle.Empty.WithPad("Drums", "k", new PadStyle("red", "nope", "../x.png", string.Empty)).Of("Drums", "k");
        Assert.True(bad.IsEmpty);   // a colour that is not #RRGGBB, an unknown icon and a path that leaves the project are left out
        Assert.False(PerformanceStyle.IsImagePath("C:/x.png"));
        Assert.False(PerformanceStyle.IsImagePath("/x.png"));

        PerformanceStyle moved = style.Moved("Drums", "Bass", "k");
        Assert.True(moved.Of("Drums", "k").IsEmpty);
        Assert.Equal("star", moved.Of("Bass", "k").Icon);

        PerformanceLayout layout = PerformanceLayout.Empty.AddLane("Drums").Layout!.AddClip("Drums", "k", "K").Layout!;
        Assert.Single(style.WithPad("Drums", "gone", new PadStyle(Icon: "star")).Pruned(layout).Pads);   // the pad that is no clip any more is dropped
    }

    [Fact]
    public void The_look_is_stored_under_its_own_key_and_read_back_and_the_other_keys_stay()
    {
        string root = Path.Combine(Path.GetTempPath(), "ample-pf-" + Guid.NewGuid().ToString("N"));
        try
        {
            Directory.CreateDirectory(Path.Combine(root, ".ample"));
            File.WriteAllText(Path.Combine(root, ".ample", "ui-state.json"), "{\"midiLearn\":{\"x\":1}}");
            PerformanceLayout layout = PerformanceLayout.Empty.AddLane("Drums").Layout!.AddClip("Drums", "k", "K").Layout!;
            PerformanceStyle style = PerformanceStyle.Empty.WithPad("Drums", "k", new PadStyle(Icon: "bolt")).WithLane("Drums", "#FF4FB8");

            Assert.True(PerformanceStore.SaveAll(root, layout, style).Ok);

            JsonObject state = JsonNode.Parse(File.ReadAllText(Path.Combine(root, ".ample", "ui-state.json")))!.AsObject();
            Assert.NotNull(state["midiLearn"]);
            Assert.NotNull(state[PerformanceStore.StyleKey]);
            Assert.Equal("bolt", PerformanceStore.LoadStyle(root).Of("Drums", "k").Icon);
            Assert.Single(PerformanceStore.Load(root).Lanes);   // the set the web reads has no style fields
            Assert.False(state["performanceLayout"]!.ToJsonString().Contains("bolt", StringComparison.Ordinal));
        }
        finally
        {
            if (Directory.Exists(root)) Directory.Delete(root, recursive: true);
        }
    }

    [Fact]
    public void A_pad_moves_inside_its_lane_or_to_another_lane_and_a_scene_follows_it()
    {
        PerformanceLayout layout = PerformanceLayout.Empty.AddLane("A").Layout!.AddLane("B").Layout!;
        layout = layout.AddClip("A", "x", "X").Layout!.AddClip("A", "y", "Y").Layout!.AddClip("B", "z", "Z").Layout!;
        layout = layout.AddScene("S").Layout!.WithSceneEntry("scene-1", "A", SceneIntent.Start, "x");

        PerformanceLayout inside = layout.MoveClip("A", "x", "A", 1).Layout!;
        Assert.Equal(["y", "x"], inside.Lane("A")!.Clips.Select(c => c.Id));

        PerformanceLayout across = layout.MoveClip("A", "x", "B", 0).Layout!;
        Assert.Equal(["x", "z"], across.Lane("B")!.Clips.Select(c => c.Id));
        Assert.Equal(["y"], across.Lane("A")!.Clips.Select(c => c.Id));
        Assert.Contains(across.Scenes[0].Entries, e => e.Lane == "B" && e.Clip == "x");   // the scene starts it on its new lane

        Assert.Null(layout.MoveClip("A", "x", "Nope", 0).Layout);
        Assert.Equal("Hook", layout.WithLabel("A", "x", " Hook ").Lane("A")!.Clips[0].Label);
        Assert.Equal("X", layout.WithLabel("A", "x", "   ").Lane("A")!.Clips[0].Label);
        Assert.Equal(["B", "A"], layout.MoveLane("B", 0).Lanes.Select(l => l.Name));
    }

    [Fact]
    public void A_pad_says_playing_queued_render_or_cannot_play_with_its_lap_and_countdown()
    {
        const long Bar = 48000 * 2;
        PadView playing = PadViews.Of(ClipStatus.Playing, null, true, false, true, frame: Bar * 4 + (Bar / 8), startedAt: Bar * 4, queuedAt: null, length: Bar, framesPerBar: Bar);
        Assert.Equal((PadKind.Playing, "LIVE", 1), (playing.Kind, playing.Badge, playing.LapNumber));
        Assert.Equal("lap 1/4", playing.Detail);

        PadView later = PadViews.Of(ClipStatus.Playing, null, true, false, false, frame: Bar * 7 + (Bar * 3 / 4), startedAt: Bar * 4, queuedAt: null, length: Bar, framesPerBar: Bar);
        Assert.Equal((4, "TAKE", "lap 4/4"), (later.LapNumber, later.Badge, later.Detail));

        PadView queued = PadViews.Of(ClipStatus.Queued, null, true, false, true, frame: Bar, startedAt: null, queuedAt: Bar * 3, length: Bar, framesPerBar: Bar);
        Assert.Equal((PadKind.Queued, 2, "in 2 bars"), (queued.Kind, queued.BarsToGo, queued.Detail));
        Assert.Equal("next bar", PadViews.Of(ClipStatus.Queued, null, true, false, true, Bar, null, Bar + 1, Bar, Bar).Detail);

        Assert.Equal(PadKind.Render, PadViews.Of(ClipStatus.Ready, null, false, false, true, 0, null, null, 0, Bar).Kind);
        Assert.Equal("RENDER", PadViews.Of(ClipStatus.Playing, null, true, true, true, Bar, 0, null, Bar, Bar).Badge);
        PadView cannot = PadViews.Of(ClipStatus.Ready, "The take is missing", true, false, false, 0, null, null, 0, Bar);
        Assert.Equal((PadKind.Cannot, "The take is missing"), (cannot.Kind, cannot.Detail));
    }

    [Fact]
    public void The_clock_counts_bars_and_beats_from_one_and_the_meter_is_in_decibels()
    {
        LaunchGrid grid = new(48000 * 2, 4);   // a bar of 2 s at 4 beats
        Assert.Equal("1.1", PerformanceClock.Text(0, grid));
        Assert.Equal("1.4", PerformanceClock.Text((48000 * 2 * 3 / 4) + 10, grid));
        Assert.Equal("17.3", PerformanceClock.Text((48000L * 2 * 16) + (48000 * 2 / 2) + 5, grid));
        Assert.Equal([false, true, false, false], PerformanceClock.Dots((48000 * 2 / 4) + 5, grid));
        Assert.Equal(2, PerformanceClock.BarsToGo(0, 48000 * 2 * 2, grid));
        Assert.Equal(0, PerformanceClock.BarsToGo(10, 5, grid));
        Assert.Equal(0, PerformanceClock.Db(32768), 3);
        Assert.Equal(-60, PerformanceClock.Db(0));
        Assert.Equal(1, PerformanceClock.Fill(0));
        Assert.Equal(0, PerformanceClock.Fill(-80));
    }

    [Fact]
    public void The_ribbon_draws_the_clip_that_plays_solid_and_the_clip_that_comes_in_dashed()
    {
        IReadOnlyList<RibbonBar> bars = RibbonView.BarsOf(0, loops: true, nowBar: 17.4, playingFrom: 15, lapBars: 4, queuedAt: 19, queuedLapBars: 2);
        Assert.Equal(2, bars.Count);
        Assert.False(bars[0].Queued);
        Assert.True(bars[1].Queued);
        Assert.Equal(bars[0].To, bars[1].From, 6);   // what comes in takes the lane over where the lap ends
        IReadOnlyList<RibbonBar> once = RibbonView.BarsOf(1, loops: false, nowBar: 17.4, playingFrom: 17, lapBars: 1, queuedAt: null, queuedLapBars: 0);
        Assert.Equal(1, Assert.Single(once).To - once[0].From, 6);   // a one-shot ends with its lap
        Assert.Empty(RibbonView.BarsOf(2, true, 17.4, null, 0, null, 0));
        Assert.Equal(17, RibbonView.FirstBarNumber(17.4));   // one bar behind the playhead: bar 16 is index 15, so the left edge is bar 17 - 1 + 1
    }

    [Theory]
    [InlineData("Q", 1, 0, PerformanceKeyKind.Pad, 0, 0)]
    [InlineData("R", 3, 0, PerformanceKeyKind.Pad, 0, 3)]
    [InlineData("S", 2, 0, PerformanceKeyKind.Pad, 1, 1)]
    [InlineData("D1", 5, 0, PerformanceKeyKind.Pad, 3, 0)]
    [InlineData("D8", 5, 0, PerformanceKeyKind.Pad, 4, 3)]
    [InlineData("D8", 4, 0, PerformanceKeyKind.None, -1, -1)]      // a lane the set does not have
    [InlineData("F3", 1, 3, PerformanceKeyKind.Scene, -1, -1)]
    [InlineData("F3", 1, 2, PerformanceKeyKind.None, -1, -1)]      // a scene the set does not have
    [InlineData("Escape", 0, 0, PerformanceKeyKind.Panic, -1, -1)]
    [InlineData("Space", 0, 0, PerformanceKeyKind.Quantize, -1, -1)]
    [InlineData("P", 5, 0, PerformanceKeyKind.None, -1, -1)]
    public void A_key_means_a_pad_a_scene_a_panic_or_the_quantize(string key, int lanes, int scenes, PerformanceKeyKind kind, int lane, int pad)
    {
        PerformanceKey k = PerformanceKeys.Resolve(key, lanes, scenes);
        Assert.Equal(kind, k.Kind);
        if (kind == PerformanceKeyKind.Pad) Assert.Equal((lane, pad), (k.Lane, k.Pad));
    }

    [Theory]
    [InlineData("../x.png", false)]
    [InlineData("images/../../x.png", false)]
    [InlineData("..\\x.png", false)]
    [InlineData("images\\..\\..\\x.png", false)]
    [InlineData("/x.png", false)]
    [InlineData("\\x.png", false)]
    [InlineData("C:/x.png", false)]
    [InlineData("C:\\x.png", false)]
    [InlineData("./images/a.png", true)]
    [InlineData("IMAGES/A.PNG", true)]
    [InlineData("%2e%2e/x.png", true)]   // the text of a file name, not a climb: it is not there when it is read
    public void The_early_check_of_a_pad_picture_path_only_ever_refuses_more_than_the_resolver(string path, bool expected) => Assert.Equal(expected, PerformanceStyle.IsImagePath(path));

    [Fact]
    public void A_pad_picture_is_read_only_from_inside_the_project_as_a_small_picture()
    {
        string root = Path.Combine(Path.GetTempPath(), "ample-padimg-" + Guid.NewGuid().ToString("N"));
        try
        {
            Directory.CreateDirectory(Path.Combine(root, "images"));
            File.WriteAllBytes(Path.Combine(root, "images", "a.png"), [1, 2, 3]);
            File.WriteAllBytes(Path.Combine(root, "images", "big.png"), new byte[(int)PadImages.MaxBytes + 1]);
            File.WriteAllText(Path.Combine(root, "images", "notes.txt"), "x");
            Assert.NotNull(PadImages.Resolve(root, "images/a.png").Path);
            Assert.Null(PadImages.Resolve(root, "images/big.png").Path);     // a size cap
            Assert.Null(PadImages.Resolve(root, "images/notes.txt").Path);   // only picture types
            Assert.Null(PadImages.Resolve(root, "images/none.png").Path);
            Assert.Null(PadImages.Resolve(root, "../outside.png").Path);     // never out of the project
            Assert.Null(PadImages.Resolve(root, "C:/Windows/Web/Wallpaper/Windows/img0.jpg").Path);
            Assert.Null(PadImages.Resolve(root, ".ample/ui-state.json").Path);
            Assert.Null(PadImages.Load(root, "images/a.png"));                // three bytes are no picture: nothing is drawn, nothing throws
        }
        finally
        {
            if (Directory.Exists(root)) Directory.Delete(root, recursive: true);
        }
    }
}
