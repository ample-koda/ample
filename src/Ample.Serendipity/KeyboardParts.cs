using System.Globalization;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Input;
using System.Windows.Media;

namespace Ample.Serendipity;

/// <summary>
/// The keys of the on-screen keyboard (todo K1, the twin of <c>web/app/virtual-keyboard.js</c>): white and black keys from <see cref="First"/> to <see cref="Last"/>,
/// the name at each C, lit keys, and the mouse: a press plays the key (the height where it is hit sets the velocity, low is loud), a drag over the keys plays the
/// keys it passes (a glissando), the release lets go.
/// </summary>
public sealed class KeysSurface : FrameworkElement
{
    private readonly HashSet<int> lit = [];
    private int? held;
    private bool[]? scale;
    private int root;

    /// <summary>Initializes a new instance of the <see cref="KeysSurface"/> class.</summary>
    public KeysSurface()
    {
        AutomationProperties.SetName(this, "Keys");
        MinHeight = 60;
        ClipToBounds = true;
    }

    /// <summary>A key was pressed: its pitch and where it was hit (0 at the top, 1 at the bottom).</summary>
    public event Action<int, double>? Pressed;

    /// <summary>A key was let go.</summary>
    public event Action<int>? Released;

    /// <summary>Gets the first pitch shown.</summary>
    public int First { get; private set; } = 48;

    /// <summary>Gets the last pitch shown.</summary>
    public int Last { get; private set; } = 72;

    /// <summary>Shows other keys; a key that is held is let go first.</summary>
    /// <param name="first">The first pitch.</param>
    /// <param name="last">The last pitch.</param>
    public void SetRange(int first, int last)
    {
        ReleaseHeld();
        First = first;
        Last = last;
        InvalidateVisual();
    }

    /// <summary>Lights a key (played by the mouse, the computer keyboard or MIDI) or puts it out.</summary>
    /// <param name="pitch">The pitch.</param>
    /// <param name="on">Whether it is lit.</param>
    public void Light(int pitch, bool on)
    {
        if (on ? lit.Add(pitch) : lit.Remove(pitch)) InvalidateVisual();
    }

    /// <summary>Marks the notes of a scale on the keys (the ones outside it are dimmed, the root gets a dot); null clears it.</summary>
    /// <param name="set">Twelve flags, or null.</param>
    /// <param name="rootClass">The root, 0 for C.</param>
    public void SetScale(bool[]? set, int rootClass)
    {
        scale = set;
        root = ((rootClass % 12) + 12) % 12;
        InvalidateVisual();
    }

    /// <summary>Gets a value indicating whether a key is lit.</summary>
    /// <param name="pitch">The pitch.</param>
    /// <returns>True when lit.</returns>
    public bool IsLit(int pitch) => lit.Contains(pitch);

    /// <summary>The key under a point (a black key wins over the white key under it) and how far down it was hit, or null.</summary>
    /// <param name="at">The point.</param>
    /// <returns>The pitch and the fraction.</returns>
    public (int Pitch, double Fraction)? KeyAt(Point at)
    {
        (IReadOnlyList<VirtualKey> keys, int whites) = VirtualKeys.Layout(First, Last);
        if (whites == 0 || ActualWidth <= 0 || ActualHeight <= 0 || at.Y < 0 || at.Y > ActualHeight) return null;
        double width = ActualWidth / whites, blackHeight = ActualHeight * 0.62;
        if (at.Y <= blackHeight)
        {
            foreach (VirtualKey key in keys.Where(k => k.Black))
            {
                double left = ((key.White + 1) * width) - (width * 0.3);
                if (at.X >= left && at.X < left + (width * 0.6)) return (key.Pitch, at.Y / blackHeight);
            }
        }

        foreach (VirtualKey key in keys.Where(k => !k.Black))
        {
            if (at.X >= key.White * width && at.X < (key.White + 1) * width) return (key.Pitch, at.Y / ActualHeight);
        }

        return null;
    }

