using System.Globalization;
using System.Windows;
using System.Windows.Media;

namespace Ample.Serendipity;

/// <summary>The operator diagram of an FM synth: modulators above, carriers (heard) at the bottom, an arrow for each modulation and a loop for feedback. Drawing only.</summary>
public sealed class FmDiagram : FrameworkElement
{
    private const double Box = 34;
    /// <summary>Gets or sets the accent colour.</summary>
    public Color Accent { get; set; } = Colors.DeepSkyBlue;

    /// <summary>Raised when two operators are clicked: the modulator, then the one it modulates.</summary>
    public event Action<int, int>? LinkRequested;

    /// <summary>Raised when an arrow is clicked, with the section path of its link (empty for an algorithm).</summary>
    public event Action<string>? LinkSelected;

    private int pending;
    private FmGraph graph = new([], [], [], 0, 0);

    /// <summary>Initializes a new instance of the <see cref="FmDiagram"/> class.</summary>
    public FmDiagram() => System.Windows.Automation.AutomationProperties.SetName(this, "Operator diagram");

    /// <summary>Sets the graph and draws again.</summary>
    /// <param name="newGraph">The graph.</param>
    public void SetGraph(FmGraph newGraph)
    {
        graph = newGraph;
        Height = Math.Max(60, ((graph.Any ? graph.Rows().Values.Max() + 1 : 1) * 50) + 16);
        InvalidateVisual();
    }

    /// <summary>The centre of each operator box: a row per level, the boxes of a row spread over the width.</summary>
    /// <param name="width">The width.</param>
    /// <returns>The centre by operator.</returns>
    public Dictionary<int, Point> Layout(double width)
    {
        IReadOnlyDictionary<int, int> rows = graph.Rows();
        int top = rows.Count == 0 ? 0 : rows.Values.Max();
        Dictionary<int, Point> at = [];
        foreach (IGrouping<int, int> row in rows.Keys.GroupBy(o => rows[o]))
        {
            List<int> ops = [.. row.Order()];
            for (int i = 0; i < ops.Count; i++) at[ops[i]] = new Point(width * (i + 1) / (ops.Count + 1), 8 + (Box / 2) + ((top - row.Key) * 50));
        }

        return at;
    }

    /// <inheritdoc />
    protected override void OnRender(DrawingContext dc)
    {
        Skin.DrawInset(dc, new Rect(0, 0, ActualWidth, ActualHeight));
        if (!graph.Any) return;
        Brush text = (Brush)(TryFindResource("Text") ?? Brushes.White);
        Brush accent = new SolidColorBrush(Accent);
        Pen glow = new(new SolidColorBrush(Color.FromArgb(0x50, Accent.R, Accent.G, Accent.B)), 6);
        Pen arrow = new(accent, 1.8);
        Dictionary<int, Point> at = Layout(ActualWidth);
        foreach ((int from, int to) in graph.Links)
        {
            if (from == to) continue;
            Point a = new(at[from].X, at[from].Y + (Box / 2)), b = new(at[to].X, at[to].Y - (Box / 2));
            dc.DrawLine(glow, a, b);
            dc.DrawLine(arrow, a, b);
            LinkLabel(dc, graph.Links.ToList().IndexOf((from, to)), a, b);
            Vector d = b - a;
            if (d.Length < 1) continue;
            d.Normalize();
            Vector n = new(-d.Y, d.X);
            dc.DrawGeometry(accent, null, new PathGeometry([new PathFigure(b, [new LineSegment(b - (d * 9) + (n * 5), true), new LineSegment(b - (d * 9) - (n * 5), true)], true)]));
        }

        double dpi = VisualTreeHelper.GetDpi(this).PixelsPerDip;
        CultureInfo inv = CultureInfo.InvariantCulture;
        foreach ((int op, Point c) in at)
        {
            bool carrier = graph.Carriers.Contains(op);
            Rect r = new(c.X - (Box / 2), c.Y - (Box / 2), Box, Box);
            Brush face = carrier
                ? new RadialGradientBrush(Color.FromRgb(0xFF, 0xFF, 0xFF), Accent) { GradientOrigin = new Point(0.35, 0.3), RadiusX = 0.9, RadiusY = 0.9 }
                : Skin.Vertical(Color.FromArgb(0xFF, 0x3A, 0x35, 0x58), Color.FromArgb(0xFF, 0x1E, 0x1A, 0x34));
            dc.DrawRoundedRectangle(new SolidColorBrush(Color.FromArgb(0x40, Accent.R, Accent.G, Accent.B)), null, new Rect(r.X - 3, r.Y - 3, r.Width + 6, r.Height + 6), 9, 9);
            dc.DrawRoundedRectangle(face, new Pen(accent, 1.5), r, 7, 7);
            FormattedText label = new(op.ToString(inv), inv, FlowDirection.LeftToRight, new Typeface("Segoe UI Semibold"), 15, carrier ? Brushes.Black : text, dpi);
            dc.DrawText(label, new Point(c.X - (label.Width / 2), c.Y - (label.Height / 2)));
            if (graph.Feedback == op || graph.Links.Contains((op, op)) || graph.FeedbackText.ContainsKey(op))
            {
                dc.DrawEllipse(null, new Pen(accent, 1.5), new Point(r.Right + 7, r.Top + 3), 7, 7);
                if (graph.FeedbackText.TryGetValue(op, out string? fb)) Small(dc, "fb " + fb, new Point(r.Right + 16, r.Top - 4));
            }

            if (op == pending) dc.DrawRoundedRectangle(null, new Pen(Brushes.White, 2), new Rect(r.X - 4, r.Y - 4, r.Width + 8, r.Height + 8), 9, 9);
        }
    }

    private void LinkLabel(DrawingContext dc, int link, Point a, Point b)
    {
        if (link < 0 || link >= graph.LinkIndex.Count || graph.LinkIndex[link].Length == 0) return;
        Small(dc, "i " + graph.LinkIndex[link], new Point(((a.X + b.X) / 2) + 6, ((a.Y + b.Y) / 2) - 8));
    }

    private void Small(DrawingContext dc, string text, Point at)
    {
        Brush muted = (Brush)(TryFindResource("Text") ?? Brushes.White);
        CultureInfo inv = CultureInfo.InvariantCulture;
        FormattedText t = new(text, inv, FlowDirection.LeftToRight, new Typeface("Consolas"), 11, muted, VisualTreeHelper.GetDpi(this).PixelsPerDip);
        dc.DrawText(t, at);
    }

    /// <inheritdoc />
    protected override void OnMouseLeftButtonDown(System.Windows.Input.MouseButtonEventArgs e)
    {
        base.OnMouseLeftButtonDown(e);
        if (!graph.Any) return;
        Point p = e.GetPosition(this);
        Dictionary<int, Point> at = Layout(ActualWidth);
        int op = FmHit.OperatorAt(at, p, Box);
        if (op > 0)
        {
            if (pending == 0 || pending == op) pending = pending == op ? 0 : op;
            else
            {
                int from = pending;
                pending = 0;
                LinkRequested?.Invoke(from, op);
            }

            InvalidateVisual();
            return;
        }

        pending = 0;
        int link = FmHit.LinkAt(graph, at, p, Box, 8);
        if (link >= 0 && link < graph.LinkPaths.Count) LinkSelected?.Invoke(graph.LinkPaths[link]);
        InvalidateVisual();
    }
}
