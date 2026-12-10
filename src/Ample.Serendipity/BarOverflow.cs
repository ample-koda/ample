using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Media;

namespace Ample.Serendipity;

/// <summary>
/// The items of the » menu for a zone of the bar that folded: one item per button of the zone, with the button's name, its check and its state, that does
/// what a click on the button does (a toggle flips, then the button's own Click handlers run); a zone without buttons (the audio meter) is one line
/// with what it shows.
/// </summary>
public static class BarOverflow
{
    /// <summary>The menu items of a folded zone.</summary>
    /// <param name="zone">The zone.</param>
    /// <returns>The items, in the order of the buttons.</returns>
    public static IReadOnlyList<MenuItem> Items(UIElement zone)
    {
        ArgumentNullException.ThrowIfNull(zone);
        List<MenuItem> items = [];
        foreach (ButtonBase button in Buttons(zone))
        {
            string name = AutomationProperties.GetName(button);
            if (string.IsNullOrEmpty(name) || button.Visibility == Visibility.Collapsed) continue;   // a hidden button (the Playlist, by its setting) is not offered
            MenuItem item = new() { Header = name, IsEnabled = button.IsEnabled, ToolTip = button.ToolTip };
            if (button is ToggleButton toggle)
            {
                item.IsCheckable = true;
                item.IsChecked = toggle.IsChecked == true;
            }

            item.Click += (_, _) => Press(button);
            items.Add(item);
        }

        if (items.Count == 0 && Find<AudioLoadMeter>(zone) is { } meter) items.Add(new MenuItem { Header = meter.HintText, IsEnabled = false });
        if (items.Count == 0 && Find<Slider>(zone) is { } slider && AutomationProperties.GetName(slider) is { Length: > 0 } title) items.Add(Volume(slider, title));
        return items;
    }

    /// <summary>A slider of a folded zone (the listening volume) as a menu item with a few steps; the one in use is checked.</summary>
    /// <param name="slider">The slider.</param>
    /// <param name="title">Its name.</param>
    /// <returns>The item.</returns>
    public static MenuItem Volume(Slider slider, string title)
    {
        ArgumentNullException.ThrowIfNull(slider);
        MenuItem item = new() { Header = title + ": " + Percent(slider.Value, slider) };
        foreach (double part in VolumeSteps)
        {
            double value = slider.Minimum + (part * (slider.Maximum - slider.Minimum));
            MenuItem step = new() { Header = Percent(value, slider), IsCheckable = true, IsChecked = Math.Abs(slider.Value - value) < 1e-6 };
            step.Click += (_, _) => slider.Value = value;
            item.Items.Add(step);
        }

        return item;
    }

    /// <summary>Does what a click on a button does: a toggle flips and its Click runs, a button runs its Click.</summary>
    /// <param name="button">The button.</param>
    public static void Press(ButtonBase button)
    {
        ArgumentNullException.ThrowIfNull(button);
        if (!button.IsEnabled) return;
        if (button is ToggleButton toggle) toggle.IsChecked = toggle.IsChecked != true;   // as a click: the check flips first, then Click runs
        button.RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent, button));
    }

    private static readonly double[] VolumeSteps = [1, 0.75, 0.5, 0.25, 0];

    private static string Percent(double value, Slider slider) =>
        (100 * (value - slider.Minimum) / Math.Max(1e-9, slider.Maximum - slider.Minimum)).ToString("0", System.Globalization.CultureInfo.InvariantCulture) + " %";

    // the buttons inside a zone, in the order they are drawn
    private static IEnumerable<ButtonBase> Buttons(DependencyObject root)
    {
        for (int i = 0; i < VisualTreeHelper.GetChildrenCount(root); i++)
        {
            DependencyObject child = VisualTreeHelper.GetChild(root, i);
            if (child is ButtonBase button)
            {
                yield return button;
                continue;
            }

            foreach (ButtonBase inner in Buttons(child)) yield return inner;
        }
    }

    private static T? Find<T>(DependencyObject root) where T : DependencyObject
    {
        for (int i = 0; i < VisualTreeHelper.GetChildrenCount(root); i++)
        {
            DependencyObject child = VisualTreeHelper.GetChild(root, i);
            if (child is T found) return found;
            if (Find<T>(child) is { } inner) return inner;
        }

        return null;
    }
}