    /// <summary>Lets go of the key the mouse holds.</summary>
    public void ReleaseHeld()
    {
        if (held is not { } pitch) return;
        held = null;
        Released?.Invoke(pitch);
    }

    /// <inheritdoc/>
    protected override void OnRender(DrawingContext drawingContext)
    {
        ArgumentNullException.ThrowIfNull(drawingContext);
        (IReadOnlyList<VirtualKey> keys, int whites) = VirtualKeys.Layout(First, Last);
        if (whites == 0) return;
        double width = ActualWidth / whites, height = ActualHeight, blackHeight = height * 0.62;
        Brush accent = NeonParts.Brush(this, "Accent");
        Brush line = NeonParts.Brush(this, "Line");
        Pen edge = new(line, 1);
        Brush white = new SolidColorBrush(Color.FromRgb(0xEC, 0xEC, 0xF0));
        Brush black = new SolidColorBrush(Color.FromRgb(0x1B, 0x1B, 0x22));
        Brush name = new SolidColorBrush(Color.FromRgb(0x55, 0x55, 0x60));
        double dpi = VisualTreeHelper.GetDpi(this).PixelsPerDip;
        Brush dim = new SolidColorBrush(Color.FromArgb(0x90, 0x30, 0x30, 0x38));
        void Mark(Rect r, int pitch)
        {
            if (scale is null) return;
            int pc = ((pitch % 12) + 12) % 12;
            if (!scale[pc]) drawingContext.DrawRectangle(dim, null, r);
            if (pc == root) drawingContext.DrawEllipse(accent, null, new Point(r.X + (r.Width / 2), r.Bottom - (r.Height * 0.3)), 3, 3);
        }

        foreach (VirtualKey key in keys.Where(k => !k.Black))
        {
            Rect r = new(key.White * width, 0, width, height);
            drawingContext.DrawRoundedRectangle(lit.Contains(key.Pitch) ? accent : white, edge, r, 3, 3);
            Mark(r, key.Pitch);
            if (key.Pitch % 12 != 0) continue;
            FormattedText label = new(VirtualKeys.PitchName(key.Pitch), CultureInfo.InvariantCulture, FlowDirection.LeftToRight, new Typeface("Segoe UI"), 10, name, dpi);
            drawingContext.DrawText(label, new Point(r.X + ((width - label.Width) / 2), height - label.Height - 4));
        }

        foreach (VirtualKey key in keys.Where(k => k.Black))
        {
            Rect r = new(((key.White + 1) * width) - (width * 0.3), 0, width * 0.6, blackHeight);
            drawingContext.DrawRoundedRectangle(lit.Contains(key.Pitch) ? accent : black, edge, r, 2, 2);
            Mark(r, key.Pitch);
        }
    }

    /// <inheritdoc/>
    protected override void OnMouseLeftButtonDown(MouseButtonEventArgs e)
    {
        ArgumentNullException.ThrowIfNull(e);
        base.OnMouseLeftButtonDown(e);
        if (KeyAt(e.GetPosition(this)) is not { } hit) return;
        Focus();
        CaptureMouse();
        Press(hit.Pitch, hit.Fraction);
        e.Handled = true;
    }

    /// <inheritdoc/>
    protected override void OnMouseMove(MouseEventArgs e)
    {
        ArgumentNullException.ThrowIfNull(e);
        base.OnMouseMove(e);
        if (held is null || !IsMouseCaptured || KeyAt(e.GetPosition(this)) is not { } hit || hit.Pitch == held) return;
        ReleaseHeld();   // a glissando: the key that is left stops, the key that is reached starts
        Press(hit.Pitch, hit.Fraction);
    }

    /// <inheritdoc/>
    protected override void OnMouseLeftButtonUp(MouseButtonEventArgs e)
    {
        base.OnMouseLeftButtonUp(e);
        ReleaseHeld();
        ReleaseMouseCapture();
    }

    /// <inheritdoc/>
    protected override void OnLostMouseCapture(MouseEventArgs e)
    {
        base.OnLostMouseCapture(e);
        ReleaseHeld();
    }

