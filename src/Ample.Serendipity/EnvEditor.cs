using System.Globalization;
using System.Windows;
using System.Windows.Input;
using System.Windows.Media;

namespace Ample.Serendipity;

/// <summary>The envelope as a graph with handles: drag the end of the attack, the end of the decay (also sets the sustain) and the end of the release. Written on release.</summary>
public sealed class EnvEditor : FrameworkElement
{
    private const double Reach = 18;
    private (double A, double D, double S, double R) values = (5, 300, 80, 200);
    private int dragging = -1;
    private Point pressedOn;
    private Vector beside;   // from the middle of the handle to where it was grabbed
    private bool moved;
    private (double A, double D, double S, double R) pressed;   // the values before the press

    /// <summary>Initializes a new instance of the <see cref="EnvEditor"/> class.</summary>
    public EnvEditor()
    {
        Height = 120;
        System.Windows.Automation.AutomationProperties.SetName(this, "Envelope graph");
    }

    /// <summary>Raised on release with the new attack, decay, sustain and release.</summary>
    public event Action<(double A, double D, double S, double R)>? Commit;

    /// <summary>Raised while a handle is dragged, with the values it shows.</summary>
    public event Action<(double A, double D, double S, double R)>? Moving;

    /// <summary>Raised when a drag ends where it began: nothing is written.</summary>
    public event Action? Returned;

    /// <summary>Sets the values (not while dragging).</summary>
    /// <param name="attack">Attack in ms.</param>
    /// <param name="decay">Decay in ms.</param>
    /// <param name="sustain">Sustain in percent.</param>
    /// <param name="release">Release in ms.</param>
    public void SetValues(double attack, double decay, double sustain, double release)
    {
        if (dragging >= 0) return;
        values = (attack, decay, sustain, release);
        InvalidateVisual();
    }

    /// <summary>Gets or sets the accent colour.</summary>
    public Color Accent { get; set; } = Colors.DeepSkyBlue;

    /// <inheritdoc />
    protected override void OnRender(DrawingContext dc)
    {
        Brush text = (Brush)(TryFindResource("Text") ?? Brushes.White);
        Brush muted = (Brush)(TryFindResource("Muted") ?? Brushes.Gray);
        double top = 20, h = ActualHeight - top - 4;
        Skin.DrawInset(dc, new Rect(0, 0, ActualWidth, ActualHeight));
        Pen grid = new(new SolidColorBrush(Color.FromArgb(0x22, 255, 255, 255)), 1);
        for (int i = 1; i < 8; i++) dc.DrawLine(grid, new Point(ActualWidth * i / 8, top), new Point(ActualWidth * i / 8, top + h));
        for (int i = 0; i <= 2; i++) dc.DrawLine(grid, new Point(0, top + (h * i / 2)), new Point(ActualWidth, top + (h * i / 2)));
        (double X, double Y)[] p = EnvShape.Points(ActualWidth, h, values.A, values.D, values.S, values.R);
        Point P(int i) => new(p[i].X, top + p[i].Y);
        StreamGeometry line = new(), fill = new();
        using (StreamGeometryContext c = line.Open())
        {
            c.BeginFigure(new Point(0, top + h), false, false);
            for (int i = 0; i < 4; i++) c.LineTo(P(i), true, false);
        }

        using (StreamGeometryContext c = fill.Open())
        {
            c.BeginFigure(new Point(0, top + h), true, true);
            for (int i = 0; i < 4; i++) c.LineTo(P(i), true, false);
            c.LineTo(new Point(P(3).X, top + h), true, false);
        }

        Brush area = Skin.Vertical(Color.FromArgb(0x70, Accent.R, Accent.G, Accent.B), Color.FromArgb(0x00, Accent.R, Accent.G, Accent.B));
        dc.DrawGeometry(area, null, fill);
        dc.DrawGeometry(null, new Pen(new SolidColorBrush(Color.FromArgb(0x50, Accent.R, Accent.G, Accent.B)), 7) { LineJoin = PenLineJoin.Round }, line);
        dc.DrawGeometry(null, new Pen(new SolidColorBrush(Accent), 2) { LineJoin = PenLineJoin.Round }, line);
        Brush knobFace = new RadialGradientBrush(Colors.White, Accent) { GradientOrigin = new Point(0.35, 0.3) };
        foreach (int i in new[] { 0, 1, 3 }) dc.DrawEllipse(i == dragging ? new SolidColorBrush(Colors.White) : knobFace, new Pen(new SolidColorBrush(Accent), 1.5), P(i), 6.5, 6.5);
        string label = string.Create(CultureInfo.InvariantCulture, $"A {values.A:0.##} ms   D {values.D:0.##} ms   S {values.S:0.##} %   R {values.R:0.##} ms");
        FormattedText ft = new(label, CultureInfo.InvariantCulture, FlowDirection.LeftToRight, new Typeface("Consolas"), 12, text, VisualTreeHelper.GetDpi(this).PixelsPerDip);
        dc.DrawText(ft, new Point(8, 4));
        _ = muted;
    }

