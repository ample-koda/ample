using System.Windows;
using System.Windows.Input;
using Ample.Language;

namespace Ample.Serendipity.Tests;

/// <summary>The rules of the roll gestures that need no window: tools and their keys, the edges of a note, paint, slice, the rows, the overview frame and the status line.</summary>
public sealed class RollGestureTests
{
    private static readonly double[] Inside = [100.5, 103.5, 104.5, 105.5, 108.5];
    private static readonly int[] Numbers = [1, 2, 3, 4, 5];

    [Fact]
    public void There_are_seven_tools_and_each_has_its_key_in_the_key_map_in_both_profiles()
    {
        Assert.Equal(["Draw", "Paint", "Delete", "Slice", "Select", "Zoom", "Play"], RollGesture.Tools.Select(t => t.Name));
        Assert.Equal(["P", "B", "D", "C", "E", "Z", "Y"], RollGesture.Tools.Select(t => t.Key));
        foreach (RollToolInfo info in RollGesture.Tools)
        {
            StudioCommand command = KeyMap.Find(info.Command)!;
            Assert.Equal("roll", command.View);
            Assert.Equal(info.Key, KeyMap.DefaultFor(KeyMap.ProfileVisualStudio, info.Command));
            Assert.Equal(info.Key, KeyMap.DefaultFor(KeyMap.ProfileFlStudio, info.Command));
            Assert.StartsWith(info.Name + " (", RollGesture.Tip(info.Tool));
            Assert.Contains(info.Key, RollGesture.Tip(info.Tool));
        }
    }

    [Theory]
    [InlineData(null, RollTool.Draw)]
    [InlineData("nonsense", RollTool.Draw)]
    [InlineData("paint", RollTool.Paint)]
    [InlineData("play", RollTool.Play)]
    public void A_tool_is_read_from_its_name_and_an_unknown_one_is_draw(string? id, RollTool expected) => Assert.Equal(expected, RollGesture.ToolOf(id));

    [Fact]
    public void The_new_keys_of_the_roll_clash_with_nothing_in_either_profile()
    {
        Assert.Empty(KeyMap.Conflicts(null, KeyMap.ProfileVisualStudio));
        Assert.Empty(KeyMap.Conflicts(null, KeyMap.ProfileFlStudio));
        Dictionary<string, (Key Key, ModifierKeys Mods)> expected = new()
        {
            ["roll-octave-up"] = (Key.Up, ModifierKeys.Control),
            ["roll-octave-down"] = (Key.Down, ModifierKeys.Control),
            ["roll-zoom-in"] = (Key.PageUp, ModifierKeys.None),
            ["roll-zoom-out"] = (Key.PageDown, ModifierKeys.None),
            ["roll-view-clip"] = (Key.D1, ModifierKeys.Shift),
            ["roll-view-1"] = (Key.D2, ModifierKeys.Shift),
            ["roll-view-4"] = (Key.D3, ModifierKeys.Shift),
            ["roll-view-8"] = (Key.D4, ModifierKeys.Shift),
            ["roll-view-selection"] = (Key.D5, ModifierKeys.Shift),
            ["roll-legato"] = (Key.L, ModifierKeys.Control),
            ["roll-glue"] = (Key.G, ModifierKeys.Control),
            ["roll-strum"] = (Key.S, ModifierKeys.Alt),
            ["roll-chop"] = (Key.U, ModifierKeys.Alt),
        };
        foreach ((string id, (Key key, ModifierKeys mods)) in expected) Assert.Equal(id, KeyMap.ViewCommandFor(null, "roll", new KeyChord(key, mods))?.Id);
        // the value of the lane moved away from Ctrl+Up: that is an octave now
        Assert.Null(KeyMap.ViewCommandFor(null, "roll", new KeyChord(Key.Up, ModifierKeys.Control | ModifierKeys.Alt)));
        Assert.Equal("roll-lane-up", KeyMap.ViewCommandFor(null, "roll", new KeyChord(Key.PageUp, ModifierKeys.Alt))?.Id);
    }