    private void Press(int pitch, double fraction)
    {
        held = pitch;
        Pressed?.Invoke(pitch, fraction);
    }
}

/// <summary>The thin bar under the keys (the web's <c>vkb-scroll</c>): the track is the whole range of notes, the handle is what is shown; drag it, or click the track to jump there.</summary>
public sealed class KeysOverview : FrameworkElement
{
    private double dragFrom = double.NaN;
    private (int First, int Last) dragRange;

    /// <summary>Initializes a new instance of the <see cref="KeysOverview"/> class.</summary>
    public KeysOverview()
    {
        Height = 12;
        AutomationProperties.SetName(this, "Which keys are shown");
        ToolTip = "Drag to scroll the keys; click the bar to jump there";
    }

    /// <summary>Another range is asked for (the same number of keys).</summary>
    public event Action<int, int>? RangeRequested;

    /// <summary>Gets the first pitch shown.</summary>
    public int First { get; private set; }

    /// <summary>Gets the last pitch shown.</summary>
    public int Last { get; private set; }

    /// <summary>Shows the range.</summary>
    /// <param name="first">The first pitch.</param>
    /// <param name="last">The last pitch.</param>
    public void Show(int first, int last)
    {
        First = first;
        Last = last;
        AutomationProperties.SetItemStatus(this, VirtualKeys.PitchName(first) + " - " + VirtualKeys.PitchName(last));
        InvalidateVisual();
    }

    /// <inheritdoc/>
    protected override void OnRender(DrawingContext drawingContext)
    {
        ArgumentNullException.ThrowIfNull(drawingContext);
        double w = ActualWidth, h = ActualHeight;
        drawingContext.DrawRoundedRectangle(NeonParts.Brush(this, "Field"), null, new Rect(0, 2, w, h - 4), 3, 3);
        Pen tick = new(NeonParts.Brush(this, "Line"), 1);
        for (int c = 12; c < 128; c += 12) drawingContext.DrawLine(tick, new Point(c / 128.0 * w, 3), new Point(c / 128.0 * w, h - 3));
        Rect handle = new(First / 128.0 * w, 1, Math.Max(4, (Last - First + 1) / 128.0 * w), h - 2);
        drawingContext.DrawRoundedRectangle(NeonParts.Brush(this, "Accent"), null, handle, 3, 3);
    }

    /// <inheritdoc/>
    protected override void OnMouseLeftButtonDown(MouseButtonEventArgs e)
    {
        ArgumentNullException.ThrowIfNull(e);
        base.OnMouseLeftButtonDown(e);
        double x = e.GetPosition(this).X, w = Math.Max(1, ActualWidth);
        int pitch = (int)Math.Round(x / w * 128);
        e.Handled = true;
        if (pitch < First || pitch > Last)
        {
            (int a, int b) = VirtualKeys.MoveRange(First, Last, pitch - ((First + Last) / 2));
            RangeRequested?.Invoke(a, b);
            return;
        }

        dragFrom = x;
        dragRange = (First, Last);
        CaptureMouse();
    }

    /// <inheritdoc/>
    protected override void OnMouseMove(MouseEventArgs e)
    {
        ArgumentNullException.ThrowIfNull(e);
        base.OnMouseMove(e);
        if (double.IsNaN(dragFrom) || !IsMouseCaptured) return;
        int delta = (int)Math.Round((e.GetPosition(this).X - dragFrom) / Math.Max(1, ActualWidth) * 128);
        (int a, int b) = VirtualKeys.MoveRange(dragRange.First, dragRange.Last, delta);
        if (a != First || b != Last) RangeRequested?.Invoke(a, b);
    }

    /// <inheritdoc/>
    protected override void OnMouseLeftButtonUp(MouseButtonEventArgs e)
    {
        base.OnMouseLeftButtonUp(e);
        dragFrom = double.NaN;
        ReleaseMouseCapture();
    }
}

