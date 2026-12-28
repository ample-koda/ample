namespace Ample.Serendipity;

/// <summary>A view that draws its own rows and keeps its own scroll position: what a scroll bar beside it needs (<see cref="RowScrollBar"/>).</summary>
public interface IRowScroll
{
    /// <summary>Raised when the position, the height of the rows or the room for them changed.</summary>
    event Action? RowsMoved;

    /// <summary>Gets the rows as they stand now.</summary>
    RowScroll Rows { get; }

    /// <summary>Scrolls the rows.</summary>
    /// <param name="at">The first pixel in view, from the top of the first row; a value outside the rows is limited.</param>
    void ScrollRows(double at);
}

/// <summary>A view with bars that scrolls itself sideways: what a scroll bar under it needs (<see cref="RowScrollBar"/>).</summary>
public interface IBarScroll : IBarView
{
    /// <summary>Gets the bars as they stand now.</summary>
    BarScroll Bars { get; }

    /// <summary>Scrolls the bars.</summary>
    /// <param name="at">The bars scrolled past.</param>
    void ScrollBarsTo(double at);
}

/// <summary>The bars of a view.</summary>
/// <param name="At">The bars scrolled past.</param>
/// <param name="All">The bars of the song.</param>
/// <param name="Shown">The bars there is room for.</param>
/// <param name="Needed">False when something else in the view moves the bars (the minimap), or when there is no room for them.</param>
public readonly record struct BarScroll(double At, double All, double Shown, bool Needed)
{
    /// <summary>Gets how far the bars can scroll: to the end of the song, or to where the view stands when that is later; 0 when no scroll bar is needed.</summary>
    public double Most => !Needed || !MinimapMath.Shown(Shown, 1, All, At) ? 0 : Math.Max(Math.Max(0, All - Shown), At);
}

/// <summary>The rows of a view, in its own pixels.</summary>
/// <param name="At">The first pixel in view.</param>
/// <param name="All">The height of all rows.</param>
/// <param name="Shown">The room for them.</param>
/// <param name="Above">What stands above the rows and does not scroll (the ruler).</param>
/// <param name="Below">What stands under them and does not scroll.</param>
/// <param name="Step">One notch of the wheel.</param>
public readonly record struct RowScroll(double At, double All, double Shown, double Above, double Below, double Step)
{
    /// <summary>Gets how far the rows can scroll; 0 when all are in view.</summary>
    public double Most => Math.Max(0, All - Shown);
}
