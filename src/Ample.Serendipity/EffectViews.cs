using System.Globalization;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Automation.Peers;
using System.Windows.Automation.Provider;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Threading;

namespace Ample.Serendipity;

/// <summary>
/// A knob of an effect panel (plan F4, web <c>web/app/studio/knob.js</c>): drag up or down (Shift: fine), the wheel or the arrow keys; it draws itself only when its
/// value changes. While it moves it says <see cref="Previewed"/> (a curve follows); when the gesture ends it says <see cref="Committed"/> once (one change in the song).
/// UI Automation sees a slider with a range value.
/// </summary>
public sealed class Knob : FrameworkElement
{
    private const double Dial = 40;

    /// <summary>The height the knob draws in: the name, the dial and the value box (a lower height cuts the value off).</summary>
    public const double DrawnHeight = 18 + Dial + 8 + 17 + 3;
    private static readonly Typeface Face = new("Segoe UI");
    private readonly DispatcherTimer wheelCommit;
    private Color? tint;
    private double value;
    private double committed;
    private Point dragStart;
    private double dragFrom;
    private bool heard;   // a value was previewed since the last write
    private bool dragging;

    /// <summary>Initializes a new instance of the <see cref="Knob"/> class.</summary>
    /// <param name="label">The name above the dial.</param>
    /// <param name="value">The value now.</param>
    /// <param name="min">The lowest value.</param>
    /// <param name="max">The highest value.</param>
    /// <param name="unit">The unit shown after the value.</param>
    /// <param name="decimals">The decimals of the value.</param>
    /// <param name="log">True for a log scale (frequencies, times).</param>
    public Knob(string label, double value, double min, double max, string unit, int decimals, bool log = false)
    {
        Label = label;
        Min = min;
        Max = max > min ? max : min + 1;
        Unit = unit;
        Decimals = Math.Clamp(decimals, 0, 4);
        Log = log && min > 0;
        this.value = committed = Snap(value);
        Width = 72;
        Height = 100;
        Focusable = true;
        FocusVisualStyle = null;
        Cursor = Cursors.SizeNS;
        ToolTip = $"{label}: drag up or down (Shift: fine), the wheel or the arrow keys";
        AutomationProperties.SetName(this, label);
        wheelCommit = UiTurn.Rest(TimeSpan.FromMilliseconds(450));
        wheelCommit.Tick += (_, _) =>
        {
            wheelCommit.Stop();
            Commit();
        };
        GotKeyboardFocus += (_, _) => InvalidateVisual();
        LostKeyboardFocus += (_, _) => InvalidateVisual();
    }

    /// <summary>The value while it moves.</summary>
    public event Action<double>? Previewed;

    /// <summary>The value when a gesture ends (once per gesture, only when it changed).</summary>
    public event Action<double>? Committed;

    /// <summary>The movement was taken back with Esc: what was heard before it is heard again.</summary>
    internal event Action? Cancelled;

    /// <summary>The value another control of the same parameter moved it to (<see cref="Follow"/>): it is shown, not heard or written again.</summary>
    internal event Action<double>? Followed;

    /// <summary>Gets the name above the dial.</summary>
    public string Label { get; }

    /// <summary>Gets the lowest value.</summary>
    public double Min { get; }

    /// <summary>Gets the highest value.</summary>
    public double Max { get; }

    /// <summary>Gets the unit.</summary>
    public string Unit { get; }

    /// <summary>Gets the decimals.</summary>
    public int Decimals { get; }

    /// <summary>Gets a value indicating whether the scale is logarithmic.</summary>
    public bool Log { get; }

    /// <summary>Gets the value.</summary>
    public double Value => value;

    /// <summary>The value as the knob shows it.</summary>
    public string Text => Format(value, Decimals) + (Unit.Length > 0 ? " " + Unit : string.Empty);

    private string? learnState;

    /// <summary>Gets or sets the parameter a MIDI controller can turn (K3, <see cref="KnobLearn.Attach(Knob, LearnTarget)"/>), or null for a knob that does not learn.</summary>
    public LearnTarget? Learn { get; set; }

    /// <summary>Gets or sets what the knob shows under its value about MIDI-learn ("MIDI Learn", "Knob 1"), or null.</summary>
    public string? LearnState
    {
        get => learnState;
        set
        {
            if (learnState == value) return;
            learnState = value;
            InvalidateVisual();
        }
    }

    private bool isMapped;