/// <summary>The pitch wheel beside the keys (the web's <c>createBendStrip</c>): drag the handle up or down, it springs back to the middle when it is let go.</summary>
public sealed class BendWheel : FrameworkElement
{
    /// <summary>Initializes a new instance of the <see cref="BendWheel"/> class.</summary>
    public BendWheel()
    {
        Width = 22;
        Margin = new Thickness(0, 0, 6, 0);
        AutomationProperties.SetName(this, "Pitch bend");
        ToolTip = "Pitch wheel: drag up or down, it springs back";
    }

    /// <summary>The wheel moved: -1 (all the way down) to 1 (all the way up).</summary>
    public event Action<double>? Bent;

    /// <summary>Gets the value, -1 to 1.</summary>
    public double Value { get; private set; }

    /// <inheritdoc/>
    protected override void OnRender(DrawingContext drawingContext)
    {
        ArgumentNullException.ThrowIfNull(drawingContext);
        double w = ActualWidth, h = ActualHeight;
        drawingContext.DrawRoundedRectangle(NeonParts.Brush(this, "Field"), new Pen(NeonParts.Brush(this, "Line"), 1), new Rect(0, 0, w, h), 4, 4);
        drawingContext.DrawLine(new Pen(NeonParts.Brush(this, "Line"), 1), new Point(3, h / 2), new Point(w - 3, h / 2));
        double y = (1 - ((Value + 1) / 2)) * h;
        drawingContext.DrawRoundedRectangle(NeonParts.Brush(this, "Accent"), null, new Rect(2, Math.Clamp(y - 5, 0, h - 10), w - 4, 10), 3, 3);
    }

    /// <inheritdoc/>
    protected override void OnMouseLeftButtonDown(MouseButtonEventArgs e)
    {
        ArgumentNullException.ThrowIfNull(e);
        base.OnMouseLeftButtonDown(e);
        CaptureMouse();
        Set(From(e.GetPosition(this).Y));
        e.Handled = true;
    }

    /// <inheritdoc/>
    protected override void OnMouseMove(MouseEventArgs e)
    {
        ArgumentNullException.ThrowIfNull(e);
        base.OnMouseMove(e);
        if (IsMouseCaptured) Set(From(e.GetPosition(this).Y));
    }

    /// <inheritdoc/>
    protected override void OnMouseLeftButtonUp(MouseButtonEventArgs e)
    {
        base.OnMouseLeftButtonUp(e);
        ReleaseMouseCapture();
    }

    /// <inheritdoc/>
    protected override void OnLostMouseCapture(MouseEventArgs e)
    {
        base.OnLostMouseCapture(e);
        Set(0);   // it springs back
    }

    /// <summary>Shows a value the wheel did not make itself (a MIDI keyboard's wheel); nothing is raised, and a wheel that is held keeps its place.</summary>
    /// <param name="value">-1 to 1.</param>
    public void Show(double value)
    {
        if (IsMouseCaptured) return;
        Value = double.IsFinite(value) ? Math.Clamp(value, -1, 1) : 0;
        InvalidateVisual();
    }

    private double From(double y) => Math.Clamp(1 - (2 * (y / Math.Max(1, ActualHeight))), -1, 1);

    private void Set(double value)
    {
        Value = value;
        AutomationProperties.SetItemStatus(this, value.ToString("0.00", CultureInfo.InvariantCulture));
        InvalidateVisual();
        Bent?.Invoke(value);
    }
}

/// <summary>
/// The review strip of a take (the web's <c>jam-take-review.js</c>): the notes of the take over its bars, and a range of bars chosen by dragging over it; the
/// window keeps the chosen bars (or the whole take) as notes of the clip.
/// </summary>
public sealed class TakeStrip : FrameworkElement
{
    private IReadOnlyList<ToolNote> notes = [];
    private double beatsPerBar = 4;
    private int anchor = -1;

    /// <summary>Initializes a new instance of the <see cref="TakeStrip"/> class.</summary>
    public TakeStrip()
    {
        Height = 36;
        AutomationProperties.SetName(this, "Take");
        ToolTip = "Drag over the bars to keep only those";
    }