    [Fact]
    public void A_wide_note_has_an_edge_at_each_end_and_a_short_one_keeps_its_middle_third_for_moving()
    {
        Assert.Equal([NoteEdge.Left, NoteEdge.None, NoteEdge.Right], new double[] { 101, 150, 199 }.Select(x => RollGesture.EdgeAt(x, 100, 200)));
        Assert.Equal(NoteEdge.None, RollGesture.EdgeAt(100 + 6.5, 100, 200));
        // nine pixels: a third of three pixels at each end, the middle three move the note
        Assert.Equal([NoteEdge.Left, NoteEdge.None, NoteEdge.None, NoteEdge.None, NoteEdge.Right], Inside.Select(x => RollGesture.EdgeAt(x, 100, 109)));
        Assert.Equal(NoteEdge.None, RollGesture.EdgeAt(101.5, 100, 103));   // the width of the shortest drawn note: the middle is one pixel
        Assert.Equal(NoteEdge.None, RollGesture.EdgeAt(5, 10, 10));         // a note without width has no edge
    }

    [Fact]
    public void Paint_puts_one_note_per_length_up_to_the_mouse_and_passes_over_places_that_are_taken()
    {
        (List<double> starts, double next) = RollGesture.PaintStarts(1, 2.1, 0.5, 16, _ => true);
        Assert.Equal([1, 1.5, 2], starts);
        Assert.Equal(2.5, next);
        (starts, next) = RollGesture.PaintStarts(next, 2.6, 0.5, 16, _ => true);   // the next move goes on from where the last note ended
        Assert.Equal([2.5], starts);
        (starts, _) = RollGesture.PaintStarts(0, 1.4, 0.5, 16, start => start != 0.5);
        Assert.Equal([0, 1], starts);                                                // 0.5 is taken: nothing is put over it, the stretch goes on
        (starts, _) = RollGesture.PaintStarts(15.5, 40, 0.5, 16, _ => true);
        Assert.Equal([15.5], starts);                                                // never at or past the end of the clip
        (starts, next) = RollGesture.PaintStarts(3, 9, 0, 16, _ => true);
        Assert.Equal((0, 3.0), (starts.Count, next));                                  // a length of nothing puts nothing and does not loop
        (starts, _) = RollGesture.PaintStarts(3, double.NaN, 0.5, 16, _ => true);
        Assert.Empty(starts);
    }

    [Fact]
    public void A_slice_line_cuts_a_note_where_it_crosses_the_middle_of_its_row()
    {
        Rect note = new(100, 50, 80, 14);
        Assert.Equal(139.25, RollGesture.CutX(new Point(130, 20), new Point(150, 100), note)!.Value, 6);   // the middle of the row is 37 of 80 pixels down the line: x = 130 + 20 * 37 / 80
        Assert.Null(RollGesture.CutX(new Point(0, 20), new Point(10, 100), note));                      // it crosses the row left of the note
        Assert.Null(RollGesture.CutX(new Point(130, 20), new Point(130, 40), note));                    // it stops above the note
        Assert.Equal(120, RollGesture.CutX(new Point(120, 57), new Point(160, 57), note));              // along one row: where it starts, when that lies on the note
        Assert.Null(RollGesture.CutX(new Point(90, 57), new Point(160, 57), note));
    }

    [Fact]
    public void A_row_is_between_8_and_40_pixels_and_the_pitch_under_the_mouse_stays_under_it()
    {
        Assert.Equal([8, 40, 16, 22], new[] { 1.0, 300, double.NaN, 22 }.Select(RollGesture.ClampRow));
        Assert.Equal(16, RollGesture.FirstRow);
        // 10.5 rows lie above the mouse, which is 100 pixels down the grid: with rows of 24 the grid is scrolled so that this stays true
        double scroll = RollGesture.ScrollForRow(10.5, 100, 24);
        Assert.Equal(10.5, (scroll + 100) / 24, 9);
        Assert.Equal(0, RollGesture.ScrollForRow(1, 100, 8));   // never under the top
        Assert.Equal(40, RollGesture.RowForRows(2, 300));
        Assert.Equal(8, RollGesture.RowForRows(128, 300));
        Assert.Equal(25, RollGesture.RowForRows(12, 300));
    }

    [Fact]
    public void The_keys_one_to_four_show_the_clip_or_one_four_or_eight_bars_and_five_is_the_selection()
    {
        Assert.Equal([16, 4, 16, 32, null], Numbers.Select(n => RollGesture.PresetBeats(n, 16, 4)));
        Assert.Equal(3.0, RollGesture.PresetBeats(2, 16, 3));
        Assert.Equal(4.0, RollGesture.PresetBeats(1, 0, 4));   // an empty clip shows one bar, not nothing
        Assert.Equal(600, RollGesture.BeatPixelsFor(0, 800));
        Assert.Equal(4, RollGesture.BeatPixelsFor(10000, 800));
    }