    /// <summary>Gets or sets a value indicating whether a control is mapped to the parameter: the knob has a dot, and its tooltip names the control.</summary>
    public bool IsMapped
    {
        get => isMapped;
        set
        {
            if (isMapped == value) return;
            isMapped = value;
            AutomationProperties.SetHelpText(this, value ? "Mapped" : string.Empty);
            InvalidateVisual();
        }
    }

    /// <summary>Gets or sets the tooltip without the words about MIDI Learn.</summary>
    internal string? PlainTip { get; set; }

    /// <summary>A MIDI controller turns the knob (K3): the value follows at once and is heard, and one change is written when the controller rests.</summary>
    /// <param name="norm">The controller as 0 to 1 over the knob's range (log knobs on their log scale).</param>
    public void Drive(double norm)
    {
        Move(EffectMath.Denormalize(Math.Clamp(double.IsFinite(norm) ? norm : 0, 0, 1), Min, Max, Log));
        wheelCommit.Stop();
        wheelCommit.Start();   // one change when the controller rests, as the wheel
    }

    /// <summary>
    /// Shows the value that another control of the same parameter has now. That control is the one that is heard and writes; this knob does neither. A knob that is turned
    /// itself keeps its own value.
    /// </summary>
    /// <param name="next">The value.</param>
    internal void Follow(double next)
    {
        if (dragging || wheelCommit.IsEnabled) return;
        double snapped = Snap(next);
        committed = snapped;
        if (snapped == value) return;
        value = snapped;
        InvalidateVisual();
        Followed?.Invoke(value);
    }

    /// <summary>Writes a turn of a controller or of the wheel that still waits.</summary>
    internal void Land()
    {
        if (!wheelCommit.IsEnabled) return;
        wheelCommit.Stop();
        Commit();
    }

    /// <summary>
    /// Takes over a gesture from the knob it replaces (the panel was rebuilt while the mouse was down): the value the user holds, the drag in progress and the mouse capture.
    /// The old knob no longer commits.
    /// </summary>
    /// <param name="held">The knob that was held.</param>
    internal void TakeOver(Knob held)
    {
        ArgumentNullException.ThrowIfNull(held);
        value = held.value;
        committed = held.committed;
        dragStart = held.dragStart;
        dragFrom = held.dragFrom;
        bool drag = held.dragging;
        held.dragging = false;
        if (drag && held.IsMouseCaptured) held.ReleaseMouseCapture();
        InvalidateVisual();
        if (drag) dragging = CaptureMouse();
    }

    /// <summary>Sets the value and commits it as one gesture (UI Automation, a test).</summary>
    /// <param name="next">The value.</param>
    public void SetAndCommit(double next)
    {
        Move(next);
        Commit();
    }

    /// <summary>The text of a number with at most the given decimals (no trailing zeros, never "-0").</summary>
    public static string Format(double v, int decimals)
    {
        // "F" rounds the exact value and takes a half away from zero, as toFixed of the browser does; Math.Round takes a half to the even number
        string t = v.ToString("F" + Math.Max(0, decimals).ToString(CultureInfo.InvariantCulture), CultureInfo.InvariantCulture);
        if (t.Contains('.', StringComparison.Ordinal)) t = t.TrimEnd('0').TrimEnd('.');
        return t == "-0" ? "0" : t;
    }

    /// <summary>
    /// The largest size at which a text fits. It is measured again at every size: the width of a font does not shrink exactly with its size, and a text that is a
    /// fraction too wide loses its last letters.
    /// </summary>
    /// <param name="room">The room.</param>
    /// <param name="largest">The size to begin with.</param>
    /// <param name="smallest">The size to stop at.</param>
    /// <param name="widthAt">The width at a size.</param>
    internal static double FitSize(double room, double largest, double smallest, Func<double, double> widthAt)
    {
        double size = largest;
        while (size > smallest && widthAt(size) > room) size = Math.Max(smallest, size - 0.25);
        return size;
    }

    /// <inheritdoc/>
    protected override AutomationPeer OnCreateAutomationPeer() => new KnobPeer(this);

    /// <summary>Gets or sets the colour of the lit parts; null follows the theme.</summary>
    public Color? Tint
    {
        get => tint;
        set
        {
            tint = value;
            InvalidateVisual();
        }
    }