    /// <summary>The chosen bars changed.</summary>
    public event Action? SelectionChanged;

    /// <summary>Gets the bars of the take.</summary>
    public int Bars { get; private set; } = 1;

    /// <summary>Gets the first chosen bar (0 based).</summary>
    public int From { get; private set; }

    /// <summary>Gets the bar after the last chosen one.</summary>
    public int To { get; private set; } = 1;

    /// <summary>Shows a take with every bar chosen.</summary>
    /// <param name="take">The notes in beats.</param>
    /// <param name="barBeats">The beats of a bar.</param>
    public void Show(IReadOnlyList<ToolNote> take, double barBeats)
    {
        notes = take ?? [];
        beatsPerBar = barBeats > 0 ? barBeats : 4;
        Bars = VirtualKeys.TakeBars(notes, beatsPerBar);
        Choose(0, Bars);
    }

    /// <summary>Chooses bars.</summary>
    /// <param name="from">The first bar.</param>
    /// <param name="to">The bar after the last.</param>
    public void Choose(int from, int to)
    {
        From = Math.Clamp(Math.Min(from, to), 0, Bars - 1);
        To = Math.Clamp(Math.Max(from, to), From + 1, Bars);
        AutomationProperties.SetItemStatus(this, $"bars {From + 1} to {To} of {Bars}");
        InvalidateVisual();
        SelectionChanged?.Invoke();
    }

    /// <inheritdoc/>
    protected override void OnRender(DrawingContext drawingContext)
    {
        ArgumentNullException.ThrowIfNull(drawingContext);
        double w = ActualWidth, h = ActualHeight, barWidth = w / Math.Max(1, Bars);
        drawingContext.DrawRoundedRectangle(NeonParts.Brush(this, "Field"), null, new Rect(0, 0, w, h), 3, 3);
        Brush chosen = NeonParts.Brush(this, "Selection");
        drawingContext.DrawRectangle(chosen, null, new Rect(From * barWidth, 0, (To - From) * barWidth, h));
        Pen line = new(NeonParts.Brush(this, "Line"), 1);
        for (int b = 1; b < Bars; b++) drawingContext.DrawLine(line, new Point(b * barWidth, 0), new Point(b * barWidth, h));
        if (notes.Count == 0) return;
        int low = notes.Min(n => n.Pitch), high = Math.Max(low + 1, notes.Max(n => n.Pitch));
        double total = Bars * beatsPerBar;
        Brush mark = NeonParts.Brush(this, "Accent");
        foreach (ToolNote n in notes)
        {
            double y = (1 - ((n.Pitch - low) / (double)(high - low))) * (h - 6);
            drawingContext.DrawRectangle(mark, null, new Rect(n.Start / total * w, y + 1, Math.Max(2, n.Length / total * w), 3));
        }
    }

    /// <inheritdoc/>
    protected override void OnMouseLeftButtonDown(MouseButtonEventArgs e)
    {
        ArgumentNullException.ThrowIfNull(e);
        base.OnMouseLeftButtonDown(e);
        anchor = VirtualKeys.BarAt(e.GetPosition(this).X, ActualWidth, Bars);
        CaptureMouse();
        Choose(anchor, anchor + 1);
        e.Handled = true;
    }

    /// <inheritdoc/>
    protected override void OnMouseMove(MouseEventArgs e)
    {
        ArgumentNullException.ThrowIfNull(e);
        base.OnMouseMove(e);
        if (anchor < 0 || !IsMouseCaptured) return;
        int at = VirtualKeys.BarAt(e.GetPosition(this).X, ActualWidth, Bars);
        Choose(Math.Min(anchor, at), Math.Max(anchor, at) + 1);
    }

    /// <inheritdoc/>
    protected override void OnMouseLeftButtonUp(MouseButtonEventArgs e)
    {
        base.OnMouseLeftButtonUp(e);
        anchor = -1;
        ReleaseMouseCapture();
    }
}
