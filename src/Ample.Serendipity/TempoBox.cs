using System.Diagnostics;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Threading;

namespace Ample.Serendipity;

/// <summary>
/// The tempo in the transport bar (issue 72): drag up and down (1 for every 4 pixels, with Ctrl 0.1), the wheel, a double click or Enter to type, and
/// a menu with Tap tempo. Only the number moves while
/// it is dragged or turned; the song is written once, when it is let go or the wheel rests, because another tempo makes almost every sound again. A
/// song with later tempos has no one tempo: at rest this
/// is the first one and says so, while it plays it shows the tempo of the bar that plays and cannot be changed.
/// </summary>
public sealed class TempoBox : UserControl, IBarCompact
{
    private readonly TextBlock number = new()
    {
        FontSize = 18,
        FontWeight = FontWeights.SemiBold,
        HorizontalAlignment = HorizontalAlignment.Center,
        FontFamily = new FontFamily("Cascadia Mono, Consolas")
    };
    private readonly TextBlock unit = new() { FontSize = 11, HorizontalAlignment = HorizontalAlignment.Center, Text = "BPM" };
    private readonly TextBox typing = new()
    {
        Visibility = Visibility.Collapsed,
        FontSize = 15,
        VerticalAlignment = VerticalAlignment.Center,
        HorizontalContentAlignment = HorizontalAlignment.Center,
        MaxLength = 24
    };
    private readonly StackPanel lines;
    private readonly Border face;
    private readonly DispatcherTimer rest;
    private readonly TempoTaps taps = new();
    private double written = 120;
    private double shown = 120;
    private double? playing;
    private bool later;
    private string? closed = "Open a song first.";
    private bool flat;
    private double pressY;
    private double pressTempo;
    private bool dragging;

    private const double Wide = 64, Narrow = 48, Beside = 4;

    /// <inheritdoc/>
    public bool Compact
    {
        get => face.Width < Wide;
        set
        {
            if (value == Compact || flat) return;
            (face.Width, Margin) = value ? (Narrow, default) : (Wide, new Thickness(Beside, 0, 0, 0));
            // the bar measures again at once: everything between the face and this has to know
            for (DependencyObject? at = face; at is UIElement element && !ReferenceEquals(at, this); at = VisualTreeHelper.GetParent(at)) element.InvalidateMeasure();
        }
    }

    /// <summary>Initializes a new instance of the <see cref="TempoBox"/> class.</summary>
    public TempoBox()
    {
        lines = new StackPanel { VerticalAlignment = VerticalAlignment.Center, Children = { Held(number), Held(unit) } };
        number.SetResourceReference(TextBlock.ForegroundProperty, "BarDigits");
        unit.SetResourceReference(TextBlock.ForegroundProperty, "BarMuted");
        face = Well.Around(new Grid { Children = { lines, typing } }, "BarLcdBack", "BarLcdShade", 6, 5, new Thickness(4, 2, 4, 2));
        face.Width = Wide;
        face.Cursor = Cursors.SizeNS;
        Content = face;
        Focusable = true;
        IsTabStop = true;
        Margin = new Thickness(Beside, 0, 0, 0);
        AutomationProperties.SetName(this, "Tempo");
        rest = UiTurn.Rest(TimeSpan.FromMilliseconds(300));
        rest.Tick += (_, _) => Land();
        typing.KeyDown += TypingKey;
        typing.LostKeyboardFocus += (_, _) => EndTyping();
        AutomationProperties.SetName(typing, "Tempo in beats per minute");
        ContextMenu = new ContextMenu();
        ContextMenu.Opened += (_, _) => FillMenu();
        FillMenu();
        Render();
    }

    /// <summary>Gets or sets whether the tempo is a line of the song display (AMPLE Metal): the number and BPM beside each other, without a box; it is changed in the same ways.</summary>
    internal bool Flat
    {
        get => flat;
        set
        {
            flat = value;
            if (!value) return;
            face.Width = double.NaN;
            (face.Background, face.BorderThickness, Margin) = (Brushes.Transparent, default, default);
            Grid inside = (Grid)face.Child;
            Border inner = (Border)inside.Children[0];
            (inner.BorderThickness, inner.Padding) = (default, default);
            inside.Children[1].Visibility = Visibility.Collapsed;   // the shade of the well
            lines.Orientation = Orientation.Horizontal;
            number.FontFamily = unit.FontFamily = new FontFamily("Consolas");
            (number.FontSize, unit.FontSize, number.FontWeight) = (11, 11, FontWeights.Normal);
            unit.Margin = new Thickness(3, 0, 0, 0);
            unit.SetResourceReference(TextBlock.ForegroundProperty, "BarDigits");
            (typing.FontSize, typing.MinWidth, typing.Padding) = (11, 52, default);
        }
    }

