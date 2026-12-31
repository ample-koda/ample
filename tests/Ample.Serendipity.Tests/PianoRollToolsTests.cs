using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using Ample.Language;

namespace Ample.Serendipity.Tests;

/// <summary>The tool strip of the roll bar and what each tool, the rows, the edges, the note window, the note tools and the overview do, without a real mouse.</summary>
public sealed class PianoRollToolsTests
{
    private static readonly bool[] Both = [true, false];
    private const string Four = "1:0:0.5:60:96 1:1:0.5:60:96 1:2:0.5:60:96 1:3:0.5:60:96";

    private static void Sta(Action work)
    {
        Exception? failed = null;
        WpfThread.Run(() => { try { work(); } catch (Exception ex) { failed = ex; } });
        Assert.Null(failed);
    }

    private static PianoRollView Laid(string notes, out List<string> changes, RollTool tool = RollTool.Draw, bool full = true, RollBars? bars = null, int barCount = 4, double width = 900)
    {
        PianoRollView roll = new() { Width = width, Height = 420, FullGestures = full };
        roll.UseTool(tool);
        List<string> seen = [];
        roll.NotesChanged += seen.Add;
        roll.Show(notes, bars ?? RollBars.Of(4), barCount);
        Grid host = new() { Width = width, Height = 420, Children = { roll } };
        host.Measure(new Size(width, 420));
        host.Arrange(new Rect(0, 0, width, 420));
        host.UpdateLayout();
        changes = seen;
        return roll;
    }

    private static void Click(PianoRollView roll, Point at, int clicks = 1, MouseButton button = MouseButton.Left)
    {
        roll.Press(at, button, clicks);
        roll.LaneUp(at);
    }

    private static void Drag(PianoRollView roll, Point from, Point to, MouseButton button = MouseButton.Left)
    {
        roll.Press(from, button, 1);
        roll.LaneDrag(to);
        roll.LaneUp(to);
    }

    // ---------- the bars that a clip hides at its start (ClipWindow) ----------

    [Fact]
    public void The_hidden_bars_lie_in_the_shade_and_a_note_there_can_be_moved() => Sta(() =>
    {
        PianoRollView roll = Laid("1:1:1:60:96 3:0:1:64:96", out List<string> seen, RollTool.Select);
        Assert.Equal(roll.GridSpot(0, 60).X, roll.ShadeEnd);   // nothing is hidden: no shade
        roll.HiddenBars = 2;
        roll.UpdateLayout();
        Assert.Equal(roll.GridSpot(8, 60).X, roll.ShadeEnd);   // to the start of bar 3
        System.Windows.Media.Imaging.RenderTargetBitmap picture = new(900, 420, 96, 96, System.Windows.Media.PixelFormats.Pbgra32);
        picture.Render(roll);
        int Light(double beat)
        {
            byte[] dot = new byte[4];
            Point at = roll.GridSpot(beat, 62);
            picture.CopyPixels(new Int32Rect((int)at.X, (int)at.Y, 1, 1), dot, 4, 0);
            return dot[0] + dot[1] + dot[2];
        }

        Assert.True(Light(5.6) < Light(9.6), $"bar 2 {Light(5.6)}, bar 3 {Light(9.6)}");
        Assert.Equal(Light(1.6), Light(5.6));
        Assert.Equal(Light(9.6), Light(13.6));
        Drag(roll, roll.GridSpot(1.5, 60), roll.GridSpot(2.5, 62));
        Assert.Equal(["1:2:1:62:96 3:0:1:64:96"], seen);
        Assert.Equal(2, roll.HiddenBars);
    });

    // ---------- Draw ----------

    [Fact]
    public void Draw_places_a_note_at_the_press_a_drag_moves_it_and_the_release_writes_one_change() => Sta(() =>
    {
        PianoRollView roll = Laid(string.Empty, out List<string> seen);
        Point from = roll.GridSpot(1.1, 62), to = roll.GridSpot(2.1, 64);
        roll.Press(from, MouseButton.Left, 1);
        Assert.Single(roll.AllNotes);   // there at once
        Assert.Empty(seen);                     // written when the button goes up
        roll.LaneDrag(to);
        roll.LaneUp(to);
        Assert.Equal(["1:2:0.25:64:96"], seen);
        Assert.Equal(0.25, roll.NextLength);
    });

    [Fact]
    public void Draw_with_Shift_sets_the_length_from_the_drag_and_the_next_note_takes_it() => Sta(() =>
    {
        PianoRollView roll = Laid(string.Empty, out List<string> seen);
        roll.ModifiersForTest = ModifierKeys.Shift;
        Drag(roll, roll.GridSpot(1.1, 62), roll.GridSpot(2.6, 62));
        roll.ModifiersForTest = null;
        ToolNote note = Assert.Single(roll.AllNotes);
        Assert.Equal((1.0, 1.75), (note.Start, note.Length));
        Assert.Single(seen);
        Assert.Equal(1.75, roll.NextLength);
        Click(roll, roll.GridSpot(5, 62));
        Assert.Equal(1.75, roll.AllNotes[^1].Length);
    });

    [Fact]
    public void Esc_during_a_press_that_drew_a_note_takes_the_note_back_and_writes_nothing() => Sta(() =>
    {
        PianoRollView roll = Laid(string.Empty, out List<string> seen);
        roll.Press(roll.GridSpot(1.1, 62), MouseButton.Left, 1);
        roll.LaneCancel();
        Assert.Empty(roll.AllNotes);
        Assert.Empty(seen);
    });

