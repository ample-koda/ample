using System.Windows;

namespace Ample.Serendipity;

/// <summary>How the board is fitted into the minimap: the board point at the top-left corner and the scale (minimap pixels per board unit).</summary>
/// <param name="X0">The board x at the left edge.</param>
/// <param name="Y0">The board y at the top edge.</param>
/// <param name="Scale">The scale.</param>
public sealed record MiniFrame(double X0, double Y0, double Scale)
{
    /// <summary>A board rectangle in minimap coordinates (relative to the minimap's corner).</summary>
    /// <param name="board">The rectangle on the board.</param>
    /// <returns>The rectangle in the minimap.</returns>
    public Rect ToMini(Rect board) => new((board.X - X0) * Scale, (board.Y - Y0) * Scale, board.Width * Scale, board.Height * Scale);

    /// <summary>A point of the minimap (relative to its corner) as a board point.</summary>
    /// <param name="mini">The point in the minimap.</param>
    /// <returns>The board point.</returns>
    public Point ToBoard(Point mini) => new(X0 + (mini.X / Scale), Y0 + (mini.Y / Scale));
}

/// <summary>
/// The minimap of the board, as the web draws it (drawMini in web/app/canvas.js): every card as a small block in a frame around all of them with a margin of 300, the links as
/// lines, and the part the view shows as a rectangle; a press or drag on it centres the view there. Pure: the board draws and handles the mouse.
/// </summary>
public static class MiniMap
{
    /// <summary>The margin around the cards, in board units (as on the web).</summary>
    public const double Margin = 300;

    /// <summary>The frame that fits the cards into a minimap of this size, or null when there are no cards.</summary>
    /// <param name="cards">The rectangles of the cards on the board.</param>
    /// <param name="width">The width of the minimap.</param>
    /// <param name="height">The height of the minimap.</param>
    /// <returns>The frame.</returns>
    public static MiniFrame? Fit(IEnumerable<Rect> cards, double width, double height)
    {
        ArgumentNullException.ThrowIfNull(cards);
        double x0 = double.MaxValue, y0 = double.MaxValue, x1 = double.MinValue, y1 = double.MinValue;
        bool any = false;
        foreach (Rect r in cards)
        {
            any = true;
            x0 = Math.Min(x0, r.Left);
            y0 = Math.Min(y0, r.Top);
            x1 = Math.Max(x1, r.Right);
            y1 = Math.Max(y1, r.Bottom);
        }

        if (!any || width <= 0 || height <= 0) return null;
        x0 -= Margin;
        y0 -= Margin;
        x1 += Margin;
        y1 += Margin;
        return new MiniFrame(x0, y0, Math.Min(width / (x1 - x0), height / (y1 - y0)));
    }

    /// <summary>The part of the board the view shows, as a board rectangle.</summary>
    /// <param name="panX">The pan of the view (screen x of board 0).</param>
    /// <param name="panY">The pan of the view (screen y of board 0).</param>
    /// <param name="zoom">The zoom.</param>
    /// <param name="viewWidth">The width of the view.</param>
    /// <param name="viewHeight">The height of the view.</param>
    /// <returns>The rectangle.</returns>
    public static Rect Visible(double panX, double panY, double zoom, double viewWidth, double viewHeight) =>
        new(-panX / zoom, -panY / zoom, Math.Max(0, viewWidth) / zoom, Math.Max(0, viewHeight) / zoom);

    /// <summary>The pan that puts a board point in the middle of the view.</summary>
    /// <param name="board">The board point.</param>
    /// <param name="zoom">The zoom.</param>
    /// <param name="viewWidth">The width of the view.</param>
    /// <param name="viewHeight">The height of the view.</param>
    /// <returns>The pan.</returns>
    public static (double PanX, double PanY) CentreOn(Point board, double zoom, double viewWidth, double viewHeight) =>
        ((viewWidth / 2) - (board.X * zoom), (viewHeight / 2) - (board.Y * zoom));
}
