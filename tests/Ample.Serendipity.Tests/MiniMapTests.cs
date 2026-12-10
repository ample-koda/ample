using System.Windows;

namespace Ample.Serendipity.Tests;

/// <summary>The minimap of the board: the cards fitted with a margin, the visible part, and a press that centres the view.</summary>
public sealed class MiniMapTests
{
    [Fact]
    public void The_cards_fit_with_a_margin_of_300_by_the_tighter_side()
    {
        MiniFrame frame = MiniMap.Fit([new Rect(0, 0, 200, 100), new Rect(400, 300, 200, 100)], 180, 120)!;
        // the board from -300,-300 to 900,700: 1200 by 1000; 180/1200 = 0.15 against 120/1000 = 0.12
        Assert.Equal((-300.0, -300.0, 0.12), (frame.X0, frame.Y0, frame.Scale));
        Rect mini = frame.ToMini(new Rect(0, 0, 200, 100));
        Assert.Equal(36, mini.X, 6);
        Assert.Equal(24, mini.Width, 6);
        Assert.Null(MiniMap.Fit([], 180, 120));
        Assert.Null(MiniMap.Fit([new Rect(0, 0, 1, 1)], 0, 120));
    }

    [Fact]
    public void A_point_of_the_minimap_is_the_board_point_under_it_and_the_view_centres_there()
    {
        MiniFrame frame = new(-300, -300, 0.12);
        Point board = frame.ToBoard(new Point(36, 24));
        Assert.Equal(0, board.X, 6);
        Assert.Equal(-100, board.Y, 6);
        (double panX, double panY) = MiniMap.CentreOn(new Point(100, 50), 2, 800, 600);
        Assert.Equal((200.0, 200.0), (panX, panY));
        Rect seen = MiniMap.Visible(panX, panY, 2, 800, 600);
        Assert.Equal(new Point(100, 50), new Point(seen.X + (seen.Width / 2), seen.Y + (seen.Height / 2)));
    }
}