    /// <inheritdoc/>
    protected override void OnRender(DrawingContext dc)
    {
        ArgumentNullException.ThrowIfNull(dc);
        double pixels = VisualTreeHelper.GetDpi(this).PixelsPerDip;
        Brush text = Paint(0xF1, 0xF1, 0xF1), muted = Paint(0x9D, 0x9D, 0x9D), accent = Paint(0x00, 0x7A, 0xCC);
        dc.DrawRectangle(Brushes.Transparent, null, new Rect(RenderSize));
        FormattedText name = new(Label, CultureInfo.CurrentCulture, FlowDirection.LeftToRight, Face, 10.5, muted, pixels) { MaxTextWidth = ActualWidth, Trimming = TextTrimming.CharacterEllipsis };
        dc.DrawText(name, new Point(Math.Max(0, (ActualWidth - name.Width) / 2), 0));
        Point centre = new(ActualWidth / 2, 18 + (Dial / 2));
        double n = EffectMath.Normalize(value, Min, Max, Log);
        Color glow = tint ?? (TryFindResource("Accent") is SolidColorBrush themed ? themed.Color : Color.FromRgb(0x00, 0x7A, 0xCC));
        KnobControl.DrawKnob(dc, centre, (Dial / 2) - 2, IsEnabled ? n : 0, glow, ShotFocus.Shows(this));
        double lcdWidth = Math.Min(ActualWidth - 2, 62), lcdTop = 18 + Dial + 8;
        Rect lcd = new((ActualWidth - lcdWidth) / 2, lcdTop, lcdWidth, 17);
        Skin.DrawInset(dc, lcd);
        Brush lcdText = StudioMaterials.On ? StudioMaterials.CyanBrush : new SolidColorBrush(Color.FromRgb((byte)Math.Min(255, glow.R + 70), (byte)Math.Min(255, glow.G + 70), (byte)Math.Min(255, glow.B + 70)));
        // one line in the box: a value wider than the box is drawn smaller (down to 8), never wrapped onto a second line under the box
        FormattedText shown = new(Text, CultureInfo.CurrentCulture, FlowDirection.LeftToRight, new Typeface("Consolas"), 11, lcdText, pixels);
        double room = Math.Max(10, lcd.Width - 4);
        double size = FitSize(room, 11, 8, s =>
        {
            shown.SetFontSize(s);
            return shown.WidthIncludingTrailingWhitespace;
        });
        shown.SetFontSize(size);
        shown.MaxTextWidth = room;
        shown.MaxLineCount = 1;
        shown.Trimming = TextTrimming.CharacterEllipsis;
        dc.DrawText(shown, new Point(lcd.X + Math.Max(2, (lcd.Width - shown.Width) / 2), lcd.Y + 1));
        if (isMapped) dc.DrawEllipse(accent, null, new Point(centre.X + (Dial / 2) + 3, 21), 2.5, 2.5);
        if (learnState is { Length: > 0 } learned)
        {
            // that the knob is being learned, in small letters over the dial
            FormattedText tag = new(learned, CultureInfo.CurrentCulture, FlowDirection.LeftToRight, Face, 8.5, accent, pixels) { MaxTextWidth = Math.Max(10, ActualWidth) };
            dc.DrawText(tag, new Point(Math.Max(0, (ActualWidth - tag.Width) / 2), 12 + (Dial / 2) - (tag.Height / 2)));
        }
    }

    /// <inheritdoc/>
    protected override void OnMouseRightButtonUp(MouseButtonEventArgs e)
    {
        ArgumentNullException.ThrowIfNull(e);
        if (Learn is { } target && Keyboard.Modifiers.HasFlag(ModifierKeys.Shift))
        {
            KnobLearn.Ask(target);   // learns, or opens the mapping it has; a slip never clears one
            e.Handled = true;
            return;
        }

        base.OnMouseRightButtonUp(e);
    }

    /// <inheritdoc/>
    protected override void OnMouseLeftButtonDown(MouseButtonEventArgs e)
    {
        ArgumentNullException.ThrowIfNull(e);
        if (!IsEnabled) return;
        if (KnobLearn.Picking && Learn is { } wanted)
        {
            KnobLearn.Learn(wanted);
            e.Handled = true;
            return;
        }

        Focus();
        dragging = CaptureMouse();
        dragStart = e.GetPosition(this);
        dragFrom = EffectMath.Normalize(value, Min, Max, Log);
        e.Handled = true;
    }

    /// <inheritdoc/>
    protected override void OnMouseMove(MouseEventArgs e)
    {
        ArgumentNullException.ThrowIfNull(e);
        if (!dragging) return;
        double fine = Keyboard.Modifiers.HasFlag(ModifierKeys.Shift) ? 0.1 : 1;
        double n = dragFrom + ((dragStart.Y - e.GetPosition(this).Y) / 200 * fine);
        Move(EffectMath.Denormalize(n, Min, Max, Log));
    }