    /// <inheritdoc />
    protected override void OnMouseLeftButtonDown(MouseButtonEventArgs e)
    {
        base.OnMouseLeftButtonDown(e);
        Press(e.GetPosition(this));
        if (dragging >= 0) CaptureMouse();
    }

    /// <summary>A press takes the handle that is near it.</summary>
    /// <param name="pt">The place on the graph.</param>
    internal void Press(Point pt)
    {
        double top = 20, h = ActualHeight - top - 4;
        (double X, double Y)[] p = EnvShape.Points(ActualWidth, h, values.A, values.D, values.S, values.R);
        dragging = EnvShape.Hit(p, pt.X, pt.Y - top, Reach);
        if (dragging >= 0) beside = new Vector(pt.X - p[dragging].X, pt.Y - top - p[dragging].Y);
        pressed = values;
        pressedOn = pt;
        moved = false;
        InvalidateVisual();
    }

    /// <inheritdoc />
    protected override void OnMouseMove(MouseEventArgs e)
    {
        base.OnMouseMove(e);
        Drag(e.GetPosition(this));
    }

    /// <summary>The handle that is held goes along.</summary>
    /// <param name="pt">The place on the graph.</param>
    internal void Drag(Point pt)
    {
        if (dragging < 0 || (!moved && pt == pressedOn)) return;   // the capture of the mouse tells of a move that is none
        moved = true;
        double top = 20, h = ActualHeight - top - 4;
        // the handle keeps the distance it was grabbed at; back where it was pressed it has its values of before
        values = pt == pressedOn ? pressed : EnvShape.Drag(dragging, pt.X - beside.X, pt.Y - top - beside.Y, ActualWidth, h, values);
        InvalidateVisual();
        Moving?.Invoke(values);
    }

    /// <inheritdoc />
    protected override void OnMouseLeftButtonUp(MouseButtonEventArgs e)
    {
        base.OnMouseLeftButtonUp(e);
        LetGo();
    }

    /// <summary>The handle is let go.</summary>
    internal void LetGo()
    {
        if (dragging < 0) return;
        dragging = -1;
        ReleaseMouseCapture();
        Ended();
        InvalidateVisual();
    }

    // written only when a value is another one; a recording keeps a movement that came back
    private void Ended()
    {
        if (values != pressed || (moved && KnobTape.IsOpen)) Commit?.Invoke(values);
        else if (moved) Returned?.Invoke();
        moved = false;
    }

    /// <summary>Something else took the mouse (a menu, another window): the turn ends here, and what was turned is written.</summary>
    /// <inheritdoc />
    protected override void OnLostMouseCapture(MouseEventArgs e)
    {
        base.OnLostMouseCapture(e);
        if (dragging < 0) return;
        dragging = -1;
        Ended();
        InvalidateVisual();
    }
}
