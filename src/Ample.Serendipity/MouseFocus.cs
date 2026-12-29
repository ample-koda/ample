using System.Windows;

namespace Ample.Serendipity;

/// <summary>
/// The keyboard focus for a view that was clicked. WPF scrolls what gets the focus into view, from its top left: a view that is larger than the page it scrolls in then jumps
/// between the press and the release, and the click ends on something else. Who clicks sees the place already.
/// </summary>
internal static class MouseFocus
{
    /// <summary>Gives a view the keyboard focus and leaves the page where it is.</summary>
    /// <param name="view">The view that was clicked.</param>
    public static void Take(FrameworkElement view)
    {
        ArgumentNullException.ThrowIfNull(view);
        static void Stay(object sender, RequestBringIntoViewEventArgs e) => e.Handled = true;
        view.RequestBringIntoView += Stay;
        try
        {
            view.Focus();
        }
        finally
        {
            view.RequestBringIntoView -= Stay;
        }
    }
}
