using System.Windows;
using System.Windows.Input;
using System.Windows.Media;

namespace Ample.Serendipity;

/// <summary>
/// The group cards of the board, drawn like the web's group node (web/app/canvas.js, .node.grp): a card with a thicker edge in the group colour of the palette, the title,
/// the arrow that shows or hides the contents, the number of blocks and lines, the ports of the lines that cross its edge and, when expanded, a small picture of its
/// inside. Inside an open group the inputs card and the outputs card are drawn dashed. The blocks of a group are never drawn at the song level.
/// </summary>
public sealed partial class BlockGraphView
{
    private static readonly Brush GroupFill = Frozen(new SolidColorBrush(StudioTheme.Rgb(0x1D, 0x27, 0x33)));   // --panel of the web
    private static readonly Pen GroupEdge = Frozen(new Pen(new SolidColorBrush(StudioTheme.Rgb(0xF0, 0xC8, 0x69)), 2));   // --warn, the group colour of the web's minimap
    private static readonly Pen ProxyEdge = Frozen(new Pen(new SolidColorBrush(StudioTheme.Rgb(0x9A, 0xA3, 0xAD)), 1.2) { DashStyle = DashStyles.Dash });   // --dim
    private static readonly Brush GroupArrow = Frozen(new SolidColorBrush(StudioTheme.Rgb(0x5F, 0xB3, 0xFF)));   // --acc
    private static readonly Brush PreviewBack = Frozen(new SolidColorBrush(StudioTheme.Rgb(0x15, 0x1A, 0x20)));   // --bg
    private static readonly Pen PreviewEdge = Frozen(new Pen(new SolidColorBrush(StudioTheme.Rgb(0x36, 0x40, 0x4A)), 1));   // --line
    private static readonly Brush PreviewCard = Frozen(new SolidColorBrush(StudioTheme.Rgb(0x26, 0x2D, 0x35)));   // --panel2
    private static readonly Pen PreviewLine = Frozen(new Pen(new SolidColorBrush(StudioTheme.Rgb(0x6B, 0x75, 0x80)), 0.8));
    private readonly Dictionary<GraphNode, DrawingGroup> previews = new(ReferenceEqualityComparer.Instance);

    private (string Text, Point At)? hoverLinkTip;
    private Pen? hitPen;   // the wide pen of the link hit test, made again only when the zoom changes
    private double hitPenZoom;

    // whether a collapsed point carries a link: its links name the point and the inner port ("group:all-in|q.notes")
    private static bool UsesPoint(HashSet<string> used, string card, string point)
    {
        string start = card + "\n" + point + "|";
        foreach (string u in used)
        {
            if (u.StartsWith(start, StringComparison.Ordinal)) return true;
        }

        return false;
    }

    /// <summary>Gets how many link curves the hit test has looked at (a measurement and a test: a mouse move over the board must not test every link).</summary>
    internal int LinkCurveTests { get; private set; }
    private readonly Dictionary<(string, int), string> fittedBlocks = [];

    /// <summary>Raised when the ports button of a group card is clicked: the group, and whether its ports are to collapse.</summary>
    public event Action<string, bool>? GroupPortsRequested;

    /// <summary>Whether a new link may start or end at a port of a block or card (never at the collapsed points of a group card).</summary>
    /// <param name="node">The block or card.</param>
    /// <returns>True when it may.</returns>
    internal static bool TakesNewLinks(GraphNode node) => node is not null && !node.PortsCollapsed;

    private bool TakesNewLinks(string block) => !derived.ByName.TryGetValue(block, out GraphNode? node) || TakesNewLinks(node);

    // the button left of the open button of a group card: collapse the ports to two points, or show them all
    private static Rect PortsRect(Point p) { Rect open = SourceRect(p); return new Rect(open.X - 36, open.Y, 32, open.Height); }

