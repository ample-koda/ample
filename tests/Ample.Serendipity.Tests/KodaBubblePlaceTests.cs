namespace Ample.Serendipity.Tests;

/// <summary>The bubble stays in the window next to Koda, wherever Koda stands and however small the window is. Pure numbers.</summary>
public sealed class KodaBubblePlaceTests
{
    private const double W = 150, H = 139;

    [Fact]
    public void With_room_above_the_bubble_is_above_Koda_and_is_not_moved()
    {
        KodaBubbleSpot spot = KodaBubblePlace.Of(800, 420, W, H, 1000, 600, 327, 300);
        Assert.Equal((0.0, 0.0, false), (spot.Dx, spot.Dy, spot.Below));
        Assert.Equal(420 - KodaBubblePlace.Gap - KodaBubblePlace.Edge, spot.MaxHeight);   // never higher than the room above Koda: the rest scrolls
    }

    [Fact]
    public void Near_the_left_edge_the_bubble_is_moved_into_the_window()
    {
        KodaBubbleSpot spot = KodaBubblePlace.Of(20, 420, W, H, 1000, 600, 327, 300);
        double left = 20 + W - 327 + spot.Dx;
        Assert.Equal(KodaBubblePlace.Edge, left);
    }

    [Fact]
    public void Near_the_top_the_bubble_hangs_under_Koda()
    {
        KodaBubbleSpot spot = KodaBubblePlace.Of(800, 10, W, H, 1000, 600, 327, 300);
        Assert.True(spot.Below);
        double top = 10 - KodaBubblePlace.Gap - 300 + spot.Dy;   // its own spot is above Koda
        Assert.Equal(10 + H + KodaBubblePlace.Gap, top);
        Assert.True(top + Math.Min(300, spot.MaxHeight) <= 600 - KodaBubblePlace.Edge + 0.001);
    }

    [Fact]
    public void A_long_answer_is_held_to_the_room_there_is()
    {
        KodaBubbleSpot spot = KodaBubblePlace.Of(800, 300, W, H, 1000, 600, 327, 5000);
        Assert.False(spot.Below);
        Assert.Equal(300 - KodaBubblePlace.Gap - KodaBubblePlace.Edge, spot.MaxHeight);
    }

    [Fact]
    public void In_a_small_window_the_bubble_is_no_wider_than_the_window_and_starts_inside_it()
    {
        KodaBubbleSpot spot = KodaBubblePlace.Of(140, 150, W, H, 300, 300, 640, 400);
        Assert.Equal(300 - (2 * KodaBubblePlace.Edge), spot.MaxWidth);
        double shown = Math.Min(640, spot.MaxWidth), high = Math.Min(400, spot.MaxHeight);
        double left = 140 + W - shown + spot.Dx, top = 150 - KodaBubblePlace.Gap - high + spot.Dy;
        Assert.True(left >= KodaBubblePlace.Edge - 0.001 && left + shown <= 300 - KodaBubblePlace.Edge + 0.001, $"left {left}");
        Assert.True(top >= KodaBubblePlace.Edge - 0.001, $"top {top}");
    }

    [Fact]
    public void When_what_must_show_fits_neither_above_nor_under_Koda_the_bubble_lies_over_Koda_inside_the_window()
    {
        KodaBubbleSpot spot = KodaBubblePlace.Of(200, 150, W, H, 380, 320, 327, 400, need: 230);
        Assert.False(spot.Below);
        Assert.Equal(320 - (2 * KodaBubblePlace.Edge), spot.MaxHeight);
        double high = Math.Min(400, spot.MaxHeight), top = 150 - KodaBubblePlace.Gap - high + spot.Dy;
        Assert.Equal(KodaBubblePlace.Edge, top);
        Assert.True(top + high <= 320 - KodaBubblePlace.Edge + 0.001);
    }

    [Theory]
    [InlineData(0, KodaBubblePlace.DefaultWidth)]
    [InlineData(double.NaN, KodaBubblePlace.DefaultWidth)]
    [InlineData(100, KodaBubblePlace.MinWidth)]
    [InlineData(400, 400)]
    [InlineData(5000, KodaBubblePlace.MaxWidth)]
    public void A_width_from_a_person_or_a_file_is_held_to_what_a_bubble_can_be(double asked, double kept) => Assert.Equal(kept, KodaBubblePlace.Width(asked));

    [Fact]
    public void A_height_of_nothing_means_as_high_as_the_window_lets_it_be()
    {
        Assert.Equal(0, KodaBubblePlace.Height(0));
        Assert.Equal(0, KodaBubblePlace.Height(double.NegativeInfinity));
        Assert.Equal(60, KodaBubblePlace.Height(5));
        Assert.Equal(240, KodaBubblePlace.Height(240));
    }
}