    [Fact]
    public void With_the_plain_gestures_a_press_on_the_empty_grid_keeps_the_old_way_a_click_draws_at_the_release_and_a_drag_is_a_band() => Sta(() =>
    {
        PianoRollView roll = Laid(Four, out List<string> seen, full: false);
        Point at = roll.GridSpot(6, 62);
        roll.Press(at, MouseButton.Left, 1);
        Assert.Equal(4, roll.AllNotes.Count);   // nothing yet
        roll.LaneUp(at);
        Assert.Equal(5, roll.AllNotes.Count);
        Assert.Single(seen);
        seen.Clear();
        Drag(roll, roll.GridSpot(-0.1 + 0.2, 64), roll.GridSpot(3.2, 58));   // a band over the four notes of the row
        Assert.Empty(seen);
        Assert.Equal(4, roll.SelectedNotes.Count);
    });

    [Fact]
    public void In_a_read_only_roll_the_editing_tools_ask_to_edit_and_change_nothing() => Sta(() =>
    {
        foreach (RollTool tool in new[] { RollTool.Draw, RollTool.Paint, RollTool.Delete, RollTool.Slice })
        {
            PianoRollView roll = Laid(Four, out List<string> seen, tool);
            int asked = 0;
            roll.EditWanted += () => asked++;
            roll.ReadOnly = true;
            Click(roll, roll.GridSpot(6, 62));
            Drag(roll, roll.GridSpot(0.1, 60), roll.GridSpot(3.2, 60));
            Assert.True(asked > 0, tool.ToString());
            Assert.Equal(4, roll.AllNotes.Count);
            Assert.Empty(seen);
        }
    });

    // ---------- the selection in every tool ----------

    [Theory]
    [InlineData(RollTool.Draw)]
    [InlineData(RollTool.Paint)]
    [InlineData(RollTool.Delete)]
    [InlineData(RollTool.Slice)]
    [InlineData(RollTool.Select)]
    [InlineData(RollTool.Zoom)]
    [InlineData(RollTool.Play)]
    public void Ctrl_and_a_drag_is_a_selection_band_in_every_tool(RollTool tool) => Sta(() =>
    {
        PianoRollView roll = Laid(Four, out List<string> seen, tool);
        double scale = roll.PixelsPerBeat;
        roll.ModifiersForTest = ModifierKeys.Control;
        Drag(roll, roll.GridSpot(0.3, 64), roll.GridSpot(2.3, 58));
        roll.ModifiersForTest = null;
        Assert.Equal(3, roll.SelectedNotes.Count);   // the notes at 0, 1 and 2 touch the band
        Assert.Equal(4, roll.AllNotes.Count);
        Assert.Empty(seen);
        Assert.Equal(scale, roll.PixelsPerBeat);
    });

    [Fact]
    public void Ctrl_and_a_click_adds_a_note_to_the_selection_and_takes_it_out_again() => Sta(() =>
    {
        PianoRollView roll = Laid(Four, out List<string> seen);
        Click(roll, roll.GridSpot(0.2, 60));
        Assert.Equal([0.0], roll.SelectedNotes.Select(n => n.Start));
        roll.ModifiersForTest = ModifierKeys.Control;
        Click(roll, roll.GridSpot(1.2, 60));
        Assert.Equal([0.0, 1.0], roll.SelectedNotes.Select(n => n.Start));
        Click(roll, roll.GridSpot(0.2, 60));
        Assert.Equal([1.0], roll.SelectedNotes.Select(n => n.Start));
        Click(roll, roll.GridSpot(6, 62));   // Ctrl and a click on nothing draws nothing
        roll.ModifiersForTest = null;
        Assert.Equal(4, roll.AllNotes.Count);
        Assert.Empty(seen);
    });

    [Fact]
    public void The_Select_tool_lets_go_of_the_selection_on_a_click_on_nothing_and_draws_nothing() => Sta(() =>
    {
        PianoRollView roll = Laid(Four, out List<string> seen, RollTool.Select);
        roll.SelectAll();
        Click(roll, roll.GridSpot(6, 62));
        Assert.Empty(roll.SelectedNotes);
        Assert.Equal(4, roll.AllNotes.Count);
        Assert.Empty(seen);
    });

    // ---------- Paint ----------

    [Fact]
    public void Paint_puts_notes_one_behind_the_other_never_over_a_note_of_the_same_pitch_in_one_change() => Sta(() =>
    {
        PianoRollView roll = Laid("1:1.5:0.25:62:96", out List<string> seen, RollTool.Paint);
        Drag(roll, roll.GridSpot(1.1, 62), roll.GridSpot(2.3, 62));
        Assert.Single(seen);
        List<ToolNote> row = [.. roll.AllNotes.Where(n => n.Pitch == 62).OrderBy(n => n.Start)];
        Assert.Equal([1.0, 1.25, 1.5, 1.75, 2.0, 2.25], row.Select(n => n.Start));   // 1.5 was there: the stretch went on over it
        Assert.All(row, n => Assert.Equal(0.25, n.Length));
        for (int i = 1; i < row.Count; i++) Assert.True(row[i].Start >= row[i - 1].Start + row[i - 1].Length - 1e-9);
    });

    [Fact]
    public void Paint_with_the_last_length_and_Esc_takes_every_painted_note_back() => Sta(() =>
    {
        PianoRollView roll = Laid(string.Empty, out List<string> seen, RollTool.Paint);
        roll.Press(roll.GridSpot(1.1, 62), MouseButton.Left, 1);
        roll.LaneDrag(roll.GridSpot(3.1, 62));
        Assert.True(roll.AllNotes.Count > 3);
        roll.LaneCancel();
        Assert.Empty(roll.AllNotes);
        Assert.Empty(seen);
    });

