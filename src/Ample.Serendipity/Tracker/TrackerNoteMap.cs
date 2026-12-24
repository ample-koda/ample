using System.Globalization;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Automation.Peers;
using System.Windows.Input;
using System.Windows.Media;
using Ample.Tracker;

namespace Ample.Serendipity.Tracker;

/// <summary>The keys of an instrument as a keyboard: ten rows of an octave, every key in the colour of the sample it plays. Drag over keys, or use the arrows with Shift, to give
/// them a sample.</summary>
public sealed class TrackerNoteMap : FrameworkElement
{
    private const int Octaves = 10;
    private const double RowHeight = 15, Left = 26;
    private static readonly bool[] Black = [false, true, false, true, false, false, true, false, true, false, true, false];
    private TrackerInstrument? shown;
    private int from = TrackerNote.Middle, to = TrackerNote.Middle;
    private bool pressed;

    /// <summary>Initializes a new instance of the <see cref="TrackerNoteMap"/> class.</summary>
    public TrackerNoteMap()
    {
        Height = (Octaves * RowHeight) + 2;
        Focusable = true;
        ClipToBounds = true;
        Margin = new Thickness(0, 0, 0, 4);
        AutomationProperties.SetName(this, "Keys and samples");
        AutomationProperties.SetHelpText(this, "Arrows move over the keys, Shift selects more, Enter gives them a sample.");
    }

    /// <summary>Raised when keys are chosen to get a sample: the first and the last, 1 to 120.</summary>
    public event Action<int, int>? Asked;

    /// <summary>Raised when other keys are selected.</summary>
    public event Action? Chosen;

    /// <summary>Gets the selected keys.</summary>
    public (int From, int To) Keys => (Math.Min(from, to), Math.Max(from, to));

    /// <summary>Gets what the selected keys play, as a sentence.</summary>
    public string Status
    {
        get
        {
            (int a, int b) = Keys;
            string keys = a == b ? CellCodec.NoteName((byte)a) : $"{CellCodec.NoteName((byte)a)} to {CellCodec.NoteName((byte)b)}";
            if (shown is null || a - TrackerNote.Min >= shown.Map.Length) return keys;
            NoteMapEntry e = shown.Map[a - TrackerNote.Min];
            return e.Sample == 0 ? $"{keys}: no sample" : $"{keys}: sample {e.Sample.ToString(CultureInfo.InvariantCulture)}{(e.Note == a ? string.Empty : " at " + CellCodec.NoteName(e.Note))}";
        }
    }

    /// <summary>Shows an instrument.</summary>
    /// <param name="instrument">The instrument, or null.</param>
    public void Show(TrackerInstrument? instrument)
    {
        if (ReferenceEquals(shown, instrument)) return;
        shown = instrument;
        AutomationProperties.SetItemStatus(this, Status);
        InvalidateVisual();
    }

    /// <inheritdoc/>
    protected override AutomationPeer OnCreateAutomationPeer() => new DrawnViewPeer(this, nameof(TrackerNoteMap));

    /// <inheritdoc/>
    protected override void OnRender(DrawingContext dc)
    {
        ArgumentNullException.ThrowIfNull(dc);
        TrackerColors c = TrackerColors.For(this);
        dc.DrawRectangle(c.Back, null, new Rect(RenderSize));
        double key = KeyWidth, dpi = VisualTreeHelper.GetDpi(this).PixelsPerDip;
        (int a, int b) = Keys;
        for (int o = 0; o < Octaves; o++)
        {
            double y = (Octaves - 1 - o) * RowHeight;
            dc.DrawText(Label("C" + o.ToString(CultureInfo.InvariantCulture), c.Muted, dpi, 9), new Point(2, y + 1));
            for (int n = 0; n < 12; n++)
            {
                int note = (o * 12) + n + TrackerNote.Min;
                Rect box = new(Left + (n * key), y + 1, Math.Max(1, key - 1), RowHeight - 2);
                int sample = shown is not null && note - TrackerNote.Min < shown.Map.Length ? shown.Map[note - TrackerNote.Min].Sample : 0;
                dc.DrawRectangle(sample > 0 ? ColorOf(sample) : Black[n] ? c.Bar : c.Beat, note >= a && note <= b ? c.Cursor : null, box);
                // the number says it too: the colour is not the only sign
                if (sample > 0 && key >= 16) dc.DrawText(Label(sample.ToString(CultureInfo.InvariantCulture), Brushes.Black, dpi, 9), new Point(box.X + 2, y + 1));
            }
        }
    }

    /// <inheritdoc/>
    protected override void OnMouseLeftButtonDown(MouseButtonEventArgs e)
    {
        ArgumentNullException.ThrowIfNull(e);
        Focus();
        pressed = CaptureMouse();
        from = to = KeyAt(e.GetPosition(this));
        Told();
        e.Handled = true;
    }

    /// <inheritdoc/>
    protected override void OnMouseMove(MouseEventArgs e)
    {
        ArgumentNullException.ThrowIfNull(e);
        if (!pressed) return;
        to = KeyAt(e.GetPosition(this));
        Told();
    }

    /// <inheritdoc/>
    protected override void OnMouseLeftButtonUp(MouseButtonEventArgs e)
    {
        if (!pressed) return;
        ReleaseMouseCapture();
        // a click only selects, so a key can be read; a drag asks for its sample at once
        if (from != to) Asked?.Invoke(Keys.From, Keys.To);
    }

    /// <inheritdoc/>
    protected override void OnLostMouseCapture(MouseEventArgs e) => pressed = false;

    /// <inheritdoc/>
    protected override void OnKeyDown(KeyEventArgs e)
    {
        ArgumentNullException.ThrowIfNull(e);
        int by = e.Key switch { Key.Left => -1, Key.Right => 1, Key.Up => 12, Key.Down => -12, _ => 0 };
        if (by != 0)
        {
            to = Math.Clamp(to + by, TrackerNote.Min, TrackerNote.Max);
            if (!Keyboard.Modifiers.HasFlag(ModifierKeys.Shift)) from = to;
            Told();
        }
        else if (e.Key == Key.Enter)
        {
            Asked?.Invoke(Keys.From, Keys.To);
        }
        else
        {
            return;
        }

        e.Handled = true;
    }

    private double KeyWidth => Math.Max(4, (ActualWidth - Left) / 12);

    private static Brush ColorOf(int sample) => StaticFrozen.Of(new SolidColorBrush(WaveColors.FromHsl(sample * 47 % 360, 0.45, 0.72)));

    private static FormattedText Label(string text, Brush color, double dpi, double size) =>
        new(text, CultureInfo.InvariantCulture, FlowDirection.LeftToRight, new Typeface("Segoe UI"), size, color, dpi);

    private int KeyAt(Point at)
    {
        int octave = Math.Clamp(Octaves - 1 - (int)Math.Floor(at.Y / RowHeight), 0, Octaves - 1), n = Math.Clamp((int)Math.Floor((at.X - Left) / KeyWidth), 0, 11);
        return (octave * 12) + n + TrackerNote.Min;
    }

    private void Told()
    {
        AutomationProperties.SetItemStatus(this, Status);
        Chosen?.Invoke();
        InvalidateVisual();
    }
}
