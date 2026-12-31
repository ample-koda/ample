using System.Windows;
using System.Windows.Input;
using System.Windows.Media;

namespace Ample.Serendipity;

/// <summary>The drawn wave of an operator: one cycle as points. Drag a point up or down, click to add one, right-click a point to remove it; the option is written on release.</summary>
public sealed class WaveEditor : FrameworkElement
{
    private const double Radius = 14;
    private IReadOnlyList<double> values = [];
    private int dragging = -1;
    private string pressed = string.Empty;
    private double beside;   // the value under the pointer minus the point's, at the grab

    /// <summary>Initializes a new instance of the <see cref="WaveEditor"/> class.</summary>
    public WaveEditor()
    {
        Height = 120;
        MinWidth = 260;
        Cursor = Cursors.Hand;
        System.Windows.Automation.AutomationProperties.SetName(this, "Drawn wave");
    }

    /// <summary>Raised on release with the text of the points option.</summary>
    public event Action<string>? Commit;

    /// <summary>Sets the values (not while a point is dragged).</summary>
    /// <param name="newValues">The values.</param>
    public void SetValues(IReadOnlyList<double> newValues)
    {
        if (dragging >= 0) return;
        values = newValues;
        InvalidateVisual();
    }

    /// <summary>Gets or sets the accent colour.</summary>
    public Color Accent { get; set; } = Colors.DeepSkyBlue;

    /// <inheritdoc />
    protected override void OnRender(DrawingContext dc)
    {
        Skin.DrawInset(dc, new Rect(0, 0, ActualWidth, ActualHeight));
        Pen grid = new(new SolidColorBrush(Color.FromArgb(0x22, 255, 255, 255)), 1);
        for (int i = 1; i < 8; i++) dc.DrawLine(grid, new Point(ActualWidth * i / 8, 0), new Point(ActualWidth * i / 8, ActualHeight));
        for (int i = 1; i < 4; i++) dc.DrawLine(i == 2 ? new Pen(new SolidColorBrush(Color.FromArgb(0x50, 255, 255, 255)),
            1) : grid, new Point(0, ActualHeight * i / 4), new Point(ActualWidth, ActualHeight * i / 4));
        if (values.Count < 2) return;
        Point P(int i) => new(WavePoints.X(i, values.Count, ActualWidth), WavePoints.Y(values[i], ActualHeight));
        StreamGeometry line = new(), fill = new();
        using (StreamGeometryContext c = line.Open())
        {
            c.BeginFigure(P(0), false, false);
            for (int i = 1; i < values.Count; i++) c.LineTo(P(i), true, false);
        }

        using (StreamGeometryContext c = fill.Open())
        {
            c.BeginFigure(new Point(0, ActualHeight / 2), true, true);
            for (int i = 0; i < values.Count; i++) c.LineTo(P(i), true, false);
            c.LineTo(new Point(ActualWidth, ActualHeight / 2), true, false);
        }

        dc.DrawGeometry(Skin.Vertical(Color.FromArgb(0x50, Accent.R, Accent.G, Accent.B), Color.FromArgb(0x10, Accent.R, Accent.G, Accent.B)), null, fill);
        dc.DrawGeometry(null, new Pen(new SolidColorBrush(Color.FromArgb(0x50, Accent.R, Accent.G, Accent.B)), 7) { LineJoin = PenLineJoin.Round }, line);
        dc.DrawGeometry(null, new Pen(new SolidColorBrush(Accent), 2) { LineJoin = PenLineJoin.Round }, line);
        if (values.Count > 64) return;
        Brush face = new RadialGradientBrush(Colors.White, Accent) { GradientOrigin = new Point(0.35, 0.3) };
        for (int i = 0; i < values.Count; i++) dc.DrawEllipse(i == dragging ? new SolidColorBrush(Colors.White) : face, new Pen(new SolidColorBrush(Accent), 1.5), P(i), 6, 6);
    }

    /// <inheritdoc />
    protected override void OnMouseLeftButtonDown(MouseButtonEventArgs e)
    {
        base.OnMouseLeftButtonDown(e);
        if (Press(e.GetPosition(this))) CaptureMouse();
        InvalidateVisual();
    }

    /// <summary>A press takes the point that is near, or makes one.</summary>
    /// <param name="p">The place.</param>
    /// <returns>True when a point is held.</returns>
    internal bool Press(Point p)
    {
        dragging = WavePoints.Hit(values, p.X, p.Y, ActualWidth, ActualHeight, Radius);
        if (dragging < 0)
        {
            values = WavePoints.Insert(values, p.X / Math.Max(1, ActualWidth), WavePoints.ValueAt(p.Y, ActualHeight));
            Commit?.Invoke(WavePoints.Format(values));
            return false;
        }

        pressed = WavePoints.Format(values);
        beside = WavePoints.ValueAt(p.Y, ActualHeight) - values[dragging];
        return true;
    }

    /// <inheritdoc />
    protected override void OnMouseMove(MouseEventArgs e)
    {
        base.OnMouseMove(e);
        Drag(e.GetPosition(this));
    }

    /// <summary>The point that is held follows the pointer, at the distance it was grabbed at.</summary>
    /// <param name="p">The place.</param>
    internal void Drag(Point p)
    {
        if (dragging < 0) return;
        values = WavePoints.Move(values, dragging, WavePoints.ValueAt(p.Y, ActualHeight) - beside);
        InvalidateVisual();
    }

    /// <inheritdoc />
    protected override void OnMouseLeftButtonUp(MouseButtonEventArgs e)
    {
        base.OnMouseLeftButtonUp(e);
        LetGo();
    }

    /// <summary>The point is let go.</summary>
    internal void LetGo()
    {
        if (dragging < 0) return;
        dragging = -1;
        ReleaseMouseCapture();
        if (WavePoints.Format(values) != pressed) Commit?.Invoke(WavePoints.Format(values));
        InvalidateVisual();
    }

    /// <inheritdoc />
    protected override void OnMouseRightButtonUp(MouseButtonEventArgs e)
    {
        base.OnMouseRightButtonUp(e);
        Point p = e.GetPosition(this);
        int hit = WavePoints.Hit(values, p.X, p.Y, ActualWidth, ActualHeight, Radius);
        if (hit < 0 || values.Count <= 2) return;
        values = WavePoints.Remove(values, hit);
        Commit?.Invoke(WavePoints.Format(values));
        InvalidateVisual();
    }
}
