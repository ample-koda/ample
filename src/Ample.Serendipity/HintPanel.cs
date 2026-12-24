using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;

namespace Ample.Serendipity;

/// <summary>
/// The hint of a control for the <see cref="HintPanel"/>: <see cref="TextProperty"/> when set (for a control whose tooltip is long), else the first line of its
/// tooltip text.
/// </summary>
public static class Hint
{
    /// <summary>The one-line hint of an element; wins over its tooltip.</summary>
    public static readonly DependencyProperty TextProperty =
        DependencyProperty.RegisterAttached("Text", typeof(string), typeof(Hint), new PropertyMetadata(null));

    /// <summary>Gets the hint set on an element.</summary>
    /// <param name="element">The element.</param>
    /// <returns>The hint, or null.</returns>
    public static string? GetText(DependencyObject element) => (string?)element?.GetValue(TextProperty);

    /// <summary>Sets the hint of an element.</summary>
    /// <param name="element">The element.</param>
    /// <param name="value">The hint.</param>
    public static void SetText(DependencyObject element, string? value) => element?.SetValue(TextProperty, value);

    /// <summary>The hint for what the mouse is over: the nearest element from there up to the root that has a hint or a text tooltip.</summary>
    /// <param name="over">The element under the mouse (may be a text run or a part of a template).</param>
    /// <returns>One line, or empty when nothing up the tree has a hint.</returns>
    public static string Find(DependencyObject? over)
    {
        for (DependencyObject? at = over; at is not null; at = Parent(at))
        {
            if (Own(at) is { Length: > 0 } text) return text;
        }

        return string.Empty;
    }

    private static string? Own(DependencyObject at)
    {
        if (GetText(at) is { Length: > 0 } set) return FirstLine(set);
        object? tip = at switch { FrameworkElement e => e.ToolTip, FrameworkContentElement c => c.ToolTip, _ => null };
        return tip switch
        {
            string s => FirstLine(s),
            ToolTip { Content: string s } => FirstLine(s),
            TextBlock { Text: { } s } => FirstLine(s),
            _ => null,
        };
    }

    private static string FirstLine(string text)
    {
        string trimmed = text.Trim();
        int end = trimmed.IndexOfAny(['\r', '\n']);
        return end < 0 ? trimmed : trimmed[..end].TrimEnd();
    }

    private static DependencyObject? Parent(DependencyObject at) =>
        at is Visual or System.Windows.Media.Media3D.Visual3D ? VisualTreeHelper.GetParent(at) ?? LogicalTreeHelper.GetParent(at) : LogicalTreeHelper.GetParent(at);
}

/// <summary>
/// The panel of the transport bar, a recessed well with the song name on top and one line of help for the control under the mouse below it (empty over nothing with a hint).
/// <see cref="Watch"/> it on the window; the panel follows the mouse moves of that root and never speaks to a screen reader.
/// </summary>
public sealed class HintPanel : UserControl
{
    private readonly TextBlock song = new() { FontSize = 12, FontWeight = FontWeights.SemiBold, TextTrimming = TextTrimming.CharacterEllipsis, TextWrapping = TextWrapping.NoWrap };
    private readonly InfoMarquee info = new();
    private readonly TextBlock hint;
    private PlayMode mode = PlayMode.Build;
    private UIElement? root;
    private string found = string.Empty;
    private string rest = TransportRules.Ready(KeyMap.PlayKeyOf(KeyMap.OwnKeys()));

