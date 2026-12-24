using System.Windows;
using System.Windows.Controls.Primitives;
using System.Windows.Input;

namespace Ample.Serendipity;

/// <summary>
/// The keys of a window with a piano roll, the same for a clip and for a channel of a sequencer: the letters of the computer keyboard play while they are on, Space plays and
/// stops what the roll shows, Esc stops it, and the rest are the shortcuts of the main window (Ctrl+Z, Ctrl+Y).
/// </summary>
internal static class RollKeys
{
    /// <summary>Gives a window its keys.</summary>
    /// <param name="window">The window; its owner, or the owner of that one, is the main window.</param>
    /// <param name="playing">Whether what the roll shows plays now.</param>
    /// <param name="toggle">Plays it or stops it.</param>
    /// <param name="stop">Stops it.</param>
    public static void Wire(Window window, Func<bool> playing, Action toggle, Action stop)
    {
        ArgumentNullException.ThrowIfNull(window);
        window.PreviewKeyDown += (_, e) =>
        {
            if (Keyboard.FocusedElement is TextBoxBase) return;
            MainWindow? main = MainOf(window);
            if (main?.TypingKeyDown(e) == true)
            {
                e.Handled = true;   // the letters play here too while they are on
                return;
            }

            if (e.Key == Key.Space && Keyboard.Modifiers == ModifierKeys.None) toggle();
            else if (e.Key == Key.Escape && playing()) stop();
            else if (main?.ShortcutFrom(e) != true) return;
            e.Handled = true;
        };
        window.PreviewKeyUp += (_, e) => e.Handled = MainOf(window)?.TypingKeyUp(e) == true || e.Handled;
        window.Deactivated += (_, _) => MainOf(window)?.ReleaseTypedKeys();
    }

    private static MainWindow? MainOf(Window window)
    {
        for (Window? at = window.Owner; at is not null; at = at.Owner)
        {
            if (at is MainWindow main) return main;
        }

        return null;
    }
}
