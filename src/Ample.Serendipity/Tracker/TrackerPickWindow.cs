using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Input;

namespace Ample.Serendipity.Tracker;

/// <summary>A list to pick from, with a box that filters it.</summary>
public sealed class TrackerPickWindow : Window
{
    private readonly ListBox list = new() { Margin = new Thickness(12, 0, 12, 0) };

    /// <summary>Initializes a new instance of the <see cref="TrackerPickWindow"/> class.</summary>
    /// <param name="title">The title.</param>
    /// <param name="all">What there is.</param>
    public TrackerPickWindow(string title, IReadOnlyList<string> all)
    {
        ArgumentNullException.ThrowIfNull(all);
        Title = title;
        Width = 480;
        Height = 520;
        WindowStartupLocation = WindowStartupLocation.CenterOwner;
        ShowInTaskbar = false;
        SetResourceReference(BackgroundProperty, "Chrome");
        SetResourceReference(ForegroundProperty, "Text");
        TextBox find = new() { Margin = new Thickness(12, 10, 12, 6) };
        AutomationProperties.SetName(find, "Filter");
        AutomationProperties.SetName(list, title);
        find.TextChanged += (_, _) => list.ItemsSource = all.Where(a => a.Contains(find.Text.Trim(), StringComparison.OrdinalIgnoreCase)).ToList();
        find.PreviewKeyDown += (_, e) =>
        {
            if (e.Key != Key.Down || list.Items.Count == 0) return;
            list.SelectedIndex = 0;
            list.Focus();
            e.Handled = true;
        };
        list.ItemsSource = all;
        list.MouseDoubleClick += (_, _) => Take();
        Button ok = new() { Content = "OK", MinWidth = 80, IsDefault = true, Margin = new Thickness(0, 0, 8, 0) }, cancel = new() { Content = "Cancel", MinWidth = 80, IsCancel = true };
        ok.Click += (_, _) => Take();
        StackPanel buttons = new() { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right, Margin = new Thickness(12) };
        buttons.Children.Add(ok);
        buttons.Children.Add(cancel);
        DockPanel root = new();
        DockPanel.SetDock(find, Dock.Top);
        DockPanel.SetDock(buttons, Dock.Bottom);
        root.Children.Add(find);
        root.Children.Add(buttons);
        root.Children.Add(list);
        Content = root;
        Loaded += (_, _) => find.Focus();
    }

    /// <summary>Asks.</summary>
    /// <param name="owner">The window it belongs to.</param>
    /// <param name="title">The title.</param>
    /// <param name="all">What there is.</param>
    /// <returns>What was picked, or null.</returns>
    public static string? Ask(Window? owner, string title, IReadOnlyList<string> all)
    {
        TrackerPickWindow window = new(title, all) { Owner = owner };
        return window.ShowDialog() == true ? window.list.SelectedItem as string : null;
    }

    private void Take()
    {
        if (list.SelectedItem is not null) DialogResult = true;
    }
}
