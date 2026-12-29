using System.Windows;
using System.Windows.Input;
using System.Windows.Media;

namespace Ample.Serendipity.Controls;

/// <summary>
/// A stepped choice: the standard look is a knob with the names around it (up to eight), the alternative look a window with the name and arrows (any number).
/// With more than eight names the standard look falls back to the window. Click a name, drag the knob, turn the wheel, or use the arrow keys.
/// </summary>
public sealed class RotarySwitchControl : FrameworkElement
{
    private const double Start = 135, Sweep = 270, StepPixels = 18;
    private IReadOnlyList<string> labels = [];
    private int index;
    private bool dragging, alt;
    private double dragStartY;
    private int dragStartIndex;

    /// <summary>Initializes a new instance of the <see cref="RotarySwitchControl"/> class.</summary>
    public RotarySwitchControl()
    {
        Focusable = true;
        HorizontalAlignment = HorizontalAlignment.Left;
        VerticalAlignment = VerticalAlignment.Center;
        Cursor = Cursors.Hand;
        System.Windows.Automation.AutomationProperties.SetName(this, "Rotary switch");
    }

    /// <summary>Raised when the user changes the choice, with the new index.</summary>
    public event Action<int>? Changed;

    /// <summary>Gets or sets the colour of the lit parts.</summary>
    public Color Accent { get; set; } = Color.FromRgb(0xFF, 0x4F, 0xB8);

    /// <summary>Gets or sets the names of the positions.</summary>
    public IReadOnlyList<string> Labels
    {
        get => labels;
        set
        {
            labels = value ?? [];
            index = Math.Clamp(index, 0, Math.Max(0, labels.Count - 1));
            InvalidateMeasure();
            InvalidateVisual();
        }
    }