    [Fact]
    public void Paint_stops_at_the_end_of_the_clip() => Sta(() =>
    {
        PianoRollView roll = Laid(string.Empty, out List<string> seen, RollTool.Paint, barCount: 1);
        Drag(roll, roll.GridSpot(3.1, 62), roll.GridSpot(7.5, 62));
        Assert.Equal([3.0, 3.25, 3.5, 3.75], roll.AllNotes.Select(n => n.Start));
        Assert.Single(seen);
    });

    // ---------- Delete ----------

    [Fact]
    public void Delete_wipes_with_the_left_button_as_one_change_also_with_the_plain_gestures() => Sta(() =>
    {
        foreach (bool full in Both)
        {
            PianoRollView roll = Laid(Four, out List<string> seen, RollTool.Delete, full);
            Drag(roll, roll.GridSpot(0.1, 60), roll.GridSpot(3.2, 60));
            Assert.Empty(roll.AllNotes);
            Assert.Equal([string.Empty], seen);
        }
    });

    [Fact]
    public void The_right_button_wipes_in_every_tool_but_Play_and_Zoom() => Sta(() =>
    {
        foreach (RollTool tool in new[] { RollTool.Draw, RollTool.Paint, RollTool.Select, RollTool.Slice })
        {
            PianoRollView roll = Laid(Four, out List<string> seen, tool);
            Drag(roll, roll.GridSpot(0.1, 60), roll.GridSpot(3.2, 60), MouseButton.Right);
            Assert.Empty(roll.AllNotes);
            Assert.Single(seen);
        }

        PianoRollView zoom = Laid(Four, out List<string> kept, RollTool.Zoom);
        Click(zoom, zoom.GridSpot(1.2, 60), 1, MouseButton.Right);
        Assert.Equal(4, zoom.AllNotes.Count);
        Assert.Empty(kept);
    });

    // ---------- Slice ----------

    [Fact]
    public void Slice_cuts_every_note_the_line_crosses_at_the_snap_in_one_change() => Sta(() =>
    {
        PianoRollView roll = Laid("1:0:2:60:96 1:0:2:64:96 1:0:2:72:96", out List<string> seen, RollTool.Slice);
        Drag(roll, roll.GridSpot(1.1, 66), roll.GridSpot(1.1, 57));   // down across 64 and 60; 72 lies above the line
        Assert.Single(seen);
        Assert.Equal([0.0, 0.0, 0.0, 1.0, 1.0], roll.AllNotes.Select(n => n.Start).Order());
        Assert.Equal([1.0, 1.0, 1.0, 1.0, 2.0], roll.AllNotes.Select(n => n.Length).Order());
    });

    [Fact]
    public void A_click_with_Slice_cuts_one_note_and_a_click_between_notes_cuts_nothing() => Sta(() =>
    {
        PianoRollView roll = Laid("1:0:2:60:96 1:0:2:64:96", out List<string> seen, RollTool.Slice);
        Click(roll, roll.GridSpot(1.0, 64));
        Assert.Equal(3, roll.AllNotes.Count);
        Assert.Single(seen);
        Click(roll, roll.GridSpot(1.0, 70));
        Assert.Single(seen);
    });

    // ---------- Zoom ----------

    [Fact]
    public void Zoom_drags_a_box_to_fill_the_grid_and_a_right_click_shows_the_whole_clip() => Sta(() =>
    {
        PianoRollView roll = Laid(Four, out List<string> seen, RollTool.Zoom);
        double grid = 900 - PianoRollView.KeysWidth;
        Drag(roll, roll.GridSpot(2, 66), roll.GridSpot(4, 56));
        Assert.Equal(grid / 2, roll.PixelsPerBeat, 3);
        Assert.Equal(2, roll.ViewFirstBeat, 3);
        Click(roll, roll.GridSpot(2.5, 60), 1, MouseButton.Right);
        Assert.Equal(grid / 16, roll.PixelsPerBeat, 3);
        Assert.Equal(0, roll.ViewFirstBeat, 3);
        Assert.Empty(seen);
        Click(roll, roll.GridSpot(2.5, 60));   // a click without a drag does not zoom
        Assert.Equal(grid / 16, roll.PixelsPerBeat, 3);
    });

    [Fact]
    public void A_second_right_click_with_Zoom_goes_back_to_the_view_of_before() => Sta(() =>
    {
        PianoRollView roll = Laid(Four, out List<string> seen, RollTool.Zoom);
        Drag(roll, roll.GridSpot(2, 66), roll.GridSpot(4, 56));
        double zoomed = roll.PixelsPerBeat;
        Click(roll, roll.GridSpot(2.5, 60), 1, MouseButton.Right);
        double whole = roll.PixelsPerBeat;
        Assert.True(whole < zoomed);
        Click(roll, roll.GridSpot(2.5, 60), 1, MouseButton.Right);
        Assert.Equal((zoomed, 2), (roll.PixelsPerBeat, Math.Round(roll.ViewFirstBeat, 3)));
        Click(roll, roll.GridSpot(2.5, 60), 1, MouseButton.Right);
        roll.SetView(4, 4);   // the person moved: there is no view of before any more
        Click(roll, roll.GridSpot(5, 60), 1, MouseButton.Right);
        Assert.Equal(whole, roll.PixelsPerBeat, 3);
        Assert.Empty(seen);
    });

