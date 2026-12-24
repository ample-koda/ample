using System.Globalization;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using Ample.Tracker;

namespace Ample.Serendipity.Tracker;

/// <summary>What every side panel has: the editor, a row of buttons, a list to choose the thing from, and a menu of its commands.</summary>
public abstract class TrackerPanel : StackPanel, ITrackerPanel
{
    private bool filling;

    /// <summary>Initializes a new instance of the <see cref="TrackerPanel"/> class.</summary>
    /// <param name="view">The workspace.</param>
    protected TrackerPanel(TrackerView view) => View = view ?? throw new ArgumentNullException(nameof(view));

    /// <summary>Gets the workspace.</summary>
    protected TrackerView View { get; }

    /// <summary>Gets the working part.</summary>
    protected TrackerController Controller => View.Controller;

    /// <summary>Gets the module, or null.</summary>
    protected TrackerModule? Module => View.Controller.Module;

    /// <inheritdoc/>
    public abstract void Refresh();

    /// <summary>Adds a line of text that wraps.</summary>
    /// <param name="muted">Whether it is less important.</param>
    /// <returns>The text.</returns>
    protected TextBlock Line(bool muted = true)
    {
        TextBlock line = new() { TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 2, 0, 6) };
        line.SetResourceReference(TextBlock.ForegroundProperty, muted ? "Muted" : "Text");
        Children.Add(line);
        return line;
    }

    /// <summary>Adds a title.</summary>
    /// <param name="text">The title.</param>
    protected void Title(string text)
    {
        TextBlock title = new() { Text = text, FontWeight = FontWeights.SemiBold, Margin = new Thickness(0, 8, 0, 4) };
        title.SetResourceReference(TextBlock.ForegroundProperty, "Text");
        AutomationProperties.SetHeadingLevel(title, AutomationHeadingLevel.Level3);
        Children.Add(title);
    }

    /// <summary>Adds a row of controls that wraps.</summary>
    /// <param name="parts">The controls.</param>
    /// <returns>The row.</returns>
    protected WrapPanel Bar(params UIElement[] parts)
    {
        WrapPanel bar = new() { Margin = new Thickness(0, 0, 0, 6) };
        foreach (UIElement part in parts)
        {
            if (part is FrameworkElement { Margin.Bottom: 0 } f) f.Margin = new Thickness(f.Margin.Left, 0, 4, 4);
            bar.Children.Add(part);
        }

        Children.Add(bar);
        return bar;
    }

    /// <summary>Adds the list to choose the thing from.</summary>
    /// <param name="name">What it is.</param>
    /// <param name="chosen">What happens with the number that is chosen.</param>
    /// <returns>The list.</returns>
    protected ComboBox Choice(string name, Action<int> chosen)
    {
        ComboBox box = new() { Margin = new Thickness(0, 0, 0, 6), MaxDropDownHeight = 480 };
        AutomationProperties.SetName(box, name);
        box.SelectionChanged += (_, _) =>
        {
            if (!filling && box.SelectedItem is ComboBoxItem { Tag: int number }) chosen(number);
        };
        Children.Add(box);
        return box;
    }

    /// <summary>Fills a list; nothing changes when it has the same things.</summary>
    /// <param name="box">The list.</param>
    /// <param name="items">The numbers and names.</param>
    /// <param name="now">The number that is chosen.</param>
    protected void Fill(ComboBox box, IReadOnlyList<(int Number, string Name)> items, int now)
    {
        ArgumentNullException.ThrowIfNull(box);
        ArgumentNullException.ThrowIfNull(items);
        filling = true;
        try
        {
            if (box.Items.Count != items.Count) box.Items.Clear();
            for (int i = 0; i < items.Count; i++)
            {
                string text = $"{items[i].Number.ToString("00", CultureInfo.InvariantCulture)} {items[i].Name}".TrimEnd();
                if (i == box.Items.Count) box.Items.Add(new ComboBoxItem { Content = text, Tag = items[i].Number });
                else if (box.Items[i] is ComboBoxItem old && ((string)old.Content != text || (int)old.Tag != items[i].Number)) (old.Content, old.Tag) = (text, items[i].Number);
            }

            int at = -1;
            for (int i = 0; i < items.Count; i++) if (items[i].Number == now) at = i;
            if (box.SelectedIndex != at) box.SelectedIndex = at;
        }
        finally
        {
            filling = false;
        }
    }

    /// <summary>A button that opens commands of the table.</summary>
    /// <param name="menus">The menus.</param>
    /// <returns>The button.</returns>
    protected Button More(params string[] menus)
    {
        Button button = null!;
        button = TrackerView.Tool("More…", $"More for {menus[0].ToLowerInvariant()}", "Everything else that can be done here", () =>
        {
            ContextMenu menu = new() { PlacementTarget = button };
            foreach (string name in menus)
            {
                if (menu.Items.Count > 0) menu.Items.Add(new Separator());
                View.AddCommands(menu.Items, name, null);
            }

            menu.IsOpen = true;
        });
        return button;
    }

    /// <summary>A button that runs a command of the table.</summary>
    /// <param name="title">What it says.</param>
    /// <param name="op">The command.</param>
    /// <returns>The button.</returns>
    protected Button Command(string title, string op) => TrackerView.Tool(title, TrackerCommandTable.Find(op)!.Title.TrimEnd('.'), TrackerCommandTable.Find(op)!.Help,
        () => _ = View.AskAsync(op, View.StartOf(op)));   // with what is selected, as the menu does
}