    // the text of a port: the port name, and the block it belongs to small and dimmed toward the inside of the card (cut in its middle when there is no room)
    private void DrawPortLabel(DrawingContext dc, string name, string block, double edge, double y, bool input, double dpi, bool overWave = false)
    {
        const double Room = 88;
        FormattedText main = Text(name, overWave ? WavePortStyle : PortStyle, Room, dpi);
        double nameWidth = main.WidthIncludingTrailingWhitespace;
        FormattedText sep = Text(PortLabels.Separator, PortBlockStyle, 20, dpi);
        double rest = Room - nameWidth - sep.WidthIncludingTrailingWhitespace;
        if (block.Length == 0 || rest < 14)
        {
            DrawText(dc, main, new Point(input ? edge : edge - nameWidth, y));
            return;
        }

        if (!fittedBlocks.TryGetValue((block, (int)rest), out string? fitted))
        {
            if (fittedBlocks.Count > 2000) fittedBlocks.Clear();
            fitted = PortLabels.MiddleEllipsis(block, rest, t => Text(t, PortBlockStyle, 1000, dpi).WidthIncludingTrailingWhitespace);
            fittedBlocks[(block, (int)rest)] = fitted;
        }

        FormattedText dim = Text(fitted, PortBlockStyle, 1000, dpi);
        double low = main.Baseline - dim.Baseline;   // the smaller text sits on the same baseline
        if (input)
        {
            DrawText(dc, main, new Point(edge, y));
            DrawText(dc, sep, new Point(edge + nameWidth, y + low));
            DrawText(dc, dim, new Point(edge + nameWidth + sep.WidthIncludingTrailingWhitespace, y + low));
            return;
        }

        double start = edge - nameWidth - sep.WidthIncludingTrailingWhitespace - dim.WidthIncludingTrailingWhitespace;
        DrawText(dc, dim, new Point(start, y + low));
        DrawText(dc, sep, new Point(start + dim.WidthIncludingTrailingWhitespace, y + low));
        DrawText(dc, main, new Point(edge - nameWidth, y));
    }

    /// <summary>Raised when the arrow of a group card is clicked: the group, and whether its contents are to show.</summary>
    public event Action<string, bool>? GroupExpandRequested;

    /// <summary>Gets or sets what handles a key on the board for the groups first (open, back up, ungroup); true when it did.</summary>
    public Func<Key, ModifierKeys, bool>? GroupKeys { get; set; }

    // whether a link runs between two cards of groups: AMPLE Metal draws all of those between the same two as one cable
    private static bool IsCable(GraphLink link, Dictionary<string, GraphNode> byName) =>
        byName.TryGetValue(link.From, out GraphNode? from) && byName.TryGetValue(link.To, out GraphNode? to) && from.Type == BlockGraph.GroupCardType && to.Type == BlockGraph.GroupCardType;

    // the card that the way is shown of: the chosen one, or the closed group that holds the chosen block
    private string? ChosenCard(Dictionary<string, GraphNode> byName) =>
        selected.Count == 1 && SelectedBlock is { } one && byName.ContainsKey(one) ? one : selected.Count <= 1 && holder is { } group && byName.ContainsKey(group) ? group : null;

    private readonly Dictionary<(Point Start, Point End, int Cards), (StreamGeometry Curve, Point Last)> cableCurves = [];

