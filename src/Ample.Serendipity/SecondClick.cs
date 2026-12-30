using System.Windows;
using System.Windows.Media;

namespace Ample.Serendipity;

/// <summary>
/// The bars above the documents (a MIDI device, Exit preview, source control) take room, so what is under them moves up when one goes, and the Undo of the
/// history lies over the documents. The second click of a double click on such a bar then came down on what was or had moved there: the cross of the tab of
/// the song. It belongs to the bar, so nothing else gets it.
/// </summary>
/// <param name="bars">The bars that come and go.</param>
internal sealed class SecondClick(params FrameworkElement[] bars)
{
    private FrameworkElement? pressed;

    /// <summary>Tells whether a press must go nowhere. Every press of the window has to pass here, the first of a double click too.</summary>
    /// <param name="source">What the press came down on.</param>
    /// <param name="clicks">Which click it is in a row at one place (WPF counts them).</param>
    /// <returns>Whether it is a later click of a row that began on a bar that is not there any more.</returns>
    public bool IsLost(object source, int clicks)
    {
        FrameworkElement? bar = BarOf(source);
        if (clicks <= 1)
        {
            pressed = bar;
            return false;
        }

        return pressed is not null && !ReferenceEquals(bar, pressed);
    }

    private FrameworkElement? BarOf(object source)
    {
        for (DependencyObject? at = source as DependencyObject; at is not null; at = at is Visual ? VisualTreeHelper.GetParent(at) : LogicalTreeHelper.GetParent(at))
        {
            if (at is FrameworkElement element && bars.Contains(element)) return element;
        }

        return null;
    }
}
