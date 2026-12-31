using Ample.Docs;
using Ample.Language;
using Ample.Serendipity.MidiLive;

namespace Ample.Serendipity.Tests.MidiLive;

/// <summary>The knobs of a take (M25, "Record knob moves"): their beats, what is kept of them, the curve in the song and how they sound in Play take.</summary>
public sealed class KnobMovesTests
{
    private const string Head = "composition \"t\" { ample 3 tempo 120 master-seed 1 }\n\n";
    private static readonly SpecData Spec = SpecRoot.At(global::Ample.Testing.RepoRoot.Folder).LoadSpecData();
    private static readonly SongEditContext Context = new(Spec, text => Parser.Parse(text, Spec, new ParseOptions { RequireProjectLine = false }), () => new ParseOptions());
    private static readonly AutoRange Percent = new(0, 100, "%");

    private static KnobLane Lane(string block, string parameter, params (double Beat, double Value, int Lap)[] points) =>
        new(block, parameter, [.. points.Select(p => new KnobPoint(p.Beat, p.Value, p.Lap))]);

    // at 120 a beat is 500 ticks of a millisecond
    [Fact]
    public void A_turn_has_the_beat_of_a_note_played_at_that_moment_and_the_lap_of_the_loop()
    {
        TakeClock clock = TakeClock.Fixed(1000, 0, 0, 120);
        KnobTurn At(long ticks, double value) => new("lead", "cutoff", ticks, value, string.Empty);
        KnobLane plain = Assert.Single(TakeBuilder.Knobs([At(600, 1), At(1100, 2), At(9000, 3)], clock, new TakeFrame(4, 0, true) { LatencyTicks = 100 }, 4100));
        Assert.Equal([new KnobPoint(1, 1, 0), new KnobPoint(2, 2, 0)], plain.Points);   // the last one came after the end
        KnobLane looped = Assert.Single(TakeBuilder.Knobs([At(500, 1), At(2500, 2)], clock, new TakeFrame(4, 0, true) { LoopTo = 4 }, 4000));
        Assert.Equal([new KnobPoint(1, 1, 0), new KnobPoint(1, 2, 1)], looped.Points);   // beat 5 is beat 1 of the second lap
        KnobLane punched = Assert.Single(TakeBuilder.Knobs([At(500, 1), At(2500, 2), At(4500, 3)], clock, new TakeFrame(4, 0, true) { PunchIn = 4, PunchOut = 8 }, 6000));
        Assert.Equal([new KnobPoint(5, 2, 0)], punched.Points);
    }

    [Fact]
    public void Only_the_bars_and_the_lap_that_are_kept_have_their_knobs_and_a_grid_does_not_move_them()
    {
        Take take = new([], 0, 8, 4, 0, 4, 2, true) { Knobs = [Lane("lead", "cutoff", (0.1, 1, 0), (3, 2, 0), (1.1, 3, 1)), Lane("lead", "gain", (3, 5, 0))] };
        Assert.Equal(2, TakeEdit.KeepKnobs(take, new TakeChoice { Grid = 1 }).Count);
        KnobLane second = Assert.Single(TakeEdit.KeepKnobs(take, new TakeChoice { Lap = 1, Grid = 1 }));
        Assert.Equal([new KnobPoint(1.1, 3, 1)], second.Points);
        Assert.Empty(TakeEdit.KeepKnobs(take, new TakeChoice { FromBar = 1 }));
    }

    [Fact]
    public void A_straight_turn_is_two_points_and_a_rest_is_held_to_the_next_turn()
    {
        KnobMove[] straight = [.. Enumerable.Range(0, 26).Select(i => new KnobMove(1 + (i * 0.04), i))];
        Assert.Equal([new AutoPoint(1, 0), new AutoPoint(2, 25)], KnobCurve.Movement(straight, Percent));
        KnobMove[] jump = [new KnobMove(1, 10), new KnobMove(3, 90)];
        Assert.Equal([new AutoPoint(1, 10), new AutoPoint(2.99, 10), new AutoPoint(3, 90)], KnobCurve.Movement(jump, Percent));
        KnobMove[] wild = [.. Enumerable.Range(0, 400).Select(i => new KnobMove(1 + (i * 0.01), i * 37 % 100))];
        Assert.InRange(KnobCurve.Movement(wild, Percent).Count, 2, 4 * KnobCurve.PerBar);
    }