    // The way of a cable: through the room between two cards of each column it passes, never behind a card. The last point is where it leaves the last column.
    private (StreamGeometry Curve, Point Last) CableCurve(Point start, Point end)
    {
        List<Rect> cards = [.. graph.Nodes.Where(n => n.Type == BlockGraph.GroupCardType).Select(n => new Rect(Where(n), new Size(BlockGraph.NodeWidth, n.Height)))
            .Where(r => r.Left > start.X + 8 && r.Right < end.X - 8).OrderBy(r => r.Left).ThenBy(r => r.Top)];
        if (cards.Count == 0) return (Curve(start, end), start);
        HashCode hash = default;
        foreach (Rect r in cards) hash.Add(r);
        (Point, Point, int) key = (start, end, hash.ToHashCode());
        if (cableCurves.TryGetValue(key, out (StreamGeometry Curve, Point Last) known)) return known;
        if (cableCurves.Count > 512) cableCurves.Clear();
        List<(Point In, Point Out)> gates = [];
        double y = start.Y;
        foreach (IGrouping<double, Rect> column in cards.GroupBy(r => Math.Round(r.Left / 40)))
        {
            Rect[] down = [.. column];
            List<double> gaps = [down[0].Top - 12, down[^1].Bottom + 12];
            for (int i = 1; i < down.Length; i++) if (down[i].Top - down[i - 1].Bottom >= 10) gaps.Add((down[i].Top + down[i - 1].Bottom) / 2);
            double gap = gaps.MinBy(g => Math.Abs(g - y));
            gap += Math.Sign(start.Y - gap) * 3;   // two cables in one gap lie beside each other
            gates.Add((new Point(down.Min(r => r.Left) - 6, gap), new Point(down.Max(r => r.Right) + 6, gap)));
            y = gap;
        }

        StreamGeometry curve = new();
        Point at = start;
        using (StreamGeometryContext g = curve.Open())
        {
            g.BeginFigure(start, false, false);
            foreach ((Point into, Point outof) in gates)
            {
                double bend = Math.Max(8, (into.X - at.X) * 0.6);
                g.BezierTo(new Point(at.X + bend, at.Y), new Point(into.X - bend, into.Y), into, true, true);
                g.LineTo(outof, true, true);
                at = outof;
            }

            double last = Math.Max(20, (end.X - at.X) / 2);
            g.BezierTo(new Point(at.X + last, at.Y), new Point(end.X - last, end.Y), end, true, true);
        }

        curve.Freeze();
        return cableCurves[key] = (curve, at);
    }

    // the pictures on the keys of a group card, drawn: one box with a line (its ports) and one arrow to two corners (what is inside)
    private static void DrawPortsSign(DrawingContext dc, Rect key, bool collapsed)
    {
        Pen pen = StudioMaterials.Line(StudioMaterials.LightInk, 1.3);
        double x = key.X + (key.Width / 2), y = key.Y + (key.Height / 2);
        dc.DrawRectangle(null, pen, new Rect(x - 5, y - 5, 10, 10));
        dc.DrawLine(pen, new Point(x - 2.5, y), new Point(x + 2.5, y));
        if (collapsed) dc.DrawLine(pen, new Point(x, y - 2.5), new Point(x, y + 2.5));
    }

    private static void DrawOpenSign(DrawingContext dc, Rect key)
    {
        Pen pen = StudioMaterials.Line(StudioMaterials.LightInk, 1.3);
        double x = key.X + (key.Width / 2), y = key.Y + (key.Height / 2);
        foreach ((double ax, double ay, double bx, double by) in new[] { (-4.5, 4.5, 4.5, -4.5), (0.5, -4.5, 4.5, -4.5), (4.5, -4.5, 4.5, -0.5), (-4.5, 0.5, -4.5, 4.5), (-4.5, 4.5, -0.5, 4.5) })
            dc.DrawLine(pen, new Point(x + ax, y + ay), new Point(x + bx, y + by));
    }

    private static readonly Geometry HeadRight = StaticFrozen.Of(Geometry.Parse("M-2.5,-4.5 L3,0 L-2.5,4.5 Z")), HeadDown = StaticFrozen.Of(Geometry.Parse("M-4.5,-2.5 L0,3 L4.5,-2.5 Z"));