    [Fact]
    public void A_right_click_with_Play_stops_and_wipes_no_note() => Sta(() =>
    {
        PianoRollView roll = Laid("1:0:1:60:96 1:1:1:64:96", out List<string> seen, RollTool.Play);
        int stops = 0;
        roll.StopRequested += () => stops++;
        Click(roll, roll.GridSpot(0.5, 60), 1, MouseButton.Right);
        Assert.Equal(1, stops);
        Assert.Empty(seen);
        roll.UseTool(RollTool.Draw);
        Click(roll, roll.GridSpot(0.5, 60), 1, MouseButton.Right);
        Assert.Equal(1, stops);
        Assert.Single(seen);   // Draw still wipes
    });

    [Fact]
    public void Zoom_and_Play_work_in_a_read_only_roll_without_asking_to_edit() => Sta(() =>
    {
        PianoRollView roll = Laid(Four, out List<string> seen, RollTool.Zoom);
        int asked = 0;
        roll.EditWanted += () => asked++;
        roll.ReadOnly = true;
        Drag(roll, roll.GridSpot(2, 66), roll.GridSpot(4, 56));
        Assert.True(roll.PixelsPerBeat > 100);
        roll.UseTool(RollTool.Play);
        List<double> seeks = [];
        roll.SeekRequested += seeks.Add;
        Click(roll, roll.GridSpot(2.1, 60));
        Assert.Equal((0, 1), (asked, seeks.Count));
        Assert.Empty(seen);
    });

    // ---------- Play ----------

    [Fact]
    public void Play_sounds_the_notes_a_drag_passes_and_plays_from_where_the_button_goes_up() => Sta(() =>
    {
        PianoRollView roll = Laid("1:0:1:60:96 1:1:1:64:96 1:2:1:67:96", out List<string> seen, RollTool.Play);
        List<int> heard = [];
        List<double> seeks = [];
        roll.NotePreviewRequested += heard.Add;
        roll.SeekRequested += seeks.Add;
        roll.Press(roll.GridSpot(0.5, 70), MouseButton.Left, 1);
        Assert.Equal([60], heard);                           // the note under the press
        roll.LaneDrag(roll.GridSpot(1.5, 70));
        roll.LaneDrag(roll.GridSpot(2.5, 70));
        Assert.Equal([60, 64, 67], heard);
        Assert.Empty(seeks);
        roll.LaneUp(roll.GridSpot(2.6, 70));
        Assert.Equal([1 + (2.5 / 4)], seeks);                // the snap place: 2.5 beats from the start
        Assert.Empty(seen);
    });

    [Fact]
    public void The_ruler_plays_from_the_nearest_snap_place_and_with_the_Play_tool_a_drag_on_it_sounds_notes() => Sta(() =>
    {
        PianoRollView roll = Laid("1:0:1:60:96 1:1:1:64:96", out List<string> seen, RollTool.Draw);
        List<double> seeks = [];
        roll.SeekRequested += seeks.Add;
        Point ruler = new(roll.GridSpot(2.1, 60).X, 10);
        Click(roll, ruler);
        Assert.Equal([1 + (2.0 / 4)], seeks);   // not the start of the bar, not 2.1
        roll.UseTool(RollTool.Play);
        List<int> heard = [];
        roll.NotePreviewRequested += heard.Add;
        roll.Press(new Point(roll.GridSpot(0.5, 60).X, 10), MouseButton.Left, 1);
        roll.LaneDrag(new Point(roll.GridSpot(1.5, 60).X, 10));
        roll.LaneUp(new Point(roll.GridSpot(1.5, 60).X, 10));
        Assert.Equal([60, 64], heard);
        Assert.Equal(2, seeks.Count);
        Assert.Empty(seen);
    });

    [Fact]
    public void Ctrl_and_a_drag_on_the_ruler_selects_the_notes_of_that_time_and_a_plain_drag_still_loops() => Sta(() =>
    {
        PianoRollView roll = Laid(Four, out List<string> seen);
        List<double> seeks = [];
        List<LoopRange?> loops = [];
        roll.SeekRequested += seeks.Add;
        roll.LoopRequested += loops.Add;
        double y = 10;
        roll.ModifiersForTest = ModifierKeys.Control;
        Drag(roll, new Point(roll.GridSpot(0.9, 60).X, y), new Point(roll.GridSpot(2.1, 60).X, y));
        roll.ModifiersForTest = null;
        Assert.Equal([1.0, 2.0], roll.SelectedNotes.Select(n => n.Start));
        Assert.Empty(seeks);
        Assert.Empty(loops);
        Drag(roll, new Point(roll.GridSpot(0.9, 60).X, y), new Point(roll.GridSpot(5.1, 60).X, y));
        Assert.Single(loops);
        Assert.Empty(seen);
    });

    // ---------- the edges of a note ----------

    [Fact]
    public void The_left_edge_of_a_note_can_be_dragged_and_its_end_stays() => Sta(() =>
    {
        PianoRollView roll = Laid("1:1:2:60:96", out List<string> seen);
        Rect r = roll.NoteBox(0);
        Point edge = new(r.Left + 2, r.Top + (r.Height / 2));
        Assert.Equal(Cursors.SizeWE, roll.CursorAt(edge));
        Drag(roll, edge, new Point(edge.X + (0.5 * roll.PixelsPerBeat), edge.Y));
        ToolNote note = Assert.Single(roll.AllNotes);
        Assert.Equal((1.5, 1.5), (note.Start, note.Length));
        Assert.Equal(["1:1.5:1.5:60:96"], seen);
        Drag(roll, new Point(roll.NoteBox(0).Left + 2, edge.Y), new Point(edge.X + (9 * roll.PixelsPerBeat), edge.Y));   // dragged past the end: the note keeps its end and its grid step
        Assert.Equal(3.0, roll.AllNotes[0].Start + roll.AllNotes[0].Length, 6);
        Assert.True(roll.AllNotes[0].Length >= 0.25 - 1e-9);
    });

