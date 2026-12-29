using System.Windows;

namespace Ample.Serendipity;

/// <summary>Moving a view by hand: with the middle button down, what is under the mouse stays under it. The piano roll and the board work the same way.</summary>
internal sealed class HandPan
{
    private Point down;
    private double left, top;

    /// <summary>Gets a value indicating whether the view is held.</summary>
    public bool Held { get; private set; }

    /// <summary>Takes hold of the view.</summary>
    /// <param name="at">The mouse, in a frame that does not scroll along.</param>
    /// <param name="scrollX">The pixels scrolled past sideways.</param>
    /// <param name="scrollY">The pixels scrolled past downwards.</param>
    public void Take(Point at, double scrollX, double scrollY) => (down, left, top, Held) = (at, scrollX, scrollY, true);

    /// <summary>Where the view stands with the mouse here.</summary>
    /// <param name="at">The mouse.</param>
    /// <returns>The pixels scrolled past, not limited.</returns>
    public (double X, double Y) To(Point at) => (left + down.X - at.X, top + down.Y - at.Y);

    /// <summary>Lets the view go.</summary>
    /// <returns>Whether it was held.</returns>
    public bool Drop()
    {
        bool was = Held;
        Held = false;
        return was;
    }
}
