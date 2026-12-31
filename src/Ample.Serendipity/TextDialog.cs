using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;

namespace Ample.Serendipity;

/// <summary>A small dark window that shows a text to read and copy (what <c>ample check</c> would print), with Copy and Close.</summary>
public sealed class TextDialog : Window
{
    /// <summary>Initializes a new instance of the <see cref="TextDialog"/> class.</summary>
    /// <param name="title">The title.</param>
    /// <param name="intro">One line above the text.</param>
    /// <param name="text">The text.</param>
    public TextDialog(string title, string intro, string text)
    {
        Title = title;
        Width = 760;
        Height = 360;
        WindowStartupLocation = WindowStartupLocation.CenterOwner;
        ShowInTaskbar = false;
        SetResourceReference(BackgroundProperty, "Chrome");
        SetResourceReference(ForegroundProperty, "Text");
        TextBlock head = new() { Text = UserFolderText.InText(intro), Margin = new Thickness(12, 10, 12, 6), TextWrapping = TextWrapping.Wrap };
        TextBox body = new()
        {
            Text = UserFolderText.InText(text),   // Copy gives the text as it is
            IsReadOnly = true,
            FontFamily = new FontFamily("Cascadia Mono, Consolas"),
            FontSize = 12,
            HorizontalScrollBarVisibility = ScrollBarVisibility.Auto,
            VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
            Margin = new Thickness(12, 0, 12, 0),
            Padding = new Thickness(6),
        };
        System.Windows.Automation.AutomationProperties.SetName(body, title + " text");
        Button copy = new() { Content = "Copy", MinWidth = 80, Margin = new Thickness(0, 0, 8, 0) };
        copy.Click += (_, _) => Clipboard.SetText(text);   // the person asks for the copy
        Button close = new() { Content = "Close", MinWidth = 80, IsCancel = true, IsDefault = true };
        close.Click += (_, _) => Close();
        StackPanel buttons = new() { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right, Margin = new Thickness(12, 10, 12, 12) };
        buttons.Children.Add(copy);
        buttons.Children.Add(close);
        DockPanel root = new();
        DockPanel.SetDock(head, Dock.Top);
        DockPanel.SetDock(buttons, Dock.Bottom);
        root.Children.Add(head);
        root.Children.Add(buttons);
        root.Children.Add(body);
        Content = root;
    }
}