    [Fact]
    public void On_a_short_note_the_middle_third_moves_the_note_and_the_ends_resize_it() => Sta(() =>
    {
        PianoRollView roll = Laid("1:1:0.1:60:96", out List<string> seen);   // 4 pixels at the zoom of the test, widened to the least a note shows
        roll.ZoomTime(2.5);
        roll.ScrollToBeat(0);
        Rect r = roll.NoteBox(0);
        Assert.True(r.Width is > 8 and < 14, r.Width.ToString(System.Globalization.CultureInfo.InvariantCulture));
        double y = r.Top + (r.Height / 2);
        Assert.Equal(Cursors.SizeAll, roll.CursorAt(new Point(r.Left + (r.Width / 2), y)));
        Assert.Equal(Cursors.SizeWE, roll.CursorAt(new Point(r.Left + 1, y)));
        Assert.Equal(Cursors.SizeWE, roll.CursorAt(new Point(r.Right - 1, y)));
        Drag(roll, new Point(r.Left + (r.Width / 2), y), new Point(r.Left + (r.Width / 2) + roll.PixelsPerBeat, y));
        Assert.Equal(2.0, roll.AllNotes[0].Start, 6);   // moved, not resized
        Assert.Equal(0.1, roll.AllNotes[0].Length, 6);
        Assert.Single(seen);
    });

    // ---------- the rows ----------

    [Fact]
    public void A_row_has_the_height_that_was_chosen_between_8_and_40_and_every_hit_test_follows() => Sta(() =>
    {
        PianoRollView roll = Laid(Four, out List<string> seen);
        Assert.Equal(RollGesture.FirstRow, roll.RowHeightPixels);
        Assert.Equal(16, Math.Abs(roll.GridSpot(0, 61).Y - roll.GridSpot(0, 60).Y));
        roll.RowHeightPixels = 5;
        Assert.Equal(8, roll.RowHeightPixels);
        roll.RowHeightPixels = 400;
        Assert.Equal(40, roll.RowHeightPixels);
        roll.RowHeightPixels = double.NaN;
        Assert.Equal(16, roll.RowHeightPixels);
        roll.RowHeightPixels = 28;
        Assert.Equal(28, Math.Abs(roll.GridSpot(0, 61).Y - roll.GridSpot(0, 60).Y));
        Rect note = roll.NoteBox(0);
        Assert.True(note.Height > 25, note.Height.ToString(System.Globalization.CultureInfo.InvariantCulture));
        Click(roll, new Point(note.Left + 3, note.Top + 2));   // a pixel near the top of the high row still hits the note
        Assert.Equal([0.0], roll.SelectedNotes.Select(n => n.Start));
        Assert.Empty(seen);
    });

    [Fact]
    public void Changing_the_rows_keeps_the_pitch_under_the_mouse_where_it_was() => Sta(() =>
    {
        PianoRollView roll = Laid(Four, out _);
        double y = roll.GridSpot(0, 60).Y;
        foreach (double height in new[] { 24.0, 40, 12, 9 })
        {
            roll.SetRowHeight(height, y);
            Assert.Equal(y, roll.GridSpot(0, 60).Y, 3);
        }
    });

    [Fact]
    public void A_new_roll_takes_the_height_of_the_setting_and_a_middle_drag_on_the_keys_changes_it() => Sta(() =>
    {
        double before = PianoRollView.RowHeightDefault;
        try
        {
            PianoRollView.RowHeightDefault = 24;
            Assert.Equal(24, new PianoRollView().RowHeightPixels);
            PianoRollView.RowHeightDefault = 1000;
            Assert.Equal(40, new PianoRollView().RowHeightPixels);
            PianoRollView.RowHeightDefault = before;
            PianoRollView roll = Laid(Four, out _);
            List<double> chosen = [];
            PianoRollView.RowHeightChosen += chosen.Add;
            Point keys = roll.KeySpot(60);
            roll.Press(keys, MouseButton.Middle, 1);
            roll.LaneDrag(new Point(keys.X, keys.Y - 40));   // up: higher rows
            roll.LaneUp(new Point(keys.X, keys.Y - 40));
            PianoRollView.RowHeightChosen -= chosen.Add;
            Assert.True(roll.RowHeightPixels > 16);
            Assert.Equal([roll.RowHeightPixels], chosen);
        }
        finally
        {
            PianoRollView.RowHeightDefault = before;
        }
    });

    // ---------- keys and tools ----------

    [Fact]
    public void The_keys_of_the_tools_choose_them_and_the_choice_goes_to_every_listener() => Sta(() =>
    {
        RollTool before = PianoRollView.ToolDefault;
        List<RollTool> told = [];
        PianoRollView.ToolChosen += told.Add;
        try
        {
            PianoRollView roll = Laid(Four, out List<string> seen);
            foreach (RollToolInfo info in RollGesture.Tools)
            {
                Assert.True(roll.RunCommand(info.Command));
                Assert.Equal(info.Tool, roll.Tool);
            }

            Assert.Equal(RollGesture.Tools.Select(t => t.Tool), told);
            Assert.Equal(RollTool.Play, PianoRollView.ToolDefault);
            Assert.Empty(seen);
        }
        finally
        {
            PianoRollView.ToolChosen -= told.Add;
            PianoRollView.ToolDefault = before;
        }
    });

