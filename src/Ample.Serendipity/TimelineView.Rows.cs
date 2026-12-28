namespace Ample.Serendipity;

/// <summary>The rows of the view for the scroll bar beside it (<see cref="RowScrollBar"/>).</summary>
public sealed partial class TimelineView : IRowScroll
{
    private RowScroll shownRows;   // what RowsMoved told last

    /// <inheritdoc/>
    public event Action? RowsMoved;

    /// <inheritdoc/>
    public RowScroll Rows => new(scrollY, RowsHeight, RoomForRows, RulerHeight, 0, LaneHeight);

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
