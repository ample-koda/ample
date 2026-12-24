using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;

namespace Ample.Serendipity;

/// <summary>
/// The keys of the main window in a window of its own (issue 38): Space plays and stops there too, and so do the F keys, Undo and the rest. A key that the window or its control uses
/// itself, and typing in a field, always comes first: only what nobody took goes on.
/// </summary>
internal static class WindowKeys
{
    /// <summary>Lets the keys that a window does not use go to the main window that owns it.</summary>
    /// <param name="window">The window.</param>
    public static void Follow(Window window)
    {
        ArgumentNullException.ThrowIfNull(window);
        // Space on a button or a switch that was clicked would press it again: it plays the song. Enter still presses it, and so does Space when the person came there with Tab
        bool byMouse = false;
        window.PreviewMouseDown += (_, _) => byMouse = true;
        window.PreviewKeyDown += (_, e) =>
        {
            if (e.Key == Key.Tab) byMouse = false;
            if (!e.Handled && e.Key == Key.Space && byMouse && TakesSpace(Keyboard.FocusedElement) && Owning(window) is { } main && main.ShortcutFrom(e)) e.Handled = true;
        };
        window.KeyDown += (_, e) =>
        {
            if (!e.Handled && Owning(window) is { } main && GoesOn(e.Key, Keyboard.Modifiers, Keyboard.FocusedElement) && main.ShortcutFrom(e)) e.Handled = true;
        };
    }

    /// <summary>Whether Space would press what has the keyboard: a button, a check box or a switch.</summary>
    /// <param name="focus">What has the keyboard.</param>
    /// <returns>True for such a control.</returns>
    public static bool TakesSpace(IInputElement? focus) => focus is System.Windows.Controls.Primitives.ButtonBase;

    /// <summary>Whether a key may go on to the main window.</summary>
    /// <param name="key">The key.</param>
    /// <param name="modifiers">What is held with it.</param>
    /// <param name="focus">What has the keyboard.</param>
    /// <returns>False for a key that a list, a menu or a field uses, also when it did not say so.</returns>
    public static bool GoesOn(Key key, ModifierKeys modifiers, IInputElement? focus)
    {
        if (focus is System.Windows.Controls.Primitives.TextBoxBase or PasswordBox or MenuItem) return false;
        // a plain letter or digit finds an item in a list; Space chooses it
        return modifiers != ModifierKeys.None || focus is not (ComboBox or ComboBoxItem or ListBoxItem or TreeViewItem) || key is >= Key.F1 and <= Key.F24;
    }

    // the window that owns this one, also when another window of the song stands between them
    private static MainWindow? Owning(Window window)
    {
        for (Window? at = window.Owner; at is not null; at = at.Owner)
        {
            if (at is MainWindow main) return main;
        }

        return null;
    }
}