    /// <summary>Raised once for a drag, a turn of the wheel, a typed number or a row of taps: the new tempo of the song.</summary>
    public event Action<double>? TempoCommitted;

    /// <summary>Raised when a typed text is no tempo, with the reason.</summary>
    public event Action<string>? Refused;

    /// <summary>Raised when the menu asks for the meter of the song or for its later tempos.</summary>
    public event Action<string>? AskedFor;

    /// <summary>Gets or sets the clock of the taps in milliseconds (a test gives its own).</summary>
    internal Func<double> Now { get; set; } = () => Stopwatch.GetTimestamp() * 1000.0 / Stopwatch.Frequency;

    /// <summary>Gets the number that shows.</summary>
    public double Shown => shown;

    /// <summary>Gets whether it can be changed now.</summary>
    public bool CanChange => closed is null && !(later && playing is not null);

    /// <summary>Shows a song.</summary>
    /// <param name="tempo">The first tempo of the song.</param>
    /// <param name="hasLater">Whether the song has later tempos.</param>
    /// <param name="why">Why it cannot be changed, or null.</param>
    public void Show(double tempo, bool hasLater, string? why)
    {
        written = tempo;
        later = hasLater;
        closed = why;
        Render();
    }

    /// <summary>Tells the tempo of the bar that plays, or null when nothing plays.</summary>
    /// <param name="tempo">The tempo.</param>
    public void ShowPlaying(double? tempo)
    {
        double? next = tempo is { } t ? Math.Round(t, 2) : null;
        if (next == playing) return;
        playing = next;
        if (later) Render();
    }

    // a long number (92.3456) gets smaller, it is never cut
    private static Viewbox Held(TextBlock text) => new() { Child = text, Stretch = Stretch.Uniform, StretchDirection = StretchDirection.DownOnly };

    private bool Busy => dragging || rest.IsEnabled || typing.Visibility == Visibility.Visible;

    private void Render()
    {
        if (!Busy) shown = later && playing is { } now ? now : written;
        number.Text = TempoTyping.Text(shown);
        unit.Text = later && playing is null ? "at bar 1" : "BPM";
        face.Opacity = closed is null ? 1 : 0.5;
        face.Cursor = CanChange ? Cursors.SizeNS : Cursors.Arrow;
        ToolTip = closed ?? (later
            ? playing is not null ? "The tempo of the bar that plays. This song has later tempos: stop to change the first one."
                : "The tempo at bar 1. This song has later tempos: change those in the tempo lane."
            : "The tempo of the song. Drag to change it, or double-click to type. Hold Ctrl for tenths.");
        AutomationProperties.SetItemStatus(this, TempoTyping.Text(shown) + " BPM");
    }

    private void Put(double tempo)
    {
        shown = tempo;
        number.Text = TempoTyping.Text(tempo);
    }

    private void Land()
    {
        rest.Stop();
        double tempo = shown;
        taps.Reset();
        Commit(tempo);
        Render();
    }

    // the number stays while the song is written and checked again; the host shows the old one when the song refuses it
    private void Commit(double tempo)
    {
        if (tempo == written) return;
        written = tempo;
        TempoCommitted?.Invoke(tempo);
    }

    private void WaitToLand(double milliseconds)
    {
        rest.Interval = TimeSpan.FromMilliseconds(milliseconds);
        rest.Stop();
        rest.Start();
    }

    /// <summary>A step of the wheel or an arrow key: shown at once, written when it rests.</summary>
    /// <param name="up">Up or down.</param>
    /// <param name="fine">A tenth.</param>
    internal void Step(bool up, bool fine)
    {
        if (!CanChange) return;
        double from = rest.IsEnabled ? shown : written;
        WaitToLand(300);
        Put(TempoTyping.Dragged(from, up ? 4 : -4, fine));
    }

    /// <summary>A tap on the beat; the taps are written two seconds after the last one.</summary>
    internal void Tap()
    {
        if (!CanChange || taps.Hear(Now()) is not { } tempo) return;
        WaitToLand(2000);
        Put(tempo);
    }

