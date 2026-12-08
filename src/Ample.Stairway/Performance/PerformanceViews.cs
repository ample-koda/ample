using System.Globalization;
using System.Windows;
using System.Windows.Media;

namespace Ample.Stairway.Performance;

/// <summary>One bar of the ribbon: what a lane plays (solid) or what comes in (dashed), in bars from the left edge of the ribbon.</summary>
/// <param name="Lane">The lane index.</param>
/// <param name="From">Where it starts, in bars.</param>
/// <param name="To">Where it ends, in bars.</param>
/// <param name="Queued">Whether it is what comes in (dashed).</param>
public readonly record struct RibbonBar(int Lane, double From, double To, bool Queued);

/// <summary>The ribbon of the next bars per lane (PF4): a row per lane, the clip that plays as a solid bar, the clip that comes in as a dashed one, the bar numbers on top and the playhead.</summary>
public sealed class RibbonView : FrameworkElement
{
    /// <summary>The bars the ribbon shows (one behind the playhead, the others ahead).</summary>
    public const double Window = 8;

    /// <summary>How many bars lie behind the playhead.</summary>
    public const double Behind = 1;

    private static readonly Typeface Face = new("Segoe UI");
    private IReadOnlyList<(string Name, uint Color)> lanes = [];
    private IReadOnlyList<RibbonBar> bars = [];
    private int firstBar = 1;
    private double head = Behind;

    /// <summary>Shows the ribbon.</summary>
    /// <param name="laneRows">The lanes in order, with their colours.</param>
    /// <param name="barList">The bars.</param>
    /// <param name="firstBarNumber">The number of the bar at the left edge.</param>
    /// <param name="headBars">Where the playhead is, in bars from the left edge.</param>
    public void Show(IReadOnlyList<(string Name, uint Color)> laneRows, IReadOnlyList<RibbonBar> barList, int firstBarNumber, double headBars)
    {
        head = headBars;
        lanes = laneRows;
        bars = barList;
        firstBar = firstBarNumber;
        InvalidateVisual();
    }

    /// <summary>The bar number at the left edge for a heard position (1-based).</summary>
    /// <param name="nowBar">The heard position in bars (0 is the start of bar 1).</param>
    /// <returns>The number.</returns>
    public static int FirstBarNumber(double nowBar) => (int)(Math.Floor(nowBar) - Behind) + 1;

    /// <summary>The playhead in bars from the left edge.</summary>
    /// <param name="nowBar">The heard position in bars.</param>
    /// <returns>The place.</returns>
    public static double HeadOf(double nowBar) => nowBar - (Math.Floor(nowBar) - Behind);

    /// <summary>The ribbon bars of a lane for what plays and what is queued (pure, tested).</summary>
    /// <param name="lane">The lane index.</param>
    /// <param name="loops">Whether the lane loops (it plays to the end of the ribbon) or plays once.</param>
    /// <param name="nowBar">The heard position in bars (a fraction).</param>
    /// <param name="playingFrom">Where the clip that plays started, in bars, or null.</param>
    /// <param name="lapBars">The length of one lap in bars (0 when unknown: it plays to the end).</param>
    /// <param name="queuedAt">Where the queued clip comes in, in bars, or null.</param>
    /// <param name="queuedLapBars">The lap of the queued clip in bars (0 when unknown).</param>
    /// <returns>The bars, in bars from the left edge of the ribbon.</returns>
    public static IReadOnlyList<RibbonBar> BarsOf(int lane, bool loops, double nowBar, double? playingFrom, double lapBars, double? queuedAt, double queuedLapBars)
    {
        double left = Math.Floor(nowBar) - Behind, right = left + Window;
        List<RibbonBar> list = [];
        if (playingFrom is { } start)
        {
            double end = loops || lapBars <= 0 ? right : start + lapBars;
            if (queuedAt is { } q && q < end) end = q;   // what comes in takes the lane over
            double a = Math.Max(start, left), b = Math.Min(end, right);
            if (b > a) list.Add(new RibbonBar(lane, a - left, b - left, false));
        }

        if (queuedAt is { } at)
        {
            double end = loops || queuedLapBars <= 0 ? right : at + queuedLapBars;
            double a = Math.Max(at, left), b = Math.Min(end, right);
            if (b > a) list.Add(new RibbonBar(lane, a - left, b - left, true));
        }

        return list;
    }

