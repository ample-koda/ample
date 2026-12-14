namespace Ample.Serendipity;

/// <summary>A block for Auto format: its place, its size, and whether it is the master (it always ends in the last column).</summary>
/// <param name="Id">The block.</param>
/// <param name="X">Left.</param>
/// <param name="Y">Top.</param>
/// <param name="W">Width.</param>
/// <param name="H">Height.</param>
/// <param name="Last">Whether it is the master.</param>
/// <param name="Placed">Whether the song has a layout line for it (Auto format "New blocks only" places the others).</param>
public sealed record ArrangeNode(string Id, double X, double Y, double W, double H, bool Last = false, bool Placed = true);

/// <summary>Which way Auto format lays out the signal: left to right, top to bottom, or left to right in bands below each other.</summary>
public enum ArrangeMode
{
    /// <summary>Left to right.</summary>
    LeftToRight,

    /// <summary>Top to bottom.</summary>
    TopToBottom,

    /// <summary>Left to right, folded into bands.</summary>
    Wrap,
}

/// <summary>
/// Auto formatting of the blocks on the board, the native twin of <c>web/lib/auto-arrange.mjs</c> (same rules, same tests): the selected blocks go in columns by the way the
/// signal flows (what feeds a block is left of it), the rows of a column follow the rows of what feeds them so the links cross less, a link that jumps over columns gets a lane of
/// its own, blocks that are not linked to the others go in a grid below, and the group keeps its top left corner. Pinned blocks never move and the others are placed around them.
/// </summary>
public static class AutoArrange
{
    private const double DefaultColumnGap = 70, DefaultRowGap = 30, Snap = 10, WrapWidth = 1500, BandGap = 70, Margin = 20;
    private const int GridColumns = 4;

    /// <summary>Works out the new place of every arranged block.</summary>
    /// <param name="nodes">The blocks of the board with their size.</param>
    /// <param name="links">The links (from, to).</param>
    /// <param name="selected">The blocks to arrange.</param>
    /// <param name="pinned">Blocks that stay where they are.</param>
    /// <param name="mode">The layout.</param>
    /// <returns>The new places (empty when fewer than two movable blocks are chosen and none is pinned).</returns>
    public static Dictionary<string, (double X, double Y)> Arrange(
        IReadOnlyList<ArrangeNode> nodes, IReadOnlyList<(string From, string To)> links, IEnumerable<string> selected, IEnumerable<string>? pinned = null,
        ArrangeMode mode = ArrangeMode.LeftToRight)
    {
        ArgumentNullException.ThrowIfNull(nodes);
        ArgumentNullException.ThrowIfNull(links);
        ArgumentNullException.ThrowIfNull(selected);
        if (mode == ArrangeMode.TopToBottom)
        {
            // the same layout with the axes swapped: the sizes and places are turned, arranged left to right, and turned back
            List<ArrangeNode> turned = [.. nodes.Select(n => n with { X = n.Y, Y = n.X, W = n.H, H = n.W })];
            Dictionary<string, (double X, double Y)> back = Core(turned, links, selected, pinned, false, 50, 40);
            return back.ToDictionary(p => p.Key, p => (p.Value.Y, p.Value.X), StringComparer.Ordinal);
        }

        return Core(nodes, links, selected, pinned, mode == ArrangeMode.Wrap, DefaultColumnGap, DefaultRowGap);
    }

    private static double SnapTo(double v) => Math.Floor((v / Snap) + 0.5) * Snap;   // as Math.round of the browser (halves go up)