    /// <summary>Opens the field to type in.</summary>
    internal void Type()
    {
        if (closed is not null) Refused?.Invoke(closed);   // a double click that does nothing says why
        if (!CanChange) return;
        rest.Stop();
        typing.Text = TempoTyping.Text(written);
        typing.Visibility = Visibility.Visible;
        lines.Visibility = Visibility.Hidden;
        typing.Focus();
        typing.SelectAll();
    }

    private void EndTyping()
    {
        if (typing.Visibility != Visibility.Visible) return;
        typing.Visibility = Visibility.Collapsed;
        lines.Visibility = Visibility.Visible;
        Render();
    }

    private void TypingKey(object sender, KeyEventArgs e)
    {
        if (e.Key == Key.Escape)
        {
            EndTyping();
            Focus();
            e.Handled = true;
        }
        else if (e.Key == Key.Enter)
        {
            (double tempo, string? error) = TempoTyping.Read(typing.Text);
            e.Handled = true;
            if (error is not null)
            {
                Refused?.Invoke(error);   // the old tempo stays; the field stays open with what was typed
                typing.ToolTip = error;
                typing.SelectAll();
                return;
            }

            EndTyping();
            Focus();
            Commit(tempo);
            Render();
        }
    }

    private void FillMenu()
    {
        ContextMenu!.Items.Clear();
        MenuItem Item(string header, Action run, bool enabled, string keys = "")
        {
            MenuItem item = new() { Header = header, IsEnabled = enabled, InputGestureText = keys };
            item.Click += (_, _) => run();
            ContextMenu.Items.Add(item);
            return item;
        }

        Item("Tap tempo", Tap, CanChange).StaysOpenOnClick = true;   // the menu stays: the next taps go on the same line
        Item("Type a tempo…", Type, CanChange, "Double-click");
        ContextMenu.Items.Add(new Separator());
        Item("Meter…", () => AskedFor?.Invoke("meter"), closed is null);
        Item("Tempo changes over the song…", () => AskedFor?.Invoke("lane"), closed is null);
    }

    /// <inheritdoc/>
    protected override void OnMouseLeftButtonDown(MouseButtonEventArgs e)
    {
        ArgumentNullException.ThrowIfNull(e);
        base.OnMouseLeftButtonDown(e);
        if (typing.Visibility == Visibility.Visible) return;
        Focus();
        e.Handled = true;
        if (!CanChange) return;
        if (e.ClickCount == 2)
        {
            Type();
            return;
        }

        if (rest.IsEnabled) Land();
        pressY = e.GetPosition(this).Y;
        pressTempo = written;
        dragging = true;
        CaptureMouse();
    }

    /// <inheritdoc/>
    protected override void OnMouseMove(MouseEventArgs e)
    {
        ArgumentNullException.ThrowIfNull(e);
        base.OnMouseMove(e);
        if (dragging) Put(TempoTyping.Dragged(pressTempo, pressY - e.GetPosition(this).Y, (Keyboard.Modifiers & ModifierKeys.Control) != 0));
    }

    /// <inheritdoc/>
    protected override void OnMouseLeftButtonUp(MouseButtonEventArgs e)
    {
        base.OnMouseLeftButtonUp(e);
        EndDrag(true);
    }

    /// <inheritdoc/>
    protected override void OnLostMouseCapture(MouseEventArgs e)
    {
        base.OnLostMouseCapture(e);
        EndDrag(false);
    }

    // one drag is one change of the song; a drag that is cancelled writes nothing
    private void EndDrag(bool keep)
    {
        if (!dragging) return;
        dragging = false;
        if (IsMouseCaptured) ReleaseMouseCapture();
        double tempo = shown;
        if (keep) Commit(tempo);
        Render();
    }

    /// <inheritdoc/>
    protected override void OnMouseWheel(MouseWheelEventArgs e)
    {
        ArgumentNullException.ThrowIfNull(e);
        base.OnMouseWheel(e);
        if (!CanChange || dragging) return;
        Step(e.Delta > 0, (Keyboard.Modifiers & ModifierKeys.Control) != 0);
        e.Handled = true;
    }

    /// <inheritdoc/>
    protected override void OnKeyDown(KeyEventArgs e)
    {
        ArgumentNullException.ThrowIfNull(e);
        base.OnKeyDown(e);
        if (e.Handled || typing.Visibility == Visibility.Visible) return;
        switch (e.Key)
        {
            case Key.Escape when dragging: EndDrag(false); break;
            case Key.Enter: Type(); break;
            case Key.Up or Key.Down: Step(e.Key == Key.Up, (Keyboard.Modifiers & ModifierKeys.Control) != 0); break;
            default: return;
        }

        e.Handled = true;
    }
}
