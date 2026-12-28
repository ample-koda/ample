using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;

namespace Ample.Serendipity;

/// <summary>One line of the menu of a list.</summary>
/// <param name="Text">What it says; empty for a line between two groups.</param>
/// <param name="Run">What it does.</param>
/// <param name="Enabled">Whether it can be used.</param>
internal sealed record ListMenuLine(string Text, Action Run, bool Enabled = true);

/// <summary>The menu of a list that draws its own rows: a right click opens it at the pointer, the menu key for the chosen row.</summary>
internal static class ListMenu
{
    /// <summary>Gives a list its menu.</summary>
    /// <param name="list">The element with the rows.</param>
    /// <param name="lines">The lines for what was clicked, or for the chosen row (null); none opens nothing.</param>
    /// <param name="plan">The plan of the menu.</param>
    public static void Attach(FrameworkElement list, Func<DependencyObject?, IReadOnlyList<ListMenuLine>> lines, string plan = "plain")
    {
        ArgumentNullException.ThrowIfNull(list);
        ArgumentNullException.ThrowIfNull(lines);
        ContextMenu menu = new();
        list.ContextMenu = menu;
        ThingMenu.Keep(menu, plan);
        list.ContextMenuOpening += (_, e) =>
        {
            menu.Items.Clear();
            foreach (ListMenuLine line in lines(e.CursorLeft < 0 ? null : e.OriginalSource as DependencyObject))
            {
                if (line.Text.Length == 0)
                {
                    menu.Items.Add(new Separator());
                    continue;
                }

                MenuItem item = new() { Header = line.Text, IsEnabled = line.Enabled };
                item.Click += (_, _) => line.Run();
                menu.Items.Add(item);
            }

            if (menu.Items.Count == 0) e.Handled = true;
        };
    }

    /// <summary>Whether something that was clicked lies in a row.</summary>
    /// <param name="row">The row.</param>
    /// <param name="clicked">What was clicked.</param>
    /// <returns>True when it does.</returns>
    public static bool Holds(FrameworkElement row, DependencyObject? clicked)
    {
        for (DependencyObject? at = clicked; at is not null; at = at is Visual ? VisualTreeHelper.GetParent(at) : LogicalTreeHelper.GetParent(at))
        {
            if (ReferenceEquals(at, row)) return true;
        }

        return false;
    }

    /// <summary>Puts text on the clipboard; a clipboard that is busy keeps what it has.</summary>
    /// <param name="text">The text.</param>
    public static void Copy(string text)
    {
        try
        {
            Clipboard.SetText(text);
        }
        catch (System.Runtime.InteropServices.ExternalException)
        {
        }
    }
}
