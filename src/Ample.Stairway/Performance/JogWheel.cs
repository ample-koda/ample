using System.Windows;
using System.Windows.Automation;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Threading;

namespace Ample.Stairway.Performance;

/// <summary>
/// The jog wheel of a deck (PF12, mockup <c>v2-decks.png</c>): a round wheel with SCRATCH in the middle and a tick that turns. A mouse drag, a finger on a touch screen or a controller
/// (<see cref="Nudge"/>) turns it; while it is held the deck's <see cref="JogScratch"/> plays the sound back at the speed of the hand, and when it is let go the live sound returns.
/// The wheel only sets the twin's flag and speed; it changes nothing of the set.
/// </summary>
public sealed class JogWheel : FrameworkElement
{
    private readonly DispatcherTimer timer = new() { Interval = TimeSpan.FromMilliseconds(16) };
    private readonly uint color;
    private JogScratch? target;
    private double angle;          // the tick, in turns
    private double lastPointer;    // the angle of the pointer at the last step
    private double platterTurns;  // the turns since the wheel was touched: the platter of the twin follows it
    private bool held;
    private bool nudging;

    /// <summary>Initializes a new instance of the <see cref="JogWheel"/> class.</summary>
    /// <param name="rgb">The colour of the ring (pink for deck A, cyan for deck B).</param>
    public JogWheel(uint rgb)
    {
        color = rgb;
        Width = 190;
        Height = 190;
        Cursor = Cursors.Hand;
        Focusable = true;
        timer.Tick += (_, _) => Step();
        AutomationProperties.SetName(this, "Jog wheel");
    }

    /// <summary>Gets or sets the twin the wheel drives (null: the wheel turns and does nothing).</summary>
    public JogScratch? Target
    {
        get => target;
        set
        {
            if (!ReferenceEquals(target, value)) Release();
            target = value;
        }
    }

    /// <summary>Gets whether a hand is on the wheel.</summary>
    public bool Held => held;

    /// <summary>Gets the place of the tick in turns (0 is the top).</summary>
    public double Angle => angle;

    /// <summary>The hand is put on the wheel at a point (from the middle of the wheel).</summary>
    /// <param name="x">The x from the middle.</param>
    /// <param name="y">The y from the middle, down positive.</param>
    public void Grab(double x, double y)
    {
        held = true;
        lastPointer = JogController.TurnsOf(x, y);
        platterTurns = 0;
        target?.Touch(true);   // the turns start from 0: the platter stays where it is until the wheel moves
        InvalidateVisual();
    }

    /// <summary>The hand moves to a point.</summary>
    /// <param name="x">The x from the middle.</param>
    /// <param name="y">The y from the middle.</param>
    public void Move(double x, double y)
    {
        if (!held) return;
        double now = JogController.TurnsOf(x, y);
        double d = JogController.Between(lastPointer, now);
        lastPointer = now;
        platterTurns += d;
        target?.Platter(platterTurns);   // where the wheel is: the twin follows it smoothly
        angle = (angle + d + 1) % 1;
        InvalidateVisual();
    }

    /// <summary>The cut of the scratcher: closes or opens the sound of the deck (a baby scratch and a transformer).</summary>
    /// <param name="closed">True to cut the sound.</param>
    public void Cut(bool closed) => target?.Cut(closed);

    /// <summary>The hand lets go: the live sound comes back.</summary>
    public void Release()
    {
        if (!held) return;
        held = false;
        timer.Stop();
        target?.Touch(false);   // the motor takes the platter back to normal speed
        InvalidateVisual();
    }

    /// <summary>A controller turned the wheel by some ticks (a relative jog: each tick is a small turn); the platter follows and the wheel lets go by itself a moment after the last tick.</summary>
    /// <param name="ticks">The ticks, positive forward.</param>
    public void Nudge(int ticks)
    {
        if (ticks == 0) return;
        if (!nudging && !held)
        {
            nudging = true;
            platterTurns = 0;
            target?.Touch(true);
        }

        double turns = ticks / 200.0;   // 200 ticks make a turn
        platterTurns += turns;
        angle = (angle + turns + 1) % 1;
        target?.Platter(platterTurns);
        nudgeUntil = DateTime.UtcNow.AddMilliseconds(140);
        timer.Start();
        InvalidateVisual();
    }

    private DateTime nudgeUntil = DateTime.MinValue;

    // a controller that stopped turning lets go
    private void Step()
    {
        if (held || DateTime.UtcNow < nudgeUntil) return;
        timer.Stop();
        if (nudging)
        {
            nudging = false;
            target?.Touch(false);
        }
    }

    /// <inheritdoc />
    protected override void OnMouseLeftButtonDown(MouseButtonEventArgs e)
    {
        base.OnMouseLeftButtonDown(e);
        Point p = e.GetPosition(this);
        Grab(p.X - (ActualWidth / 2), p.Y - (ActualHeight / 2));
        CaptureMouse();
        e.Handled = true;
    }

    /// <inheritdoc />
    protected override void OnMouseMove(MouseEventArgs e)
    {
        base.OnMouseMove(e);
        if (!held) return;
        Point p = e.GetPosition(this);
        Move(p.X - (ActualWidth / 2), p.Y - (ActualHeight / 2));
    }

    /// <inheritdoc />
    protected override void OnMouseLeftButtonUp(MouseButtonEventArgs e)
    {
        base.OnMouseLeftButtonUp(e);
        ReleaseMouseCapture();
        Release();
    }

    /// <inheritdoc />
    protected override void OnLostMouseCapture(MouseEventArgs e)
    {
        base.OnLostMouseCapture(e);
        Release();
    }

    /// <inheritdoc />
    protected override void OnRender(DrawingContext dc)
    {
        double w = ActualWidth, h = ActualHeight, r = (Math.Min(w, h) / 2) - 6;
        Point middle = new(w / 2, h / 2);
        Color c = Color.FromRgb((byte)(color >> 16), (byte)(color >> 8), (byte)color);
        dc.DrawEllipse(PerformancePalette.Solid(0x120A22), new Pen(new SolidColorBrush(Color.FromArgb(held ? (byte)255 : (byte)130, c.R, c.G, c.B)), held ? 3 : 2), middle, r, r);
        dc.DrawEllipse(PerformancePalette.Solid(0x1A1030), new Pen(PerformancePalette.Line, 1.5), middle, r * 0.62, r * 0.62);
        dc.DrawEllipse(PerformancePalette.Solid(0x26173F), null, middle, r * 0.36, r * 0.36);
        FormattedText label = new("SCRATCH", System.Globalization.CultureInfo.InvariantCulture, FlowDirection.LeftToRight, new Typeface("Segoe UI"), 10.5, PerformancePalette.Muted, 1.25);
        dc.DrawText(label, new Point(middle.X - (label.Width / 2), middle.Y - 7));
        double a = angle * 2 * Math.PI;
        Point from = new(middle.X + (Math.Sin(a) * r * 0.72), middle.Y - (Math.Cos(a) * r * 0.72));
        Point to = new(middle.X + (Math.Sin(a) * r * 0.94), middle.Y - (Math.Cos(a) * r * 0.94));
        dc.DrawLine(new Pen(PerformancePalette.Pink, 4) { StartLineCap = PenLineCap.Round, EndLineCap = PenLineCap.Round }, from, to);
    }

    /// <inheritdoc />
    protected override Size MeasureOverride(Size availableSize) => new(190, 190);
}