    /// <inheritdoc/>
    protected override void OnMouseLeftButtonUp(MouseButtonEventArgs e)
    {
        ArgumentNullException.ThrowIfNull(e);
        if (!dragging) return;
        dragging = false;
        ReleaseMouseCapture();
        Commit();
        e.Handled = true;
    }

    /// <inheritdoc/>
    protected override void OnLostMouseCapture(MouseEventArgs e)
    {
        base.OnLostMouseCapture(e);
        if (!dragging) return;
        dragging = false;
        Commit();
    }

    /// <inheritdoc/>
    protected override void OnMouseWheel(MouseWheelEventArgs e)
    {
        ArgumentNullException.ThrowIfNull(e);
        if (!IsEnabled) return;
        Nudge(Math.Sign(e.Delta), Keyboard.Modifiers.HasFlag(ModifierKeys.Shift));
        wheelCommit.Stop();
        wheelCommit.Start();   // one change when the wheel rests, not one per notch
        e.Handled = true;
    }

    /// <inheritdoc/>
    protected override void OnKeyDown(KeyEventArgs e)
    {
        ArgumentNullException.ThrowIfNull(e);
        if (!IsEnabled) return;
        bool fine = Keyboard.Modifiers.HasFlag(ModifierKeys.Shift);
        switch (e.Key)
        {
            case Key.Up or Key.Right: Nudge(1, fine); break;
            case Key.Down or Key.Left: Nudge(-1, fine); break;
            case Key.PageUp: Nudge(10, false); break;
            case Key.PageDown: Nudge(-10, false); break;
            case Key.Home: Move(Min); break;
            case Key.End: Move(Max); break;
            case Key.L when Learn is { } target && Keyboard.Modifiers == ModifierKeys.None:
                KnobLearn.Ask(target);
                break;
            case Key.Escape when KnobLearn.Cancel():
                break;
            case Key.Escape:
                Move(committed);
                if (Learn is { } moved) KnobTape.Cancel(moved.Block, moved.Name);   // a recording forgets the movement
                Cancelled?.Invoke();
                break;
            default: return;
        }

        e.Handled = true;
    }

    /// <inheritdoc/>
    protected override void OnKeyUp(KeyEventArgs e)
    {
        ArgumentNullException.ThrowIfNull(e);
        if (e.Key is Key.Up or Key.Right or Key.Down or Key.Left or Key.PageUp or Key.PageDown or Key.Home or Key.End) Commit();
    }

    private static SolidColorBrush Paint(byte r, byte g, byte b)
    {
        SolidColorBrush brush = new(StudioTheme.Rgb(r, g, b));
        brush.Freeze();
        return brush;
    }

    // 0 is at the lower left (135 degrees), 1 at the lower right, through the top
    private static double Angle(double n) => (135 + (n * 270)) * Math.PI / 180;

    private static StreamGeometry Arc(Point centre, double radius, double from, double to)
    {
        StreamGeometry g = new();
        using (StreamGeometryContext c = g.Open())
        {
            double a = Angle(from), b = Angle(to);
            c.BeginFigure(new Point(centre.X + (Math.Cos(a) * radius), centre.Y + (Math.Sin(a) * radius)), false, false);
            c.ArcTo(new Point(centre.X + (Math.Cos(b) * radius), centre.Y + (Math.Sin(b) * radius)), new Size(radius, radius), 0, (to - from) * 270 > 180, SweepDirection.Clockwise, true, false);
        }

        g.Freeze();
        return g;
    }

    private double Snap(double v)
    {
        double clamped = EffectMath.Clamp(double.IsFinite(v) ? v : Min, Min, Max);
        return Math.Round(clamped, Decimals);
    }

    private void Nudge(int steps, bool fine)
    {
        double unit = Log ? 0.01 : Math.Max(Math.Pow(10, -Decimals), (Max - Min) / 100);
        if (fine) unit = Log ? 0.002 : Math.Pow(10, -Decimals);
        if (Log)
        {
            Move(EffectMath.Denormalize(EffectMath.Normalize(value, Min, Max, true) + (steps * unit), Min, Max, true));
        }
        else
        {
            Move(value + (steps * unit));
        }
    }

    private void Move(double next)
    {
        double snapped = Snap(next);
        if (snapped == value) return;
        value = snapped;
        heard = true;
        InvalidateVisual();
        Previewed?.Invoke(value);
    }

