using System.Windows;
using System.Windows.Input;
using System.Windows.Media;

namespace Ample.Serendipity;

/// <summary>A rotary knob: radial gradient body with a highlight, tick marks and a value arc in the accent colour with a glow. Drag up or down (a finger too); Shift drags fine.</summary>
public sealed class KnobControl : FrameworkElement
{
    internal const double Sweep = 270, StartAngle = 135;
    private const double DragRange = 160, FineRange = 1100;
    private static readonly Brush Body = Radial(Color.FromRgb(0x6A, 0x66, 0x82), Color.FromRgb(0x24, 0x20, 0x38));
    private static readonly Brush Highlight = new LinearGradientBrush(Color.FromArgb(0x90, 255, 255, 255), Color.FromArgb(0x00, 255, 255, 255), 90);
    private static readonly Pen Rim = new(new LinearGradientBrush(Color.FromArgb(0x90, 255, 255, 255), Color.FromArgb(0xC0, 0, 0, 0), 90), 1.5);
    private static readonly Pen Track = new(new SolidColorBrush(Color.FromArgb(0x70, 0, 0, 0)), 4) { StartLineCap = PenLineCap.Round, EndLineCap = PenLineCap.Round };
    private static readonly Pen Tick = new(new SolidColorBrush(Color.FromArgb(0x60, 255, 255, 255)), 1);
    private double position;
    private double dragStartY, dragStartPosition;
    private bool dragging;

    static KnobControl()
    {
        Body.Freeze();
        Highlight.Freeze();
        // the pens too: the type can first be touched off the UI thread (a static helper), and a pen that is not frozen belongs to that thread
        Rim.Freeze();
        Track.Freeze();
        Tick.Freeze();
    }

    /// <summary>Initializes a new instance of the <see cref="KnobControl"/> class.</summary>
    public KnobControl()
    {
        Width = 64;
        Height = 64;
        Cursor = Cursors.SizeNS;
        Focusable = true;
        WheelScroll.Watch();
        System.Windows.Automation.AutomationProperties.SetName(this, "Knob");
    }

    /// <inheritdoc />
    protected override System.Windows.Automation.Peers.AutomationPeer OnCreateAutomationPeer() => new Peer(this);

    /// <summary>Raised while dragging with the new position (0 to 1).</summary>
    public event Action<double>? Moving;

    /// <summary>Raised on release or key with the final position (0 to 1).</summary>
    public event Action<double>? Committed;

    /// <summary>Gets or sets the accent colour of the value arc.</summary>
    public Color Accent { get; set; } = Colors.DeepSkyBlue;

    /// <summary>Gets or sets the position with a mark beside the ring (0 to 1), or null: the ring is amber past it, a drag holds there for a moment and a double click goes back to it.</summary>
    public double? Mark { get; set; }

    /// <summary>Gets or sets how far a modulation route moves the value, as a part of the range from -1 to 1; 0 draws no modulation arc.</summary>
    public double ModDepth { get; set; }

    /// <summary>Gets or sets the colour of the modulation arc (the colour of the route's source).</summary>
    public Color ModColor { get; set; } = Colors.CornflowerBlue;

    // the two pens of the modulation arc, made once per colour (not per frame while a knob is dragged)
    private (Color Color, Pen Glow, Pen Line)? modPens;

    private static readonly DashStyle ModDash = Freeze(new DashStyle([1.2, 0.8], 0));

    private static T Freeze<T>(T f) where T : Freezable
    {
        f.Freeze();
        return f;
    }

    /// <summary>Gets or sets the position from 0 to 1.</summary>
    public double Position
    {
        get => position;
        set
        {
            if (dragging) return;
            position = Math.Clamp(value, 0, 1);
            InvalidateVisual();
        }
    }

    /// <summary>The position after a drag of pixels (up is more).</summary>
    /// <param name="start">The position at the start.</param>
    /// <param name="pixels">The pixels moved up.</param>
    /// <param name="fine">True when Shift is held.</param>
    /// <returns>The new position from 0 to 1.</returns>
    public static double Drag(double start, double pixels, bool fine) => Math.Clamp(start + (pixels / (fine ? FineRange : DragRange)), 0, 1);

