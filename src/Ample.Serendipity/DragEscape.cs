using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;

namespace Ample.Serendipity;

/// <summary>A drawn control whose drag Escape takes back (the knobs and faders of the mixer).</summary>
public interface ICancelDrag
{
    /// <summary>Takes back the drag that is going on: the value before it is shown again and nothing is written.</summary>
    /// <returns>True when a drag was taken back, false when none was going on.</returns>
    bool CancelDrag();
}

/// <summary>A field that uses Escape for itself while it has the keyboard (a search field with a text in it empties).</summary>
public interface ITakesEscape
{
    /// <summary>Does what Escape does in this field.</summary>
    /// <returns>True when it did something, false when the key is for the window.</returns>
    bool TakeEscape();
}

/// <summary>
/// Escape during a drag: the window's own shortcuts (Escape is the global stop) run in its PreviewKeyDown, before the control that is dragged sees the key.
/// The window asks the control that has the mouse first, then a hover popup that plays (Play or Loop of a value, whose buttons may hold the focus),
/// then a menu of the Keyboard panel that is open (<see cref="Flyout"/>); only when none of them takes the key does it go to the shortcut.
/// An open list or menu has the mouse too: it closes itself, so the key is left alone.
/// A field that has the keyboard and uses Escape itself (<see cref="ITakesEscape"/>) comes before the global stop.
/// </summary>
public static class DragEscape
{
    /// <summary>Routes a key of the window: Escape takes back a drag of the control that has the mouse; any other case runs the window's own handling.</summary>
    /// <param name="key">The key.</param>
    /// <param name="captured">The element that has the mouse (<see cref="Mouse.Captured"/>), or null.</param>
    /// <param name="shortcut">The window's handling of the key (the global stop for Escape); true when it took the key.</param>
    /// <param name="focused">The element that has the keyboard (<see cref="Keyboard.FocusedElement"/>), or null.</param>
    /// <returns>True when the key was taken.</returns>
    public static bool Route(Key key, IInputElement? captured, Func<bool> shortcut, IInputElement? focused = null)
    {
        ArgumentNullException.ThrowIfNull(shortcut);
        if (key == Key.Escape && captured is ICancelDrag control && control.CancelDrag()) return true;
        if (key == Key.Escape && captured is ComboBox { IsDropDownOpen: true } or MenuBase) return false;
        if (key == Key.Escape && CodeEditor.CloseOpenTip()) return true;
        if (key == Key.Escape && Flyout.ShutOpen()) return true;
        if (key == Key.Escape && focused is ITakesEscape field && field.TakeEscape()) return true;
        return shortcut();
    }
}
