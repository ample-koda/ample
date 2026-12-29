using System.Windows;
using System.Windows.Input;

namespace Ample.Serendipity;

/// <summary>The rows of the view for the scroll bar beside it (<see cref="RowScrollBar"/>).</summary>
public sealed partial class PlaylistView : IRowScroll
{
    private RowScroll shownRows;   // what RowsMoved told last

    /// <inheritdoc/>
    public event Action? RowsMoved;

    private readonly HandPan hand = new();

    /// <summary>Takes hold of the lines: the middle button goes down.</summary>
    /// <param name="at">The mouse.</param>
    internal void TakeHand(Point at)
    {
        hand.Take(at, scrollBars * barWidth, scrollY);
        Cursor = Cursors.ScrollAll;
        CaptureMouse();
    }

    /// <summary>Moves the lines along with the mouse while they are held.</summary>
    /// <param name="at">The mouse.</param>
    /// <returns>Whether they are held.</returns>
    internal bool HandTo(Point at)
    {
        if (!hand.Held) return false;
        (double x, double y) = hand.To(at);
        (scrollBars, scrollY) = (x / barWidth, y);
        ClampScroll();
        InvalidateVisual();
        return true;
    }

    /// <inheritdoc/>
    public RowScroll Rows => new(scrollY, ContentHeight, RoomForRows, RulerHeight, MinimapRect()?.Height ?? 0, LineHeight);

    /// <inheritdoc/>
    public void ScrollRows(double at)
    {
        scrollY = at;
        ClampScroll();
        InvalidateVisual();
    }

    // every redraw comes past here: a scroll, another size or other rows are told once
    private void TellRows()
    {
        RowScroll now = Rows;
        if (shownRows == now) return;
        shownRows = now;
        RowsMoved?.Invoke();
    }
}
