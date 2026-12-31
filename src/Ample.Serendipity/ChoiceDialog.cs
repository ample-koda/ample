using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;

namespace Ample.Serendipity;

/// <summary>
/// A question with a few named answers (not only Yes, No and Cancel), and when it helps two texts side by side to compare (the saved file and a recovery draft).
/// Escape and the close button mean the last answer, which is always the one that changes nothing.
/// </summary>
public sealed class ChoiceDialog : Window
{
    private int chosen = -1;

    internal int Chosen => chosen;

    /// <summary>Opens the window under a place on the screen (or above it when there is no room below), so the place stays in view.</summary>
    /// <param name="avoid">The place, in device-independent units.</param>
    internal void PlaceBeside(Rect avoid)
    {
        WindowStartupLocation = WindowStartupLocation.Manual;
        Left = avoid.Left;
        Top = avoid.Bottom + 4;
        SourceInitialized += (_, _) => Dispatcher.BeginInvoke(() => Fit(this, avoid), System.Windows.Threading.DispatcherPriority.Loaded);
    }

    internal static (double Left, double Top) Beside(Rect avoid, Size size, Rect area)
    {
        double top = avoid.Bottom + 4 + size.Height <= area.Bottom ? avoid.Bottom + 4 : Math.Max(area.Top, avoid.Top - 4 - size.Height);
        double left = Math.Max(area.Left, Math.Min(avoid.Left, area.Right - size.Width));
        return (left, top);
    }

    private static void Fit(Window window, Rect avoid)
    {
        (window.Left, window.Top) = Beside(avoid, new Size(window.ActualWidth, window.ActualHeight), SystemParameters.WorkArea);
    }

    internal ChoiceDialog(string title, string message, IReadOnlyList<string> answers, (string Caption, string Text)? left, (string Caption, string Text)? right,
        StudioMessageKind? kind = null, int defaultIndex = 0)
    {
        Title = UserFolderText.InText(title);
        message = UserFolderText.InText(message);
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
        FrameworkElement text;
        if (kind is null) text = new TextBlock { Text = message, TextWrapping = TextWrapping.Wrap, MaxWidth = 900, Margin = new Thickness(0, 0, 0, 12) };
        else text = MessageBody(message, kind.Value);
        DockPanel.SetDock(text, Dock.Top);
        root.Children.Add(text);

        StackPanel buttons = new() { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right, Margin = new Thickness(0, 12, 0, 0) };
        for (int i = 0; i < answers.Count; i++)
        {
            int index = i;
            string answer = UserFolderText.InText(answers[i]);
            Button button = new() { Content = answer, Padding = new Thickness(14, 4, 14, 4), Margin = new Thickness(8, 0, 0, 0), IsDefault = i == defaultIndex, IsCancel = i == answers.Count - 1 };
            System.Windows.Automation.AutomationProperties.SetName(button, answer);
            button.Click += (_, _) =>
            {
                chosen = index;
                DialogResult = true;
            };
            buttons.Children.Add(button);
        }

        DockPanel.SetDock(buttons, Dock.Bottom);
        root.Children.Add(buttons);

        if (left is { } l && right is { } r)
        {
            DiffView comparison = new(l, r);   // syntax colours, marked lines, side by side or unified
            root.Children.Add(comparison);
            PreviewKeyDown += (_, e) => e.Handled = e.Handled || comparison.TakeKey(e.Key, System.Windows.Input.Keyboard.Modifiers);   // also while a button has the focus
        }

        Content = root;
    }

    /// <summary>The text of a Studio message: a round themed icon, then the text, which can be selected and copied.</summary>
    private static DockPanel MessageBody(string message, StudioMessageKind kind)
    {
        (string glyph, string brush) = kind switch
        {
            StudioMessageKind.Question => ("?", "Accent"),
            StudioMessageKind.Warning => ("!", "Accent"),
            StudioMessageKind.Error => ("×", "Error"),
            _ => ("i", "Accent"),
        };
        Border icon = new() { Width = 32, Height = 32, CornerRadius = new CornerRadius(16), VerticalAlignment = VerticalAlignment.Top, Margin = new Thickness(0, 0, 12, 0) };
        icon.SetResourceReference(Border.BackgroundProperty, brush);
        icon.Child = new TextBlock
        {
            Text = glyph,
            FontSize = 18,
            FontWeight = FontWeights.Bold,
            Foreground = Brushes.White,
            HorizontalAlignment = HorizontalAlignment.Center,
            VerticalAlignment = VerticalAlignment.Center,
        };
        System.Windows.Automation.AutomationProperties.SetName(icon, kind.ToString());
        TextBox body = new()
        {
            Text = message,
            IsReadOnly = true,
            TextWrapping = TextWrapping.Wrap,
            MaxWidth = 700,
            BorderThickness = new Thickness(0),
            Background = Brushes.Transparent,
            VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
            MaxHeight = 500,
            Padding = new Thickness(0, 2, 0, 2),
        };
        body.SetResourceReference(Control.ForegroundProperty, "Text");
        System.Windows.Automation.AutomationProperties.SetName(body, "Message");
        DockPanel row = new() { Margin = new Thickness(0, 0, 0, 12), LastChildFill = true };
        DockPanel.SetDock(icon, Dock.Left);
        row.Children.Add(icon);
        row.Children.Add(body);
        return row;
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
