using System.Windows;
using System.Windows.Controls;

namespace Ample.Serendipity;

/// <summary>A small dark window that asks for one line of text, with OK and Cancel; a check can refuse the text and say why (the window stays open).</summary>
public sealed class PromptDialog : Window
{
    private readonly TextBox input = new() { Margin = new Thickness(12, 0, 12, 0), Padding = new Thickness(4) };
    private readonly Controls.PathTextBlock problem = new() { Margin = new Thickness(12, 4, 12, 0), TextWrapping = TextWrapping.Wrap };

    private PromptDialog(string title, string intro, string initial, Func<string?, string?>? check)
    {
        Title = title;
        Width = 520;
        SizeToContent = SizeToContent.Height;
        WindowStartupLocation = WindowStartupLocation.CenterOwner;
        ShowInTaskbar = false;
        ResizeMode = ResizeMode.NoResize;
        SetResourceReference(BackgroundProperty, "Chrome");
        SetResourceReference(ForegroundProperty, "Text");
        TextBlock head = new() { Text = intro, Margin = new Thickness(12, 10, 12, 6), TextWrapping = TextWrapping.Wrap };
        input.Text = initial;
        System.Windows.Automation.AutomationProperties.SetAutomationId(input, "PromptInput");
        System.Windows.Automation.AutomationProperties.SetName(input, title);
        problem.Foreground = System.Windows.Media.Brushes.OrangeRed;
        Button ok = new() { Content = "OK", MinWidth = 80, Margin = new Thickness(0, 0, 8, 0), IsDefault = true };
        Button cancel = new() { Content = "Cancel", MinWidth = 80, IsCancel = true };
        ok.Click += (_, _) =>
        {
            string? why = check?.Invoke(input.Text);
            if (why is not null)
            {
                problem.Text = why;
                return;
            }

            DialogResult = true;
        };
        StackPanel buttons = new() { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right, Margin = new Thickness(12, 10, 12, 12) };
        buttons.Children.Add(ok);
        buttons.Children.Add(cancel);
        StackPanel root = new();
        root.Children.Add(head);
        root.Children.Add(input);
        root.Children.Add(problem);
        root.Children.Add(buttons);
        Content = root;
        Loaded += (_, _) =>
        {
            input.Focus();
            input.SelectAll();
        };
    }

    /// <summary>Asks for a line of text.</summary>
    /// <param name="owner">The window it belongs to.</param>
    /// <param name="title">The title.</param>
    /// <param name="intro">What is asked.</param>
    /// <param name="initial">The text it starts with.</param>
    /// <param name="check">Says what is wrong with a text (null when it is fine), or null for no check.</param>
    /// <returns>The text (trimmed, maybe empty), or null when the person cancelled.</returns>
    public static string? Ask(Window? owner, string title, string intro, string initial, Func<string?, string?>? check = null)
    {
        PromptDialog dialog = new(title, intro, initial, check) { Owner = owner };
        return dialog.ShowDialog() == true ? dialog.input.Text.Trim() : null;
    }
}
