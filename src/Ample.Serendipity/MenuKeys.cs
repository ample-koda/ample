using System.Windows.Automation;
using System.Windows.Controls;

namespace Ample.Serendipity;

/// <summary>
/// Writes the keys of the key map next to the menu items (a menu item names its command with Tag="keys:id") and gives the same text to UI Automation as the
/// item's AcceleratorKey, so a screen reader and the UI tests see the shortcut of a menu item (a WPF menu item does not report its InputGestureText by itself;
/// plan/agent-findings/native-remarks-studio.md, Z11).
/// </summary>
public static class MenuKeys
{
    /// <summary>Updates <paramref name="item"/> and every menu item below it; <paramref name="keysOf"/> gives the keys of a command id ("" for none).</summary>
    public static void Show(MenuItem item, Func<string, string> keysOf)
    {
        if (item.Tag is string tag && tag.StartsWith("keys:", StringComparison.Ordinal)) item.InputGestureText = keysOf(tag[5..]);
        // also an item whose keys are written in the XAML: what the menu shows is what UI Automation reports
        AutomationProperties.SetAcceleratorKey(item, item.InputGestureText ?? string.Empty);
        foreach (MenuItem child in item.Items.OfType<MenuItem>()) Show(child, keysOf);
    }
}
