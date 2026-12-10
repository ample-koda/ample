using System.Windows;
using System.Windows.Media;
using System.Windows.Threading;

namespace Ample.Serendipity;

/// <summary>
/// S2: the rope from a llama to its block (the web's lasso, so it is clear which block a llama belongs to) and the place of a llama, kept between sessions.
/// </summary>
public sealed partial class LlamaLayer
{
    private readonly Dictionary<string, Rect?> roped = new(StringComparer.Ordinal);
    private DispatcherTimer? ropeWatch;
    private Func<string, Rect?>? blockBox;

    /// <summary>Gets or sets where the card of a block is, in the coordinates of this layer; null: no rope.</summary>
    public Func<string, Rect?>? BlockBox
    {
        get => blockBox;
        set
        {
            blockBox = value;
            if (ropeWatch is not null || value is null) return;
            // the board can be scrolled or zoomed under the llamas: look a few times a second, only while one is out
            ropeWatch = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(100) };
            ropeWatch.Tick += (_, _) =>
            {
                if (!IsVisible || avatars.Count == 0) return;
                bool moved = false;
                foreach (string block in avatars.Keys)
                {
                    Rect? now = blockBox?.Invoke(block);
                    if (!roped.TryGetValue(block, out Rect? was) || was != now) moved = true;
                    roped[block] = now;
                }

                if (moved) InvalidateVisual();
            };
            Loaded += (_, _) => ropeWatch.Start();
            Unloaded += (_, _) => ropeWatch.Stop();
            if (IsLoaded) ropeWatch.Start();
        }
    }

    /// <summary>Gets or sets what keeps the chosen pose.</summary>
    public Action<bool>? KeepPose { get; set; }

    /// <summary>Gets or sets where a llama was last time, or null.</summary>
    public Func<string, Point?>? SavedPlace { get; set; }

    /// <summary>Gets or sets what keeps the place a llama was dragged to.</summary>
    public Action<string, Point>? KeepPlace { get; set; }

    /// <summary>Where the rope runs: from the upper body of the llama to the nearest point of the block's border (the middle of its top when the llama is over it).</summary>
    /// <param name="llama">The box of the llama.</param>
    /// <param name="block">The box of the card.</param>
    /// <returns>The two ends and how far the rope sags.</returns>
    public static (Point From, Point To, double Sag) Rope(Rect llama, Rect block)
    {
        Point from = new(llama.X + (llama.Width / 2), llama.Y + (llama.Height * 0.3));
        Point to = block.Contains(from)
            ? new Point(block.X + (block.Width / 2), block.Y)
            : new Point(Math.Clamp(from.X, block.Left, block.Right), Math.Clamp(from.Y, block.Top, block.Bottom));
        return (from, to, Math.Min(70, 18 + ((to - from).Length * 0.18)));
    }

    private void DrawRope(DrawingContext dc, string block, Rect llama, bool singing)
    {
        if (blockBox?.Invoke(block) is not { } card || card.Width < 4) return;
        (Point a, Point b, double sag) = Rope(llama, card);
        StreamGeometry line = new();
        using (StreamGeometryContext path = line.Open())
        {
            path.BeginFigure(a, false, false);
            path.BezierTo(
                new Point(a.X + ((b.X - a.X) * 0.3), a.Y + ((b.Y - a.Y) * 0.1) + sag), new Point(a.X + ((b.X - a.X) * 0.7), a.Y + ((b.Y - a.Y) * 0.9) + sag), b, true, true);
        }

        line.Freeze();
        Pen glow = new(RopeGlow, singing ? 11 : 7);
        Pen rope = new(RopeLine, singing ? 3.4 : 2.4) { DashStyle = new DashStyle([3, 2.4], 0) };
        dc.DrawGeometry(null, glow, line);
        dc.DrawGeometry(null, rope, line);
        dc.DrawEllipse(null, new Pen(RopeLine, 2.4), b, 9, 6);   // the loop of the lasso on the block
    }

    private static readonly SolidColorBrush RopeLine = Frozen(Color.FromRgb(0x5B, 0xCE, 0xFA));
    private static readonly SolidColorBrush RopeGlow = Frozen(Color.FromArgb(0x38, 0xF5, 0xA9, 0xB8));

    private static SolidColorBrush Frozen(Color colour)
    {
        SolidColorBrush brush = new(colour);
        brush.Freeze();
        return brush;
    }
}
