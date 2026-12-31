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
    private readonly KeysInk ink = new();
    private int? held;
    private bool[]? scale;
    private int root;

    /// <summary>Initializes a new instance of the <see cref="KeysSurface"/> class.</summary>
    public KeysSurface()
    {
        AutomationProperties.SetName(this, "Keys");
        MinHeight = 60;
        ClipToBounds = true;
        Focusable = true;
        FocusVisualStyle = null;
        IsKeyboardFocusedChanged += (_, _) => InvalidateVisual();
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

    private IReadOnlyDictionary<int, KeyCap> caps = new Dictionary<int, KeyCap>();

    /// <summary>Gets or sets the letters of the computer keyboard on the keys, by pitch; none while they do not play.</summary>
    internal IReadOnlyDictionary<int, KeyCap> Caps
    {
        get => caps;
        set
        {
            if (value.Count == caps.Count && value.All(c => caps.TryGetValue(c.Key, out KeyCap had) && had == c.Value)) return;
            caps = value;
            InvalidateVisual();
        }
    }

    private IReadOnlyList<string?>? voices;

    /// <summary>Gets or sets the drum on each of the 128 keys, or null when the keys play no drum-voice block.</summary>
    internal IReadOnlyList<string?>? Voices
    {
        get => voices;
        set
        {
            if (ReferenceEquals(value, voices) || (value is not null && voices is not null && value.SequenceEqual(voices))) return;
            voices = value;
            InvalidateVisual();
        }
    }

    /// <summary>Where the name of a drum stands on a key: flat, upright when it is too wide, or not at all. A name is never cut.</summary>
    /// <param name="name">The size of the name.</param>
    /// <param name="room">The room on the key.</param>
    /// <returns>True for upright, false for flat, null for no name.</returns>
    internal static bool? Upright(Size name, Size room) =>
        name.Width + 2 <= room.Width && name.Height <= room.Height ? false : name.Height <= room.Width && name.Width + 2 <= room.Height ? true : null;

    /// <summary>Gets a value indicating whether a key is lit.</summary>
    /// <param name="pitch">The pitch.</param>
    /// <returns>True when lit.</returns>
    public bool IsLit(int pitch) => lit.Contains(pitch);

    /// <summary>Whether a key sounds that is not shown.</summary>
    /// <param name="low">True for one below the range, false for one above it.</param>
    /// <returns>True when one does.</returns>
    public bool SoundsBeside(bool low)
    {
        foreach (int p in lit)
        {
            if (low ? p < First : p > Last) return true;
        }

        return false;
    }

    /// <summary>Gets what the keys are painted with (a test).</summary>
    internal KeysInk Ink => ink;

    /// <summary>The key under a point (a black key wins over the white key under it) and how far down it was hit, or null.</summary>
    /// <param name="at">The point.</param>
    /// <returns>The pitch and the fraction.</returns>
    public (int Pitch, double Fraction)? KeyAt(Point at)
    {
        (VirtualKey[] whiteKeys, VirtualKey[] blackKeys, int whites) = ink.KeysOf(First, Last);
        if (whites == 0 || ActualWidth <= 0 || ActualHeight <= 0 || at.Y < 0 || at.Y > ActualHeight) return null;
        double width = ActualWidth / whites, blackHeight = ActualHeight * 0.62;
        if (at.Y <= blackHeight)
        {
            foreach (VirtualKey key in blackKeys)
            {
                double left = ((key.White + 1) * width) - (width * 0.3);
                if (at.X >= left && at.X < left + (width * 0.6)) return (key.Pitch, at.Y / blackHeight);
            }
        }

        foreach (VirtualKey key in whiteKeys)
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
        (VirtualKey[] whiteKeys, VirtualKey[] blackKeys, int whites) = ink.KeysOf(First, Last);
        if (whites == 0) return;
        double width = ActualWidth / whites, height = ActualHeight, blackHeight = height * 0.62;
        Brush accent = NeonParts.Brush(this, "Accent");
        Brush line = NeonParts.Brush(this, "Line");
        Pen edge = ink.LineOf(line);
        double dpi = VisualTreeHelper.GetDpi(this).PixelsPerDip;
        void Mark(Rect r, int pitch)
        {
            if (scale is null) return;
            int pc = ((pitch % 12) + 12) % 12;
            if (!scale[pc]) drawingContext.DrawRectangle(KeysInk.Dim, null, r);
            if (pc == root) drawingContext.DrawEllipse(accent, null, new Point(r.X + (r.Width / 2), r.Bottom - (r.Height * 0.3)), 3, 3);
        }

        void Cap(Rect r, int pitch, bool black, double bottom)
        {
            if (!caps.TryGetValue(pitch, out KeyCap cap)) return;
            FormattedText letter = ink.CapOf(cap, black, dpi);
            if (letter.Width <= r.Width && letter.Height + bottom <= r.Height) drawingContext.DrawText(letter, new Point(r.X + ((r.Width - letter.Width) / 2), r.Bottom - bottom - letter.Height));
        }

        // the name of the drum at the foot of a key, above a letter that stands there
        bool Voice(Rect r, int pitch, bool black, double bottom)
        {
            if (voices is null || pitch >= voices.Count || voices[pitch] is not { } drum) return false;
            FormattedText name = ink.DrumOf(drum, black, dpi);
            Size size = new(name.Width, name.Height);
            if (Upright(size, new Size(r.Width, Math.Max(0, r.Height - bottom))) is not { } upright) return false;
            double middle = r.X + (r.Width / 2);
            if (!upright)
            {
                drawingContext.DrawText(name, new Point(middle - (size.Width / 2), r.Bottom - bottom - size.Height));
                return true;
            }

            drawingContext.PushTransform(new RotateTransform(-90, middle, r.Bottom - bottom));
            drawingContext.DrawText(name, new Point(middle, r.Bottom - bottom - (size.Height / 2)));
            drawingContext.Pop();
            return true;
        }

        foreach (VirtualKey key in whiteKeys)
        {
            Rect r = new(key.White * width, 0, width, height);
            drawingContext.DrawRoundedRectangle(lit.Contains(key.Pitch) ? accent : StudioMaterials.On ? StudioMaterials.WhiteKeyDown : KeysInk.White, edge, r, 3, 3);
            Mark(r, key.Pitch);
            Cap(r, key.Pitch, black: false, 20);   // above the name of the C
            // only the part of a white key that no black key covers; under a letter there is room for a flat name only
            Rect foot = new(r.X, blackHeight, width, caps.ContainsKey(key.Pitch) ? 0 : height - blackHeight);
            if (foot.Height == 0) foot = new Rect(r.X, height - 18, width, 18);
            if (Voice(foot, key.Pitch, black: false, 3) || key.Pitch % 12 != 0) continue;
            FormattedText label = ink.NameOf(key.Pitch, dpi);
            drawingContext.DrawText(label, new Point(r.X + ((width - label.Width) / 2), height - label.Height - 4));
        }

        foreach (VirtualKey key in blackKeys)
        {
            Rect r = new(((key.White + 1) * width) - (width * 0.3), 0, width * 0.6, blackHeight);
            drawingContext.DrawRoundedRectangle(lit.Contains(key.Pitch) ? accent : StudioMaterials.On ? StudioMaterials.BlackKeyDown : KeysInk.Black, edge, r, 2, 2);
            Mark(r, key.Pitch);
            Cap(r, key.Pitch, black: true, 5);
            Voice(r, key.Pitch, black: true, caps.ContainsKey(key.Pitch) ? 21 : 5);
        }

        // a key that sounds beside the range: an arrow at that edge
        if (SoundsBeside(low: true)) drawingContext.DrawGeometry(accent, KeysInk.BlackLine, ink.ArrowOf(low: true, RenderSize));
        if (SoundsBeside(low: false)) drawingContext.DrawGeometry(accent, KeysInk.BlackLine, ink.ArrowOf(low: false, RenderSize));
        if (IsKeyboardFocused) drawingContext.DrawRectangle(null, ink.LineOf(NeonParts.Brush(this, "FocusLine")), new Rect(0.5, 0.5, Math.Max(0, ActualWidth - 1), Math.Max(0, height - 1)));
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
    private const double Grip = 6;   // the ends of the handle: dragged, they show more or fewer keys

    private readonly KeysInk ink = new();
    private double dragFrom = double.NaN;
    private int end;   // -1 the left end, 1 the right end, 0 the whole handle
    private (int First, int Last) dragRange;

    /// <summary>Initializes a new instance of the <see cref="KeysOverview"/> class.</summary>
    public KeysOverview()
    {
        Height = 12;
        AutomationProperties.SetName(this, "Which keys are shown");
        ToolTip = "Drag to move the keys, drag an end for more or fewer keys";
    }

    /// <summary>Another range is asked for (the same number of keys).</summary>
    public event Action<int, int>? RangeRequested;

    /// <summary>More or fewer keys are asked for.</summary>
    public event Action<int, int>? ZoomRequested;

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
        Pen tick = ink.LineOf(NeonParts.Brush(this, "Line"));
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
        double left = First / 128.0 * w, right = (Last + 1) / 128.0 * w;
        end = Math.Abs(x - left) <= Grip ? -1 : Math.Abs(x - right) <= Grip ? 1 : 0;
        if (end == 0 && (pitch < First || pitch > Last))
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
        if (end != 0)
        {
            (int first, int last) = end < 0 ? (Math.Min(dragRange.First + delta, dragRange.Last - 7), dragRange.Last) : (dragRange.First, Math.Max(dragRange.Last + delta, dragRange.First + 7));
            if (first != First || last != Last) ZoomRequested?.Invoke(first, last);
            return;
        }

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
    private readonly KeysInk ink = new();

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
        if (StudioMaterials.On && w > 4 && h > 14)
        {
            StudioMaterials.Groove(drawingContext, new Rect(0, 0, w, h));
            double at = Math.Clamp(((1 - ((Value + 1) / 2)) * h) - 7, 0, Math.Max(0, h - 14));
            StudioMaterials.FaderCap(drawingContext, new Rect(1, at, w - 2, 14), Value != 0);
            return;
        }

        drawingContext.DrawRoundedRectangle(NeonParts.Brush(this, "Field"), ink.LineOf(NeonParts.Brush(this, "Line")), new Rect(0, 0, w, h), 4, 4);
        drawingContext.DrawLine(ink.LineOf(NeonParts.Brush(this, "Line")), new Point(3, h / 2), new Point(w - 3, h / 2));
        double y = (1 - ((Value + 1) / 2)) * h;
        double grip = Math.Min(10, h);   // a low panel leaves less than the grip is high
        if (w > 4) drawingContext.DrawRoundedRectangle(NeonParts.Brush(this, "Accent"), null, new Rect(2, Math.Clamp(y - (grip / 2), 0, h - grip), w - 4, grip), 3, 3);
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
/// The review strip of a take (the web's <c>jam-take-review.js</c>): the notes of the take over its bars and beats, and a range of bars chosen by dragging over it,
/// or with the left and right keys (Shift makes it longer or shorter). The panel keeps the chosen bars.
/// </summary>
public sealed class TakeStrip : FrameworkElement
{
    private IReadOnlyList<ToolNote> notes = [];
    private double beatsPerBar = 4;
    private int anchor = -1;
    private int firstBar = 1;

    /// <summary>Initializes a new instance of the <see cref="TakeStrip"/> class.</summary>
    public TakeStrip()
    {
        MinHeight = 44;
        Focusable = true;
        FocusVisualStyle = null;
        AutomationProperties.SetName(this, "Take");
        ToolTip = "Drag over the bars to keep only those";
        IsKeyboardFocusedChanged += (_, _) => InvalidateVisual();
    }

    /// <summary>The chosen bars changed.</summary>
    public event Action? SelectionChanged;

    /// <summary>Gets the bars of the take.</summary>
    public int Bars { get; private set; } = 1;

    /// <summary>Gets the first chosen bar (0 based).</summary>
    public int From { get; private set; }

    /// <summary>Gets the bar after the last chosen one.</summary>
    public int To { get; private set; } = 1;

    /// <summary>Gets the chosen bars as a person reads them: "bars 1 to 4 of 6"; for a take in the song, with the bars of the song: "bars 9 to 12, 4 of 6".</summary>
    public string Chosen
    {
        get
        {
            int count = To - From, first = From + firstBar;
            if (count == Bars) return Bars == 1 ? "1 bar" : $"{Bars} bars";
            string which = count == 1 ? $"bar {first}" : $"bars {first} to {first + count - 1}";
            return firstBar == 1 ? $"{which} of {Bars}" : $"{which}, {count} of {Bars}";
        }
    }

    /// <summary>Shows a take with every bar chosen.</summary>
    /// <param name="take">The notes in beats.</param>
    /// <param name="barBeats">The beats of a bar.</param>
    /// <param name="first">The number of the first bar.</param>
    /// <param name="atLeast">The bars it has at least: a knob can be turned after the last note.</param>
    public void Show(IReadOnlyList<ToolNote> take, double barBeats, int first = 1, int atLeast = 1)
    {
        firstBar = first;
        notes = take ?? [];
        beatsPerBar = barBeats > 0 ? barBeats : 4;
        Bars = Math.Max(atLeast, VirtualKeys.TakeBars(notes, beatsPerBar));
        Choose(0, Bars);
    }

    /// <summary>Chooses bars.</summary>
    /// <param name="from">The first bar.</param>
    /// <param name="to">The bar after the last.</param>
    public void Choose(int from, int to)
    {
        From = Math.Clamp(Math.Min(from, to), 0, Bars - 1);
        To = Math.Clamp(Math.Max(from, to), From + 1, Bars);
        AutomationProperties.SetItemStatus(this, Chosen);
        InvalidateVisual();
        SelectionChanged?.Invoke();
    }

    /// <inheritdoc/>
    protected override void OnRender(DrawingContext drawingContext)
    {
        ArgumentNullException.ThrowIfNull(drawingContext);
        double w = ActualWidth, h = ActualHeight, barWidth = w / Math.Max(1, Bars);
        if (StudioMaterials.On) StudioMaterials.Display(drawingContext, new Rect(0, 0, w, h));
        else drawingContext.DrawRoundedRectangle(NeonParts.Brush(this, "Field"), null, new Rect(0, 0, w, h), 3, 3);
        Brush chosen = NeonParts.Brush(this, "Selection");
        drawingContext.DrawRectangle(chosen, null, new Rect(From * barWidth, 0, (To - From) * barWidth, h));
        Pen line = new(NeonParts.Brush(this, "Line"), 1);
        Brush words = NeonParts.Brush(this, "Muted");
        double dpi = VisualTreeHelper.GetDpi(this).PixelsPerDip, free = 0;
        FormattedText Number(int bar) => new(
            (bar + firstBar).ToString(CultureInfo.InvariantCulture), CultureInfo.InvariantCulture, FlowDirection.LeftToRight, new Typeface("Segoe UI"), 10, words, dpi);
        double top = Math.Ceiling(Number(0).Height) + 1;
        for (int b = 0; b < Bars; b++)
        {
            if (b > 0) drawingContext.DrawLine(line, new Point(b * barWidth, 0), new Point(b * barWidth, h));
            for (int beat = 1; barWidth / beatsPerBar >= 6 && beat < beatsPerBar; beat++)
            {
                double x = (b + (beat / beatsPerBar)) * barWidth;
                drawingContext.DrawLine(line, new Point(x, top - 4), new Point(x, top));
            }

            FormattedText number = Number(b);
            if (b * barWidth < free || ((b * barWidth) + number.Width + 3 > w && b > 0)) continue;   // no room: the next bar that has it
            drawingContext.DrawText(number, new Point((b * barWidth) + 3, 0));
            free = (b * barWidth) + number.Width + 9;
        }

        if (IsKeyboardFocused) drawingContext.DrawRectangle(null, new Pen(NeonParts.Brush(this, "FocusLine"), 1), new Rect(0.5, 0.5, Math.Max(0, w - 1), Math.Max(0, h - 1)));
        if (notes.Count == 0) return;
        int low = notes.Min(n => n.Pitch), high = Math.Max(low + 1, notes.Max(n => n.Pitch));
        double total = Bars * beatsPerBar;
        Brush mark = StudioMaterials.On ? StudioMaterials.CyanBrush : NeonParts.Brush(this, "Accent");
        foreach (ToolNote n in notes)
        {
            double y = top + ((1 - ((n.Pitch - low) / (double)(high - low))) * Math.Max(0, h - top - 5));
            drawingContext.DrawRectangle(mark, null, new Rect(n.Start / total * w, y + 1, Math.Max(2, n.Length / total * w), 3));
        }
    }

    /// <inheritdoc/>
    protected override void OnMouseLeftButtonDown(MouseButtonEventArgs e)
    {
        ArgumentNullException.ThrowIfNull(e);
        base.OnMouseLeftButtonDown(e);
        anchor = VirtualKeys.BarAt(e.GetPosition(this).X, ActualWidth, Bars);
        Focus();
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

    /// <inheritdoc/>
    protected override void OnKeyDown(KeyEventArgs e)
    {
        ArgumentNullException.ThrowIfNull(e);
        base.OnKeyDown(e);
        ModifierKeys held = Keyboard.Modifiers;
        if (e.Handled || held is not (ModifierKeys.None or ModifierKeys.Shift or ModifierKeys.Control)) return;
        (int, int)? next = e.Key switch
        {
            Key.Left when held == ModifierKeys.Shift => (From, To - 1),
            Key.Right when held == ModifierKeys.Shift => (From, To + 1),
            Key.Left when held == ModifierKeys.None => (Math.Max(0, From - 1), Math.Max(0, From - 1) + (To - From)),
            Key.Right when held == ModifierKeys.None => (Math.Min(Bars, To + 1) - (To - From), Math.Min(Bars, To + 1)),
            Key.A when held == ModifierKeys.Control => (0, Bars),
            _ => null,
        };
        if (next is not { } chosen) return;
        e.Handled = true;
        Choose(chosen.Item1, Math.Max(chosen.Item1 + 1, chosen.Item2));
    }
}