    private void DrawCables(DrawingContext dc, Dictionary<string, GraphNode> byName, Rect visible, HashSet<string>? way, double dpi)
    {
        foreach (IGrouping<(string From, string To), GraphLink> bundle in graph.Links.Where(l => IsCable(l, byName)).GroupBy(l => (l.From, l.To)))
        {
            List<(Point Start, Point End)> ends = [.. bundle.Select(l => LinkEnds(l, byName)).OfType<(Point Start, Point End)>()];
            if (ends.Count == 0) continue;
            Point start = new(ends[0].Start.X, ends.Average(e => e.Start.Y)), end = new(ends[0].End.X, ends.Average(e => e.End.Y));
            Rect around = new(start, end);
            around.Inflate(Math.Max(40, Math.Abs(end.X - start.X) / 2), 200);
            if (!around.IntersectsWith(visible)) continue;
            Color colour = HeadColour(byName[bundle.Key.From]) ?? StudioMaterials.Pink;
            double thick = Math.Min(StudioSizes.CableMost, StudioSizes.Cable + (StudioSizes.CableMore * (ends.Count - 1)));
            bool aside = way is not null && !(way.Contains(bundle.Key.From) && way.Contains(bundle.Key.To));
            (StreamGeometry curve, Point last) = CableCurve(start, end);
            thick = Math.Max(thick, 3 / zoom);   // far out a cable stays a cable
            if (aside) dc.PushOpacity(StudioSizes.OffTheWay);
            dc.DrawGeometry(null, StudioMaterials.Line(StudioMaterials.DarkInk, thick + 3, round: true), curve);
            dc.DrawGeometry(null, StudioMaterials.Line(colour, thick, round: true), curve);
            if (ends.Count > 1 && zoom >= 0.3)
            {
                FormattedText count = Text(ends.Count.ToString(System.Globalization.CultureInfo.InvariantCulture), InkTitleStyle, 60, dpi);
                double w = Math.Max(24, count.WidthIncludingTrailingWhitespace + 12), h = count.Height + 4;
                Rect plate = new(((last.X + end.X) / 2) - (w / 2), ((last.Y + end.Y) / 2) - (h / 2), w, h);
                dc.DrawRoundedRectangle(StudioMaterials.LitKey(colour), StudioMaterials.Edge, plate, h / 2, h / 2);
                DrawText(dc, count, new Point(plate.X + ((w - count.WidthIncludingTrailingWhitespace) / 2), plate.Y + 2));
            }

            if (aside) dc.Pop();
        }
    }