    [Fact]
    public void Ctrl_and_the_arrows_are_an_octave_and_the_value_of_the_lane_has_keys_of_its_own() => Sta(() =>
    {
        PianoRollView roll = Laid(Four, out List<string> seen);
        Assert.False(roll.RunCommand("roll-octave-up"));   // nothing is chosen
        roll.SelectAll();
        Assert.True(roll.RunCommand("roll-octave-up"));
        Assert.True(roll.RunCommand("roll-octave-down"));
        Assert.True(roll.RunCommand("roll-octave-down"));
        Assert.All(roll.AllNotes, n => Assert.Equal(48, n.Pitch));
        Assert.Equal(3, seen.Count);
        Assert.True(roll.RunCommand("roll-lane-up"));
        Assert.True(roll.RunCommand("roll-lane-down-10"));
        Assert.All(roll.AllNotes, n => Assert.Equal(87, n.Velocity));   // 96 + 1 - 10
        PianoRollView top = Laid("1:0:1:127:96", out _);
        top.SelectAll();
        Assert.True(top.RunCommand("roll-octave-up"));   // there is no room: it stays, quietly
        Assert.Equal(127, top.AllNotes[0].Pitch);
    });

    [Fact]
    public void The_view_keys_zoom_time_and_show_the_clip_or_one_four_or_eight_bars() => Sta(() =>
    {
        PianoRollView roll = Laid(Four, out List<string> seen, barCount: 8);
        double grid = 900 - PianoRollView.KeysWidth;
        Assert.True(roll.RunCommand("roll-view-4"));
        Assert.Equal(grid / 16, roll.PixelsPerBeat, 3);
        Assert.True(roll.RunCommand("roll-view-1"));
        Assert.Equal(grid / 4, roll.PixelsPerBeat, 3);
        Assert.True(roll.RunCommand("roll-view-8"));
        Assert.Equal(grid / 32, roll.PixelsPerBeat, 3);
        Assert.True(roll.RunCommand("roll-view-clip"));
        Assert.Equal(grid / 32, roll.PixelsPerBeat, 3);
        Assert.Equal(0, roll.ViewFirstBeat, 3);
        double zoomed = roll.PixelsPerBeat;
        Assert.True(roll.RunCommand("roll-zoom-in"));
        Assert.Equal(zoomed * 1.25, roll.PixelsPerBeat, 3);
        Assert.True(roll.RunCommand("roll-zoom-out"));
        Assert.Equal(zoomed, roll.PixelsPerBeat, 3);
        Assert.False(roll.RunCommand("roll-view-selection"));   // nothing is chosen
        Click(roll, roll.GridSpot(2.2, 60));
        Assert.True(roll.RunCommand("roll-view-selection"));
        Assert.True(roll.PixelsPerBeat > 100 && roll.ViewFirstBeat is > 1 and < 2.1, $"{roll.PixelsPerBeat} {roll.ViewFirstBeat}");
        Assert.Empty(seen);
    });

    [Fact]
    public void A_meter_of_three_four_and_a_meter_that_changes_work_with_every_tool() => Sta(() =>
    {
        PianoRollView three = Laid("1:2:1:60:96 2:0:1:60:96", out List<string> seen, bars: RollBars.Of(3), barCount: 3);
        three.SelectAll();
        Assert.True(three.RunCommand("roll-glue"));   // one note over the bar line, written as tied pieces
        Assert.Equal((1, 2.0), (three.AllNotes.Count, three.AllNotes[0].Length));
        Assert.Contains("tie=", seen[0]);
        const string Song = "composition \"n\" { ample 4  tempo 120  meter 7/8 at 3  master-seed 1 }\n\nmidi-clip notes at 1 for 6 {\n  notes \"1:0:1:60:100\"\n}\n";
        AmpleDocument doc = Parser.Parse(Song, Ample.Docs.SpecRoot.At(global::Ample.Testing.RepoRoot.Folder).LoadSpecData());
        RollBars changing = RollBars.Of(doc.Project, doc.Blocks.First(b => b.Name == "notes"));
        PianoRollView mixed = Laid(string.Empty, out List<string> drawn, RollTool.Draw, bars: changing, barCount: 6);
        Click(mixed, mixed.GridSpot(11.6, 62));   // bar 4 starts at beat 11.5
        Assert.Equal(11.5, mixed.AllNotes[0].Start, 6);
        Assert.Single(drawn);
        List<double> seeks = [];
        mixed.SeekRequested += seeks.Add;
        Click(mixed, new Point(mixed.GridSpot(9.9, 60).X, 10));   // the nearest place of the grid, in the bars it is in
        Assert.Equal(changing.BarsAt(10), seeks[0], 6);
    });

    // ---------- the note window ----------

