using System.Windows;

namespace Ample.Serendipity.Tests;

/// <summary>The segment shapes in the automation editor (plan ID13): the model keeps them, draws them as the engine joins them and the plot sets them.</summary>
public sealed class AutomationShapeModelTests
{
    private const string Text = "auto(1:0 exp 40, 3:100 hold, 5:20 sine 4, 7:80)";

    [Fact]
    public void Shapes_are_read_and_written_back_as_they_were()
    {
        IReadOnlyList<AutoPoint> points = AutomationModel.Parse(Text)!;
        Assert.Equal(["exp 40", "hold", "sine 4", string.Empty], points.Select(p => p.Shape));
        Assert.Equal(Text, AutomationModel.Format(points));
        Assert.Equal("auto(1:0, 3:100)", AutomationModel.Format(AutomationModel.Parse("auto(1:0 linear, 3:100)")!));
        Assert.Equal("auto(1:0, 3:100)", AutomationModel.Format(AutomationModel.Parse("auto(1:0, 3:100)")!));
    }

    [Theory]
    [InlineData("auto(1:0 wobble, 3:100)")]
    [InlineData("auto(1:0 exp 500, 3:100)")]
    [InlineData("auto(1:0 sine 0, 3:100)")]
    public void A_shape_the_engine_refuses_is_a_text_the_editor_does_not_show(string text)
    {
        Assert.Null(AutomationModel.Parse(text));
        Assert.True(AutomationModel.Unreadable(text));
    }

    [Fact]
    public void A_move_keeps_the_way_to_the_next_point()
    {
        IReadOnlyList<AutoPoint> points = AutomationModel.Parse(Text)!;
        IReadOnlyList<AutoPoint> moved = AutomationModel.Move(points, 1, new AutoPoint(3.5, 90));
        Assert.Equal("hold", moved.First(p => p.Bar == 3.5).Shape);
    }

    [Fact]
    public void A_shaped_segment_is_drawn_as_the_engine_joins_it()
    {
        IReadOnlyList<AutoPoint> points = AutomationModel.Parse("auto(1:0 hold, 3:100)")!;
        Assert.Equal(0, AutomationModel.ValueAt(points, 2.9));
        Assert.Equal(100, AutomationModel.ValueAt(points, 3));
        IReadOnlyList<(double Bar, double Value)> path = AutomationModel.SegmentPath(AutomationModel.Parse("auto(1:0 stairs 3, 3:100)")!, 0);
        Assert.Equal((1, 0), path[0]);
        Assert.Equal((3, 100), path[^1]);
        Assert.Equal([0.0, 50.0, 100.0], path.Select(p => p.Value).Distinct());
        Assert.Equal(2, AutomationModel.SegmentPath(AutomationModel.Parse("auto(1:0, 3:100)")!, 0).Count);
    }

    [Fact]
    public void The_tension_that_a_drag_sets_gives_back_the_curve_where_the_mouse_is()
    {
        foreach (int tension in new[] { -80, -30, 20, 60 })
        {
            int share = Ample.Audio.Engine.AutomationShapes.Exp(32768, tension);
            Assert.InRange(AutomationModel.TensionFor("exp", 0.5, share / 65536.0), tension - 2, tension + 2);
        }

        int s = Ample.Audio.Engine.AutomationShapes.SCurve(16384, 40);
        Assert.InRange(AutomationModel.TensionFor("s", 0.25, s / 65536.0), 38, 42);
    }

    [Fact]
    public void WithShape_sets_and_clears_the_shape_and_refuses_what_is_not_one()
    {
        IReadOnlyList<AutoPoint> points = AutomationModel.Parse("auto(1:0, 3:100, 5:0)")!;
        Assert.Equal("pulse 4 25", AutomationModel.WithShape(points, 0, "pulse 4 25")[0].Shape);
        Assert.Equal(string.Empty, AutomationModel.WithShape(AutomationModel.WithShape(points, 0, "hold"), 0, "linear")[0].Shape);
        Assert.Same(points, AutomationModel.WithShape(points, 0, "wobble"));
        Assert.Same(points, AutomationModel.WithShape(points, 9, "hold"));
    }

    private static void OnUiThread(Action run)
    {
        Exception? failed = null;
        WpfThread.Run(() => { try { run(); } catch (Exception ex) { failed = ex; } });
        Assert.Null(failed);
    }

    [Fact]
    public void The_plot_sets_the_shape_of_the_chosen_segment_and_finds_a_segment_under_a_place()
    {
        OnUiThread(() =>
        {
            AutoPlot plot = new(new AutoRange(0, 100, "%"), AutomationModel.Parse("auto(1:0, 9:100)")!, 16);
            int changes = 0;
            plot.Changed += () => changes++;
            Assert.Equal(("linear", string.Empty), plot.ChosenShape());
            Assert.False(plot.SetShape(1, "hold"));   // the last point has no segment
            Assert.False(plot.SetShape(0, "wobble"));
            Assert.True(plot.SetShape(0, "exp 40"));
            Assert.Equal(("exp", "40"), plot.ChosenShape());
            Assert.Equal(1, changes);
            Assert.Equal("auto(1:0 exp 40, 9:100)", AutomationModel.Format(plot.Points));
            double bar = 5;
            double value = AutomationModel.ValueAt(plot.Points, bar)!.Value;
            Assert.Equal(0, plot.SegmentAt(new Point(plot.XOf(bar), plot.YOf(value))));
            Assert.Equal(-1, plot.SegmentAt(new Point(plot.XOf(bar), plot.YOf(value) + 40)));
            Assert.Equal(-1, plot.SegmentAt(new Point(plot.XOf(1), plot.YOf(0))));   // on a point
            Assert.True(plot.SetShape(0, "linear"));
            Assert.Equal("auto(1:0, 9:100)", AutomationModel.Format(plot.Points));
        });
    }
}
