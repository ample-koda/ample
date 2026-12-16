using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Media;

namespace Ample.Serendipity;

/// <summary>A small dialog with a text box of many lines to paste into (lyrics import, I4), with Append and Replace all.</summary>
public sealed class PasteDialog : Window
{
    private readonly TextBox box = new()
    {
        AcceptsReturn = true,
        AcceptsTab = false,
        Height = 200,
        FontFamily = new FontFamily("Cascadia Mono, Consolas"),
        FontSize = 12,
        VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
        HorizontalScrollBarVisibility = ScrollBarVisibility.Auto,
    };

    private (string Text, bool Replace)? result;

    private PasteDialog(string title, string hint)
    {
        Title = title;
        Width = 560;
        SizeToContent = SizeToContent.Height;
        WindowStartupLocation = WindowStartupLocation.CenterOwner;
        ShowInTaskbar = false;
        SetResourceReference(BackgroundProperty, "Chrome");
        SetResourceReference(ForegroundProperty, "Text");
        AutomationProperties.SetName(box, "Pasted text");
        StackPanel root = new() { Margin = new Thickness(14) };
        root.Children.Add(new TextBlock { Text = hint, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 0, 0, 8) });
        root.Children.Add(box);
        StackPanel buttons = new() { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right, Margin = new Thickness(0, 10, 0, 0) };
        buttons.Children.Add(Act("Cancel", () => Close()));
        buttons.Children.Add(Act("Append", () => Done(false)));
        Button replace = Act("Replace all", () => Done(true));
        replace.IsDefault = false;
        buttons.Children.Add(replace);
        root.Children.Add(buttons);
        Content = root;
        Loaded += (_, _) => box.Focus();
    }

    /// <summary>Asks for a pasted text; null when cancelled.</summary>
    /// <param name="owner">The window it belongs to.</param>
    /// <param name="title">The title.</param>
    /// <param name="hint">What to paste.</param>
    public static (string Text, bool Replace)? Ask(Window? owner, string title, string hint)
    {
        PasteDialog dialog = new(title, hint) { Owner = owner };
        dialog.ShowDialog();
        return dialog.result;
    }

    private void Done(bool replace)
    {
        result = (box.Text, replace);
        Close();
    }

    private static Button Act(string text, Action run)
    {
        Button button = new() { Content = text, MinWidth = 80, Margin = new Thickness(6, 0, 0, 0) };
        AutomationProperties.SetName(button, text);
        button.Click += (_, _) => run();
        return button;
    }
}