    private void DrawGroupCard(DrawingContext dc, GraphNode node, HashSet<string> usedIn, HashSet<string> usedOut, string? draftType, double dpi)
    {
        Point p = Where(node);
        double w = BlockGraph.NodeWidth;
        Rect box = new(p.X, p.Y, w, node.Height);
        bool isSelected = selected.Contains(node.Name);
        bool card = node.Type == BlockGraph.GroupCardType;
        if (card) dc.DrawRoundedRectangle(ShadowNear, null, new Rect(p.X + 1, p.Y + 2, w, node.Height), Corner, Corner);
        if (isSelected) dc.DrawRoundedRectangle(null, SelectedHalo, box, Corner + 1, Corner + 1);
        BlockBadge? problems = card ? graph.Badges.GetValueOrDefault(node.Name) : null;   // the badges of its blocks added up (BlockBadges.ForGroup)
        Pen edge = isSelected ? SelectedPen : !card ? ProxyEdge : problems?.Errors > 0 ? FailedPen : GroupEdge;
        bool metal = StudioMaterials.On && card;
        Color? colour = metal ? HeadColour(node) : null;
        if (metal)
        {
            StudioMaterials.Plate(dc, box, StudioMaterials.StripFace(colour), grain: zoom >= 0.7);
            StudioMaterials.Head(dc, new Rect(p.X, p.Y, w, BlockGraph.HeadHeight), colour);
            if (colour is { } own && ReferenceEquals(edge, GroupEdge)) edge = StudioMaterials.Line(own, 2);
        }

        dc.DrawRoundedRectangle(card && !metal ? GroupFill : null, edge, box, metal ? 1 : Corner, metal ? 1 : Corner);
        if (card) dc.DrawRectangle(HeadLine, null, new Rect(p.X + 2, p.Y + BlockGraph.HeadHeight - 1, w - 4, 1));
        if (card) DrawWaveOnCard(dc, node, p, colour is not null);
        DrawPorts(dc, node, p, usedIn, usedOut, draftType, dpi);
        if (problems is not null) DrawBadge(dc, node, problems, dpi);
        if (zoom < 0.3) return;   // far out a card is a shape without text
        if (card)
        {
            CardBuildState? state = GroupState(node);
            dc.DrawEllipse(LedOf(state), metal ? StudioMaterials.Edge : null, new Point(p.X + 14, p.Y + (BlockGraph.HeadHeight / 2)), 3.5, 3.5);
            FormattedText arrow = Text(node.Expanded ? "▾" : "▸", colour is null ? ButtonStyle : InkButtonStyle, 20, dpi);
            Rect toggle = PowerRect(p);
            if (hoverButton2 == (node.Name, "contents")) dc.DrawRoundedRectangle(metal ? null : ButtonHover, metal ? StudioMaterials.Line(StudioMaterials.DarkInk, 1) : null, toggle, 4, 4);
            if (metal)
            {
                dc.PushTransform(new TranslateTransform(toggle.X + (toggle.Width / 2), toggle.Y + (toggle.Height / 2)));
                dc.DrawGeometry(colour is null ? StudioMaterials.LightInkBrush : StudioMaterials.DarkInkBrush, null, node.Expanded ? HeadDown : HeadRight);
                dc.Pop();
            }
            else DrawText(dc, arrow, new Point(toggle.X + ((toggle.Width - arrow.WidthIncludingTrailingWhitespace) / 2), toggle.Y + ((toggle.Height - arrow.Height) / 2)));
        }

        double room = w - (metal ? 84 : 60) - (problems is not null ? (BadgeRadius * 2) + 6 : 0);
        FormattedText title = Text(node.Title.Length > 0 ? node.Title : node.Name, !card ? TypeStyle : !metal ? TitleStyle : colour is null ? MetalTitleStyle : InkTitleStyle, room, dpi);
        DrawText(dc, title, new Point(metal ? p.X + 24 : p.X + ((w - title.WidthIncludingTrailingWhitespace) / 2), p.Y + ((BlockGraph.HeadHeight - title.Height) / 2)));
        if (metal && problems is null)
        {
            FormattedText many = Text(node.GroupMembers.Count.ToString(System.Globalization.CultureInfo.InvariantCulture), colour is null ? MetalTitleStyle : InkTitleStyle, 30, dpi);
            DrawText(dc, many, new Point(PowerRect(p).X - many.WidthIncludingTrailingWhitespace - 4, p.Y + ((BlockGraph.HeadHeight - many.Height) / 2)));
        }

        if (!card) return;
        double ty = p.Y + BlockGraph.HeadHeight + (BlockGraph.ToolbarHeight / 2);
        int members = node.GroupMembers.Count;
        (int ins, int outs) = PortCounts(node);
        FormattedText count = Text($"{members} block{(members == 1 ? string.Empty : "s")} · {ins} in, {outs} out", TypeStyle, w - 96, dpi);
        DrawText(dc, count, new Point(p.X + 10, ty - (count.Height / 2)));
        Rect ports = PortsRect(p);
        DrawCardButton(dc, ports, hoverButton2 == (node.Name, "ports"), 4);
        FormattedText portsGlyph = Text(node.PortsCollapsed ? "⊞" : "⊟", ButtonStyle, 30, dpi);
        if (metal) DrawPortsSign(dc, ports, node.PortsCollapsed);
        else DrawText(dc, portsGlyph, new Point(ports.X + ((ports.Width - portsGlyph.WidthIncludingTrailingWhitespace) / 2), ports.Y + ((ports.Height - portsGlyph.Height) / 2)));
        Rect open = SourceRect(p);
        DrawCardButton(dc, open, hoverButton2 == (node.Name, "open"), 4);
        FormattedText glyph = Text("⤢", ButtonStyle, 40, dpi);
        if (metal) DrawOpenSign(dc, open);
        else DrawText(dc, glyph, new Point(open.X + ((open.Width - glyph.WidthIncludingTrailingWhitespace) / 2), open.Y + ((open.Height - glyph.Height) / 2)));
        if (node.Expanded && node.PreviewBoxes.Count > 0)
        {
            Rect area = new(p.X + 8, box.Bottom - BlockGroups.PreviewHeight + 2, w - 16, BlockGroups.PreviewHeight - 10);
            dc.PushTransform(new TranslateTransform(area.X, area.Y));
            dc.DrawDrawing(Preview(node, area.Size));
            dc.Pop();
        }
    }

