namespace Ample.Serendipity;

/// <summary>The rows of the view for the scroll bar beside it (<see cref="RowScrollBar"/>).</summary>
public sealed partial class PianoRollView : IRowScroll
{
    private RowScroll shownRows;   // what RowsMoved told last

    /// <inheritdoc/>
    public event Action? RowsMoved;

    /// <inheritdoc/>
    public RowScroll Rows => new(scrollY, 128 * RowHeight, GridHeight, RulerHeight, laneHeight, RowHeight * 3);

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