    [Fact]
    public void A_curve_that_is_there_changes_only_where_the_knob_was_turned()
    {
        // from 0 in bar 1 to 100 in bar 5 and back to 0 in bar 9: 50 is halfway to bar 5, and 75 a quarter of a bar before it
        IReadOnlyList<AutoPoint> made = KnobCurve.Spliced(
            [new AutoPoint(1, 0), new AutoPoint(5, 100), new AutoPoint(9, 0)], [new AutoPoint(3, 80), new AutoPoint(4, 20)], Percent);
        Assert.Equal(
            [new AutoPoint(1, 0), new AutoPoint(2.99, 50), new AutoPoint(3, 80), new AutoPoint(4, 20), new AutoPoint(4.01, 75), new AutoPoint(5, 100), new AutoPoint(9, 0)], made);
    }

    [Fact]
    public void A_mixer_input_gets_a_curve_of_its_own_and_the_list_stays_and_Keep_again_takes_it_out()
    {
        string song = Head + "synth a {\n}\n\nsynth b {\n}\n\nmixer mix {\n  inputs 2\n  gains \"-6 -3\"\n  from a.audio -> audio1\n  from b.audio -> audio2\n}\n";
        KnobsWritten made = KnobTakeWriter.Into(song, Context, [Lane("mix", "gain2", (0, -1, 0), (4, -9, 0)), Lane("mix", "gain1", (0, -2, 0))]);
        Assert.Contains("gains \"-6 -3\"", made.Text, StringComparison.Ordinal);
        Assert.Matches(@"\n  gain2 auto\(1:-1(\.0)? ?(dB)?, ", made.Text);
        Assert.Contains("\n  gain1 auto(1:-2", made.Text, StringComparison.Ordinal);
        Assert.Equal(["gain2", "gain1"], made.Curves.Select(c => c.Parameter));
        Assert.All(made.Curves, c => Assert.Null(c.Before));
        Assert.Empty(made.Remarks);
        // a parameter that is taken away leaves its empty line, as in the editor
        string back = KnobTakeWriter.Into(made.Text, Context, [], made.Curves).Text;
        Assert.Equal(song.Split('\n', StringSplitOptions.RemoveEmptyEntries), back.Split('\n', StringSplitOptions.RemoveEmptyEntries));
    }

    [Fact]
    public void A_value_that_was_changed_by_hand_after_the_take_stays()
    {
        string song = Head + "synth lead {\n  cutoff 800 Hz\n}\n";
        KnobsWritten made = KnobTakeWriter.Into(song, Context, [Lane("lead", "cutoff", (0, 1000, 0), (4, 2000, 0))]);
        Assert.NotEqual(song, made.Text);
        string changed = song.Replace("800 Hz", "500 Hz", StringComparison.Ordinal);
        KnobsWritten again = KnobTakeWriter.Into(changed, Context, [Lane("lead", "cutoff", (0, 3000, 0))], made.Curves);
        Assert.Equal(changed, again.Text);
        Assert.Equal(["cutoff of lead was changed after this take: it stays as it is."], again.Remarks);
    }

    [Fact]
    public void A_knob_turned_outside_the_punch_is_written_as_a_value_and_one_in_the_take_is_not()
    {
        string song = Head + "synth lead {\n  cutoff 800 Hz\n  gain 0 dB\n  resonance auto(1:0, 5:50)\n}\n\nmixer mix {\n  inputs 2\n  gains \"-6 -3\"\n  from lead.audio -> audio1\n}\n";
        KnobTurn[] turns =
        [
            new("lead", "cutoff", 1, 500, "500 Hz"), new("lead", "cutoff", 2, 600, "600 Hz"), new("lead", "gain", 3, -6, "-6 dB"), new("lead", "resonance", 4, 20, "20 %"),
            new("mix", "gain1", 5, -9, "-9 dB"),
        ];
        string made = KnobValues.Beside(song, Context, turns, [Lane("lead", "gain", (4, -6, 0))]);
        Assert.Equal(song.Replace("800 Hz", "600 Hz", StringComparison.Ordinal).Replace("-6 -3", "-9 -3", StringComparison.Ordinal), made);
    }

    [Fact]
    public void A_hair_back_in_time_does_not_cut_the_turn_in_two()
    {
        string song = Head + "synth lead {\n  cutoff 800 Hz\n}\n";
        string made = KnobTakeWriter.Into(song, Context, [Lane("lead", "cutoff", (0, 1000, 0), (4, 3000, 0), (3.9999, 3000, 0), (8, 3000, 0))]).Text;
        Assert.Contains("cutoff auto(1:1000", made, StringComparison.Ordinal);
    }