    // the number of ports of a card on each side (a collapsed card says it in the text of its points: "47 in")
    private static (int Ins, int Outs) PortCounts(GraphNode node)
    {
        if (!node.PortsCollapsed) return (node.Inputs.Count, node.Outputs.Count);
        static int Lead(IReadOnlyList<string> labels) => labels.Count > 0 && int.TryParse(labels[0].Split(' ')[0], out int n) ? n : 0;
        return (Lead(node.InputLabels), Lead(node.OutputLabels));
    }

    // the picture of the inside of an expanded group card, made once per card (a new graph makes new cards)
    private DrawingGroup Preview(GraphNode node, Size size)
    {
        if (previews.TryGetValue(node, out DrawingGroup? made)) return made;
        if (previews.Count > 256) previews.Clear();
        DrawingGroup drawing = new();
        using (DrawingContext dc = drawing.Open())
        {
            dc.DrawRoundedRectangle(PreviewBack, PreviewEdge, new Rect(size), 4, 4);
            double x0 = node.PreviewBoxes.Min(b => b.X), y0 = node.PreviewBoxes.Min(b => b.Y);
            double x1 = node.PreviewBoxes.Max(b => b.X + b.W), y1 = node.PreviewBoxes.Max(b => b.Y + b.H);
            double scale = Math.Min((size.Width - 12) / Math.Max(1, x1 - x0), (size.Height - 10) / Math.Max(1, y1 - y0));
            Point At(double x, double y) => new(6 + ((x - x0) * scale), 5 + ((y - y0) * scale));
            foreach ((int from, int to) in node.PreviewLinks)
            {
                var a = node.PreviewBoxes[from];
                var b = node.PreviewBoxes[to];
                dc.DrawLine(PreviewLine, At(a.X + a.W, a.Y + (a.H / 2)), At(b.X, b.Y + (b.H / 2)));
            }

            foreach ((double x, double y, double bw, double bh, bool proxy) in node.PreviewBoxes)
            {
                Point at = At(x, y);
                dc.DrawRectangle(proxy ? null : PreviewCard, proxy ? ProxyEdge : PreviewEdge, new Rect(at, new Size(Math.Max(1, bw * scale), Math.Max(1, bh * scale))));
            }
        }

        drawing.Freeze();
        previews[node] = drawing;
        return drawing;
    }

    // the build state of a group: failed when one of its blocks failed, running while one runs, done when all are built, else the state of the first block that has one
    private CardBuildState? GroupState(GraphNode card)
    {
        CardBuildState? first = null, running = null;
        int done = 0;
        foreach (string m in card.GroupMembers)
        {
            if (buildStates.GetValueOrDefault(m) is not { } state) continue;
            if (state.Kind is CardBuildKind.Failed or CardBuildKind.Blocked) return state;
            if (state.Kind is CardBuildKind.Running or CardBuildKind.Waiting) running ??= state;
            if (state.Kind is CardBuildKind.Done or CardBuildKind.Cached) done++;
            first ??= state;
        }

        if (running is not null) return running;
        return done == card.GroupMembers.Count && done > 0 ? first : first is null ? null : new CardBuildState(CardBuildKind.None, 0, string.Empty);
    }
}

