using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Threading;
using Ample.Language;
using ICSharpCode.AvalonEdit;
using ICSharpCode.AvalonEdit.Document;
using ICSharpCode.AvalonEdit.Rendering;

namespace Ample.Serendipity;

/// <summary>
/// The tooltips of the source editor (owner rules 2026-12-08): a popup that never covers the hovered line or token (<see cref="TipPlacement"/>), that stays open
/// while the pointer is on the token or inside it, and that closes a moment after the pointer left both, on Esc and on a scroll. The hover of a value shows its
/// one-line text first and grows into the details (rows, Play and Loop) after <see cref="HoverDetailsDelay"/> seconds, or at once when the pointer moves into it.
/// </summary>
public sealed partial class CodeEditor
{
    private const double TipCloseMs = 250;
    private Popup? tipPopup;
    private Border? tipFrame;
    private (int Start, int End) tipToken;
    private Func<FrameworkElement>? tipDetails;
    private int tipLine;
    private DispatcherTimer? tipDetailsTimer;
    private DispatcherTimer? tipCloseTimer;
    private DateTime tipPlayingUntil = DateTime.MinValue;
    private bool tipLooping;
    private bool tipPlayed;

    // the editor whose hover popup is open (one at a time: a popup follows the pointer), so the window's Escape reaches it wherever the focus is
    private static CodeEditor? tipOwner;

    /// <summary>Closes the open hover popup of any editor and stops what it plays (Escape of the window, which runs before the editor sees the key).</summary>
    /// <returns>True when the popup was playing, so the key is taken; false when nothing played (the key goes on to the window's own Escape).</returns>
    internal static bool CloseOpenTip()
    {
        if (tipOwner is not { } owner) return false;
        bool played = owner.tipPlayed;
        owner.CloseTip();
        return played;
    }

    /// <summary>Gets or sets the seconds after which the hover of a value grows into its details (0: at once; the setting <c>hoverDetailsDelay</c>).</summary>
    public double HoverDetailsDelay { get; set; } = EditorSettings.DefaultHoverDetailsDelay;

    /// <summary>Gets or sets why Play of a value cannot play at a line (null: it can), set by the document.</summary>
    public Func<ValuePlay, int, string?>? ValuePlayBlocked { get; set; }

    /// <summary>Gets or sets what plays a value at a line, once or in a loop (the document plays it through the audition of the piano roll).</summary>
    public Action<ValuePlay, int, bool>? ValuePlayStart { get; set; }

    /// <summary>Gets or sets what stops the value that plays.</summary>
    public Action? ValuePlayStop { get; set; }

    /// <summary>Gets the popup of the hover that is open, or null (for a test).</summary>
    internal Popup? TipShown => tipPopup is { IsOpen: true } ? tipPopup : null;

    /// <summary>Gets the token the open popup belongs to, as a box in the text view (for a test).</summary>
    internal TipBox? TipTokenBox => tipPopup is null ? null : TokenBox(tipToken.Start, tipToken.End).Token;

    /// <summary>Gets the box of the open popup in the text view (for a test).</summary>
    internal TipBox? TipBoxShown => tipPopup is { IsOpen: true } p && tipFrame is { } f
        ? new TipBox(p.HorizontalOffset, p.VerticalOffset, p.HorizontalOffset + f.ActualWidth, p.VerticalOffset + f.ActualHeight)
        : null;

    /// <summary>Shows the details of the open popup at once (as when the delay ran out; for a test and a picture).</summary>
    internal void ExpandTip() => ShowDetails();

    // the word around an offset that a popup belongs to: the run of characters between spaces, quotes, braces, bars, brackets and commas
    private (int Start, int End) TokenAround(int offset)
    {
        string text = editor.Text;
        static bool Stop(char c) => char.IsWhiteSpace(c) || c is '"' or '{' or '}' or '|' or '(' or ')' or ',';
        int start = Math.Clamp(offset, 0, text.Length), end = start;
        while (start > 0 && !Stop(text[start - 1])) start--;
        while (end < text.Length && !Stop(text[end])) end++;
        if (end == start && end < text.Length) end++;
        return (start, end);
    }