    [Fact]
    public void The_overview_frame_stays_inside_the_bar_and_is_never_thinner_than_eight_pixels()
    {
        (double x, double width) = RollGesture.Frame(8, 8, 32, 400);
        Assert.Equal((100, 100), (x, width));
        Assert.Equal((0, 400), RollGesture.Frame(0, 100, 32, 400));        // more is seen than there is: the frame is the whole bar
        Assert.Equal((392, 8), RollGesture.Frame(32, 0.01, 32, 400));       // the thinnest frame, at the right end
        Assert.Equal((0, 0), RollGesture.Frame(0, 4, 0, 0));                // no clip, no width: nothing to divide by
        Assert.Equal((0, 400), RollGesture.Frame(0, 4, 0, 400));
        Assert.Equal(0, RollGesture.ScrollAt(10, 8, 32, 400));              // the middle of the frame goes to the click, but never before the start
        Assert.Equal(12, RollGesture.ScrollAt(200, 8, 32, 400));
        (double first, double beats) = RollGesture.ViewOfFrame(100, 200, 32, 400);
        Assert.Equal((8, 8), (first, beats));
        Assert.Equal((8, 8), RollGesture.ViewOfFrame(200, 100, 32, 400));   // dragged past the other edge
        Assert.True(RollGesture.ViewOfFrame(150, 150, 32, 400).Beats > 0);
    }

    [Fact]
    public void The_line_of_the_status_bar_says_the_pitch_the_bar_and_beat_and_the_snap()
    {
        Assert.Equal("C4, bar 2 beat 3, 1/8", RollGesture.Place(60, 6, 4, "1/8"));
        Assert.Equal("C4, bar 1 beat 1, free", RollGesture.Place(60, -3, 4, "free"));
        Assert.Equal("C4, bar 2 beat 2.5, 1/16", RollGesture.Place(60, 4.5, RollBars.Of(3), "1/16"));   // 3/4: bar 2 starts at beat 3
        Assert.Equal("G9, bar 1 beat 1, 1/16", RollGesture.Place(500, 0, 4, "1/16"));
    }

    [Fact]
    public void The_line_of_the_status_bar_follows_a_meter_change_and_the_names_of_the_setting()
    {
        const string Song = "composition \"n\" { ample 4  tempo 120  meter 7/8 at 3  master-seed 1 }\n\n"
            + "midi-clip notes at 1 for 6 {\n  notes \"1:0:1:60:100\"\n}\n";
        AmpleDocument doc = Parser.Parse(Song, Ample.Docs.SpecRoot.At(global::Ample.Testing.RepoRoot.Folder).LoadSpecData());
        RollBars bars = RollBars.Of(doc.Project, doc.Blocks.First(b => b.Name == "notes"));
        Assert.True(bars.Changes);
        Assert.Equal("D4, bar 3 beat 2, 1/16", RollGesture.Place(62, 9, bars, "1/16"));   // bars 1 and 2 are 4 beats, bar 3 starts at beat 8
        Func<string> before = PitchNames.Style;
        try
        {
            PitchNames.Style = () => PitchNames.C5;
            Assert.Equal("C5, bar 1 beat 1, 1/16", RollGesture.Place(60, 0, 4, "1/16"));
        }
        finally
        {
            PitchNames.Style = before;
        }
    }

    [Fact]
    public void Play_sounds_the_notes_a_drag_passes_and_at_a_press_the_notes_under_it()
    {
        (double Start, double Length, int Pitch)[] notes = [(0, 2, 60), (1, 1, 64), (1, 1, 64), (3, 1, 67)];
        Assert.Equal([60], RollGesture.Passed(notes, 0.5, 0.5, true));
        Assert.Equal([60, 64], RollGesture.Passed(notes, 1.5, 1.5, true));
        Assert.Equal([64], RollGesture.Passed(notes, 0.5, 1.5, false));          // each pitch once, also when two notes start together
        Assert.Equal([64, 67], RollGesture.Passed(notes, 3.5, 0.5, false));   // backwards over the same notes
        Assert.Empty(RollGesture.Passed(notes, 1.5, 2.5, false));
        Assert.Empty(RollGesture.Passed([], 0, 9, false));
    }
}