    private void Commit()
    {
        if (value == committed)
        {
            // back where it began: what was heard of the way there is taken back; a recording keeps the movement
            if (heard && !KnobTape.IsOpen)
            {
                Cancelled?.Invoke();
                if (Learn is { } turned) KnobTape.Back(turned.Block, turned.Name);
            }

            heard = false;
            return;
        }

        heard = false;
        committed = value;
        Committed?.Invoke(value);
    }

    private sealed class KnobPeer(Knob owner) : FrameworkElementAutomationPeer(owner), IRangeValueProvider
    {
        public bool IsReadOnly => !owner.IsEnabled;

        public double LargeChange => (owner.Max - owner.Min) / 10;

        public double Maximum => owner.Max;

        public double Minimum => owner.Min;

        public double SmallChange => Math.Pow(10, -owner.Decimals);

        public double Value => owner.Value;

        public void SetValue(double value) => owner.SetAndCommit(value);

        public override object GetPattern(PatternInterface patternInterface) => patternInterface == PatternInterface.RangeValue ? this : base.GetPattern(patternInterface);

        protected override AutomationControlType GetAutomationControlTypeCore() => AutomationControlType.Slider;

        protected override string GetClassNameCore() => "Knob";

        protected override string GetItemStatusCore() => owner.Text;
    }
}

/// <summary>
/// A plot of an effect panel (plan F4): a picture drawn in its own coordinates (a view box scaled to the width), with handles that can be dragged and moved with the
/// arrow keys. It draws only when a value changes (<see cref="Redraw"/>), never per frame.
/// </summary>
public sealed class EffectPlot : FrameworkElement
{
    private readonly Action<DrawingContext, EffectPlot> paint;
    private readonly List<PlotHandle> handles = [];
    private PlotHandle? active;
    private PlotHandle? chosen;

    /// <summary>Initializes a new instance of the <see cref="EffectPlot"/> class.</summary>
    /// <param name="name">The name for UI Automation.</param>
    /// <param name="width">The width of the view box.</param>
    /// <param name="height">The height of the view box.</param>
    /// <param name="paint">Draws the picture in view-box coordinates.</param>
    public EffectPlot(string name, double width, double height, Action<DrawingContext, EffectPlot> paint)
    {
        BoxWidth = width;
        BoxHeight = height;
        this.paint = paint;
        Focusable = true;
        FocusVisualStyle = null;
        MaxWidth = width * 1.2;
        Margin = new Thickness(0, 2, 0, 4);
        AutomationProperties.SetName(this, name);
        GotKeyboardFocus += (_, _) => InvalidateVisual();
        LostKeyboardFocus += (_, _) => InvalidateVisual();
        // F9.1: the play bar follows the song while the plot is shown (20 times a second, drawn again only when it moved)
        System.Windows.Threading.DispatcherTimer tick = new() { Interval = TimeSpan.FromMilliseconds(50) };
        tick.Tick += (_, _) =>
        {
            double? x = PlayX?.Invoke();
            if (x == shownPlayX) return;
            shownPlayX = x;
            InvalidateVisual();
        };
        Loaded += (_, _) => { if (PlayX is not null) tick.Start(); };
        Unloaded += (_, _) => tick.Stop();
    }

    private double? shownPlayX;
    private readonly DrawingVisual overlay = new();

    /// <summary>Gets how many times the overlay layer was drawn (a test counts it).</summary>
    internal int OverlayDraws { get; private set; }

    private bool overlayAdded;

    /// <summary>Gets or sets what is drawn on a layer of its own over the plot, in view-box coordinates (it is drawn again by <see cref="RedrawOverlay"/> without the plot).</summary>
    public Action<DrawingContext, EffectPlot>? Overlay { get; set; }

    /// <summary>Draws only the overlay layer again (a meter that moves while the song plays; the rest of the plot is not drawn).</summary>
    public void RedrawOverlay()
    {
        if (Overlay is null) return;
        if (!overlayAdded)
        {
            AddVisualChild(overlay);
            overlayAdded = true;
        }

        OverlayDraws++;
        double scale = BoxWidth > 0 ? ActualWidth / BoxWidth : 1;
        using DrawingContext dc = overlay.RenderOpen();
        dc.PushTransform(new ScaleTransform(scale, scale));
        Overlay(dc, this);
        dc.Pop();
    }

    /// <inheritdoc/>
    protected override int VisualChildrenCount => overlayAdded ? 1 : 0;

    /// <inheritdoc/>
    protected override Visual GetVisualChild(int index) => index == 0 && overlayAdded ? overlay : throw new ArgumentOutOfRangeException(nameof(index));

    /// <summary>Gets or sets where the play bar is, in the plot's own units (null: not playing or outside the plot).</summary>
    public Func<double?>? PlayX { get; set; }