    /// <summary>The position held at the mark when it is close to it.</summary>
    /// <param name="at">The position.</param>
    /// <param name="mark">The mark, or null.</param>
    /// <returns>The position.</returns>
    internal static double AtMark(double at, double? mark) => mark is { } m && Math.Abs(at - m) < 0.015 ? m : at;

    /// <inheritdoc />
    protected override void OnRender(DrawingContext dc)
    {
        long start = System.Diagnostics.Stopwatch.GetTimestamp();
        try
        {
            RenderKnob(dc);
        }
        finally
        {
            RenderTrace.Note("knob", start);
        }
    }

    private void RenderKnob(DrawingContext dc)
    {
        double half = ActualWidth / 2, arc = half - 8;
        if (StudioMaterials.On && half < 21)
        {
            // a small knob has no scale, so the metal takes that room
            arc = Math.Max(5, half - (Mark is null ? 3 : 4.5));   // the mark stands outside the ring
            StudioMaterials.Knob(dc, new Point(half, half), arc, position, 0, Accent, ShotFocus.Shows(this), marks: false);
            if (Mark is { } mark) StudioMaterials.KnobMark(dc, new Point(half, half), arc, mark, position);
        }
        else
        {
            DrawKnob(dc, new Point(half, half), arc, position, Accent, ShotFocus.Shows(this));
        }

        if (Math.Abs(ModDepth) < 0.001) return;
        // the modulation: a thin arc in the source's colour from the value as far as the route moves it, just inside the value arc
        double end = Math.Clamp(position + ModDepth, 0, 1);
        if (Math.Abs(end - position) < 0.001) return;
        Geometry modArc = Arc(new Point(half, half), arc, Math.Min(position, end), Math.Max(position, end));
        if (modPens is not { } pens || pens.Color != ModColor)
        {
            Color c = ModColor;
            Pen glowPen = Freeze(new Pen(new SolidColorBrush(Color.FromArgb(0x60, c.R, c.G, c.B)), 9) { StartLineCap = PenLineCap.Round, EndLineCap = PenLineCap.Round });
            Pen linePen = Freeze(new Pen(new SolidColorBrush(c), 3.5) { StartLineCap = PenLineCap.Round, EndLineCap = PenLineCap.Round, DashStyle = ModDash });
            modPens = pens = (c, glowPen, linePen);
        }

        Pen glow = pens.Glow, pen = pens.Line;
        dc.DrawGeometry(null, glow, modArc);
        dc.DrawGeometry(null, pen, modArc);
    }