    private static Dictionary<string, (double X, double Y)> Core(
        IReadOnlyList<ArrangeNode> nodes, IReadOnlyList<(string From, string To)> links, IEnumerable<string> selected, IEnumerable<string>? pinned, bool wrap,
        double columnGap, double rowGap)
    {
        HashSet<string> fixedIds = new(pinned ?? [], StringComparer.Ordinal);
        HashSet<string> ids = new(selected, StringComparer.Ordinal);
        List<ArrangeNode> sel = [.. nodes.Where(n => ids.Contains(n.Id) && !fixedIds.Contains(n.Id))];
        Dictionary<string, (double X, double Y)> result = new(StringComparer.Ordinal);
        if (sel.Count < 2 && !(sel.Count == 1 && fixedIds.Count > 0)) return result;
        Dictionary<string, ArrangeNode> byId = sel.ToDictionary(n => n.Id, StringComparer.Ordinal);
        List<(string From, string To)> edges = [.. links.Where(l => byId.ContainsKey(l.From) && byId.ContainsKey(l.To) && l.From != l.To)];
        Dictionary<string, List<string>> parents = sel.ToDictionary(n => n.Id, _ => new List<string>(), StringComparer.Ordinal);
        foreach ((string from, string to) in edges) parents[to].Add(from);

        // the column of a block: one further than the furthest block that feeds it (the passes stop on a loop)
        Dictionary<string, int> depth = sel.ToDictionary(n => n.Id, _ => 0, StringComparer.Ordinal);
        for (int pass = 0; pass < sel.Count; pass++)
        {
            bool changed = false;
            foreach ((string from, string to) in edges)
            {
                if (depth[to] < depth[from] + 1 && depth[from] + 1 < sel.Count)
                {
                    depth[to] = depth[from] + 1;
                    changed = true;
                }
            }

            if (!changed) break;
        }

        int furthest = Math.Max(0, depth.Values.DefaultIfEmpty(0).Max());
        foreach (ArrangeNode n in sel.Where(n => n.Last && edges.Any(e => e.To == n.Id || e.From == n.Id))) depth[n.Id] = Math.Max(depth[n.Id], furthest);
        HashSet<string> linked = new(edges.SelectMany(e => new[] { e.From, e.To }), StringComparer.Ordinal);
        List<ArrangeNode> chain = [.. sel.Where(n => linked.Contains(n.Id))];
        List<ArrangeNode> loose = [.. sel.Where(n => !linked.Contains(n.Id)).OrderBy(n => n.Y).ThenBy(n => n.X)];
        double x0 = sel.Min(n => n.X), y0 = sel.Min(n => n.Y);
        double used = 0;
        if (chain.Count > 0)
        {
            int columnCount = chain.Max(n => depth[n.Id]) + 1;
            List<ArrangeNode>?[] columns = new List<ArrangeNode>?[columnCount];
            foreach (ArrangeNode n in chain) (columns[depth[n.Id]] ??= []).Add(n);
            Dictionary<string, double> order = new(StringComparer.Ordinal);
            foreach (List<ArrangeNode>? column in columns)
            {
                if (column is null) continue;
                column.Sort((a, b) => a.Y != b.Y ? a.Y.CompareTo(b.Y) : a.X.CompareTo(b.X));
                for (int i = 0; i < column.Count; i++) order[column[i].Id] = i;
            }

            // several sweeps, down (by the blocks that feed a block) and up (by the blocks it feeds): a block goes to the average row of its neighbours
            Dictionary<string, List<string>> children = sel.ToDictionary(n => n.Id, _ => new List<string>(), StringComparer.Ordinal);
            foreach ((string from, string to) in edges) children[from].Add(to);
            void Sweep(List<ArrangeNode> column, Dictionary<string, List<string>> neighbours)
            {
                double Score(ArrangeNode n)
                {
                    List<string> p = [.. neighbours[n.Id].Where(order.ContainsKey)];
                    return p.Count > 0 ? p.Sum(id => order[id]) / p.Count : order[n.Id];
                }

                List<ArrangeNode> sorted = [.. column.OrderBy(Score).ThenBy(n => order[n.Id])];
                column.Clear();
                column.AddRange(sorted);
                for (int i = 0; i < column.Count; i++) order[column[i].Id] = i;
            }

            for (int round = 0; round < 4; round++)
            {
                for (int c = 1; c < columns.Length; c++) if (columns[c] is { } col) Sweep(col, parents);
                for (int c = columns.Length - 2; c >= 0; c--) if (columns[c] is { } col) Sweep(col, children);
            }

            double[] heights = [.. columns.Select(column => column is null ? 0 : column.Sum(n => n.H) + ((column.Count - 1) * rowGap))];
            double tallest = heights.Max();
            double x = x0;
            for (int c = 0; c < columns.Length; c++)
            {
                if (columns[c] is not { } column) continue;
                double y = y0 + ((tallest - heights[c]) / 2);   // a short column is centred against the tallest one
                foreach (ArrangeNode n in column)
                {
                    result[n.Id] = (SnapTo(x), SnapTo(y));
                    y += n.H + rowGap;
                }

                x += column.Max(n => n.W) + columnGap;
            }

            // a link that jumps over columns would run straight through the blocks in between: those columns go below both ends of it
            for (int c = 0; c < columns.Length; c++)
            {
                if (columns[c] is not { } column) continue;
                double needed = double.NegativeInfinity;
                foreach ((string from, string to) in edges)
                {
                    int f = depth[from], t = depth[to];
                    if (f < c && c < t) needed = Math.Max(needed, Math.Max(result[from].Y + byId[from].H + rowGap, result[to].Y + byId[to].H + rowGap));
                }

                double top = column.Min(n => result[n.Id].Y);
                if (needed > top)
                {
                    foreach (ArrangeNode n in column) result[n.Id] = (result[n.Id].X, SnapTo(result[n.Id].Y + needed - top));
                }
            }

            if (wrap) WrapBands(result, byId, x0, y0);
            used = Math.Max(tallest, result.Max(p => p.Value.Y + byId[p.Key].H - y0)) + (rowGap * 2);
        }

        // blocks without a link to the others: a grid below
        double gx = x0, gy = y0 + used, rowHeight = 0;
        for (int i = 0; i < loose.Count; i++)
        {
            ArrangeNode n = loose[i];
            if (i > 0 && i % GridColumns == 0)
            {
                gx = x0;
                gy += rowHeight + rowGap;
                rowHeight = 0;
            }

            result[n.Id] = (SnapTo(gx), SnapTo(gy));
            gx += n.W + (columnGap / 2);
            rowHeight = Math.Max(rowHeight, n.H);
        }

        return ClearOf(result, [.. nodes.Where(n => fixedIds.Contains(n.Id))], nodes);
    }