    // the token and its line as boxes in the text view
    private (TipBox Token, double LineTop, double LineBottom) TokenBox(int start, int end)
    {
        TextView view = editor.TextArea.TextView;
        TextLocation a = editor.Document.GetLocation(Math.Clamp(start, 0, editor.Document.TextLength));
        TextLocation b = editor.Document.GetLocation(Math.Clamp(end, 0, editor.Document.TextLength));
        Point top = view.GetVisualPosition(new TextViewPosition(a), VisualYPosition.LineTop) - view.ScrollOffset;
        Point bottom = view.GetVisualPosition(new TextViewPosition(a), VisualYPosition.LineBottom) - view.ScrollOffset;
        Point right = view.GetVisualPosition(new TextViewPosition(b), VisualYPosition.LineTop) - view.ScrollOffset;
        double r = b.Line == a.Line ? Math.Max(right.X, top.X + 1) : top.X + 8;
        return (new TipBox(top.X, top.Y, r, bottom.Y), top.Y, bottom.Y);
    }

    /// <summary>Opens a popup for the token at an offset: the content now, and the details later when there are any.</summary>
    /// <param name="content">What it shows first.</param>
    /// <param name="offset">The offset the pointer is on.</param>
    /// <param name="details">The details it grows into, or null.</param>
    /// <param name="name">The name for UI Automation.</param>
    internal void ShowTip(FrameworkElement content, int offset, Func<FrameworkElement>? details = null, string name = "Help")
    {
        CloseTip();
        tipToken = TokenAround(offset);
        tipLine = editor.Document.GetLocation(Math.Clamp(offset, 0, editor.Document.TextLength)).Line;
        tipDetails = details;
        tipFrame = new Border
        {
            Child = content,
            Background = PopupBack,
            BorderBrush = PopupLine,
            BorderThickness = new Thickness(1),
            Padding = new Thickness(10, 8, 10, 8),
        };
        TextElementFont(tipFrame);
        System.Windows.Automation.AutomationProperties.SetName(tipFrame, name);
        tipFrame.MouseEnter += (_, _) =>
        {
            tipCloseTimer?.Stop();
            ShowDetails();   // into the popup: the details at once
        };
        tipFrame.MouseLeave += (_, _) => CloseTipSoon();
        tipFrame.PreviewKeyDown += (_, e) => { if (e.Key == Key.Escape) { CloseTip(); e.Handled = true; } };
        tipPopup = new Popup
        {
            Child = tipFrame,
            StaysOpen = true,
            AllowsTransparency = true,
            Placement = PlacementMode.Relative,
            PlacementTarget = editor.TextArea.TextView,
        };
        PlaceTip();
        tipPopup.IsOpen = true;
        tipOwner = this;
        if (details is null) return;
        if (HoverDetailsDelay <= 0) { ShowDetails(); return; }
        tipDetailsTimer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(HoverDetailsDelay) };
        tipDetailsTimer.Tick += (_, _) => ShowDetails();
        tipDetailsTimer.Start();
    }

    private static void TextElementFont(Border frame)
    {
        System.Windows.Documents.TextElement.SetFontFamily(frame, UiFont);
        System.Windows.Documents.TextElement.SetFontSize(frame, 12.5);
        System.Windows.Documents.TextElement.SetForeground(frame, TextBrush);
    }

    private void ShowDetails()
    {
        tipDetailsTimer?.Stop();
        if (tipDetails is not { } make || tipFrame is null) return;
        tipDetails = null;
        tipFrame.Child = make();
        PlaceTip();
    }

    // places the popup by the rule of TipPlacement: below the line, else above, else the side with more room, capped and scrolling
    private void PlaceTip()
    {
        if (tipPopup is null || tipFrame is null) return;
        TextView view = editor.TextArea.TextView;
        (TipBox token, double lineTop, double lineBottom) = TokenBox(tipToken.Start, tipToken.End);
        TipBox room = new(0, 0, Math.Max(view.ActualWidth, 1), Math.Max(view.ActualHeight, 1));
        if (tipFrame.Child is ScrollViewer scroller) tipFrame.Child = (UIElement)scroller.Content;
        tipFrame.MaxWidth = 600;
        tipFrame.MaxHeight = double.PositiveInfinity;
        tipFrame.Measure(new Size(double.PositiveInfinity, double.PositiveInfinity));
        Size want = tipFrame.DesiredSize;
        TipPlace place = TipCallers.Hover(want.Width, want.Height, lineTop, lineBottom, token, room);
        if (place.MaxWidth is { } w)
        {
            tipFrame.MaxWidth = w;
            tipFrame.Measure(new Size(w, double.PositiveInfinity));
            place = TipCallers.Hover(Math.Min(w, tipFrame.DesiredSize.Width), tipFrame.DesiredSize.Height, lineTop, lineBottom, token, room);
        }

        if (place.MaxHeight is { } h)
        {
            UIElement inner = tipFrame.Child;
            tipFrame.Child = new ScrollViewer { Content = inner, VerticalScrollBarVisibility = ScrollBarVisibility.Auto, MaxHeight = h - 18 };
            tipFrame.MaxHeight = h;
        }

        tipPopup.HorizontalOffset = place.Left;
        tipPopup.VerticalOffset = place.Top;
    }

    // whether the pointer is on the token of the popup or inside the popup
    private bool PointerOnTip()
    {
        if (tipFrame?.IsMouseOver == true) return true;
        if (tipPopup is null) return false;
        Point at = Mouse.GetPosition(editor.TextArea.TextView);
        TipBox token = TokenBox(tipToken.Start, tipToken.End).Token;
        return at.X >= token.Left - 2 && at.X <= token.Right + 2 && at.Y >= token.Top && at.Y <= token.Bottom;
    }

    // the pointer left the token or the popup: it closes after a short grace, unless the pointer came back to one of them
    private void CloseTipSoon()
    {
        if (tipPopup is null) return;
        if (tipCloseTimer is null)
        {
            tipCloseTimer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(TipCloseMs) };
            tipCloseTimer.Tick += (_, _) =>
            {
                tipCloseTimer.Stop();
                if (!PointerOnTip()) CloseTip();
            };
        }

        tipCloseTimer.Stop();
        tipCloseTimer.Start();
    }

    /// <summary>Closes the popup of the hover and stops what it plays.</summary>
    internal void CloseTip()
    {
        tipDetailsTimer?.Stop();
        tipCloseTimer?.Stop();
        tipDetails = null;
        if (tipPlayed)
        {
            tipPlayed = false;
            tipLooping = false;
            tipPlayingUntil = DateTime.MinValue;
            ValuePlayStop?.Invoke();
        }

        if (tipOwner == this) tipOwner = null;
        if (tipPopup is null) return;
        tipPopup.IsOpen = false;
        tipPopup = null;
        tipFrame = null;
    }

    /// <summary>The details of a value: the title, a row for each fact, and Play and Loop when it can be heard.</summary>
    /// <param name="detail">The details.</param>
    /// <returns>The view.</returns>
    internal FrameworkElement ValueDetailView(ValueDetail detail)
    {
        ArgumentNullException.ThrowIfNull(detail);
        StackPanel panel = new() { MaxWidth = 560 };
        System.Windows.Automation.AutomationProperties.SetName(panel, "Value details");
        panel.Children.Add(new TextBlock { Text = detail.Title, FontSize = 14, FontWeight = FontWeights.SemiBold, Foreground = TextBrush, Margin = new Thickness(0, 0, 0, 6) });
        Grid rows = new();
        rows.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        rows.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        foreach (ValueRow row in detail.Rows)
        {
            rows.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            TextBlock label = new() { Text = row.Label, Foreground = MutedText, Margin = new Thickness(0, 2, 14, 2) };
            TextBlock value = new() { Text = row.Value, Foreground = TextBrush, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 2, 0, 2) };
            Grid.SetRow(label, rows.RowDefinitions.Count - 1);
            Grid.SetRow(value, rows.RowDefinitions.Count - 1);
            Grid.SetColumn(value, 1);
            rows.Children.Add(label);
            rows.Children.Add(value);
        }

        panel.Children.Add(rows);
        if (detail.Play is { } play) panel.Children.Add(PlayButtons(play));
        return panel;
    }

    private StackPanel PlayButtons(ValuePlay play)
    {
        int line = tipLine;
        string? blocked = ValuePlayStart is null ? "No audition here" : ValuePlayBlocked?.Invoke(play, line);
        StackPanel bar = new() { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 8, 0, 0) };
        Button once = new() { Content = "▶ Play", Padding = new Thickness(10, 2, 10, 3), Margin = new Thickness(0, 0, 6, 0), IsEnabled = blocked is null };
        ToggleButton loop = new() { Content = "⟳ Loop", Padding = new Thickness(10, 2, 10, 3), IsEnabled = blocked is null };
        foreach (ButtonBase b in new ButtonBase[] { once, loop })
        {
            b.FontFamily = UiFont;
            b.Focusable = false;   // a click keeps the keyboard where it was, so Escape still goes through the window (CloseOpenTip)
            if (blocked is not null)
            {
                b.ToolTip = blocked;
                ToolTipService.SetShowOnDisabled(b, true);
            }
        }

        System.Windows.Automation.AutomationProperties.SetName(once, "Play");
        System.Windows.Automation.AutomationProperties.SetName(loop, "Loop");
        double seconds = Math.Max(0.3, play.Beats * 60 / Math.Max(1, Tempo));
        once.Click += (_, _) =>
        {
            if (tipLooping || DateTime.UtcNow < tipPlayingUntil)
            {
                StopTipPlay(loop);   // a second click stops it
                return;
            }

            tipPlayed = true;
            tipPlayingUntil = DateTime.UtcNow.AddSeconds(seconds);
            ValuePlayStart?.Invoke(play, line, false);
        };
        loop.Click += (_, _) =>
        {
            if (loop.IsChecked != true) { StopTipPlay(loop); return; }
            tipPlayed = true;
            tipLooping = true;
            ValuePlayStart?.Invoke(play, line, true);
        };
        bar.Children.Add(once);
        bar.Children.Add(loop);
        return bar;
    }

    private void StopTipPlay(ToggleButton loop)
    {
        tipLooping = false;
        tipPlayingUntil = DateTime.MinValue;
        loop.IsChecked = false;
        ValuePlayStop?.Invoke();
    }

    /// <summary>Gets or sets the tempo of the song for the length of Play (the document keeps it current).</summary>
    public double Tempo { get; set; } = 120;

    /// <summary>The help popup of a value as the hover draws it, grown into its details, at a piece of text (a picture run and a test).</summary>
    /// <param name="needle">The text whose first character the pointer is on.</param>
    /// <returns>True when a popup opened.</returns>
    internal bool OpenValueTipAt(string needle)
    {
        int offset = editor.Text.IndexOf(needle, StringComparison.Ordinal);
        if (Assist is not { } language || offset < 0) return false;
        TextLocation at = editor.Document.GetLocation(offset);
        DocTipContent? help = language.HoverTip(editor.Text, at.Line, at.Column);
        ValueDetail? detail = language.ValueDetail(editor.Text, at.Line, at.Column);
        if (help is null) return false;
        ShowTip(DocTipView(null, help), offset, detail is null ? null : () => ValueDetailView(detail));
        return true;
    }
}
