using System.Windows.Media;

namespace Ample.Serendipity.Tests;

public sealed class DashboardMathTests
{
    [Theory]
    [InlineData(0)]
    [InlineData(0.3)]
    [InlineData(1)]
    public void The_log_scale_round_trips(double position)
    {
        double v = LogScale.ToValue(position, 0, 60000);
        Assert.Equal(position, position == 0 ? 0 : LogScale.ToPosition(v, 0, 60000), 6);
    }

    [Fact]
    public void The_log_scale_ends_at_min_and_max()
    {
        Assert.Equal(0, LogScale.ToValue(0, 0, 60000));
        Assert.Equal(60000, LogScale.ToValue(1, 0, 60000), 6);
        Assert.Equal(1, LogScale.ToPosition(60000, 0, 60000));
    }

    [Fact]
    public void The_envelope_handles_move_the_times_and_the_sustain()
    {
        (double X, double Y)[] p = EnvShape.Points(400, 100, 10, 100, 50, 100);
        Assert.Equal(0, p[0].Y);
        Assert.Equal(50, p[1].Y);
        Assert.Equal(100, p[3].Y);
        (double a, double d, double s, double r) = EnvShape.Drag(1, p[1].X, 25, 400, 100, (10, 100, 50, 100));
        Assert.Equal(10, a);
        Assert.Equal(100, d, 0);
        Assert.Equal(75, s, 6);
        Assert.Equal(100, r);
        Assert.Equal(1, EnvShape.Hit(p, p[1].X + 3, p[1].Y, 10));
        Assert.Equal(-1, EnvShape.Hit(p, 200, 90, 5));
    }

    [Fact]
    public void A_knob_drag_moves_a_hundred_sixty_pixels_per_range_and_shift_is_finer()
    {
        Assert.Equal(0.5, KnobControl.Drag(0.5, 0, false));
        Assert.Equal(1, KnobControl.Drag(0.5, 80, false), 6);
        Assert.Equal(0, KnobControl.Drag(0.1, -500, false));
        Assert.True(KnobControl.Drag(0.5, 40, true) < KnobControl.Drag(0.5, 40, false));
    }

    [Fact]
    public void The_accent_of_a_kind_turns_the_hue_and_keeps_the_rest()
    {
        Color theme = Color.FromRgb(0xD9, 0x1E, 0x8C);
        Assert.Equal(theme, Skin.Accent("op", theme));
        Color shifted = Skin.Accent("filter", theme);
        Assert.NotEqual(theme, shifted);
        Assert.Equal(theme, Skin.Shift(Skin.Shift(theme, 130), 230));
    }

    [Fact]
    public void Wave_points_are_read_changed_and_written()
    {
        Assert.Equal([0, 60, -100], WavePoints.Parse("\"0 60, -300\""));
        Assert.Empty(WavePoints.Parse("0 x"));
        IReadOnlyList<double> v = [0, 50, 0, -50];
        Assert.Equal("\"0 80 0 -50\"", WavePoints.Format(WavePoints.Move(v, 1, 80)));
        // dragging one point leaves the text of the others as it was
        Assert.Equal("\"12.5 41.7 -7.25 100 -0.5\"", WavePoints.Format(WavePoints.Move(WavePoints.Parse("\"12.5 33.333 -7.25 100 -0.5\""), 1, 41.7)));
        Assert.Equal(5, WavePoints.Insert(v, 0.5, 10).Count);
        Assert.Equal(3, WavePoints.Remove(v, 0).Count);
        Assert.Equal(2, WavePoints.Remove([1, 2], 0).Count);
        Assert.Equal(1, WavePoints.Hit(v, WavePoints.X(1, 4, 300), WavePoints.Y(50, 100), 300, 100, 6));
        Assert.Equal(-1, WavePoints.Hit(v, 5, 99, 300, 100, 6));
    }
}