    /// <summary>Gets the width of the view box.</summary>
    public double BoxWidth { get; }

    /// <summary>Gets the height of the view box.</summary>
    public double BoxHeight { get; }

    /// <summary>Gets the handles.</summary>
    public IReadOnlyList<PlotHandle> Handles => handles;

    /// <summary>Raised while a handle is dragged, after it moved (the values it changed are in the panel's live values).</summary>
    public event Action? HandleMoved;

    /// <summary>Adds a handle.</summary>
    /// <param name="handle">The handle.</param>
    public void Add(PlotHandle handle) => handles.Add(handle);

    /// <summary>Draws the plot again (after a value changed).</summary>
    public void Redraw() => InvalidateVisual();

    /// <summary>A brush of the dark palette (mapped to the theme), frozen.</summary>
    public static SolidColorBrush Paint(byte r, byte g, byte b, byte a = 0xFF)
    {
        SolidColorBrush brush = new(StudioTheme.Argb(a, r, g, b));
        brush.Freeze();
        return brush;
    }

    /// <summary>A path through points of the view box.</summary>
    public static StreamGeometry Line(IEnumerable<Point> points)
    {
        ArgumentNullException.ThrowIfNull(points);
        StreamGeometry g = new();
        using (StreamGeometryContext c = g.Open())
        {
            bool first = true;
            foreach (Point p in points)
            {
                if (first) c.BeginFigure(p, false, false);
                else c.LineTo(p, true, false);
                first = false;
            }
        }

        g.Freeze();
        return g;
    }

    /// <summary>Draws a small label in view-box coordinates.</summary>
    public void Label(DrawingContext dc, string text, Point at, double size = 10, TextAlignment align = TextAlignment.Left)
    {
        ArgumentNullException.ThrowIfNull(dc);
        // a label stays readable when the plot is drawn small: at least 9.5 pixels on the screen
        double pixels = VisualTreeHelper.GetDpi(this).PixelsPerDip;
        FormattedText t = new(text, CultureInfo.CurrentCulture, FlowDirection.LeftToRight, new Typeface("Segoe UI"), Readable(size), Paint(0x9D, 0x9D, 0x9D), pixels)
        {
            TextAlignment = align,
        };
        dc.DrawText(t, at);
    }

    /// <inheritdoc/>
    protected override Size MeasureOverride(Size availableSize)
    {
        double width = double.IsInfinity(availableSize.Width) ? BoxWidth : Math.Min(availableSize.Width, MaxWidth);
        return new Size(width, width * BoxHeight / BoxWidth);
    }

    /// <inheritdoc/>
    protected override AutomationPeer OnCreateAutomationPeer() => new DrawnViewPeer(this, "EffectPlot");

    /// <inheritdoc/>
    protected override void OnRender(DrawingContext dc)
    {
        ArgumentNullException.ThrowIfNull(dc);
        double scale = ActualWidth / BoxWidth;
        dc.DrawRoundedRectangle(Paint(0x1E, 0x1E, 0x1E), new Pen(Paint(0x3F, 0x3F, 0x46), ShotFocus.Shows(this) ? 0 : 1), new Rect(RenderSize), 3, 3);
        if (ShotFocus.Shows(this)) dc.DrawRoundedRectangle(null, new Pen(Paint(0x00, 0x7A, 0xCC), 1), new Rect(RenderSize), 3, 3);
        dc.PushTransform(new ScaleTransform(scale, scale));
        paint(dc, this);
        foreach (PlotHandle h in handles)
        {
            Point at = h.At();
            bool on = ReferenceEquals(h, chosen) && ShotFocus.Shows(this);
            dc.DrawEllipse(Paint(0x00, 0x7A, 0xCC, 0x55), new Pen(on || ReferenceEquals(h, active) ? Paint(0xF1, 0xF1, 0xF1) : Paint(0x00, 0x7A, 0xCC), 2), at, 7, 7);
        }

        if (shownPlayX is { } play && play >= 0 && play <= BoxWidth)
        {
            dc.DrawLine(new Pen(Paint(0xF1, 0xF1, 0xF1, 0xCC), 1.5), new Point(play, 0), new Point(play, BoxHeight));
        }

        dc.Pop();
        RedrawOverlay();
    }