    // the clip is laid two beats into bar 5, so it is heard half a bar later than its own time: beat 20 of the song is bar 6, which is bar 1.5 of the clip, and beat 22 is its bar 2
    [Fact]
    public void A_turn_over_a_clip_that_begins_inside_its_bar_stands_where_it_was_heard()
    {
        const string Placed = Head + "sequencer hit at 5 for 2 {\n}\n\nshift hit-place {\n  from hit.audio -> in\n  beats 2\n  of clip\n}\n";
        KnobLane[] turned = [Lane("hit", "gain", (20, -6, 0), (22, -12, 0))];
        KnobsWritten made = KnobTakeWriter.Into(Placed, Context, turned);
        Assert.Empty(made.Remarks);
        Assert.Contains("gain auto(1:0 hold, 1.5:-6,", made.Text, StringComparison.Ordinal);
        Assert.Contains(", 2:-12", made.Text, StringComparison.Ordinal);
        string whole = KnobTakeWriter.Into(Placed.Replace("beats 2", "beats 0", StringComparison.Ordinal), Context, turned).Text;
        Assert.Contains("gain auto(1:0 hold, 2:-6,", whole, StringComparison.Ordinal);   // on the bar line the same turn is half a bar later in the clip
    }

    // a beat is half a second at 120; the bars that are kept begin at beat 4
    [Fact]
    public void Play_take_turns_the_knobs_at_their_time_and_gives_the_song_its_values_back()
    {
        List<(string, double?)> heard = [];
        int changes = 0;
        TakeListen listen = new((_, _, _) => { }, (block, parameter, value) => heard.Add((block + "." + parameter, value)));
        listen.Changed += () => changes++;
        listen.Start([], 120, [Lane("lead", "cutoff", (4, 1000, 0), (6, 2000, 0))], 4);
        Assert.True(listen.IsOn);   // knobs alone play too
        listen.Step(0);
        Assert.Equal([("lead.cutoff", 1000)], heard);
        listen.Step(0.99);
        Assert.Single(heard);
        listen.Step(1);
        Assert.Equal([("lead.cutoff", 1000), ("lead.cutoff", 2000), ("lead.cutoff", null)], heard);
        Assert.Equal((false, 2), (listen.IsOn, changes));
        listen.Start([], 120, [Lane("lead", "cutoff", (4, 1000, 0), (6, 2000, 0))], 4);
        listen.Step(0);
        listen.Stop();
        Assert.Equal(("lead.cutoff", null), heard[^1]);
    }

    [Fact]
    public void Two_inputs_of_a_mixer_are_heard_together_and_the_song_has_its_list_back_at_the_end()
    {
        BlockNode mix = Context.Parse(Head + "mixer mix {\n  inputs 3\n  pan \"0 0 5\"\n}\n").Blocks.Single(b => b.Name == "mix");
        HeardInputs heard = new();
        Assert.Equal(("pan", "\"20 0 5\""), heard.Hear(mix, ("pan", 1), 20));
        Assert.Equal(("pan", "\"20 -20 5\""), heard.Hear(mix, ("pan", 2), -20));
        Assert.Equal(("gains", "\"0 -3\""), heard.Hear(mix, ("gain", 2), -3));   // another list
        Assert.Equal(("pan", "\"0 -20 5\""), heard.Hear(mix, ("pan", 1), null));
        Assert.Equal(("pan", null), heard.Hear(mix, ("pan", 2), null));
    }

    // the bars with only a knob are kept after the whole take: its clip is still in the song, and the next Keep takes those notes out first
    [Fact]
    public void A_take_that_is_kept_again_with_only_a_knob_still_knows_its_clip()
    {
        TakeSession session = new(() => 0, 1000);
        Take take = new([], 0, 8, 4, 0, 0, 1, true);
        WrittenClip clip = new(LiveTarget.Melody, "line", ["1:0:1:60"]);
        session.Keep(take, [clip], "a.amplet");
        session.Keep(take, [], "a.amplet", curves: [new WrittenCurve("lead", "cutoff", null, "auto(1:800)")]);
        Assert.Equal([clip], session.WrittenBefore(take, "a.amplet"));
        Assert.Single(session.CurvesBefore(take, "a.amplet")!);
        session.Keep(take, [], "b.amplet", curves: [new WrittenCurve("lead", "cutoff", null, "auto(1:800)")]);
        Assert.Empty(session.WrittenBefore(take, "b.amplet")!);   // another song has no clip of it
    }