    /// <summary>Gets or sets the chosen position.</summary>
    public int Index
    {
        get => index;
        set
        {
            if (dragging) return;
            index = Math.Clamp(value, 0, Math.Max(0, labels.Count - 1));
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

    /// <summary>Gets a value indicating whether the window look is drawn (asked for, or too many names for the knob).</summary>
    public bool Window => Alt || labels.Count > 8;

    /// <inheritdoc />
    protected override Size MeasureOverride(Size available) => Window ? new Size(120, 58) : new Size(150, 120);

    /// <inheritdoc />
    protected override void OnRender(DrawingContext dc)
    {
        if (labels.Count == 0) return;
        if (Window) DrawWindow(dc);
        else DrawKnob(dc);
        if (ShotFocus.Shows(this)) dc.DrawRectangle(null, new Pen(Brushes.White, 1) { DashStyle = DashStyles.Dot }, new Rect(0.5, 0.5, ActualWidth - 1, ActualHeight - 1));
    }

    /// <inheritdoc />
    protected override void OnMouseLeftButtonDown(MouseButtonEventArgs e)
    {
        base.OnMouseLeftButtonDown(e);
        Focus();
        if (labels.Count == 0) return;
        Point p = e.GetPosition(this);
        if (Window)
        {
            Set(index + (p.Y < ActualHeight / 2 ? -1 : 1));
        }
        else
        {
            Point c = Center();
            if ((p - c).Length > 26) Set(Nearest(p, c));
            else
            {
                dragging = true;
                dragStartY = p.Y;
                dragStartIndex = index;
                CaptureMouse();
            }
        }

        e.Handled = true;
    }

    /// <inheritdoc />
    protected override void OnMouseMove(MouseEventArgs e)
    {
        base.OnMouseMove(e);
        if (!dragging) return;
        int next = Math.Clamp(dragStartIndex + (int)Math.Round((dragStartY - e.GetPosition(this).Y) / StepPixels), 0, labels.Count - 1);
        if (next == index) return;
        index = next;
        InvalidateVisual();
        Changed?.Invoke(index);
    }

    /// <inheritdoc />
    protected override void OnMouseLeftButtonUp(MouseButtonEventArgs e)
    {
        base.OnMouseLeftButtonUp(e);
        if (!dragging) return;
        dragging = false;
        ReleaseMouseCapture();
    }

    /// <summary>Something else took the mouse (a menu, another window): the turn ends here; every step was told already.</summary>
    /// <inheritdoc />
    protected override void OnLostMouseCapture(MouseEventArgs e)
    {
        base.OnLostMouseCapture(e);
        dragging = false;
    }

    /// <inheritdoc />
    protected override void OnMouseWheel(MouseWheelEventArgs e)
    {
        base.OnMouseWheel(e);
        Set(index + (e.Delta > 0 ? 1 : -1));
        e.Handled = true;
    }

    /// <inheritdoc />
    protected override void OnKeyDown(KeyEventArgs e)
    {
        base.OnKeyDown(e);
        int step = e.Key is Key.Up or Key.Right ? 1 : e.Key is Key.Down or Key.Left ? -1 : 0;
        if (step == 0) return;
        Set(index + step);
        e.Handled = true;
    }

    private Point Center() => new(ActualWidth / 2, ActualHeight / 2 + 2);

    private double AngleOf(int i) => labels.Count < 2 ? Start + (Sweep / 2) : Start + (Sweep * i / (labels.Count - 1));

    private int Nearest(Point p, Point c)
    {
        double best = double.MaxValue;
        int found = index;
        for (int i = 0; i < labels.Count; i++)
        {
            double d = (ControlPaint.On(c, 40, AngleOf(i)) - p).Length;
            if (d < best)
            {
                best = d;
                found = i;
            }
        }

        return found;
    }

    private void Set(int next)
    {
        next = Math.Clamp(next, 0, labels.Count - 1);
        if (next == index) return;
        index = next;
        InvalidateVisual();
        Changed?.Invoke(index);
    }

    private void DrawKnob(DrawingContext dc)
    {
        Point c = Center();
        Brush accent = ControlPaint.Solid(Accent);
        for (int i = 0; i < labels.Count; i++)
        {
            Point at = ControlPaint.On(c, 42, AngleOf(i));
            FormattedText text = ControlPaint.Label(labels[i], i == index ? 12 : 10.5, i == index ? accent : ControlPaint.Muted, this);
            double dx = at.X < c.X - 8 ? -text.Width / 2 - 2 : at.X > c.X + 8 ? text.Width / 2 + 2 : 0;
            ControlPaint.Centered(dc, text, new Point(at.X + dx, at.Y));
        }

        ControlPaint.Cap(dc, c, 21);
        Point from = ControlPaint.On(c, 7, AngleOf(index)), to = ControlPaint.On(c, 18, AngleOf(index));
        dc.DrawLine(ControlPaint.Line(accent, 2.5), from, to);
    }

    private void DrawWindow(DrawingContext dc)
    {
        Brush accent = ControlPaint.Solid(Accent);
        Rect box = new(10, 10, ActualWidth - 20, ActualHeight - 20);
        dc.DrawRoundedRectangle(ControlPaint.Groove, ControlPaint.GroovePen, box, 7, 7);
        string name = labels[index];
        FormattedText text = ControlPaint.Label(name, 13, ControlPaint.Text, this);
        text.MaxTextWidth = box.Width - 8;
        text.MaxLineCount = 1;
        text.Trimming = TextTrimming.CharacterEllipsis;
        ControlPaint.Centered(dc, text, new Point(box.X + (box.Width / 2), box.Y + (box.Height / 2)));
        double mid = ActualWidth / 2;
        dc.DrawGeometry(index > 0 ? accent : ControlPaint.Unlit, null, Triangle(new Point(mid, 3), -1));
        dc.DrawGeometry(index < labels.Count - 1 ? accent : ControlPaint.Unlit, null, Triangle(new Point(mid, ActualHeight - 3), 1));
    }

    private static StreamGeometry Triangle(Point tip, int direction)
    {
        StreamGeometry g = new();
        using (StreamGeometryContext ctx = g.Open())
        {
            ctx.BeginFigure(new Point(tip.X, tip.Y + (direction * 5 * 0)), true, true);
            ctx.LineTo(new Point(tip.X - 5, tip.Y + (-direction * 6)), true, false);
            ctx.LineTo(new Point(tip.X + 5, tip.Y + (-direction * 6)), true, false);
        }

        g.Freeze();
        return g;
    }
}
