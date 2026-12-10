namespace Ample.Serendipity.Tests;

/// <summary>Wider and narrower bars in the arrangement: a step of 1.2, held between the limits, and the bar under the anchor stays in its place.</summary>
public sealed class ArrangementZoomTests
{
    [Fact]
    public void One_step_wider_is_a_factor_of_1_2_and_the_bar_under_the_anchor_stays()
    {
        (double width, double scroll) = ArrangementZoom.Zoom(28, 10, 280, 1);
        Assert.Equal(28 * 1.2, width, 6);
        Assert.Equal(10 + (280 / 28.0), scroll + (280 / width), 6);   // bar 20 was under the anchor and still is
    }

    [Fact]
    public void One_step_narrower_and_back_gives_the_same_view()
    {
        (double w1, double s1) = ArrangementZoom.Zoom(28, 4, 100, -1);
        (double w2, double s2) = ArrangementZoom.Zoom(w1, s1, 100, 1);
        Assert.Equal(28, w2, 6);
        Assert.Equal(4, s2, 6);
    }

    [Theory]
    [InlineData(239, 5, 240)]
    [InlineData(3.2, -5, 3)]
    [InlineData(double.NaN, 0, 28)]
    [InlineData(28, double.NaN, 28)]
    public void The_width_is_held_between_the_limits(double width, double steps, double expected) =>
        Assert.Equal(expected, ArrangementZoom.Zoom(width, 0, 0, steps).BarWidth, 6);

    [Fact]
    public void An_anchor_at_the_left_edge_keeps_the_left_bar() => Assert.Equal(7, ArrangementZoom.Zoom(28, 7, 0, 3).ScrollBars, 6);

    [Theory]
    [InlineData(28, "28 px")]
    [InlineData(33.6, "34 px")]
    public void The_label_says_the_width(double width, string text) => Assert.Equal(text, ArrangementZoom.Label(width));
}