    /// <summary>Draws a knob: tick marks, the value arc with a glow, the body with a highlight and the pointer.</summary>
    /// <param name="dc">The drawing context.</param>
    /// <param name="center">The centre.</param>
    /// <param name="r">The radius of the value arc (the body is a little smaller, the ticks outside).</param>
    /// <param name="position">0 to 1.</param>
    /// <param name="accent">The colour of the arc.</param>
    /// <param name="focused">True to draw the focus ring.</param>
    public static void DrawKnob(DrawingContext dc, Point center, double r, double position, Color accent, bool focused)
    {
        if (StudioMaterials.On)
        {
            StudioMaterials.Knob(dc, center, r, position, 0, accent, focused);
            return;
        }

        double c = center.X, body = r - 4;
        double cy = center.Y;
        for (int i = 0; i <= 10; i++)
        {
            double a = (StartAngle + (Sweep * i / 10)) * Math.PI / 180;
            dc.DrawLine(Tick, new Point(c + (Math.Cos(a) * (r + 3)), cy + (Math.Sin(a) * (r + 3))), new Point(c + (Math.Cos(a) * (r + 6)), cy + (Math.Sin(a) * (r + 6))));
        }

        dc.DrawGeometry(null, Track, Arc(center, r, 0, 1));
        if (position > 0.001)
        {
            Brush accentBrush = new SolidColorBrush(accent);
            Brush glow = new SolidColorBrush(Color.FromArgb(0x50, accent.R, accent.G, accent.B));
            Geometry arc = Arc(center, r, 0, position);
            dc.DrawGeometry(null, new Pen(glow, 8) { StartLineCap = PenLineCap.Round, EndLineCap = PenLineCap.Round }, arc);
            dc.DrawGeometry(null, new Pen(accentBrush, 3.5) { StartLineCap = PenLineCap.Round, EndLineCap = PenLineCap.Round }, arc);
        }

        dc.DrawEllipse(new SolidColorBrush(Color.FromArgb(0x60, 0, 0, 0)), null, new Point(c, cy + 2), body + 1, body + 1);
        dc.DrawEllipse(Body, Rim, center, body, body);
        dc.DrawEllipse(Highlight, null, new Point(c, cy - (body * 0.35)), body * 0.62, body * 0.42);
        double angle = (StartAngle + (Sweep * position)) * Math.PI / 180;
        dc.DrawLine(new Pen(new SolidColorBrush(accent), 2.5) { StartLineCap = PenLineCap.Round, EndLineCap = PenLineCap.Round },
            new Point(c + (Math.Cos(angle) * body * 0.35), cy + (Math.Sin(angle) * body * 0.35)),
            new Point(c + (Math.Cos(angle) * body * 0.88), cy + (Math.Sin(angle) * body * 0.88)));
        if (focused) dc.DrawEllipse(null, new Pen(Brushes.White, 1) { DashStyle = DashStyles.Dot }, center, r + 7, r + 7);
    }

    /// <inheritdoc />
    protected override void OnMouseLeftButtonDown(MouseButtonEventArgs e)
    {
        base.OnMouseLeftButtonDown(e);
        Focus();
        if (Mark is { } mark && e.ClickCount == 2)
        {
            Position = mark;
            Committed?.Invoke(position);
            e.Handled = true;
            return;
        }

        Press(e.GetPosition(this).Y);
        CaptureMouse();
        e.Handled = true;
    }

    /// <summary>A press begins a drag (the mouse, or a test).</summary>
    /// <param name="y">The height of the pointer.</param>
    internal void Press(double y)
    {
        dragging = true;
        dragStartY = y;
        dragStartPosition = position;
        moved = false;
    }

    /// <inheritdoc />
    protected override void OnMouseMove(MouseEventArgs e)
    {
        base.OnMouseMove(e);
        DragTo(e.GetPosition(this).Y, (Keyboard.Modifiers & ModifierKeys.Shift) != 0);
    }

    /// <summary>The knob that is held follows the pointer.</summary>
    /// <param name="y">The height of the pointer.</param>
    /// <param name="fine">Whether Shift is held.</param>
    internal void DragTo(double y, bool fine)
    {
        if (!dragging || (!moved && y == dragStartY)) return;   // the capture of the mouse tells of a move that is none
        moved = true;
        double at = Drag(dragStartPosition, dragStartY - y, fine);
        position = fine ? at : AtMark(at, Mark);
        InvalidateVisual();
        Moving?.Invoke(position);
    }

    /// <inheritdoc />
    protected override void OnMouseLeftButtonUp(MouseButtonEventArgs e)
    {
        base.OnMouseLeftButtonUp(e);
        LetGo();
    }

    /// <summary>The knob is let go.</summary>
    internal void LetGo()
    {
        if (!dragging) return;
        dragging = false;
        ReleaseMouseCapture();
        Ended(dragStartPosition);
    }

    /// <summary>Raised when a turn ends where it began: nothing is written, and what was heard of it is taken back.</summary>
    public event Action? Returned;

    /// <summary>Gets or sets a value indicating whether the place that is shown is not the written value (outside the range): any move is then a change.</summary>
    public bool Differs { get; set; }

    // the end of a turn: written only when the place is another one; a recording keeps a movement that came back
    private void Ended(double start)
    {
        if (position != start || (moved && (Differs || KnobTape.IsOpen))) Committed?.Invoke(position);
        else if (moved) Returned?.Invoke();
        moved = false;
    }

