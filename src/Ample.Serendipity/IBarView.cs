namespace Ample.Serendipity;

/// <summary>A view with the bars of the song on its horizontal axis: what a lane above it asks to put its own things on the same bars.</summary>
public interface IBarView
{
    /// <summary>Raised when the bars lie elsewhere: another zoom or scroll, another width, or another song.</summary>
    event Action? BarsMoved;

    /// <summary>Gets the bars of the song that is shown.</summary>
    BarAxis Axis { get; }

    /// <summary>Gets the x where the bars start, right of the names of the lanes.</summary>
    double BarsLeft { get; }

    /// <summary>The x of a bar.</summary>
    /// <param name="bar0">The bar, from 0, with a fraction.</param>
    /// <returns>The x; it can lie outside the view.</returns>
    double XOfBar(double bar0);

    /// <summary>The bar at an x.</summary>
    /// <param name="x">The x.</param>
    /// <returns>The bar, from 0, with a fraction.</returns>
    double BarOfX(double x);
}
