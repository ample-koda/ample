namespace Ample.Serendipity;

/// <summary>The bars of the view for what lies above it: the tempo lane (<see cref="TempoLane"/>).</summary>
public sealed partial class PlaylistView : IBarView
{
    private (double Width, double Scroll, double Left, double Actual, BarAxis Axis)? shownBars;   // what BarsMoved told last

    /// <inheritdoc/>
    public event Action? BarsMoved;

    /// <inheritdoc/>
    public BarAxis Axis => axis;

    /// <inheritdoc/>
    public double BarsLeft => HeaderWidth;

    /// <inheritdoc/>
    public double XOfBar(double bar0) => BarX(bar0);

    /// <inheritdoc/>
    public double BarOfX(double x) => BarAt(x);

    // every redraw comes past here: a scroll, a zoom, another size or another song is told once
    private void TellBars()
    {
        (double, double, double, double, BarAxis) now = (barWidth, scrollBars, HeaderWidth, ActualWidth, axis);
        if (shownBars == now) return;
        shownBars = now;
        BarsMoved?.Invoke();
    }
}