    [Fact]
    public void A_double_click_on_a_note_opens_its_window_and_the_answer_is_one_change_for_the_whole_selection() => Sta(() =>
    {
        PianoRollView roll = Laid("1:0:1:60:96 1:2:1:64:96", out List<string> seen);
        List<string> keys = [];
        roll.FormAsk = (title, fields) =>
        {
            keys.AddRange(fields.Select(f => f.Key));
            Assert.Equal("C4", fields.First(f => f.Key == "pitch").Value);
            return fields.ToDictionary(f => f.Key, f => f.Value, StringComparer.Ordinal) is { } answer ? Change(answer) : null;
        };
        roll.SelectAll();
        Click(roll, roll.GridSpot(0.3, 60));
        roll.SelectAll();
        Click(roll, roll.GridSpot(0.3, 60), 2);
        Assert.Equal(["pitch", "bar", "beat", "length", "velocity", "pan", "fine", "rel", "cut", "slide", "port"], keys);
        Assert.Single(seen);
        Assert.Equal([62, 66], roll.AllNotes.Select(n => n.Pitch));   // the pitch moved by the same two steps
        Assert.All(roll.AllNotes, n => Assert.Equal(110, n.Velocity));
        Assert.Contains("pan=-20", seen[0]);

        static Dictionary<string, string> Change(Dictionary<string, string> answer)
        {
            answer["pitch"] = "D4";
            answer["velocity"] = "110";
            answer["pan"] = "-20";
            return answer;
        }
    });

    [Fact]
    public void Cancel_in_the_note_window_and_a_read_only_roll_change_nothing() => Sta(() =>
    {
        PianoRollView roll = Laid("1:0:1:60:96", out List<string> seen);
        roll.FormAsk = (_, _) => null;
        Click(roll, roll.GridSpot(0.3, 60), 2);
        Assert.Empty(seen);
        roll.FormAsk = (_, _) => throw new InvalidOperationException("the window must not open");
        int asked = 0;
        roll.EditWanted += () => asked++;
        roll.ReadOnly = true;
        Click(roll, roll.GridSpot(0.3, 60), 2);
        Assert.Equal(1, asked);
        Assert.Empty(seen);
    });

    [Fact]
    public void A_double_click_on_empty_grid_draws_one_note_and_opens_no_window() => Sta(() =>
    {
        PianoRollView roll = Laid(string.Empty, out List<string> seen);
        roll.FormAsk = (_, _) => throw new InvalidOperationException("the window must not open");
        Click(roll, roll.GridSpot(1.1, 62));
        Click(roll, roll.GridSpot(1.1, 62), 2);
        Assert.Single(roll.AllNotes);
        Assert.Single(seen);   // the first click wrote the note, the second only selected it
    });

    // ---------- the note tools of the roll ----------

    [Fact]
    public void Legato_glue_chop_and_strum_are_one_change_each_and_leave_what_cannot_change_alone() => Sta(() =>
    {
        PianoRollView roll = Laid("1:0:0.5:60:96 1:2:0.5:62:96", out List<string> seen);
        Assert.True(roll.ApplyLegato());
        Assert.Equal([2.0, 0.5], roll.AllNotes.Select(n => n.Length));
        Assert.Single(seen);
        Assert.False(roll.ApplyLegato());   // already so: nothing to write
        Assert.Single(seen);
        Assert.False(roll.ApplyStrum(new StrumOptions()));   // no chord
        Assert.True(roll.ApplyChop(new ChopOptions("1/4")));
        Assert.Equal(8, roll.AllNotes.Count);   // four pieces of each note
        Assert.Equal(2, seen.Count);
        roll.SelectAll();
        Assert.True(roll.ApplyGlue());
        Assert.Equal(2, roll.AllNotes.Count);   // the four pieces touch and are one note again
        Assert.Equal(3, seen.Count);
        PianoRollView tied = Laid("1:3:2:60:96;tie=1 2:1:1:60:96;tie=1", out List<string> tiedSeen);   // one note over a bar line
        Assert.Single(tied.AllNotes);
        Assert.False(tied.ApplyChop(new ChopOptions("1/4")));
        Assert.False(tied.ApplyGlue());
        Assert.Empty(tiedSeen);
    });

    [Fact]
    public void Strum_in_the_roll_staggers_a_chord_and_keeps_the_ends() => Sta(() =>
    {
        PianoRollView roll = Laid("1:0:1:60:100 1:0:1:64:100 1:0:1:67:100", out List<string> seen);
        Assert.True(roll.ApplyStrum(new StrumOptions("down", "even", 0.3, 20, true)));
        Assert.Single(seen);
        Assert.Equal([(67, 0.0, 1.0), (64, 0.15, 0.85), (60, 0.3, 0.7)], roll.AllNotes.OrderBy(n => n.Start).Select(n => (n.Pitch, n.Start, n.Length)));
    });

    // ---------- the settings and the look ----------

    [Fact]
    public void The_roll_settings_keep_the_tool_the_row_height_and_the_lanes_and_hold_them_to_known_values()
    {
        RollSettings fresh = new();
        Assert.Equal(("draw", null, null), (fresh.Tool, fresh.RowHeight, fresh.LanesOpen));
        RollSettings odd = new() { Tool = "something", RowHeight = 3, LanesOpen = true };
        odd.Normalize();
        Assert.Equal(("draw", null, true), (odd.Tool, odd.RowHeight, odd.LanesOpen));
        RollSettings good = new() { Tool = "slice", RowHeight = 22 };
        good.Normalize();
        Assert.Equal(("slice", 22.0), (good.Tool, good.RowHeight));
        RollSettings nan = new() { RowHeight = double.NaN };
        nan.Normalize();
        Assert.Null(nan.RowHeight);
    }

    [Fact]
    public void The_lane_under_the_grid_is_about_eighty_pixels_and_has_one_row_of_tabs_for_the_velocity() => Sta(() =>
    {
        Assert.Equal(80, PianoRollView.LaneHeightDefault);
        PianoRollView roll = Laid(Four, out _);
        Assert.Equal(80, roll.LaneHeight);
        Assert.False(roll.TabCenter("mode:curve").HasValue);   // the velocity has no curve: no second row of buttons
        roll.Field = LaneField.X;
        Assert.True(roll.TabCenter("mode:curve").HasValue);
    });