    [Fact]
    public void Knob_moves_are_recorded_unless_the_person_switched_it_off() => Assert.True(new TakeSettings().KnobMoves);

    [Fact]
    public void Notes_are_kept_as_played_until_the_person_chooses_a_grid() => Assert.Equal(0, new TakeSettings().Grid);

    [Fact]
    public void A_parameter_with_a_curve_can_be_turned_and_starts_at_the_value_of_the_curve()
    {
        AmpleDocument song = Context.Parse(Head + "synth lead {\n  cutoff auto(1:1000, 5:3000)\n}\n");
        LaunchkeyParameter knob = LaunchkeyParameters.OfBlock(song, Spec, "lead").Single(p => p.Knob.Key.EndsWith("\ncutoff", StringComparison.Ordinal));
        Assert.Equal(("Curve", "1000 Hz"), (knob.Knob.Title, knob.Knob.Text));
        Assert.Equal(2000, CurvePlace.ValueAt(song, Spec, "lead", "cutoff", 3));   // halfway
    }

    // 200 Hz in bar 1 and 10200 Hz in bar 5: a straight line in Hz, 2500 a bar, so 5200 in bar 3.
    [Fact]
    public void An_option_of_a_section_with_a_curve_can_be_turned_and_kept()
    {
        string text = Head + "synth lead {\n  filter 1 {\n    cutoff auto(1:200, 5:10200)\n  }\n}\n";
        AmpleDocument song = Context.Parse(text);
        LearnTarget target = new("lead", "filter1.cutoff");
        LaunchkeyParameter knob = SongValues.Find(song, Spec, target)!;
        Assert.Equal(("Curve", "200 Hz"), (knob.Knob.Title, knob.Knob.Text));
        Assert.Equal("200 Hz", knob.At(knob.Knob.Norm).Value);   // the place on the knob is that of the value
        Assert.Equal(("filter1.cutoff", "20000 Hz"), (knob.At(1).Name, knob.At(1).Value));
        Assert.Equal(5200, CurvePlace.ValueAt(song, Spec, "lead", "filter1.cutoff", 3));
        Assert.Equal("5200 Hz", SongValues.Find(song, Spec, target, 5200)!.Knob.Text);
        KnobsWritten made = KnobTakeWriter.Into(text, Context, [Lane("lead", "filter1.cutoff", (8, 1000, 0), (12, 2000, 0))]);
        Assert.Contains("cutoff auto(1:200, 2.99:5175, 3:1000, 3.99:1000, 4:2000, 4.01:7725, 5:10200)", made.Text, StringComparison.Ordinal);
        Assert.Equal(text, KnobTakeWriter.Into(made.Text, Context, [], made.Curves).Text);
    }

    [Fact]
    public void An_option_that_was_not_written_goes_again_when_the_take_is_kept_without_it()
    {
        string text = Head + "synth lead {\n  filter 1 {\n    cutoff 1000 Hz\n  }\n}\n";
        KnobsWritten made = KnobTakeWriter.Into(text, Context, [Lane("lead", "filter1.resonance", (4, 40, 0), (8, 60, 0))]);
        Assert.Contains("resonance auto(1:0 hold, 2:40", made.Text, StringComparison.Ordinal);
        Assert.Null(Assert.Single(made.Curves).Before);
        Assert.Equal(text, KnobTakeWriter.Into(made.Text, Context, [], made.Curves).Text);
    }

    [Theory]
    [InlineData(0, 1, "1 knob")]
    [InlineData(1, 0, "1 note")]
    [InlineData(4, 2, "4 notes, 2 knobs")]
    public void A_take_says_what_is_in_it(int notes, int knobs, string words)
    {
        TakePart part = new(LiveTarget.Melody, null, [.. Enumerable.Range(0, notes).Select(i => new TakeNote(i, 0.5, 60, 90, 0, []))], []);
        Take take = new([part], 0, 8, 4, 0, 0, 1, true) { Knobs = [.. Enumerable.Range(0, knobs).Select(i => Lane("lead", "p" + i, (0, 1, 0)))] };
        Assert.Equal((words, true), (TakeWords.Content(take), take.HasContent));
        Assert.Equal("Curves: a, b and 2 more", TakeWords.Curves(["a", "b", "c", "d"]));
    }
}
