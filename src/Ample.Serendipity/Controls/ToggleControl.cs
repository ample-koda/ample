using System.Windows;
using System.Windows.Input;
using System.Windows.Media;

namespace Ample.Serendipity.Controls;

/// <summary>An on/off switch: the standard look is a pill with a bead that glows when on, the alternative look a round power key with a lit ring. A click, Space or Enter flips it.</summary>
public sealed class ToggleControl : FrameworkElement
{
    private bool on, alt;

    /// <summary>Initializes a new instance of the <see cref="ToggleControl"/> class.</summary>
    public ToggleControl()
    {
        Focusable = true;
        HorizontalAlignment = HorizontalAlignment.Left;
        VerticalAlignment = VerticalAlignment.Center;
        Cursor = Cursors.Hand;
        System.Windows.Automation.AutomationProperties.SetName(this, "Toggle");
    }

    /// <summary>Raised when the user flips it, with the new state.</summary>
    public event Action<bool>? Toggled;

    /// <summary>Gets or sets the colour of the lit parts.</summary>
    public Color Accent { get; set; } = Color.FromRgb(0xFF, 0x4F, 0xB8);

    /// <summary>Gets or sets a value indicating whether it is on.</summary>
    public bool IsOn
    {
        get => on;
        set
        {
            on = value;
            InvalidateVisual();
        }
    }

    /// <summary>Gets or sets a value indicating whether it uses the alternative look.</summary>
    public bool Alt
    {
        get => alt;
        set
        {
            alt = value;
            InvalidateMeasure();
            InvalidateVisual();
        }
    }

    /// <inheritdoc />
    protected override Size MeasureOverride(Size available) => Alt ? new Size(48, 48) : new Size(54, 28);

    /// <inheritdoc />
    protected override void OnRender(DrawingContext dc)
    {
        Brush accent = ControlPaint.Solid(Accent);
        if (Alt) DrawPower(dc, accent);
        else DrawPill(dc, accent);
        if (ShotFocus.Shows(this)) dc.DrawRectangle(null, new Pen(Brushes.White, 1) { DashStyle = DashStyles.Dot }, new Rect(0.5, 0.5, ActualWidth - 1, ActualHeight - 1));
    }

    /// <inheritdoc />
    protected override void OnMouseLeftButtonDown(MouseButtonEventArgs e)
    {
        base.OnMouseLeftButtonDown(e);
        Focus();
        Flip();
        e.Handled = true;
    }

    /// <inheritdoc />
    protected override void OnKeyDown(KeyEventArgs e)
    {
        base.OnKeyDown(e);
        if (e.Key is not (Key.Space or Key.Enter)) return;
        Flip();
        e.Handled = true;
    }

    private void Flip()
    {
        on = !on;
        InvalidateVisual();
        Toggled?.Invoke(on);
    }

    private void DrawPill(DrawingContext dc, Brush accent)
    {
        double w = ActualWidth - 4, h = ActualHeight - 4;
        Rect track = new(2, 2, w, h);
        dc.DrawRoundedRectangle(on ? ControlPaint.Solid(Color.FromArgb(0xB0, Accent.R, Accent.G, Accent.B)) : ControlPaint.Groove, ControlPaint.GroovePen, track, h / 2, h / 2);
        if (on) dc.DrawRoundedRectangle(ControlPaint.Glow(Accent), null, new Rect(0, 0, ActualWidth, ActualHeight), h / 2, h / 2);
        double r = (h / 2) - 2;
        ControlPaint.Cap(dc, new Point(on ? 2 + w - (h / 2) : 2 + (h / 2), 2 + (h / 2)), r);
    }

    private void DrawPower(DrawingContext dc, Brush accent)
    {
        Point c = new(ActualWidth / 2, ActualHeight / 2);
        double r = Math.Min(ActualWidth, ActualHeight) / 2;
        if (on) dc.DrawEllipse(null, ControlPaint.Line(ControlPaint.Glow(Accent), 7), c, r - 4, r - 4);
        dc.DrawEllipse(null, ControlPaint.Line(on ? accent : ControlPaint.Solid(Color.FromRgb(0x3A, 0x28, 0x60)), 3), c, r - 4, r - 4);
        ControlPaint.Cap(dc, new Point(c.X, c.Y + (on ? 1 : 0)), r - 9);
        Pen mark = ControlPaint.Line(on ? accent : ControlPaint.Muted, 2);
        dc.DrawLine(mark, new Point(c.X, c.Y - 8), new Point(c.X, c.Y - 1));
        dc.DrawGeometry(null, mark, Arc(c, 7));
    }

    private static StreamGeometry Arc(Point c, double r)
    {
        StreamGeometry g = new();
        using (StreamGeometryContext ctx = g.Open())
        {
            ctx.BeginFigure(ControlPaint.On(c, r, -55), false, false);
            ctx.ArcTo(ControlPaint.On(c, r, 235), new Size(r, r), 0, true, SweepDirection.Clockwise, true, true);
        }

        g.Freeze();
        return g;
    }
}