    /// <summary>Initializes a new instance of the <see cref="HintPanel"/> class.</summary>
    public HintPanel()
    {
        BarFold.SetNoMenu(this, true);   // its hints stay in the tooltips of the controls
        hint = info.Line;
        hint.FontSize = 12;
        hint.FontFamily = new FontFamily("Bahnschrift SemiCondensed, Bahnschrift, Segoe UI");   // the owner's pick: narrow letters, so more fits without scrolling
        info.Text = TransportRules.Ready(KeyMap.PlayKeyOf(KeyMap.OwnKeys()));
        ShowMode();
        foreach (TextBlock line in new[] { song, hint })
        {
            line.Padding = new Thickness(0, 1, 0, 2);   // the descenders and accents stay inside the box the scroll clips at its sides
            line.LineHeight = line.FontSize * 1.4;
            line.LineStackingStrategy = LineStackingStrategy.MaxHeight;
        }

        song.SetResourceReference(TextBlock.ForegroundProperty, "BarSongText");
        Content = Well.Around(new StackPanel { VerticalAlignment = VerticalAlignment.Center, Children = { song, info } }, "BarWellBack", "BarWellShade", 4, 4,
            new Thickness(10, 1, 10, 1));
        Focusable = false;
        IsHitTestVisible = false;   // the panel itself is never what the mouse is over
        AutomationProperties.SetName(this, "Hint");
        AutomationProperties.SetLiveSetting(this, AutomationLiveSetting.Off);
        AutomationProperties.SetLiveSetting(hint, AutomationLiveSetting.Off);
    }

    /// <summary>Gets or sets the play mode: it colours the second line (amber in Build, blue in Fuse, green in Pulse).</summary>
    public PlayMode Mode
    {
        get => mode;
        set
        {
            if (mode == value) return;
            mode = value;
            ShowMode();
        }
    }

    /// <summary>Gets the resource key of the colour of a mode.</summary>
    /// <param name="mode">The mode.</param>
    /// <returns>The key.</returns>
    public static string ColorKey(PlayMode mode) => mode switch { PlayMode.Fuse => "BarInfoFuse", PlayMode.Pulse => "BarInfoPulse", _ => "BarInfoBuild" };

    /// <summary>Gets the scrolling second line.</summary>
    public InfoMarquee Info => info;

    private void ShowMode() => hint.SetResourceReference(TextBlock.ForegroundProperty, ColorKey(mode));

    /// <summary>Gets or sets the song name on the first line.</summary>
    public string SongName
    {
        get => song.Text;
        set => song.Text = value ?? string.Empty;
    }

    /// <summary>Gets the hint of what the mouse is over now (empty for none; the line then shows <see cref="RestText"/>).</summary>
    public string HintText => found;

    /// <summary>Gets or sets the line shown while the mouse is over nothing with a hint: the state of the transport (<see cref="TransportRules.Rest"/>).</summary>
    public string RestText
    {
        get => rest;
        set
        {
            rest = value ?? string.Empty;
            Show();
        }
    }

    /// <summary>Gets the second line as it shows now.</summary>
    public string ShownText => info.Text;

    /// <summary>Follows the mouse over a root (normally the main window): the hint of what it is over is shown, and cleared when it leaves.</summary>
    /// <param name="over">The root, or null to stop.</param>
    public void Watch(UIElement? over)
    {
        if (root is not null)
        {
            root.RemoveHandler(PreviewMouseMoveEvent, (MouseEventHandler)Moved);
            root.RemoveHandler(MouseLeaveEvent, (MouseEventHandler)Left);
        }

        root = over;
        if (over is null) return;
        over.AddHandler(PreviewMouseMoveEvent, (MouseEventHandler)Moved, handledEventsToo: true);
        over.AddHandler(MouseLeaveEvent, (MouseEventHandler)Left, handledEventsToo: true);
    }

    /// <summary>Shows the hint for an element (what a mouse move over it does; null clears).</summary>
    /// <param name="over">The element under the mouse.</param>
    public void ShowFor(DependencyObject? over)
    {
        found = Hint.Find(over);
        Show();
    }

    // the hint, else the state at rest: never an empty line
    private void Show()
    {
        string text = found.Length > 0 ? found : rest;
        info.Text = text;
    }

    private void Moved(object sender, MouseEventArgs e) => ShowFor(e.OriginalSource as DependencyObject);

    private void Left(object sender, MouseEventArgs e) => ShowFor(null);
}
