using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;

namespace Ample.Serendipity;

/// <summary>One button of a <see cref="RollPrompt"/>.</summary>
/// <param name="Text">The word on it.</param>
/// <param name="Run">What it does.</param>
public sealed record PromptChoice(string Text, Action Run);

/// <summary>
/// A small frame over the piano roll that says why something does not work there and offers the way on, at the place where the person clicked: the notes are written as
/// chords (issue 44), or the clip ends here (issue 10). Enter takes the first button, Esc is "Not now".
/// </summary>
public sealed class RollPrompt : Border
{
    private const string NotNow = "Not now";

    private readonly TextBlock line = new() { TextWrapping = TextWrapping.Wrap, FontWeight = FontWeights.SemiBold, Margin = new Thickness(0, 0, 0, 8) };
    private readonly StackPanel buttons = new() { Orientation = Orientation.Horizontal };
    private PromptChoice? first;
    private Action? later;
    private IInputElement? before;

    /// <summary>Initializes a new instance of the <see cref="RollPrompt"/> class; it is hidden until <see cref="Show"/>.</summary>
    public RollPrompt()
    {
        Visibility = Visibility.Collapsed;
        HorizontalAlignment = HorizontalAlignment.Center;
        VerticalAlignment = VerticalAlignment.Center;
        MaxWidth = 560;
        Padding = new Thickness(16, 12, 16, 12);
        BorderThickness = new Thickness(1);
        CornerRadius = new CornerRadius(4);
        Focusable = true;
        FocusVisualStyle = null;
        SetResourceReference(BackgroundProperty, "Panel");
        SetResourceReference(BorderBrushProperty, "Accent");
        line.SetResourceReference(TextBlock.ForegroundProperty, "Text");
        AutomationProperties.SetName(this, "Piano roll question");
        AutomationProperties.SetLiveSetting(line, AutomationLiveSetting.Polite);
        Child = new StackPanel { Children = { line, buttons } };
        PreviewKeyDown += (_, e) =>
        {
            if (e.Key == Key.Escape) Close(later);
            else if (e.Key == Key.Enter && !buttons.Children.OfType<Button>().Skip(1).Any(b => b.IsKeyboardFocused)) Close(first?.Run ?? later);
            else return;
            e.Handled = true;
        };
    }

    /// <summary>Gets a value indicating whether the frame shows.</summary>
    public bool IsOpen => Visibility == Visibility.Visible;

    /// <summary>Gets the line it shows.</summary>
    public string Line => line.Text;

    /// <summary>Shows a line with buttons; "Not now" comes behind them.</summary>
    /// <param name="text">The line.</param>
    /// <param name="choices">The buttons, the first one is what Enter does.</param>
    /// <param name="notNow">What "Not now" does besides closing, or null.</param>
    public void Show(string text, IReadOnlyList<PromptChoice> choices, Action? notNow = null)
    {
        ArgumentNullException.ThrowIfNull(choices);
        line.Text = text;
        first = choices.Count > 0 ? choices[0] : null;
        later = notNow;
        buttons.Children.Clear();
        foreach (PromptChoice choice in choices) buttons.Children.Add(Make(choice.Text, choice.Run, ReferenceEquals(choice, first)));
        buttons.Children.Add(Make(NotNow, notNow, false));
        if (!IsOpen) before = Keyboard.FocusedElement;
        Visibility = Visibility.Visible;
        buttons.Children[0].Focus();
    }

    /// <summary>Hides the frame without a choice (another clip is shown).</summary>
    public void Hide() => Visibility = Visibility.Collapsed;

    private void Close(Action? run)
    {
        Hide();
        before?.Focus();   // back to the roll, so the next click or key goes there
        before = null;
        run?.Invoke();
    }

    private Button Make(string text, Action? run, bool primary)
    {
        Button button = new() { Content = text, Margin = new Thickness(0, 0, 8, 0), Padding = new Thickness(12, 3, 12, 3), MinHeight = 24 };
        AutomationProperties.SetName(button, text);
        if (primary)
        {
            button.SetResourceReference(BackgroundProperty, "Accent");
            button.Foreground = Brushes.White;
        }

        button.Click += (_, _) => Close(run);
        return button;
    }
}
