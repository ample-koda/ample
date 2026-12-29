namespace Ample.Serendipity;

/// <summary>The bars of the view for what lies above it: the tempo lane (<see cref="TempoLane"/>).</summary>
public sealed partial class PlaylistView : IBarScroll
{
    private (double Width, double Scroll, double Left, double Actual, BarAxis Axis, int SongBars)? shownBars;   // what BarsMoved told last

    /// <inheritdoc/>
    public event Action? BarsMoved;

    /// <inheritdoc/>
    public BarAxis Axis => axis;

    /// <inheritdoc/>
    public double BarsLeft => HeaderWidth;

    /// <inheritdoc/>
    public BarScroll Bars
    {
        get
        {
            double room = Math.Max(0, ActualWidth - HeaderWidth);
            return new(scrollBars, axis.Measures(Math.Max(1, layout.SongBars)), room / barWidth, StudioMaterials.On && room > 0);
        }
    }

    /// <inheritdoc/>
    public void ScrollBarsTo(double at)
    {
        scrollBars = at;
        ClampScroll();
        InvalidateVisual();
    }

    /// <inheritdoc/>
    public double XOfBar(double bar0) => BarX(bar0);

    /// <inheritdoc/>
    public double BarOfX(double x) => BarAt(x);

    // every redraw comes past here: a scroll, a zoom, another size or another song is told once
    private void TellBars()
    {
        (double, double, double, double, BarAxis, int) now = (barWidth, scrollBars, HeaderWidth, ActualWidth, axis, layout.SongBars);
        if (shownBars == now) return;
        shownBars = now;
        BarsMoved?.Invoke();
    }
}
