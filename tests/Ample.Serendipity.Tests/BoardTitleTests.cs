namespace Ample.Serendipity.Tests;

/// <summary>The song title at the top left of the board (owner, 2026-11-29): half more room than before, and a longer title is drawn smaller so it shows whole.</summary>
public sealed class BoardTitleTests
{
    [Theory]
    [InlineData(200, 1.0)]     // fits: drawn as it is
    [InlineData(330, 1.0)]
    [InlineData(440, 0.75)]    // a third too long: three quarters of the size
    [InlineData(2000, 0.6)]    // far too long: not below 60 %, the rest is cut with "…"
    public void A_long_title_is_drawn_smaller_to_fit(double natural, double scale) => Assert.Equal(scale, BlockGraphView.CrumbScale(natural), 3);

    [Fact]
    public void The_title_has_half_more_room_than_before() => Assert.Equal(220 * 1.5, BlockGraphView.CrumbRoom);
}