    /// <inheritdoc/>
    protected override void OnMouseLeftButtonDown(MouseButtonEventArgs e)
    {
        ArgumentNullException.ThrowIfNull(e);
        Focus();
        Point at = ToBox(e.GetPosition(this));
        active = handles.Where(h => (h.At() - at).Length < 14).OrderBy(h => (h.At() - at).Length).FirstOrDefault();
        if (active is null) return;
        chosen = active;
        CaptureMouse();
        InvalidateVisual();
        e.Handled = true;
    }

    /// <inheritdoc/>
    protected override void OnMouseMove(MouseEventArgs e)
    {
        ArgumentNullException.ThrowIfNull(e);
        if (active is null) return;
        active.Drag(ToBox(e.GetPosition(this)));
        HandleMoved?.Invoke();   // F4: the panel hears the values the drag gives when the block runs live
        InvalidateVisual();
    }

    /// <inheritdoc/>
    protected override void OnMouseLeftButtonUp(MouseButtonEventArgs e)
    {
        ArgumentNullException.ThrowIfNull(e);
        if (active is null) return;
        PlotHandle done = active;
        active = null;
        ReleaseMouseCapture();
        done.Commit();
        InvalidateVisual();
        e.Handled = true;
    }

    /// <inheritdoc/>
    protected override void OnKeyDown(KeyEventArgs e)
    {
        ArgumentNullException.ThrowIfNull(e);
        if (handles.Count == 0) return;
        chosen ??= handles[0];
        int step = Keyboard.Modifiers.HasFlag(ModifierKeys.Shift) ? 10 : 1;
        switch (e.Key)
        {
            case Key.Tab when handles.Count > 1 && Keyboard.Modifiers.HasFlag(ModifierKeys.Control):
                chosen = handles[(handles.IndexOf(chosen) + 1) % handles.Count];
                break;
            case Key.Up: chosen.Nudge(0, step); break;
            case Key.Down: chosen.Nudge(0, -step); break;
            case Key.Right: chosen.Nudge(step, 0); break;
            case Key.Left: chosen.Nudge(-step, 0); break;
            default: return;
        }

        if (e.Key is not Key.Tab) HandleMoved?.Invoke();   // an arrow key that is held is heard and shown as a drag
        InvalidateVisual();
        e.Handled = true;
    }

    /// <inheritdoc/>
    protected override void OnKeyUp(KeyEventArgs e)
    {
        ArgumentNullException.ThrowIfNull(e);
        if (chosen is not null && e.Key is Key.Up or Key.Down or Key.Left or Key.Right) chosen.Commit();
    }

    private double Readable(double size) => ActualWidth > 0 ? Math.Max(size, 9.5 * BoxWidth / ActualWidth) : size;

    private Point ToBox(Point p)
    {
        double scale = ActualWidth > 0 ? ActualWidth / BoxWidth : 1;
        return new Point(p.X / scale, p.Y / scale);
    }
}

/// <summary>A handle of a plot: where it is (view box), what a drag to a point does, what an arrow key does (x and y steps), and the commit at the end of a gesture.</summary>
/// <param name="Name">The name.</param>
/// <param name="At">Where it is.</param>
/// <param name="Drag">Moves it to a point.</param>
/// <param name="Nudge">Moves it by steps (x, y).</param>
/// <param name="Commit">Writes it to the song (only when it changed).</param>
public sealed record PlotHandle(string Name, Func<Point> At, Action<Point> Drag, Action<int, int> Nudge, Action Commit);

/// <summary>
/// A row of step buttons (plan F4 duck and F7 step editors, web duck panel and <c>stepseq</c>): x is on, a dot is off; a click toggles a step, a drag paints the steps it
/// passes with the value of the first one, and the row is written once when the gesture ends. Each step is a toggle button that UI Automation sees.
/// </summary>
public sealed class StepRow : UniformGrid
{
    private const string StepXaml = """
        <ControlTemplate xmlns="http://schemas.microsoft.com/winfx/2006/xaml/presentation"
            xmlns:x="http://schemas.microsoft.com/winfx/2006/xaml" TargetType="ToggleButton">
          <Border x:Name="Cell" Margin="1" CornerRadius="2" Background="{TemplateBinding Background}" BorderBrush="{TemplateBinding BorderBrush}" BorderThickness="1">
            <ContentPresenter HorizontalAlignment="Center" VerticalAlignment="Center" />
          </Border>
          <ControlTemplate.Triggers>
            <Trigger Property="IsKeyboardFocused" Value="True">
              <Setter TargetName="Cell" Property="BorderBrush" Value="#F1F1F1" />
            </Trigger>
          </ControlTemplate.Triggers>
        </ControlTemplate>
        """;

