using System.Windows;
using System.Windows.Input;
using System.Windows.Media;

namespace Ample.Serendipity.Controls;

/// <summary>
/// A fader: the standard look is a recessed groove with a round cap like the knob's, the alternative look a channel fader with a flat cap and tick marks.
/// Vertical by default (the top is 1); horizontal puts 1 on the right. Drag the cap or click the groove; Shift drags fine; arrow keys step.
/// </summary>
public sealed class FaderControl : FrameworkElement
{
    private const double Pad = 12, FineFactor = 0.15;
    private double position;
    private bool dragging, alt, horizontal;
    private double pressedAt;   // the place before the press
    private double held;   // how far beside the middle of the cap it was grabbed
    private bool moved;
    private double dragStart, dragStartPosition;

    /// <summary>Initializes a new instance of the <see cref="FaderControl"/> class.</summary>
    public FaderControl()
    {
        Focusable = true;
        Cursor = Cursors.Hand;
        System.Windows.Automation.AutomationProperties.SetName(this, "Fader");
    }

    /// <summary>Raised while dragging with the new position (0 to 1).</summary>
    public event Action<double>? Moving;

    /// <summary>Raised on release or key with the final position (0 to 1).</summary>
    public event Action<double>? Committed;

    /// <summary>Gets or sets the colour of the filled part.</summary>
    public Color Accent { get; set; } = Color.FromRgb(0xFF, 0x4F, 0xB8);

    /// <summary>Gets or sets a value indicating whether it uses the alternative look.</summary>
    public bool Alt
    {
        get => alt;
        set
        {
            alt = value;
            InvalidateVisual();
        }
    }

    /// <summary>Gets or sets a value indicating whether it lies horizontally.</summary>
    public bool Horizontal
    {
        get => horizontal;
        set
        {
            horizontal = value;
            InvalidateMeasure();
            InvalidateVisual();
        }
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

    /// <summary>The position for a point along the track.</summary>
    /// <param name="along">The distance from the low end, in pixels.</param>
    /// <param name="length">The length of the control.</param>
    /// <returns>0 to 1.</returns>
    public static double PositionAt(double along, double length) => Math.Clamp((along - Pad) / Math.Max(1, length - (2 * Pad)), 0, 1);

    /// <inheritdoc />
    protected override Size MeasureOverride(Size available) => Horizontal ? new Size(Math.Min(available.Width, 150), 36) : new Size(36, Math.Min(available.Height, 130));

    /// <inheritdoc />
    protected override void OnRender(DrawingContext dc)
    {
        double length = Horizontal ? ActualWidth : ActualHeight, thickness = Horizontal ? ActualHeight : ActualWidth;
        // draw upright (low end at the bottom), then lay it down for the horizontal one
        if (Horizontal) dc.PushTransform(new MatrixTransform(0, 1, -1, 0, length, 0));
        double x = thickness / 2, top = Pad, bottom = Math.Max(top, length - Pad), cap = bottom - ((bottom - top) * position);
        if (Alt) DrawChannel(dc, x, top, bottom, cap);
        else DrawRecessed(dc, x, top, bottom, cap);
        if (Horizontal) dc.Pop();
        if (ShotFocus.Shows(this)) dc.DrawRectangle(null, new Pen(Brushes.White, 1) { DashStyle = DashStyles.Dot }, new Rect(0.5, 0.5, ActualWidth - 1, ActualHeight - 1));
    }

    /// <inheritdoc />
    protected override void OnMouseLeftButtonDown(MouseButtonEventArgs e)
    {
        base.OnMouseLeftButtonDown(e);
        Focus();
        Point p = e.GetPosition(this);
        double length = Horizontal ? ActualWidth : ActualHeight;
        Press(Horizontal ? p.X : length - p.Y, length);
        CaptureMouse();
        e.Handled = true;
    }

    // how near the middle of the cap a press takes the cap; further away is the track
    private const double Grab = 10;

    /// <summary>A press: on the cap it is taken where it is; on the track the cap comes to the pointer.</summary>
    /// <param name="along">The distance from the low end.</param>
    /// <param name="length">The length of the control.</param>
    internal void Press(double along, double length)
    {
        pressedAt = position;
        double cap = Pad + (position * Math.Max(1, length - (2 * Pad)));
        held = Math.Abs(along - cap) <= Grab ? along - cap : 0;
        if (Math.Abs(along - cap) > Grab) position = PositionAt(along, length);
        dragging = true;
        moved = position != pressedAt;
        dragStart = along;
        dragStartPosition = position;
        InvalidateVisual();
        if (moved) Moving?.Invoke(position);
    }

    /// <inheritdoc />
    protected override void OnMouseMove(MouseEventArgs e)
    {
        base.OnMouseMove(e);
        if (!dragging) return;
        Point p = e.GetPosition(this);
        double length = Horizontal ? ActualWidth : ActualHeight;
        Drag(Horizontal ? p.X : length - p.Y, length, (Keyboard.Modifiers & ModifierKeys.Shift) != 0);
    }

    /// <summary>The cap that is held follows the pointer, at the distance it was grabbed at.</summary>
    /// <param name="along">The distance from the low end.</param>
    /// <param name="length">The length of the control.</param>
    /// <param name="fine">Whether Shift is held.</param>
    internal void Drag(double along, double length, bool fine)
    {
        if (!dragging || (!moved && along == dragStart)) return;   // the capture of the mouse tells of a move that is none
        position = fine ? Math.Clamp(dragStartPosition + ((along - dragStart) / Math.Max(1, length - (2 * Pad)) * FineFactor), 0, 1)
            : along == dragStart ? dragStartPosition : PositionAt(along - held, length);
        InvalidateVisual();
        moved |= position != pressedAt;
        Moving?.Invoke(position);
    }

    /// <inheritdoc />
    protected override void OnMouseLeftButtonUp(MouseButtonEventArgs e)
    {
        base.OnMouseLeftButtonUp(e);
        LetGo();
    }

    /// <summary>The cap is let go.</summary>
    internal void LetGo()
    {
        if (!dragging) return;
        dragging = false;
        ReleaseMouseCapture();
        Ended();
    }

    /// <summary>Raised when a move ends where it began: nothing is written, and what was heard of it is taken back.</summary>
    public event Action? Returned;

    /// <summary>Gets or sets a value indicating whether the place that is shown is not the written value (outside the range): any move is then a change.</summary>
    public bool Differs { get; set; }

    // a recording keeps a movement that came back
    private void Ended()
    {
        if (position != pressedAt || (moved && (Differs || KnobTape.IsOpen))) Committed?.Invoke(position);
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
        Ended();
    }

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
    }