/// <summary>A measurement of the board for a picture run (AMPLE_STUDIO_SHOT_BOARDPERF): the time to show a graph and to draw a frame while panning and zooming.</summary>
public sealed partial class BlockGraphView
{
    /// <summary>Shows a graph and draws 120 frames of panning and zooming into a drawing (the board's own drawing code, without the screen); a measurement.</summary>
    /// <param name="make">Makes the graph (its time counts as showing).</param>
    /// <returns>The numbers, as one line.</returns>
    internal string MeasureForPicture(Func<BlockGraph> make)
    {
        GC.Collect();
        GC.WaitForPendingFinalizers();
        GC.Collect();
        long start = System.Diagnostics.Stopwatch.GetTimestamp();
        BlockGraph shown = make();
        Show(shown);
        UpdateLayout();
        Fit();
        DrawOnce();
        double showMs = System.Diagnostics.Stopwatch.GetElapsedTime(start).TotalMilliseconds;
        long heap = GC.GetTotalMemory(forceFullCollection: true);
        List<double> frames = [];
        long bytes = GC.GetAllocatedBytesForCurrentThread();
        for (int i = 0; i < 120; i++)
        {
            if (i < 60) { panX += 7; panY += 3; }
            else zoom = Math.Clamp(zoom * (i % 2 == 0 ? 1.05 : 0.97), 0.1, 3);
            long t = System.Diagnostics.Stopwatch.GetTimestamp();
            DrawOnce();
            frames.Add(System.Diagnostics.Stopwatch.GetElapsedTime(t).TotalMilliseconds);
        }

        long perFrame = (GC.GetAllocatedBytesForCurrentThread() - bytes) / frames.Count;
        frames.Sort();
        double p95 = frames[(int)(frames.Count * 0.95)];
        string size = FormattableString.Invariant($"{shown.Nodes.Count} cards, {shown.Links.Count} links; show {showMs:0.0} ms");
        string frame = FormattableString.Invariant($"frame avg {frames.Average():0.00} ms, p95 {p95:0.00} ms, max {frames[^1]:0.00} ms");
        return FormattableString.Invariant($"{size}; {frame}; {perFrame / 1024.0:0} KB made per frame; managed heap {heap / 1048576.0:0.0} MB");
    }

    private void DrawOnce() => DrawToDrawing();

    /// <summary>Draws the board once into a drawing, as a frame on the screen draws it (measurements and tests).</summary>
    /// <returns>The drawing.</returns>
    internal DrawingGroup DrawToDrawing()
    {
        DrawingGroup drawing = new();
        using (DrawingContext dc = drawing.Open()) RenderBoard(dc);
        return drawing;
    }
}