    // folds the columns into bands: a column that would make the row wider than one screen starts a new band below the previous one
    private static void WrapBands(Dictionary<string, (double X, double Y)> result, Dictionary<string, ArrangeNode> byId, double x0, double y0)
    {
        Dictionary<double, List<string>> columns = [];
        foreach ((string id, (double x, double _)) in result)
        {
            if (!columns.TryGetValue(x, out List<string>? list)) columns[x] = list = [];
            list.Add(id);
        }

        List<double> xs = [.. columns.Keys.OrderBy(v => v)];
        double bandX = xs[0], dx = 0, dy = 0, bottom = double.NegativeInfinity, bandBottom = double.NegativeInfinity;
        foreach (double x in xs)
        {
            double width = columns[x].Max(id => byId[id].W);
            if (x + width - bandX > WrapWidth && x != bandX)
            {
                bandX = x;
                dx = x0 - x;
                dy = bottom + BandGap - y0;
                bandBottom = double.NegativeInfinity;
            }

            foreach (string id in columns[x])
            {
                (double ax, double ay) = result[id];
                result[id] = (SnapTo(ax + dx), SnapTo(ay + dy));
                bandBottom = Math.Max(bandBottom, ay + dy + byId[id].H);
            }

            bottom = Math.Max(bottom, bandBottom);
        }
    }

    // moves the arranged blocks down together, by one whole-number step, until none of them lies on an obstacle, so their shape is kept
    internal static Dictionary<string, (double X, double Y)> ClearAsOne(Dictionary<string, (double X, double Y)> result, List<ArrangeNode> obstacles, IReadOnlyList<ArrangeNode> nodes)
    {
        Dictionary<string, ArrangeNode> size = [];
        foreach (ArrangeNode n in nodes) size[n.Id] = n;
        double dy = 0;
        for (int guard = 0; guard < 60; guard++)
        {
            double need = 0;
            foreach ((string id, (double x, double y)) in result)
            {
                ArrangeNode node = size[id];
                foreach (ArrangeNode o in obstacles)
                {
                    if (Overlaps((x, y + dy, node.W, node.H), (o.X, o.Y, o.W, o.H))) need = Math.Max(need, Math.Ceiling(o.Y + o.H + Margin - (y + dy)));
                }
            }

            if (need <= 0) break;
            dy += need;
        }

        return dy == 0 ? result : result.ToDictionary(p => p.Key, p => (p.Value.X, p.Value.Y + dy));
    }

    private static bool Overlaps((double X, double Y, double W, double H) a, (double X, double Y, double W, double H) b) =>
        a.X < b.X + b.W + Margin && b.X < a.X + a.W + Margin && a.Y < b.Y + b.H + Margin && b.Y < a.Y + a.H + Margin;

    // moves the arranged blocks down, one by one, past the pinned blocks and the blocks placed before them, so nothing lies on top of anything
    internal static Dictionary<string, (double X, double Y)> ClearOf(Dictionary<string, (double X, double Y)> result, List<ArrangeNode> pinned, IReadOnlyList<ArrangeNode> nodes)
    {
        Dictionary<string, ArrangeNode> size = [];
        foreach (ArrangeNode n in nodes) size[n.Id] = n;
        List<(double X, double Y, double W, double H)> obstacles = [.. pinned.Select(n => (n.X, n.Y, n.W, n.H))];
        foreach ((string id, (double x, double y0)) in result.OrderBy(p => p.Value.X).ThenBy(p => p.Value.Y).ToList())
        {
            ArrangeNode node = size[id];
            double y = y0;
            for (int guard = 0; guard < 60; guard++)
            {
                (double X, double Y, double W, double H)? hit = obstacles.Select(o => ((double, double, double, double)?)o).FirstOrDefault(o => Overlaps((x, y, node.W, node.H), o!.Value));
                if (hit is not { } h) break;
                y = Math.Ceiling((h.Y + h.H + Margin) / Snap) * Snap;
            }

            result[id] = (x, y);
            obstacles.Add((x, y, node.W, node.H));
        }

        return result;
    }
}
