using System.Windows;
using System.Windows.Input;

namespace Ample.Serendipity;

/// <summary>A drawn control whose drag Escape takes back (the knobs and faders of the mixer).</summary>
public interface ICancelDrag
{
    /// <summary>Takes back the drag that is going on: the value before it is shown again and nothing is written.</summary>
    /// <returns>True when a drag was taken back, false when none was going on.</returns>
    bool CancelDrag();
}

/// <summary>
/// Escape during a drag: the window's own shortcuts (Escape is the global stop) run in its PreviewKeyDown, before the control that is dragged sees the key.
/// The window asks the control that has the mouse first, then a hover popup that plays (Play or Loop of a value, whose buttons may hold the focus),
/// then a menu of the Keyboard panel that is open (<see cref="Flyout"/>); only when none of them takes the key does it go to the shortcut.
/// </summary>
public static class DragEscape
{
    /// <summary>Routes a key of the window: Escape takes back a drag of the control that has the mouse; any other case runs the window's own handling.</summary>
    /// <param name="key">The key.</param>
    /// <param name="captured">The element that has the mouse (<see cref="Mouse.Captured"/>), or null.</param>
    /// <param name="shortcut">The window's handling of the key (the global stop for Escape); true when it took the key.</param>
    /// <returns>True when the key was taken.</returns>
    public static bool Route(Key key, IInputElement? captured, Func<bool> shortcut)
    {
        ArgumentNullException.ThrowIfNull(shortcut);
        if (key == Key.Escape && captured is ICancelDrag control && control.CancelDrag()) return true;
        if (key == Key.Escape && CodeEditor.CloseOpenTip()) return true;
        if (key == Key.Escape && Flyout.ShutOpen()) return true;
        return shortcut();
    }
}