/// <summary>A picture of one card for a picture run (AMPLE_STUDIO_SHOT_CARD): the card alone, drawn by the board's own code at a zoom.</summary>
public sealed partial class BlockGraphView
{
    /// <summary>Draws one card into a PNG at a zoom (a picture run; nothing else of the board).</summary>
    /// <param name="name">The card.</param>
    /// <param name="atZoom">The zoom.</param>
    /// <param name="file">The PNG.</param>
    /// <param name="testText">True to draw the test text "Agjpqy ÉÅ" in the first port names and block names (to look for clipped letters).</param>
    internal void CardPicture(string name, double atZoom, string file, bool testText)
    {
        if (!derived.ByName.TryGetValue(name, out GraphNode? node)) return;
        if (testText)
        {
            const string Test = "Agjpqy ÉÅ";
            static List<string> First(IReadOnlyList<string> list) => [.. list.Select((v, i) => i == 0 ? Test : v)];
            node = node with { InputLabels = First(node.InputLabels), InputBlocks = First(node.InputBlocks), OutputBlocks = First(node.OutputBlocks), OutputLabels = First(node.OutputLabels) };
        }

        double was = zoom;
        zoom = atZoom;
        try
        {
            HashSet<string> usedIn = [.. graph.Links.Select(l => l.To + "\n" + l.Input)], usedOut = [.. graph.Links.Select(l => l.From + "\n" + l.Output)];
            Point at = Where(node);
            const double Margin = 30;
            int w = (int)Math.Ceiling((BlockGraph.NodeWidth + (2 * Margin)) * atZoom), h = (int)Math.Ceiling((node.Height + (2 * Margin)) * atZoom);
            DrawingVisual visual = new();
            using (DrawingContext dc = visual.RenderOpen())
            {
                dc.DrawRectangle(BoardBack, null, new Rect(0, 0, w, h));
                dc.PushTransform(new ScaleTransform(atZoom, atZoom));
                dc.PushTransform(new TranslateTransform(Margin - at.X, Margin - at.Y));
                DrawNode(dc, node, usedIn, usedOut, null, 1);
            }

            System.Windows.Media.Imaging.RenderTargetBitmap bitmap = new(w, h, 96, 96, PixelFormats.Pbgra32);
            bitmap.Render(visual);
            System.Windows.Media.Imaging.PngBitmapEncoder png = new();
            png.Frames.Add(System.Windows.Media.Imaging.BitmapFrame.Create(bitmap));
            using System.IO.FileStream stream = System.IO.File.Create(file);
            png.Save(stream);
        }
        finally
        {
            zoom = was;
        }
    }
}

/// <summary>A measurement of the hover test of links (AMPLE_STUDIO_SHOT_HOVERPERF), and what a test reads of it.</summary>
public sealed partial class BlockGraphView
{
    /// <summary>Gets the hover text of the link under the mouse, or null (for a test).</summary>
    internal string? HoverLinkText => hoverLinkTip?.Text;

    /// <summary>
    /// Times mouse moves over a grid of points of the board: the hover as it is now, and the link test as it ran before (every link, a new map and pen per move).
    /// </summary>
    /// <param name="moves">How many points.</param>
    /// <returns>The average ms per move now and before, and the curves looked at per move now.</returns>
    internal (double Now, double Before, double CurvesPerMove) MeasureHover(int moves)
    {
        List<Point> points = [];
        int side = Math.Max(1, (int)Math.Sqrt(moves));
        for (int i = 0; i < moves; i++) points.Add(new Point((i % side + 0.5) * ActualWidth / side, (i / side % side + 0.5) * ActualHeight / side));
        int tests = LinkCurveTests;
        long start = System.Diagnostics.Stopwatch.GetTimestamp();
        foreach (Point p in points) UpdateHover(p);
        double now = System.Diagnostics.Stopwatch.GetElapsedTime(start).TotalMilliseconds / points.Count;
        double curves = (double)(LinkCurveTests - tests) / points.Count;
        start = System.Diagnostics.Stopwatch.GetTimestamp();
        foreach (Point p in points)
        {
            Point b = ToBoard(p);
            Dictionary<string, GraphNode> byName = graph.Nodes.ToDictionary(n => n.Name, StringComparer.Ordinal);
            Pen wide = new(Brushes.Black, Math.Max(8, 10 / zoom));
            _ = graph.Links.LastOrDefault(l => LinkEnds(l, byName) is { } ends && Curve(ends.Start, ends.End).StrokeContains(wide, b));
        }

        double before = System.Diagnostics.Stopwatch.GetElapsedTime(start).TotalMilliseconds / points.Count;
        UpdateHover(new Point(-1, -1));
        return (now, before, curves);
    }
}