    /// <inheritdoc />
    protected override void OnRender(DrawingContext dc)
    {
        double w = ActualWidth, h = ActualHeight;
        if (w < 40 || h < 20) return;
        double labelWidth = 56, plot = w - labelWidth - 6, top = 14;
        double rowHeight = 24;
        for (int b = 0; b <= (int)Window; b++)
        {
            double x = labelWidth + (b * plot / Window);
            dc.DrawLine(new Pen(PerformancePalette.Line, 1), new Point(x, top - 2), new Point(x, h));
            if (b < Window) dc.DrawText(new FormattedText((firstBar + b).ToString(CultureInfo.InvariantCulture), CultureInfo.InvariantCulture, FlowDirection.LeftToRight, Face, 9.5,
                PerformancePalette.Muted, 1.25), new Point(x + 2, -1));
        }

        for (int i = 0; i < lanes.Count; i++)
        {
            double y = top + (i * rowHeight);
            dc.DrawText(new FormattedText(lanes[i].Name.ToUpperInvariant(), CultureInfo.InvariantCulture, FlowDirection.LeftToRight, Face, 9.5, PerformancePalette.Muted,
                1.25) { MaxTextWidth = labelWidth - 4, MaxLineCount = 1 },
                new Point(0, y + (rowHeight / 2) - 7));
        }

        foreach (RibbonBar r in bars)
        {
            if (r.Lane < 0 || r.Lane >= lanes.Count) continue;
            uint c = lanes[r.Lane].Color;
            Color color = Color.FromRgb((byte)(c >> 16), (byte)(c >> 8), (byte)c);
            double y = top + (r.Lane * rowHeight), x0 = labelWidth + (r.From * plot / Window), x1 = labelWidth + (r.To * plot / Window);
            Rect box = new(x0, y, Math.Max(2, x1 - x0), 20);
            if (r.Queued) dc.DrawRoundedRectangle(new SolidColorBrush(Color.FromArgb(30, color.R, color.G, color.B)), new Pen(new SolidColorBrush(color),
                1.2) { DashStyle = DashStyles.Dash }, box, 2, 2);
            else dc.DrawRoundedRectangle(new SolidColorBrush(color), null, box, 2, 2);
        }

        double playhead = labelWidth + (Math.Clamp(head, 0, Window) * plot / Window);
        dc.DrawLine(new Pen(Brushes.White, 1.5), new Point(playhead, top - 2), new Point(playhead, h));
    }
}

/// <summary>The master meter of the Perform screen (PF3): two bars, left and right, of small segments: lime low, amber above, pink at the top; the segments under the level are lit.</summary>
public sealed class MasterMeterView : FrameworkElement
{
    /// <summary>The number of segments of a bar.</summary>
    public const int SegmentCount = 20;

    private double left;
    private double right;

    /// <summary>Shows the levels.</summary>
    /// <param name="leftFill">The left bar, 0 to 1.</param>
    /// <param name="rightFill">The right bar, 0 to 1.</param>
    public void Show(double leftFill, double rightFill)
    {
        double l = Math.Clamp(leftFill, 0, 1), r = Math.Clamp(rightFill, 0, 1);
        if (l == left && r == right) return;
        left = l;
        right = r;
        InvalidateVisual();
    }

    /// <inheritdoc />
    protected override void OnRender(DrawingContext dc)
    {
        double w = ActualWidth, h = ActualHeight;
        if (w < 10 || h < 10) return;
        double bar = (w - 8) / 2, gap = 2, seg = (h - ((SegmentCount - 1) * gap)) / SegmentCount;
        for (int side = 0; side < 2; side++)
        {
            double x = side * (bar + 8), level = side == 0 ? left : right;
            for (int i = 0; i < SegmentCount; i++)
            {
                double y = h - ((i + 1) * seg) - (i * gap);
                bool lit = (i + 1) / (double)SegmentCount <= level + 0.0001;
                Brush color = i >= SegmentCount * 0.85 ? PerformancePalette.Pink : i >= SegmentCount * 0.6 ? PerformancePalette.Amber : PerformancePalette.Lime;
                dc.DrawRoundedRectangle(lit ? color : PerformancePalette.Solid(0xFFFFFF, 26), null, new Rect(x, y, bar, seg), 1.5, 1.5);
            }
        }
    }
}

/// <summary>The beats of a bar as dots (PF3): the beat that sounds is lit, the downbeat in pink and the others in cyan.</summary>
public sealed class BeatDotsView : FrameworkElement
{
    private IReadOnlyList<bool> dots = [];

    /// <summary>Shows the dots.</summary>
    /// <param name="lit">One flag per beat of the bar.</param>
    public void Show(IReadOnlyList<bool> lit)
    {
        if (lit.SequenceEqual(dots)) return;
        dots = lit;
        InvalidateVisual();
    }

    /// <inheritdoc />
    protected override void OnRender(DrawingContext dc)
    {
        for (int i = 0; i < dots.Count; i++)
        {
            Brush on = i == 0 ? PerformancePalette.Pink : PerformancePalette.Cyan;
            if (dots[i]) dc.DrawEllipse(i == 0 ? PerformancePalette.Solid(0xFF4FB8, 70) : PerformancePalette.Solid(0x2DE2FF, 70), null, new Point(11 + (i * 34), 12), 14, 14);   // the glow
            dc.DrawEllipse(dots[i] ? on : PerformancePalette.Line, null, new Point(11 + (i * 34), 12), 11, 11);
        }
    }

    /// <inheritdoc />
    protected override Size MeasureOverride(Size availableSize) => new(Math.Max(1, dots.Count) * 34, 26);
}
