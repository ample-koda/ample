using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;

namespace Ample.Serendipity;

/// <summary>One row of a <see cref="QuickPick"/>: the text, a detail at the right (a shortcut, a folder) and what the row stands for.</summary>
/// <param name="Text">The text people read.</param>
/// <param name="Detail">The text at the right, or empty.</param>
/// <param name="Value">What is given back when the row is chosen.</param>
public sealed record QuickPickItem(string Text, string Detail, object Value);

/// <summary>
/// A small box at the top of the window with a list under it (as the file switcher, Ctrl+P): typing filters the list, the arrows choose, Enter runs the row and Esc
/// closes it. The list of open files (H3) and the command palette (U1) use it.
/// </summary>
public static class QuickPick
{
    /// <summary>Opens the box over <paramref name="owner"/>.</summary>
    /// <param name="owner">The window.</param>
    /// <param name="boxName">The UI Automation name of the text box.</param>
    /// <param name="listName">The UI Automation name of the list.</param>
    /// <param name="rows">Gives the rows for what was typed.</param>
    /// <param name="chosen">Runs the chosen row (after the box closed).</param>
    /// <returns>The popup.</returns>
    public static Popup Show(FrameworkElement owner, string boxName, string listName, Func<string, IReadOnlyList<QuickPickItem>> rows, Action<QuickPickItem> chosen)
    {
        ArgumentNullException.ThrowIfNull(owner);
        ArgumentNullException.ThrowIfNull(rows);
        ArgumentNullException.ThrowIfNull(chosen);
        TextBox box = new() { MinWidth = 560, Padding = new Thickness(6, 4, 6, 4), FontSize = 13 };
        AutomationProperties.SetName(box, boxName);
        ListBox list = new() { MaxHeight = 420, BorderThickness = new Thickness(0), Background = System.Windows.Media.Brushes.Transparent };
        list.SetResourceReference(Control.ForegroundProperty, "Text");
        AutomationProperties.SetName(list, listName);
        TextBlock hint = new() { Margin = new Thickness(6, 4, 6, 4), Opacity = 0.7, Visibility = Visibility.Collapsed };
        StackPanel content = new();
        content.Children.Add(box);
        content.Children.Add(hint);
        content.Children.Add(list);
        Border frame = new() { Child = content, Padding = new Thickness(4), BorderThickness = new Thickness(1) };
        frame.SetResourceReference(Border.BackgroundProperty, "Chrome");
        frame.SetResourceReference(Border.BorderBrushProperty, "Accent");
        Popup popup = new()
        {
            Child = frame,
            PlacementTarget = owner,
            Placement = PlacementMode.Relative,
            HorizontalOffset = Math.Max(0, (owner.ActualWidth - 580) / 2),
            VerticalOffset = 40,
            StaysOpen = false,
            AllowsTransparency = true,
        };

        void Refresh()
        {
            list.Items.Clear();
            foreach (QuickPickItem row in rows(box.Text)) list.Items.Add(Row(row));
            if (list.Items.Count > 0) list.SelectedIndex = 0;
            hint.Text = list.Items.Count == 0 ? "Nothing matches." : string.Empty;
            hint.Visibility = hint.Text.Length > 0 ? Visibility.Visible : Visibility.Collapsed;
        }

        void Choose()
        {
            if (list.SelectedItem is not ListBoxItem { Tag: QuickPickItem row }) return;
            popup.IsOpen = false;
            chosen(row);
        }

        void Move(int by)
        {
            if (list.Items.Count == 0) return;
            list.SelectedIndex = Math.Clamp(list.SelectedIndex + by, 0, list.Items.Count - 1);
            list.ScrollIntoView(list.SelectedItem);
        }

        box.TextChanged += (_, _) => Refresh();
        box.PreviewKeyDown += (_, e) =>
        {
            switch (e.Key)
            {
                case Key.Down: Move(1); e.Handled = true; break;
                case Key.Up: Move(-1); e.Handled = true; break;
                case Key.PageDown: Move(10); e.Handled = true; break;
                case Key.PageUp: Move(-10); e.Handled = true; break;
                case Key.Enter: Choose(); e.Handled = true; break;
                case Key.Escape: popup.IsOpen = false; e.Handled = true; break;
            }
        };
        list.MouseDoubleClick += (_, _) => Choose();
        Refresh();
        popup.IsOpen = true;
        box.Focus();
        return popup;
    }

    // a row: the text at the left, the detail at the right; UI Automation reads the text (a test finds the row by it)
    private static ListBoxItem Row(QuickPickItem row)
    {
        Grid grid = new() { MinWidth = 540 };
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        TextBlock text = new() { Text = row.Text, TextTrimming = TextTrimming.CharacterEllipsis };
        TextBlock detail = new() { Text = row.Detail, Margin = new Thickness(16, 0, 4, 0), Opacity = 0.7 };
        Grid.SetColumn(detail, 1);
        grid.Children.Add(text);
        grid.Children.Add(detail);
        ListBoxItem item = new() { Content = grid, Tag = row };
        AutomationProperties.SetName(item, row.Detail.Length > 0 ? row.Text + " (" + row.Detail + ")" : row.Text);
        return item;
    }
}
