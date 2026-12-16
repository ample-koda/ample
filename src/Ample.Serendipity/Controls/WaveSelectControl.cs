using System.Windows;
using System.Windows.Input;
using System.Windows.Media;

namespace Ample.Serendipity.Controls;

/// <summary>
/// A choice between wave shapes: the standard look is a row of keys with a small drawing of each shape, the alternative look a window with the chosen shape
/// drawn large and arrows to step through. Click a key or an arrow, turn the wheel, or use the arrow keys.
/// </summary>
public sealed class WaveSelectControl : FrameworkElement
{
    private static readonly Pen Midline = MakeMidline();
    private IReadOnlyList<WaveShape> shapes = [WaveShape.Sine, WaveShape.Triangle, WaveShape.Saw, WaveShape.Square];
    private int index;
    private bool alt;

    /// <summary>Initializes a new instance of the <see cref="WaveSelectControl"/> class.</summary>
    public WaveSelectControl()
    {
        Focusable = true;
        HorizontalAlignment = HorizontalAlignment.Left;
        VerticalAlignment = VerticalAlignment.Center;
        Cursor = Cursors.Hand;
        System.Windows.Automation.AutomationProperties.SetName(this, "Wave shape");
    }

    /// <summary>Raised when the user changes the shape, with the new index.</summary>
    public event Action<int>? Changed;

    /// <summary>Gets or sets the colour of the chosen shape.</summary>
    public Color Accent { get; set; } = Color.FromRgb(0xFF, 0x4F, 0xB8);

    /// <summary>Gets or sets the shapes to choose from.</summary>
    public IReadOnlyList<WaveShape> Shapes
    {
        get => shapes;
        set
        {
            shapes = value ?? [];
            index = Math.Clamp(index, 0, Math.Max(0, shapes.Count - 1));
            InvalidateMeasure();
            InvalidateVisual();
        }
    }

    /// <summary>Gets or sets the chosen shape.</summary>
    public int Index
    {
        get => index;
        set
        {
            index = Math.Clamp(value, 0, Math.Max(0, shapes.Count - 1));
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

    /// <summary>The name of a shape, for a caption.</summary>
    /// <param name="shape">The shape.</param>
    /// <returns>Its name in lower case.</returns>
    public static string NameOf(WaveShape shape) => shape.ToString().ToLowerInvariant();

    /// <inheritdoc />
    protected override Size MeasureOverride(Size available) => Alt ? new Size(130, 74) : new Size(Math.Max(1, shapes.Count) * 45, 40);

    /// <inheritdoc />
    protected override void OnRender(DrawingContext dc)
    {
        if (shapes.Count == 0) return;
        if (Alt) DrawWindow(dc);
        else DrawKeys(dc);
        if (ShotFocus.Shows(this)) dc.DrawRectangle(null, new Pen(Brushes.White, 1) { DashStyle = DashStyles.Dot }, new Rect(0.5, 0.5, ActualWidth - 1, ActualHeight - 1));
    }

    /// <inheritdoc />
    protected override void OnMouseLeftButtonDown(MouseButtonEventArgs e)
    {
        base.OnMouseLeftButtonDown(e);
        Focus();
        if (shapes.Count == 0) return;
        Point p = e.GetPosition(this);
        if (Alt) Set(index + (p.X < ActualWidth / 2 ? -1 : 1));
        else Set((int)Math.Clamp(p.X / 45, 0, shapes.Count - 1));
        e.Handled = true;
    }

    /// <inheritdoc />
    protected override void OnMouseWheel(MouseWheelEventArgs e)
    {
        base.OnMouseWheel(e);
        Set(index + (e.Delta > 0 ? -1 : 1));
        e.Handled = true;
    }

    /// <inheritdoc />
    protected override void OnKeyDown(KeyEventArgs e)
    {
        base.OnKeyDown(e);
        int step = e.Key is Key.Right or Key.Down ? 1 : e.Key is Key.Left or Key.Up ? -1 : 0;
        if (step == 0) return;
        Set(index + step);
        e.Handled = true;
    }

    private void Set(int next)
    {
        next = Math.Clamp(next, 0, shapes.Count - 1);
        if (next == index) return;
        index = next;
        InvalidateVisual();
        Changed?.Invoke(index);
    }

    private void DrawKeys(DrawingContext dc)
    {
        Brush accent = ControlPaint.Solid(Accent);
        for (int i = 0; i < shapes.Count; i++)
        {
            Rect key = new((i * 45) + 3, 3, 39, 33);
            bool chosen = i == index;
            if (chosen) ControlPaint.Block(dc, key, 7);
            else dc.DrawRoundedRectangle(ControlPaint.Groove, ControlPaint.GroovePen, key, 7, 7);
            Rect drawing = new(key.X + 8, key.Y + 9, key.Width - 16, key.Height - 18);
            dc.DrawGeometry(null, ControlPaint.Line(chosen ? accent : ControlPaint.Muted, chosen ? 2.4 : 1.7), ControlPaint.Wave(shapes[i], drawing));
        }
    }

    private void DrawWindow(DrawingContext dc)
    {
        Brush accent = ControlPaint.Solid(Accent);
        Rect box = new(14, 4, ActualWidth - 28, 46);
        dc.DrawRoundedRectangle(ControlPaint.Groove, ControlPaint.GroovePen, box, 8, 8);
        dc.DrawLine(Midline, new Point(box.X + 4, box.Y + (box.Height / 2)), new Point(box.Right - 4, box.Y + (box.Height / 2)));
        dc.DrawGeometry(null, ControlPaint.Line(accent, 2.5), ControlPaint.Wave(shapes[index], new Rect(box.X + 12, box.Y + 9, box.Width - 24, box.Height - 18)));
        FormattedText name = ControlPaint.Label(NameOf(shapes[index]), 11, ControlPaint.Text, this);
        ControlPaint.Centered(dc, name, new Point(ActualWidth / 2, 62));
        double y = 62;
        dc.DrawGeometry(index > 0 ? accent : ControlPaint.Unlit, null, Arrow(new Point(ActualWidth / 2 - 30, y), -1));
        dc.DrawGeometry(index < shapes.Count - 1 ? accent : ControlPaint.Unlit, null, Arrow(new Point(ActualWidth / 2 + 30, y), 1));
    }

    private static Pen MakeMidline()
    {
        Pen pen = new(ControlPaint.Unlit, 1) { DashStyle = DashStyles.Dot };
        pen.Freeze();
        return pen;
    }

    private static StreamGeometry Arrow(Point tip, int direction)
    {
        StreamGeometry g = new();
        using (StreamGeometryContext ctx = g.Open())
        {
            ctx.BeginFigure(new Point(tip.X + (direction * 3), tip.Y), true, true);
            ctx.LineTo(new Point(tip.X - (direction * 3), tip.Y - 5), true, false);
            ctx.LineTo(new Point(tip.X - (direction * 3), tip.Y + 5), true, false);
        }

        g.Freeze();
        return g;
    }
}