    /// <summary>Something else took the mouse (a menu, another window): the turn ends here, and what was turned is written.</summary>
    /// <inheritdoc />
    protected override void OnLostMouseCapture(MouseEventArgs e)
    {
        base.OnLostMouseCapture(e);
        if (!dragging) return;
        dragging = false;
        Ended(dragStartPosition);
    }

    /// <summary>
    /// The wheel over the knob turns it where the person works that way (<c>knob.wheel</c>): 2 % a notch, a tenth of that with Shift. It is written
    /// once, when the wheel rests. Else the page scrolls, as it always did.
    /// </summary>
    /// <inheritdoc />
    protected override void OnMouseWheel(MouseWheelEventArgs e)
    {
        ArgumentNullException.ThrowIfNull(e);
        base.OnMouseWheel(e);
        if (dragging || !IsEnabled || e.Delta == 0 || StudioBehaviour.Of("knob.wheel") != "hover") return;
        if (wheelRest is not { IsEnabled: true } && WheelScroll.Holds(WheelScroll.Now())) return;   // the page scrolls on
        e.Handled = true;
        double next = Math.Clamp(position + (Math.Sign(e.Delta) * ((Keyboard.Modifiers & ModifierKeys.Shift) != 0 ? 0.002 : 0.02)), 0, 1);
        if (wheelRest is null)
        {
            wheelRest = new System.Windows.Threading.DispatcherTimer { Interval = TimeSpan.FromMilliseconds(400) };
            wheelRest.Tick += (_, _) =>
            {
                wheelRest.Stop();
                Ended(wheelStart);
            };
        }

        if (!wheelRest.IsEnabled) wheelStart = position;
        moved = true;
        wheelRest.Stop();
        wheelRest.Start();
        position = next;
        InvalidateVisual();
        Moving?.Invoke(position);
    }

    private System.Windows.Threading.DispatcherTimer? wheelRest;
    private double wheelStart;
    private bool moved;

    /// <inheritdoc />
    protected override void OnKeyDown(KeyEventArgs e)
    {
        base.OnKeyDown(e);
        double step = e.Key is Key.Up or Key.Right ? 0.02 : e.Key is Key.Down or Key.Left ? -0.02 : 0;
        if (step == 0) return;
        e.Handled = true;
        double next = Math.Clamp(position + step, 0, 1);
        if (next == position && !Differs) return;   // at an end
        position = next;
        InvalidateVisual();
        Moving?.Invoke(position);
        Committed?.Invoke(position);
        e.Handled = true;
    }

    private static Brush Radial(Color light, Color dark)
    {
        RadialGradientBrush b = new(light, dark) { GradientOrigin = new Point(0.35, 0.3), Center = new Point(0.5, 0.5), RadiusX = 0.75, RadiusY = 0.75 };
        return b;
    }

    internal static StreamGeometry Arc(Point center, double radius, double from, double to)
    {
        double a0 = (StartAngle + (Sweep * from)) * Math.PI / 180, a1 = (StartAngle + (Sweep * to)) * Math.PI / 180;
        StreamGeometry g = new();
        using (StreamGeometryContext ctx = g.Open())
        {
            ctx.BeginFigure(new Point(center.X + (Math.Cos(a0) * radius), center.Y + (Math.Sin(a0) * radius)), false, false);
            ctx.ArcTo(new Point(center.X + (Math.Cos(a1) * radius), center.Y + (Math.Sin(a1) * radius)), new Size(radius, radius), 0, (to - from) * Sweep > 180, SweepDirection.Clockwise, true, false);
        }

        g.Freeze();
        return g;
    }

    // without a peer UI Automation reports the focus of a knob as the window ("Synth lead"); the peer gives it its own name (AutomationProperties.Name)
    private sealed class Peer(KnobControl knob) : System.Windows.Automation.Peers.FrameworkElementAutomationPeer(knob)
    {
        protected override System.Windows.Automation.Peers.AutomationControlType GetAutomationControlTypeCore() => System.Windows.Automation.Peers.AutomationControlType.Slider;

        protected override string GetClassNameCore() => nameof(KnobControl);

        protected override bool IsKeyboardFocusableCore() => true;
    }
}
