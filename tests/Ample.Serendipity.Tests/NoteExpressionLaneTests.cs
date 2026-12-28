using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace Ample.Serendipity.Tests;

/// <summary>The lane of the roll under the grid edits the expression marks of the notes (ID07): the text it writes, the keys, and pictures (written only when AMPLE_SHOTS_DIR is set).</summary>
public sealed class NoteExpressionLaneTests
{
    private static readonly double[] Widths = [300.0, 760.0];
    private static readonly bool[] Both = [false, true];
    private static readonly double[] Scales = [1.0, 1.5];
    private const string CurveNotes = "1:0:2:60:100;x=20;xcurve=auto(0:20,0.5:80,1.5:40);ycurve=auto(0:0,2:100)"
        + ";pressurecurve=auto(0:10,1:90);timbrecurve=auto(0:50,1:100,2:10)"
        + ";pitchcurve=auto(0:0,0.5:300,1:-200,2:0);gain=-60"
        + " 1:2:1:67:100;x=70;xcurve=auto(0:70,1:10);pitchcurve=auto(0:-100,1:200)"
        + " 2:0:2:64:90;timbre=30";
    private const string Notes = "1:0:1:60:100;x=80 1:1:1:64:100;timbre=20;gain=-60 1:2:1:67:100;tie=3 2:0:2:60:90";

    [Theory]
    [InlineData(";tie=3", "x", 40, 0, ";x=40;tie=3")]
    [InlineData(";x=40;tie=3", "x", 0, 0, ";tie=3")]
    [InlineData("", "timbre", 50, 50, "")]
    [InlineData(";gain=-30;x=5", "gain", 120, 0, ";x=5;gain=120")]
    public void A_mark_is_written_in_the_order_of_the_language_and_left_out_at_its_default(string marks, string key, int value, int fallback, string expected) =>
        Assert.Equal(expected, NoteExpressionLane.Set(marks, key, value, fallback));

    [Fact]
    public void A_mark_is_read_with_its_default_for_a_note_without_it()
    {
        Assert.Equal(-60, NoteExpressionLane.Get(";x=1;gain=-60", "gain", 0));
        Assert.Equal(50, NoteExpressionLane.Get(";x=1", "timbre", 50));
    }

    private static void Sta(Action work)
    {
        Exception? failed = null;
        WpfThread.Run(() => { try { work(); } catch (Exception ex) { failed = ex; } });
        Assert.Null(failed);
    }

    private static PianoRollView Laid(string notes, double width, out List<string> changes)
    {
        PianoRollView roll = new() { Width = width, Height = 360 };
        List<string> seen = [];
        roll.NotesChanged += t => seen.Add(t);
        roll.Show(notes, 4, 2);
        Grid host = new() { Width = width, Height = 360 };
        host.Children.Add(roll);
        host.Measure(new Size(width, 360));
        host.Arrange(new Rect(0, 0, width, 360));
        host.UpdateLayout();
        changes = seen;
        return roll;
    }

    private static List<(long Micro, int Value)> CurveOfFirstNote(string text, LaneField field) => NoteExpressionLane.ReadCurve(NotesText.Parse(text).Notes[0].Marks, field);

    [Fact]
    public void The_keys_pick_a_field_and_change_the_selected_notes_and_the_text_follows()
    {
        Sta(() =>
        {
            PianoRollView roll = Laid(Notes, 760, out List<string> seen);
            roll.SelectAll();
            Assert.Equal(LaneField.Velocity, roll.Field);
            roll.CycleField(1);
            Assert.Equal(LaneField.X, roll.Field);
            Assert.True(roll.NudgeLane(10));
            Assert.Contains("1:0:1:60:100;x=90", seen[^1], StringComparison.Ordinal);
            Assert.Contains("1:1:1:64:100;x=10;timbre=20;gain=-60", seen[^1], StringComparison.Ordinal);
            Assert.Contains("1:2:1:67:100;x=10;tie=3", seen[^1], StringComparison.Ordinal);
            while (roll.Field != LaneField.Gain) roll.CycleField(1);
            Assert.True(roll.NudgeLane(-1000));
            Assert.Contains(";gain=-240", seen[^1], StringComparison.Ordinal);
            roll.CycleField(1);
            Assert.Equal(LaneField.Pitch, roll.Field);
            roll.CycleField(1);
            Assert.Equal(LaneField.Velocity, roll.Field);
            Assert.True(roll.NudgeLane(5));
            Assert.Contains("2:0:2:60:95", seen[^1], StringComparison.Ordinal);
        });
    }

    [Fact]
    public void A_drag_in_the_lane_sets_the_value_of_a_bar_with_one_change_and_a_double_click_resets_it()
    {
        Sta(() =>
        {
            PianoRollView roll = Laid("1:0:1:60:100", 760, out List<string> seen);
            roll.Field = LaneField.X;
            roll.LaneDown(roll.LaneSpot(0.02, 0), System.Windows.Input.ModifierKeys.None, 1);
            roll.LaneDrag(roll.LaneSpot(0.02, 40));
            roll.LaneDrag(roll.LaneSpot(0.02, 70));
            roll.LaneUp(roll.LaneSpot(0.02, 70));
            Assert.Single(seen);
            int x = NoteExpressionLane.Get(NotesText.Parse(seen[0]).Notes[0].Marks, "x", 0);
            Assert.InRange(x, 67, 73);
            roll.LaneDown(roll.LaneSpot(0.02, x), System.Windows.Input.ModifierKeys.None, 2);
            Assert.Equal(2, seen.Count);
            Assert.DoesNotContain("x=", seen[1], StringComparison.Ordinal);
        });
    }

