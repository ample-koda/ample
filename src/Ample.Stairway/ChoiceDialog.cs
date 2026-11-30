using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;

namespace Ample.Stairway;

/// <summary>
/// A question with a few named answers (not only Yes, No and Cancel), and when it helps two texts side by side to compare (the saved file and a recovery draft).
/// Escape and the close button mean the last answer, which is always the one that changes nothing.
/// </summary>
public sealed class ChoiceDialog : Window
{
    private int chosen = -1;

    internal ChoiceDialog(string title, string message, IReadOnlyList<string> answers, (string Caption, string Text)? left, (string Caption, string Text)? right)
    {
        Title = title;
        SizeToContent = left is null ? SizeToContent.WidthAndHeight : SizeToContent.Manual;
        Width = left is null ? double.NaN : 1000;
        Height = left is null ? double.NaN : 620;
        MinWidth = 420;
        ResizeMode = left is null ? ResizeMode.NoResize : ResizeMode.CanResize;
        WindowStartupLocation = WindowStartupLocation.CenterOwner;
        ShowInTaskbar = false;
        SetResourceReference(BackgroundProperty, "Chrome");
        SetResourceReference(ForegroundProperty, "Text");
        FontFamily = new FontFamily("Segoe UI");
        FontSize = 12;

        DockPanel root = new() { Margin = new Thickness(16) };
        TextBlock text = new() { Text = message, TextWrapping = TextWrapping.Wrap, MaxWidth = 900, Margin = new Thickness(0, 0, 0, 12) };
        DockPanel.SetDock(text, Dock.Top);
        root.Children.Add(text);

        StackPanel buttons = new() { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right, Margin = new Thickness(0, 12, 0, 0) };
        for (int i = 0; i < answers.Count; i++)
        {
            int index = i;
            Button button = new() { Content = answers[i], Padding = new Thickness(14, 4, 14, 4), Margin = new Thickness(8, 0, 0, 0), IsDefault = i == 0, IsCancel = i == answers.Count - 1 };
            System.Windows.Automation.AutomationProperties.SetName(button, answers[i]);
            button.Click += (_, _) =>
            {
                chosen = index;
                DialogResult = true;
            };
            buttons.Children.Add(button);
        }

        DockPanel.SetDock(buttons, Dock.Bottom);
        root.Children.Add(buttons);

        if (left is { } l && right is { } r) root.Children.Add(new DiffView(l, r));   // syntax colours, marked lines, side by side or unified

        Content = root;
    }

    /// <summary>Asks the question and gives the index of the answer; closing the window gives the last answer (the one that changes nothing).</summary>
    /// <param name="owner">The window it belongs to.</param>
    /// <param name="title">The title.</param>
    /// <param name="message">The question.</param>
    /// <param name="answers">The answers, the safe one last.</param>
    /// <param name="left">A text to show on the left (caption and text), or null.</param>
    /// <param name="right">A text to show on the right, or null.</param>
    /// <returns>The index of the answer.</returns>
    public static int Ask(Window owner, string title, string message, IReadOnlyList<string> answers, (string Caption, string Text)? left = null, (string Caption, string Text)? right = null)
    {
        ArgumentNullException.ThrowIfNull(answers);
        ChoiceDialog dialog = new(title, message, answers, left, right) { Owner = owner };
        dialog.ShowDialog();
        return dialog.chosen < 0 ? answers.Count - 1 : dialog.chosen;
    }
}
