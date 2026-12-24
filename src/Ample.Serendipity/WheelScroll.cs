using System.Diagnostics;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;

namespace Ample.Serendipity;

/// <summary>
/// Keeps a scroll a scroll (issue 83): the wheel that began beside a knob and moves the page until a knob lies under the mouse turns nothing, until the wheel has rested. The web has the same rule in
/// <c>web/app/studio/knob.js</c>.
/// </summary>
internal static class WheelScroll
{
    /// <summary>How long the wheel has to rest, in milliseconds.</summary>
    public const long RestMs = 300;

    private static long last = long.MinValue / 2;

    static WheelScroll() => EventManager.RegisterClassHandler(typeof(ScrollViewer), UIElement.PreviewMouseWheelEvent, new MouseWheelEventHandler(Seen), handledEventsToo: true);

    /// <summary>Starts looking at the wheel in every page that scrolls.</summary>
    public static void Watch()
    {
        // the static constructor does it, once
    }

    /// <summary>Notes a notch of the wheel that is no turn of a knob.</summary>
    /// <param name="nowMs">The time.</param>
    public static void Scrolled(long nowMs) => last = nowMs;

    /// <summary>Whether a notch over a knob still belongs to a scroll; it then makes the scroll last longer.</summary>
    /// <param name="nowMs">The time.</param>
    /// <returns>True when the knob must not turn.</returns>
    public static bool Holds(long nowMs)
    {
        if (nowMs - last >= RestMs) return false;
        last = nowMs;
        return true;
    }

    /// <summary>The time these are counted in.</summary>
    /// <returns>Milliseconds.</returns>
    public static long Now() => Stopwatch.GetTimestamp() / (Stopwatch.Frequency / 1000);

    private static void Seen(object sender, MouseWheelEventArgs e)
    {
        for (DependencyObject? at = e.OriginalSource as DependencyObject; at is not null; at = at is Visual ? VisualTreeHelper.GetParent(at) : null)
        {
            if (at is KnobControl) return;
        }

        Scrolled(Now());
    }
}