    private void DrawRecessed(DrawingContext dc, double x, double top, double bottom, double cap)
    {
        dc.DrawRoundedRectangle(ControlPaint.Groove, ControlPaint.GroovePen, new Rect(x - 5, top - 4, 10, bottom - top + 8), 5, 5);
        dc.DrawRoundedRectangle(ControlPaint.Unlit, null, new Rect(x - 2, top, 4, bottom - top), 2, 2);
        if (bottom - cap > 1)
        {
            dc.DrawRoundedRectangle(ControlPaint.Glow(Accent), null, new Rect(x - 4, cap, 8, bottom - cap), 3, 3);
            dc.DrawRoundedRectangle(ControlPaint.Solid(Accent), null, new Rect(x - 2, cap, 4, bottom - cap), 2, 2);
        }

        ControlPaint.Cap(dc, new Point(x, cap), 8);
        dc.DrawEllipse(ControlPaint.Solid(Accent), null, new Point(x, cap), 2.2, 2.2);
    }

    private void DrawChannel(DrawingContext dc, double x, double top, double bottom, double cap)
    {
        dc.DrawRoundedRectangle(ControlPaint.Groove, ControlPaint.GroovePen, new Rect(x - 3, top - 3, 6, bottom - top + 6), 3, 3);
        if (bottom - cap > 1) dc.DrawRoundedRectangle(ControlPaint.Solid(Accent), null, new Rect(x - 1.5, cap, 3, bottom - cap), 1.5, 1.5);
        for (int i = 0; i <= 4; i++)
        {
            double y = bottom - ((bottom - top) * i / 4);
            dc.DrawLine(ControlPaint.Tick, new Point(x + 8, y), new Point(x + 13, y));
        }

        ControlPaint.Block(dc, new Rect(x - 12, cap - 8, 24, 16), 4);
        dc.DrawLine(ControlPaint.Line(ControlPaint.Solid(Accent), 2), new Point(x - 8, cap), new Point(x + 8, cap));
    }
}