    [Fact]
    public void The_tabs_and_buttons_of_the_lane_work_with_a_click()
    {
        Sta(() =>
        {
            PianoRollView roll = Laid(Notes, 300, out _);
            void Click(string id) => roll.LaneDown(roll.TabCenter(id)!.Value, System.Windows.Input.ModifierKeys.None, 1);
            Click("field:Timbre");
            Assert.Equal(LaneField.Timbre, roll.Field);
            Assert.False(roll.CurveMode);
            Click("mode:curve");
            Assert.True(roll.CurveMode);
            Click("mode:bars");
            Assert.False(roll.CurveMode);
            Click("field:Gain");
            Click("field:Pitch");
            Assert.True(roll.PitchZoom);    // no points, so every point fits: it starts zoomed
            Click("zoom");
            Assert.False(roll.PitchZoom);
            Click("field:Y");
            Assert.Null(roll.TabCenter("zoom"));   // a button that does not apply is not there
            Click("field:Gain");
            Assert.Null(roll.TabCenter("mode:curve"));
            Click("field:Pitch");
            Assert.Null(roll.TabCenter("mode:bars"));
            Assert.NotNull(roll.TabCenter("zoom"));
        });
    }

    [Fact]
    public void A_curve_is_drawn_with_the_mouse_in_the_lane_one_change_per_gesture()
    {
        Sta(() =>
        {
            PianoRollView roll = Laid("1:0:2:60:100;x=20", 760, out List<string> seen);
            roll.Field = LaneField.X;
            roll.CurveMode = true;
            // a press inside the note adds a point there (and the base point at the start), the drag moves it, the release is one change
            roll.LaneDown(roll.LaneSpot(1.0, 20), System.Windows.Input.ModifierKeys.None, 1);
            roll.LaneDrag(roll.LaneSpot(1.0, 60));
            roll.LaneDrag(roll.LaneSpot(1.5, 90));
            roll.LaneUp(roll.LaneSpot(1.5, 90));
            Assert.Single(seen);
            List<(long Micro, int Value)> points = CurveOfFirstNote(seen[0], LaneField.X);
            Assert.Equal(2, points.Count);
            Assert.Equal((0L, 20), points[0]);
            Assert.InRange(points[1].Micro, 1_450_000, 1_550_000);
            Assert.InRange(points[1].Value, 87, 93);
            Assert.Contains(";x=20;xcurve=auto(0:20,", seen[0], StringComparison.Ordinal);   // the value of the note stays the base
            // a second point after the first, then the first one moves but not past its neighbour
            roll.LaneDown(roll.LaneSpot(1.9, 10), System.Windows.Input.ModifierKeys.None, 1);
            roll.LaneUp(roll.LaneSpot(1.9, 10));
            Assert.Equal(2, seen.Count);
            Assert.Equal(3, CurveOfFirstNote(seen[1], LaneField.X).Count);
            roll.LaneDown(roll.LaneSpot(1.5, 90), System.Windows.Input.ModifierKeys.None, 1);
            roll.LaneDrag(roll.LaneSpot(1.95, 40));
            roll.LaneUp(roll.LaneSpot(1.95, 40));
            List<(long Micro, int Value)> moved = CurveOfFirstNote(seen[2], LaneField.X);
            Assert.True(moved[1].Micro <= moved[2].Micro);
            // a double click takes a point away; Escape during a drag leaves the curve as it was
            roll.LaneDown(roll.LaneSpot(1.95, 40), System.Windows.Input.ModifierKeys.None, 2);
            Assert.Equal(2, CurveOfFirstNote(seen[3], LaneField.X).Count);
            roll.LaneDown(roll.LaneSpot(0.0, 20), System.Windows.Input.ModifierKeys.None, 1);
            roll.LaneDrag(roll.LaneSpot(0.0, 95));
            roll.LaneCancel();
            Assert.Equal(4, seen.Count);
        });
    }

