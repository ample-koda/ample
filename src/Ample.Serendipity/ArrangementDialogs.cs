using System.Globalization;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;

namespace Ample.Serendipity;

/// <summary>
/// The small questions of the arrangement, in the look of the Studio: the exact timing of a clip (start bar and length, as the web "Clip timing" dialog) and a name (a section).
/// Each control has a name for UI Automation, so a test can fill it in through its patterns.
/// </summary>
public static class ArrangementDialogs
{
    /// <summary>Asks the exact start bar and length of a clip.</summary>
    /// <param name="owner">The window it belongs to.</param>
    /// <param name="block">The block (for the text).</param>
    /// <param name="at">The start bar now.</param>
    /// <param name="length">The length now.</param>
    /// <returns>The new start and length; (0, 0) when what was typed is not a whole number (the edit then refuses it with the rule); null when the person cancelled.</returns>
    public static (int At, int Length)? AskTiming(Window? owner, string block, int at, int length)
    {
        TextBox start = Field(at.ToString(CultureInfo.InvariantCulture), "Start bar");
        TextBox bars = Field(length.ToString(CultureInfo.InvariantCulture), "Length in bars");
        StackPanel body = new();
        body.Children.Add(Label($"{block} · enter the exact bar position and length."));
        body.Children.Add(Label("Start bar"));
        body.Children.Add(start);
        body.Children.Add(Label("Length in bars"));
        body.Children.Add(bars);
        if (!Show(owner, "Clip timing", body, "Apply timing", start)) return null;
        bool ok = int.TryParse(start.Text.Trim(), NumberStyles.None, CultureInfo.InvariantCulture, out int newAt)
            & int.TryParse(bars.Text.Trim(), NumberStyles.None, CultureInfo.InvariantCulture, out int newLength);
        return ok ? (newAt, newLength) : (0, 0);
    }

    /// <summary>Asks a name (a new section, or another name for one).</summary>
    /// <param name="owner">The window it belongs to.</param>
    /// <param name="title">The title.</param>
    /// <param name="value">The name to start from.</param>
    /// <returns>The trimmed name, or null when the person cancelled.</returns>
    public static string? AskName(Window? owner, string title, string value)
    {
        TextBox name = Field(value, "Name of the section");
        name.MaxLength = SongSections.MaxName;
        StackPanel body = new();
        body.Children.Add(Label("The name shows above the ruler."));
        body.Children.Add(Label("Name"));
        body.Children.Add(name);
        return Show(owner, title, body, "OK", name) ? name.Text.Trim() : null;
    }

    /// <summary>Asks a name with its own hint (a pattern of a step editor, F7).</summary>
    /// <param name="owner">The window it belongs to.</param>
    /// <param name="title">The title.</param>
    /// <param name="value">The name to start from.</param>
    /// <param name="hint">The line above the field.</param>
    /// <returns>The trimmed name, or null when the person cancelled.</returns>
    public static string? AskName(Window? owner, string title, string value, string hint)
    {
        TextBox name = Field(value, "Name");
        name.MaxLength = 64;
        StackPanel body = new();
        body.Children.Add(Label(hint));
        body.Children.Add(Label("Name"));
        body.Children.Add(name);
        return Show(owner, title, body, "OK", name) ? name.Text.Trim() : null;
    }

    private static TextBox Field(string text, string name)
    {
        TextBox box = new() { Text = text, MinWidth = 220, Margin = new Thickness(0, 2, 0, 8), Padding = new Thickness(4, 2, 4, 2) };
        System.Windows.Automation.AutomationProperties.SetName(box, name);
        return box;
    }

    private static TextBlock Label(string text)
    {
        TextBlock label = new() { Text = text, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 0, 0, 2) };
        label.SetResourceReference(TextBlock.ForegroundProperty, "Text");
        return label;
    }

    // a modal window with the body and OK / Cancel; Enter is OK, Escape is Cancel
    private static bool Show(Window? owner, string title, UIElement body, string okText, TextBox first)
    {
        Window window = new()
        {
            Title = title,
            Owner = owner,
            SizeToContent = SizeToContent.WidthAndHeight,
            ResizeMode = ResizeMode.NoResize,
            WindowStartupLocation = owner is null ? WindowStartupLocation.CenterScreen : WindowStartupLocation.CenterOwner,
            ShowInTaskbar = false,
        };
        window.SetResourceReference(Control.BackgroundProperty, "Chrome");
        Button ok = new() { Content = okText, IsDefault = true, MinWidth = 90, Margin = new Thickness(0, 0, 6, 0) };
        Button cancel = new() { Content = "Cancel", IsCancel = true, MinWidth = 80 };
        System.Windows.Automation.AutomationProperties.SetName(ok, okText);
        System.Windows.Automation.AutomationProperties.SetName(cancel, "Cancel");
        ok.Click += (_, _) => window.DialogResult = true;
        StackPanel buttons = new() { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right, Margin = new Thickness(0, 6, 0, 0) };
        buttons.Children.Add(ok);
        buttons.Children.Add(cancel);
        StackPanel all = new() { Margin = new Thickness(14) };
        all.Children.Add(body);
        all.Children.Add(buttons);
        window.Content = all;
        window.Loaded += (_, _) =>
        {
            first.Focus();
            first.SelectAll();
            Keyboard.Focus(first);
        };
        return window.ShowDialog() == true;
    }
}