    private static readonly ControlTemplate? StepTemplate = Parse();
    private readonly List<ToggleButton> steps = [];
    private char[] pattern;
    private string committed;
    private bool painting;
    private bool paintValue;

    /// <summary>Initializes a new instance of the <see cref="StepRow"/> class.</summary>
    /// <param name="name">The name of the row (UI Automation: "name step 3").</param>
    /// <param name="pattern">The steps as x and dots (padded with dots or cut to the count).</param>
    /// <param name="count">The number of steps.</param>
    public StepRow(string name, string pattern, int count = 16)
    {
        ArgumentNullException.ThrowIfNull(pattern);
        Rows = 1;
        Columns = count;
        Height = 22;
        this.pattern = [.. Clean(pattern, count)];
        committed = new string(this.pattern);
        AutomationProperties.SetName(this, name);
        for (int i = 0; i < count; i++)
        {
            int index = i;
            ToggleButton step = new()
            {
                IsChecked = this.pattern[i] == 'x',
                Focusable = true,
                Foreground = EffectPlot.Paint(0xF1, 0xF1, 0xF1),
                FontSize = 9,
                Content = i % 4 == 0 ? ((i / 4) + 1).ToString(CultureInfo.InvariantCulture) : string.Empty,
                ToolTip = $"Step {i + 1}",
            };
            if (StepTemplate is not null) step.Template = StepTemplate;
            AutomationProperties.SetName(step, $"{name} step {i + 1}");
            step.PreviewMouseLeftButtonDown += (_, e) =>
            {
                painting = true;
                paintValue = this.pattern[index] != 'x';
                Set(index, paintValue);
                Mouse.Capture(this, CaptureMode.SubTree);
                e.Handled = true;
            };
            step.Click += (_, _) => Commit();   // the keyboard (Space) and UI Automation (Toggle)
            step.Checked += (_, _) =>
            {
                this.pattern[index] = 'x';
                Paint(step);
            };
            step.Unchecked += (_, _) =>
            {
                this.pattern[index] = '.';
                Paint(step);
            };
            Paint(step);
            steps.Add(step);
            Children.Add(step);
        }

        PreviewMouseMove += (_, e) =>
        {
            if (!painting) return;
            if (InputHitTest(e.GetPosition(this)) is DependencyObject hit && Owner(hit) is { } over) Set(steps.IndexOf(over), paintValue);
        };
        PreviewMouseLeftButtonUp += (_, e) =>
        {
            if (!painting) return;
            painting = false;
            Mouse.Capture(null);
            Commit();
            e.Handled = true;
        };
    }

    /// <summary>The row as x and dots when a gesture ended and it changed.</summary>
    public event Action<string>? Committed;

    /// <summary>Gets the row as x and dots.</summary>
    public string Pattern => new(pattern);

    /// <summary>The row as x and dots of exactly <paramref name="count"/> steps: other characters are off, a short row gets dots.</summary>
    public static string Clean(string text, int count)
    {
        string bare = (text ?? string.Empty).Trim().Trim('"');
        char[] cells = new char[count];
        for (int i = 0; i < count; i++) cells[i] = i < bare.Length && bare[i] is 'x' or 'X' ? 'x' : '.';
        return new string(cells);
    }

    // a step on is the theme's accent, off the panel's field colour (Z20: through StudioTheme, never a fixed AMPLE Dark blue)
    private static void Paint(ToggleButton step)
    {
        bool on = step.IsChecked == true;
        step.Background = on ? EffectPlot.Paint(0x00, 0x7A, 0xCC) : EffectPlot.Paint(0x2D, 0x2D, 0x30);
        step.BorderBrush = EffectPlot.Paint(0x3F, 0x3F, 0x46);
    }

    private ToggleButton? Owner(DependencyObject hit)
    {
        for (DependencyObject? d = hit; d is not null; d = VisualTreeHelper.GetParent(d))
        {
            if (d is ToggleButton t && steps.Contains(t)) return t;
        }

        return null;
    }

    private void Set(int index, bool on)
    {
        if (index < 0 || index >= steps.Count) return;
        pattern[index] = on ? 'x' : '.';
        steps[index].IsChecked = on;
    }

    private void Commit()
    {
        string now = new(pattern);
        if (now == committed) return;
        committed = now;
        Committed?.Invoke(now);
    }

    private static ControlTemplate? Parse()
    {
        try
        {
            return System.Windows.Markup.XamlReader.Parse(StudioTheme.InTheme(StepXaml)) as ControlTemplate;
        }
        catch (System.Windows.Markup.XamlParseException)
        {
            return null;
        }
    }
}