    [Fact]
    public void The_pitch_lane_has_a_curve_only_and_the_keys_add_a_point_move_the_curve_and_clear_it()
    {
        Sta(() =>
        {
            PianoRollView roll = Laid("1:0:2:60:100", 760, out List<string> seen);
            roll.Field = LaneField.Pitch;
            roll.PitchZoom = false;
            roll.LaneDown(roll.LaneSpot(1.0, 300), System.Windows.Input.ModifierKeys.None, 1);
            roll.LaneUp(roll.LaneSpot(1.0, 300));
            List<(long Micro, int Value)> points = CurveOfFirstNote(seen[^1], LaneField.Pitch);
            Assert.Equal(2, points.Count);
            Assert.Equal((0L, 0), points[0]);
            Assert.InRange(points[1].Value, 290, 310);
            roll.SelectAll();
            Assert.True(roll.NudgeLane(-100));
            Assert.InRange(CurveOfFirstNote(seen[^1], LaneField.Pitch)[0].Value, -101, -99);
            Assert.True(roll.AddCurvePoint());
            Assert.Equal(3, CurveOfFirstNote(seen[^1], LaneField.Pitch).Count);
            Assert.True(roll.ClearCurves());
            Assert.DoesNotContain("pitchcurve", seen[^1], StringComparison.Ordinal);
            roll.PitchZoom = true;   // the zoom shows 200 cents either way: a press at 150 cents gives 150
            roll.LaneDown(roll.LaneSpot(1.0, 150), System.Windows.Input.ModifierKeys.None, 1);
            roll.LaneUp(roll.LaneSpot(1.0, 150));
            Assert.InRange(CurveOfFirstNote(seen[^1], LaneField.Pitch)[1].Value, 145, 155);
        });
    }

    [Fact]
    public void The_top_edge_of_the_lane_is_dragged_to_resize_it_within_limits()
    {
        Sta(() =>
        {
            PianoRollView roll = Laid(Notes, 760, out _);
            double start = roll.LaneHeight;
            Assert.Equal(PianoRollView.LaneHeightDefault, start);
            List<double> saved = [];
            void Remember(double h) => saved.Add(h);
            PianoRollView.LaneHeightChanged += Remember;
            try
            {
                roll.LaneDown(new Point(300, 360 - start - 20), System.Windows.Input.ModifierKeys.None, 1);   // the grid bottom edge
                roll.LaneDrag(new Point(300, 360 - 160));
                roll.LaneUp(new Point(300, 360 - 160));
                Assert.Equal(160, roll.LaneHeight, 3);
                Assert.Equal([160d], saved);
                roll.LaneDown(new Point(300, 360 - 160 - 20), System.Windows.Input.ModifierKeys.None, 1);
                roll.LaneDrag(new Point(300, 0));
                roll.LaneUp(new Point(300, 0));
                Assert.InRange(roll.LaneHeight, 160, 180);   // at most half of the roll
                roll.LaneHeight = 10;
                Assert.Equal(80, roll.LaneHeight);
            }
            finally
            {
                PianoRollView.LaneHeightChanged -= Remember;
            }
        });
    }

    [Fact]
    public void The_gain_bars_run_from_the_zero_line_and_there_is_none_at_zero()
    {
        Sta(() =>
        {
            PianoRollView roll = Laid("1:0:1:60:100;gain=60 1:1:1:60:100 1:2:1:60:100;gain=-120", 760, out _);
            roll.Field = LaneField.Gain;
            Point zero = roll.LaneSpot(0, 0);
            Rect up = roll.BarOf(0), flat = roll.BarOf(1), down = roll.BarOf(2);
            Assert.Equal(zero.Y, up.Bottom, 3);
            Assert.True(up.Height > 5);
            Assert.True(flat.Height < 0.5);
            Assert.Equal(zero.Y, down.Top, 3);
            Assert.True(down.Height > up.Height);
        });
    }

    [Fact]
    public void The_lane_with_every_field_and_a_curve_is_drawn_whole()
    {
        string? dir = Environment.GetEnvironmentVariable("AMPLE_SHOTS_DIR");
        if (string.IsNullOrEmpty(dir)) return;
        Sta(() =>
        {
            Directory.CreateDirectory(dir);
            foreach (double width in Widths)
            {
                foreach (double scale in Scales)
                {
                    foreach (LaneField field in NoteExpressionLane.Fields)
                    {
                        foreach (bool curves in Both)
                        {
                            if (curves && NoteExpressionLane.CurveKey(field) is null) continue;
                            PianoRollView roll = new() { Width = width, Height = 360 };
                            roll.Show(CurveNotes, 4, 2);
                            roll.Field = field;
                            roll.CurveMode = curves;
                            roll.SelectAll();
                            Grid host = new() { Width = width, Height = 360, LayoutTransform = new ScaleTransform(scale, scale) };
                            host.Children.Add(roll);
                            host.Measure(new Size(width * scale, 360 * scale));
                            host.Arrange(new Rect(0, 0, host.DesiredSize.Width, host.DesiredSize.Height));
                            host.UpdateLayout();
                            RenderTargetBitmap bmp = new((int)Math.Ceiling(host.DesiredSize.Width), (int)Math.Ceiling(host.DesiredSize.Height), 96, 96, PixelFormats.Pbgra32);
                            bmp.Render(host);
                            PngBitmapEncoder png = new();
                            png.Frames.Add(BitmapFrame.Create(bmp));
                            string kind = field.ToString().ToLowerInvariant() + (curves ? "-curve" : string.Empty);
                            using FileStream file = File.Create(Path.Combine(dir, $"note-expression-lane-{kind}-w{width:0}-{scale * 100:0}.png"));
                            png.Save(file);
                        }
                    }
                }
            }
        });
    }
}
