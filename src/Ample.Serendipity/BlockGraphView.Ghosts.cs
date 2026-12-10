using System.Globalization;
using System.Windows;
using System.Windows.Media;

namespace Ample.Serendipity;

/// <summary>
/// R3 leftovers: the ghosts of Koda's draft on the board (the web's <c>koda-ghosts.js</c>): the blocks the draft would add, drawn dashed next to the block they read
/// from with a dashed line. They are not in the song and take no click; they go when the draft is decided.
/// </summary>
public sealed partial class BlockGraphView
{
    private static readonly Pen GhostEdge = GhostPen(1.6, [5, 3]);
    private static readonly Pen GhostLine = GhostPen(1.4, [4, 4]);
    private static readonly Brush GhostFill = FreezeBrush(Color.FromArgb(0x26, 0x19, 0xE3, 0xC8));
    private static readonly Brush GhostText = FreezeBrush(Color.FromRgb(0x9C, 0xF0, 0xE3));
    private static readonly Typeface GhostFace = new("Segoe UI");
    private IReadOnlyList<KodaGhost> ghosts = [];

    /// <summary>Gets or sets the blocks Koda's draft would add (empty: none). Setting it redraws the board.</summary>
    public IReadOnlyList<KodaGhost> Ghosts
    {
        get => ghosts;
        set
        {
            ghosts = value ?? [];
            InvalidateVisual();
        }
    }

    // in board coordinates, over the cards
    private void DrawGhosts(DrawingContext dc, double dpi)
    {
        if (ghosts.Count == 0) return;
        Dictionary<string, Rect> cards = new(StringComparer.Ordinal);
        foreach (GraphNode node in graph.Nodes) cards[node.Name] = new Rect(Where(node), new Size(BlockGraph.NodeWidth, node.Height));
        foreach (KodaGhostSpot spot in KodaDraft.Spots(ghosts, cards, BlockGraph.NodeWidth))
        {
            Rect card = new(spot.X, spot.Y, BlockGraph.NodeWidth, 56);
            if (spot.Anchor is { } anchor && cards.TryGetValue(anchor, out Rect from))
            {
                Point a = new(from.Right, from.Top + 28), b = new(card.Left, card.Top + 28);
                StreamGeometry curve = new();
                using (StreamGeometryContext g = curve.Open())
                {
                    g.BeginFigure(a, false, false);
                    g.BezierTo(new Point(a.X + 30, a.Y), new Point(b.X - 30, b.Y), b, true, false);
                }

                curve.Freeze();
                dc.DrawGeometry(null, GhostLine, curve);
            }

            dc.DrawRoundedRectangle(GhostFill, GhostEdge, card, 6, 6);
            GhostLabel(dc, "draft", 10, card.Left + 8, card.Top + 5, dpi);
            GhostLabel(dc, spot.Ghost.Name, 13, card.Left + 8, card.Top + 18, dpi);
            GhostLabel(dc, spot.Ghost.Type, 11, card.Left + 8, card.Top + 36, dpi);
        }
    }

    private static void GhostLabel(DrawingContext dc, string text, double size, double x, double y, double dpi)
    {
        FormattedText shaped = new(text, CultureInfo.InvariantCulture, FlowDirection.LeftToRight, GhostFace, size, GhostText, dpi)
        {
            MaxTextWidth = BlockGraph.NodeWidth - 16,
            MaxLineCount = 1,
            Trimming = TextTrimming.CharacterEllipsis,
        };
        dc.DrawText(shaped, new Point(x, y));
    }

    private static Pen GhostPen(double width, double[] dashes)
    {
        Pen pen = new(FreezeBrush(Color.FromRgb(0x19, 0xE3, 0xC8)), width) { DashStyle = new DashStyle(dashes, 0) };
        pen.Freeze();
        return pen;
    }

    private static SolidColorBrush FreezeBrush(Color c)
    {
        SolidColorBrush brush = new(c);
        brush.Freeze();
        return brush;
    }
}