    [Fact]
    public void The_roll_draws_with_no_note_one_note_and_many_at_every_row_height_and_a_narrow_width() => Sta(() =>
    {
        string many = string.Join(' ', Enumerable.Range(0, 40).Select(i => $"{1 + (i / 4)}:{i % 4}:0.5:{48 + (i % 24)}:{40 + (i * 2)}"));
        foreach (string text in new[] { string.Empty, "1:0:1:60:96", many })
        {
            foreach (double height in new[] { 8.0, 16, 40 })
            {
                foreach (double width in new[] { 120.0, 700, 1900 })
                {
                    PianoRollView roll = Laid(text, out _, width: width);
                    roll.RowHeightPixels = height;
                    roll.SelectAll();
                    roll.RunCommand("roll-view-clip");
                    Grid host = (Grid)roll.Parent;
                    RenderTargetBitmap bmp = new((int)width, 420, 96, 96, PixelFormats.Pbgra32);
                    bmp.Render(host);
                    Assert.True(bmp.PixelWidth > 0);
                    roll.UseTool(RollTool.Zoom);
                    roll.Press(roll.GridSpot(1, 60), MouseButton.Left, 1);
                    roll.LaneDrag(roll.GridSpot(3, 50));
                    bmp.Render(host);   // a box that is drawn
                    roll.LaneCancel();
                }
            }
        }
    });

    // ---------- the overview bar ----------

    [Fact]
    public void The_overview_frame_scrolls_when_it_is_dragged_and_zooms_at_its_edges() => Sta(() =>
    {
        PianoRollView roll = Laid(Four, out _, barCount: 8);
        roll.ZoomTime(2);   // the roll shows less than the clip: the frame is smaller than the bar
        RollOverview overview = new(roll);
        Grid host = new() { Width = 900, Height = 16, Children = { overview } };
        host.Measure(new Size(900, 16));
        host.Arrange(new Rect(0, 0, 900, 16));
        host.UpdateLayout();
        (double x, double width) = overview.FrameNow;
        Assert.True(width < 832 && width > 8, width.ToString(System.Globalization.CultureInfo.InvariantCulture));
        double left = PianoRollView.KeysWidth;
        overview.Press(left + x + (width / 2));
        overview.DragTo(left + x + (width / 2) + 100);
        overview.Release();
        Assert.True(roll.ViewFirstBeat > 1, roll.ViewFirstBeat.ToString(System.Globalization.CultureInfo.InvariantCulture));
        double shown = roll.ViewBeats;
        (x, width) = overview.FrameNow;
        overview.Press(left + x + width - 1);   // the right edge: zoom, the left side stays
        overview.DragTo(left + x + width + 80);
        overview.Release();
        Assert.True(roll.ViewBeats > shown);
        Assert.Equal(x, overview.FrameNow.X, 0);
        overview.Press(left + 5);   // a press outside the frame brings it there
        overview.Release();
        Assert.True(roll.ViewFirstBeat < 1);
    });

    [Fact]
    public void The_overview_of_an_empty_clip_and_of_a_clip_without_a_size_does_not_divide_by_nothing() => Sta(() =>
    {
        PianoRollView alone = new();
        RollOverview overview = new(alone);
        overview.Press(5);
        overview.DragTo(50);
        overview.Release();
        PianoRollView roll = Laid(string.Empty, out _);
        RollOverview bar = new(roll);
        bar.Press(PianoRollView.KeysWidth + 10);
        bar.DragTo(PianoRollView.KeysWidth + 400);
        bar.Release();
        Assert.True(roll.ViewFirstBeat >= 0);
    });

    // ---------- the cursors and the status line ----------

    [Fact]
    public void Each_tool_has_a_cursor_and_the_keys_and_the_ruler_have_theirs() => Sta(() =>
    {
        PianoRollView roll = Laid(string.Empty, out _);
        Point grid = roll.GridSpot(3, 62);
        Dictionary<RollTool, Cursor?> seen = [];
        foreach (RollToolInfo info in RollGesture.Tools)
        {
            roll.UseTool(info.Tool);
            seen[info.Tool] = roll.CursorAt(grid);
        }

        Assert.Equal(Cursors.Pen, seen[RollTool.Draw]);
        Assert.Equal(6, seen.Values.Distinct().Count(c => c is not null));
        Assert.Null(seen[RollTool.Select]);
        Assert.Equal(Cursors.Hand, roll.CursorAt(roll.KeySpot(60)));
    });

    [Fact]
    public void The_status_line_names_the_place_of_a_drag_and_the_length_of_a_resize() => Sta(() =>
    {
        PianoRollView roll = Laid("1:1:1:60:96", out _);
        List<string?> said = [];
        roll.StatusLine += said.Add;
        Rect r = roll.NoteBox(0);
        Point middle = new(r.Left + (r.Width / 2), r.Top + (r.Height / 2));
        roll.Press(middle, MouseButton.Left, 1);
        roll.LaneDrag(new Point(middle.X + roll.PixelsPerBeat, middle.Y - 16));
        Assert.Equal("C#4, bar 1 beat 3, 1/16", roll.StatusText);
        roll.LaneUp(new Point(middle.X + roll.PixelsPerBeat, middle.Y - 16));
        Assert.Null(roll.StatusText);
        Assert.Contains(null, said);
    });
}
