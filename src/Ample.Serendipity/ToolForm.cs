using System.Globalization;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;

namespace Ample.Serendipity;

/// <summary>One field of a <see cref="ToolForm"/>.</summary>
/// <param name="Key">The key of the value.</param>
/// <param name="Label">The label.</param>
/// <param name="Value">The value it starts with.</param>
/// <param name="Options">The choices (value, label) of a list, or null for a text or number field.</param>
/// <param name="Check">Whether it is a check box ("true" or "false").</param>
/// <param name="Secret">Whether it is a password field (the text is not shown and not kept by the form).</param>
public sealed record ToolField(
    string Key, string Label, string Value, IReadOnlyList<(string Value, string Label)>? Options = null, bool Check = false, bool Secret = false);

/// <summary>
/// A small settings card for a tool of the piano roll (arpeggiate, riff machine, chord stamp), as the forms of the web Jam (jam-forms.js): labelled fields, Enter applies,
/// Escape closes. It returns the values by key, or null when it was closed.
/// </summary>
public sealed class ToolForm : Window
{
    private readonly Dictionary<string, Func<string>> readers = [];
    private Dictionary<string, string>? result;

    private ToolForm(string title, string? hint, string apply, IReadOnlyList<ToolField> fields)
    {
        Title = title;
        SizeToContent = SizeToContent.WidthAndHeight;
        ResizeMode = ResizeMode.NoResize;
        WindowStartupLocation = WindowStartupLocation.CenterOwner;
        ShowInTaskbar = false;
        SetResourceReference(BackgroundProperty, "Chrome");
        SetResourceReference(ForegroundProperty, "Text");
        StackPanel root = new() { Margin = new Thickness(14), MinWidth = 300 };
        if (hint is not null) root.Children.Add(new TextBlock { Text = hint, TextWrapping = TextWrapping.Wrap, MaxWidth = 340, Margin = new Thickness(0, 0, 0, 10), Opacity = 0.8 });
        Grid grid = new();
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(170) });
        int row = 0;
        foreach (ToolField field in fields)
        {
            grid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            TextBlock label = new() { Text = field.Label, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 3, 10, 3) };
            Grid.SetRow(label, row);
            grid.Children.Add(label);
            FrameworkElement input;
            if (field.Check)
            {
                CheckBox box = new() { IsChecked = field.Value == "true", VerticalAlignment = VerticalAlignment.Center };
                readers[field.Key] = () => box.IsChecked == true ? "true" : "false";
                input = box;
            }
            else if (field.Secret)
            {
                PasswordBox box = new() { Margin = new Thickness(0, 3, 0, 3), Padding = new Thickness(3, 1, 3, 1) };
                readers[field.Key] = () => box.Password;
                input = box;
            }
            else if (field.Options is { } options)
            {
                ComboBox list = new() { Margin = new Thickness(0, 3, 0, 3) };
                foreach ((string _, string text) in options) list.Items.Add(text);
                list.SelectedIndex = Math.Max(0, options.ToList().FindIndex(o => o.Value == field.Value));
                readers[field.Key] = () => list.SelectedIndex >= 0 ? options[list.SelectedIndex].Value : field.Value;
                input = list;
            }
            else
            {
                TextBox box = new() { Text = field.Value, Margin = new Thickness(0, 3, 0, 3), Padding = new Thickness(3, 1, 3, 1) };
                readers[field.Key] = () => box.Text.Trim();
                input = box;
            }

            System.Windows.Automation.AutomationProperties.SetName(input, field.Label);
            Grid.SetRow(input, row);
            Grid.SetColumn(input, 1);
            grid.Children.Add(input);
            row++;
        }

        root.Children.Add(grid);
        StackPanel buttons = new() { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right, Margin = new Thickness(0, 12, 0, 0) };
        Button ok = new() { Content = apply, IsDefault = true, Padding = new Thickness(12, 2, 12, 2), Margin = new Thickness(0, 0, 6, 0) };
        Button cancel = new() { Content = "Cancel", IsCancel = true, Padding = new Thickness(12, 2, 12, 2) };
        ok.Click += (_, _) =>
        {
            result = readers.ToDictionary(r => r.Key, r => r.Value(), StringComparer.Ordinal);
            DialogResult = true;
        };
        buttons.Children.Add(ok);
        buttons.Children.Add(cancel);
        root.Children.Add(buttons);
        Content = root;
        PreviewKeyDown += (_, e) =>
        {
            if (e.Key == Key.Escape) { DialogResult = false; e.Handled = true; }
        };
    }

    /// <summary>Asks the values of a tool.</summary>
    /// <param name="owner">The window it belongs to.</param>
    /// <param name="title">The title.</param>
    /// <param name="hint">A line about the tool, or null.</param>
    /// <param name="apply">The text of the button that applies.</param>
    /// <param name="fields">The fields.</param>
    /// <returns>The values by key, or null when it was closed.</returns>
    public static Dictionary<string, string>? Ask(Window? owner, string title, string? hint, string apply, IReadOnlyList<ToolField> fields)
    {
        ToolForm form = new(title, hint, apply, fields) { Owner = owner };
        return form.ShowDialog() == true ? form.result : null;
    }

    /// <summary>Shows a form without waiting for it, for a picture of it (the picture run draws the window and closes it).</summary>
    /// <param name="owner">The window it belongs to.</param>
    /// <param name="title">The title.</param>
    /// <param name="hint">A line about the tool, or null.</param>
    /// <param name="apply">The text of the button that applies.</param>
    /// <param name="fields">The fields.</param>
    /// <returns>The window that is shown.</returns>
    internal static Window ShowForPicture(Window? owner, string title, string? hint, string apply, IReadOnlyList<ToolField> fields)
    {
        ToolForm form = new(title, hint, apply, fields) { Owner = owner };
        form.Show();
        return form;
    }

    /// <summary>Reads a whole number of a form, held inside limits (a value that does not read gives the fallback).</summary>
    /// <param name="values">The values.</param>
    /// <param name="key">The key.</param>
    /// <param name="fallback">The fallback.</param>
    /// <param name="min">The lowest.</param>
    /// <param name="max">The highest.</param>
    /// <returns>The number.</returns>
    public static int Int(IReadOnlyDictionary<string, string> values, string key, int fallback, int min, int max) =>
        values.TryGetValue(key, out string? text) && int.TryParse(text, NumberStyles.Integer, CultureInfo.InvariantCulture, out int n) ? Math.Clamp(n, min, max) : fallback;

    /// <summary>Reads a number of a form (a point or a comma), held inside limits.</summary>
    /// <param name="values">The values.</param>
    /// <param name="key">The key.</param>
    /// <param name="fallback">The fallback.</param>
    /// <param name="min">The lowest.</param>
    /// <param name="max">The highest.</param>
    /// <returns>The number.</returns>
    public static double Number(IReadOnlyDictionary<string, string> values, string key, double fallback, double min, double max) =>
        values.TryGetValue(key, out string? text) && double.TryParse(text.Replace(',', '.'), NumberStyles.Float, CultureInfo.InvariantCulture, out double n) && double.IsFinite(n)
            ? Math.Clamp(n, min, max) : fallback;
}
