using System.IO;

namespace Ample.Serendipity;

/// <summary>The kinds of Auto format the chooser offers.</summary>
public enum AutoFormatKind
{
    /// <summary>Chains and groups packed in rows, in the shape of the board view.</summary>
    Fit,

    /// <summary>One column per step of the signal (<see cref="AutoArrange"/>).</summary>
    LeftToRight,

    /// <summary>One row per step of the signal (<see cref="AutoArrange"/>).</summary>
    TopToBottom,

    /// <summary>An even grid in signal order.</summary>
    Grid,

    /// <summary>One lane per group or bus, lanes below each other.</summary>
    Lanes,

    /// <summary>Only blocks without a layout line get a place; the others stay.</summary>
    NewOnly,
}

/// <summary>One kind of Auto format as the chooser shows it.</summary>
/// <param name="Kind">The kind.</param>
/// <param name="Id">The word that is kept as the last choice of a project.</param>
/// <param name="Label">The label.</param>
/// <param name="Description">One line under the label.</param>
public sealed record AutoFormatOption(AutoFormatKind Kind, string Id, string Label, string Description);

/// <summary>
/// Auto format of the board in several kinds. <see cref="AutoFormatKind.Fit"/> (the default) is made for big songs: the blocks are cut into clusters (a group of the view, or the
/// chains that feed one bus), each cluster is laid out in layers by the way the signal flows (a tall layer is split into columns, a long chain is folded into bands), and the
/// clusters are packed in rows in signal order, sources first and the master last, with the row width chosen so the whole comes close to the shape of the board view.
/// The result depends only on the blocks, their order, their links, the groups and the shape of the view, never on where the blocks were before (except the top left corner).
/// </summary>
public static class AutoFormat
{
    private const double ColumnGap = 70, SubColumnGap = 32, RowGap = 32, BandGap = 60, ClusterGap = 90, Snap = 10;

    /// <summary>Gets the kinds in the order of the chooser; the first is the default.</summary>
    public static IReadOnlyList<AutoFormatOption> Options { get; } =
    [
        new(AutoFormatKind.Fit, "fit", "Fit to screen", "Chains and groups in rows, in the shape of the board view."),
        new(AutoFormatKind.LeftToRight, "left-to-right", "Signal flow left → right", "One column per step of the signal."),
        new(AutoFormatKind.TopToBottom, "top-to-bottom", "Signal flow top → bottom", "One row per step of the signal."),
        new(AutoFormatKind.Grid, "grid", "Compact grid", "Even grid in signal order."),
        new(AutoFormatKind.Lanes, "lanes", "By groups and buses", "One lane per group or bus."),
        new(AutoFormatKind.NewOnly, "new-only", "New blocks only", "Places blocks without a saved place. The others stay."),
    ];

    /// <summary>The kind with this id, or the default.</summary>
    /// <param name="id">The id.</param>
    /// <returns>The kind.</returns>
    public static AutoFormatOption Of(string? id) => Options.FirstOrDefault(o => o.Id == id?.Trim()) ?? Options[0];

    /// <summary>The last kind chosen in a project (kept in the Studio's own folder of the project), or the default.</summary>
    /// <param name="folder">The Studio's folder of the project.</param>
    /// <returns>The kind.</returns>
    public static AutoFormatOption Load(string folder)
    {
        try
        {
            string file = Path.Combine(folder, "auto-format.txt");
            return File.Exists(file) && new FileInfo(file).Length < 100 ? Of(File.ReadAllText(file)) : Options[0];
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return Options[0];
        }
    }

    /// <summary>Keeps the kind chosen in a project.</summary>
    /// <param name="folder">The Studio's folder of the project.</param>
    /// <param name="option">The kind.</param>
    /// <returns>True when it was written.</returns>
    public static bool Save(string folder, AutoFormatOption option)
    {
        ArgumentNullException.ThrowIfNull(option);
        try
        {
            Directory.CreateDirectory(folder);
            File.WriteAllText(Path.Combine(folder, "auto-format.txt"), option.Id);
            return true;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return false;
        }
    }

    /// <summary>
    /// Moves the placed blocks of a group as a whole so that the middle of all its blocks stays where it was (the card of a group without a place of its own sits
    /// there, so it keeps its place). The places become whole numbers and all blocks move by the same whole number, so their shape is kept.
    /// </summary>
    /// <param name="placed">The new places.</param>
    /// <param name="nodes">The blocks with their places before.</param>
    /// <param name="members">The blocks of the group.</param>
    /// <param name="keepX">True to keep the middle across.</param>
    /// <param name="keepY">True to keep the middle down.</param>
    /// <returns>The moved places.</returns>
    public static Dictionary<string, (double X, double Y)> KeepCentre(
        Dictionary<string, (double X, double Y)> placed, IReadOnlyList<ArrangeNode> nodes, IReadOnlyList<string> members, bool keepX, bool keepY)
    {
        ArgumentNullException.ThrowIfNull(placed);
        ArgumentNullException.ThrowIfNull(nodes);
        ArgumentNullException.ThrowIfNull(members);
        Dictionary<string, ArrangeNode> byId = new(StringComparer.Ordinal);
        foreach (ArrangeNode n in nodes) byId.TryAdd(n.Id, n);
        List<string> inGroup = [.. members.Where(byId.ContainsKey).Distinct(StringComparer.Ordinal)];
        List<string> moved = [.. inGroup.Where(placed.ContainsKey).Order(StringComparer.Ordinal)];
        if (moved.Count == 0 || (!keepX && !keepY)) return placed;
        Dictionary<string, (double X, double Y)> result = [];
        foreach (KeyValuePair<string, (double X, double Y)> p in placed) result[p.Key] = (Math.Round(p.Value.X), Math.Round(p.Value.Y));
        // one whole-number shift for all moved blocks per axis: the shape stays, and the card (the rounded middle of the blocks) stays where it was
        long Shift(Func<(double X, double Y), double> pick)
        {
            int n = inGroup.Count, k = moved.Count;
            double card = JsRound(inGroup.Sum(m => pick((byId[m].X, byId[m].Y))) / n);
            double after = inGroup.Sum(m => result.TryGetValue(m, out var p) ? pick(p) : pick((byId[m].X, byId[m].Y)));
            long guess = (long)Math.Round(((card * n) - after) / k);
            for (long d = 0; d <= 2; d++)
            {
                foreach (long s in (long[])[guess + d, guess - d])
                {
                    if (JsRound((after + (s * k)) / n) == card) return s;
                }
            }

            return guess;
        }

        long dx = keepX ? Shift(p => p.X) : 0;
        long dy = keepY ? Shift(p => p.Y) : 0;
        foreach (string m in moved) result[m] = (result[m].X + dx, result[m].Y + dy);
        return result;
    }

    // the rounding the group card uses for the middle of its blocks (BlockGroups)
    private static double JsRound(double v) => Math.Floor(v + 0.5);

    /// <summary>Works out the new place of the blocks for one kind.</summary>
    /// <param name="kind">The kind.</param>
    /// <param name="nodes">The blocks of the board in the order of the song, with their size.</param>
    /// <param name="links">The links (from, to).</param>
    /// <param name="selected">The blocks to place.</param>
    /// <param name="pinned">Blocks that stay where they are (pins, collapsed group cards).</param>
    /// <param name="groups">The groups of the view (members each); a block in several counts for the first.</param>
    /// <param name="aspect">Width over height of the board view.</param>
    /// <returns>The new places (empty when nothing is to be placed).</returns>
    public static Dictionary<string, (double X, double Y)> Layout(
        AutoFormatKind kind, IReadOnlyList<ArrangeNode> nodes, IReadOnlyList<(string From, string To)> links, IEnumerable<string> selected, IEnumerable<string>? pinned,
        IReadOnlyList<IReadOnlyList<string>>? groups, double aspect)
    {
        ArgumentNullException.ThrowIfNull(nodes);
        ArgumentNullException.ThrowIfNull(links);
        ArgumentNullException.ThrowIfNull(selected);
        HashSet<string> chosen = new(selected, StringComparer.Ordinal);
        HashSet<string> fixedIds = new(pinned ?? [], StringComparer.Ordinal);
        if (!(aspect > 0.05 && aspect < 20)) aspect = 16.0 / 9;
        switch (kind)
        {
            case AutoFormatKind.LeftToRight:
                return ClearOfTheRest(AutoArrange.Arrange(nodes, links, chosen, fixedIds, ArrangeMode.LeftToRight), nodes);
            case AutoFormatKind.TopToBottom:
                return ClearOfTheRest(AutoArrange.Arrange(nodes, links, chosen, fixedIds, ArrangeMode.TopToBottom), nodes);
            case AutoFormatKind.NewOnly:
                return NewOnly(nodes, links, chosen, fixedIds);
        }

        Board board = new(nodes, links, chosen, fixedIds, groups);
        if (board.Count < 2 && !(board.Count == 1 && fixedIds.Count > 0)) return [];
        Dictionary<int, (double X, double Y)> local = kind switch
        {
            AutoFormatKind.Grid => GridOf(board, aspect),
            AutoFormatKind.Lanes => LanesOf(board, aspect),
            _ => FitOf(board, aspect),
        };
        double x0 = board.Nodes.Min(n => n.X), y0 = board.Nodes.Min(n => n.Y);
        Dictionary<string, (double X, double Y)> result = new(StringComparer.Ordinal);
        foreach ((int i, (double x, double y)) in local) result[board.Nodes[i].Id] = (SnapTo(x0) + SnapTo(x), SnapTo(y0) + SnapTo(y));   // the shape does not depend on the corner
        return ClearOfTheRest(result, nodes);
    }

    // every block that does not move (pinned, a card, or not chosen) is an obstacle: a placed block is moved down until it lies on none of them
    private static Dictionary<string, (double X, double Y)> ClearOfTheRest(Dictionary<string, (double X, double Y)> result, IReadOnlyList<ArrangeNode> nodes) =>
        result.Count == 0 ? result : AutoArrange.ClearOf(result, [.. nodes.Where(n => !result.ContainsKey(n.Id))], nodes);

    private static double SnapTo(double v) => Math.Floor((v / Snap) + 0.5) * Snap;

    // the blocks to place with their links (by number, in the order of the song), the depth of each in the signal, and the clusters in signal order
    private sealed class Board
    {
        public Board(
            IReadOnlyList<ArrangeNode> all, IReadOnlyList<(string From, string To)> links, HashSet<string> chosen, HashSet<string> fixedIds,
            IReadOnlyList<IReadOnlyList<string>>? groups)
        {
            Nodes = [.. all.Where(n => chosen.Contains(n.Id) && !fixedIds.Contains(n.Id))];
            Dictionary<string, int> index = new(StringComparer.Ordinal);
            for (int i = 0; i < Nodes.Count; i++) index.TryAdd(Nodes[i].Id, i);
            Parents = [.. Nodes.Select(_ => new List<int>())];
            Children = [.. Nodes.Select(_ => new List<int>())];
            HashSet<(int, int)> seen = [];
            foreach ((string from, string to) in links)
            {
                if (!index.TryGetValue(from, out int f) || !index.TryGetValue(to, out int t) || f == t || !seen.Add((f, t))) continue;
                Children[f].Add(t);
                Parents[t].Add(f);
            }

            foreach (List<int> list in Children) list.Sort();
            foreach (List<int> list in Parents) list.Sort();
            Depth = Depths(out HashSet<(int, int)> back);
            Back = back;
            GroupOf = new int[Count];
            Array.Fill(GroupOf, -1);
            int g = 0;
            foreach (IReadOnlyList<string> members in groups ?? [])
            {
                bool any = false;
                foreach (string m in members)
                {
                    if (index.TryGetValue(m, out int i) && GroupOf[i] < 0)
                    {
                        GroupOf[i] = g;
                        any = true;
                    }
                }

                if (any) g++;
            }

            Clusters = MakeClusters();
        }

        public List<ArrangeNode> Nodes { get; }

        public int Count => Nodes.Count;

        public List<int>[] Parents { get; }

        public List<int>[] Children { get; }

        public int[] Depth { get; }

        public HashSet<(int, int)> Back { get; }

        public int[] GroupOf { get; }

        public List<List<int>> Clusters { get; }

        public bool Linked(int i) => Parents[i].Count > 0 || Children[i].Count > 0;

        // the longest path from a source, over the links without the ones that close a loop (a loop is cut at the block that comes first in the song)
        private int[] Depths(out HashSet<(int, int)> back)
        {
            back = [];
            int[] indegree = [.. Parents.Select(p => p.Count)];
            bool[] done = new bool[Count];
            SortedSet<int> ready = [.. Enumerable.Range(0, Count).Where(i => indegree[i] == 0)];
            List<int> order = new(Count);
            while (order.Count < Count)
            {
                if (ready.Count == 0)
                {
                    int cut = Enumerable.Range(0, Count).First(i => !done[i]);
                    foreach (int p in Parents[cut].Where(p => !done[p])) back.Add((p, cut));
                    indegree[cut] = 0;
                    ready.Add(cut);
                }

                int next = ready.Min;
                ready.Remove(next);
                done[next] = true;
                order.Add(next);
                foreach (int c in Children[next])
                {
                    if (done[c] || back.Contains((next, c))) continue;
                    if (--indegree[c] == 0) ready.Add(c);
                }
            }

            int[] depth = new int[Count];
            foreach (int i in order)
            {
                foreach (int c in Children[i]) if (!back.Contains((i, c))) depth[c] = Math.Max(depth[c], depth[i] + 1);
            }

            int furthest = depth.DefaultIfEmpty(0).Max();
            for (int i = 0; i < Count; i++) if (Nodes[i].Last && Linked(i)) depth[i] = furthest;   // the master ends in the last column
            return depth;
        }

        // a cluster: a group of the view, or the blocks whose signal goes first into the same bus (a block with two or more inputs, or the end of the signal);
        // blocks without links and without a group form one cluster at the end
        private List<List<int>> MakeClusters()
        {
            string Key(int i)
            {
                if (GroupOf[i] >= 0) return "g" + GroupOf[i];
                if (!Linked(i)) return "loose";
                if (Parents[i].Count >= 2 || Nodes[i].Last) return "b" + i;   // a bus ends the lane of what feeds it
                int cur = i, prev = i;
                for (int step = 0; step <= Count; step++)
                {
                    if (cur != i && GroupOf[cur] >= 0) return "b" + prev;   // a chain into a group ends before the group: the frame holds only its members
                    if (cur != i && (Parents[cur].Count >= 2 || Nodes[cur].Last)) return "b" + cur;
                    List<int> forward = [.. Children[cur].Where(c => !Back.Contains((cur, c)))];
                    if (forward.Count == 0) return "b" + cur;
                    prev = cur;
                    cur = forward[0];
                }

                return "b" + cur;
            }

            Dictionary<string, List<int>> byKey = new(StringComparer.Ordinal);
            List<string> keys = [];
            for (int i = 0; i < Count; i++)
            {
                string key = Key(i);
                if (!byKey.TryGetValue(key, out List<int>? list))
                {
                    byKey[key] = list = [];
                    keys.Add(key);
                }

                list.Add(i);
            }

            // the clusters in signal order: every cluster comes right after the clusters that feed it (a depth-first walk back from the end of the signal, the
            // feeders in the order of the song), so the chains into one bus sit next to it and their links stay short; blocks without links come last
            int k = keys.Count;
            int[] clusterOf = new int[Count];
            for (int c = 0; c < k; c++) foreach (int i in byKey[keys[c]]) clusterOf[i] = c;
            List<HashSet<int>> feeds = [.. keys.Select(_ => new HashSet<int>())];
            for (int i = 0; i < Count; i++)
            {
                foreach (int c in Children[i])
                {
                    if (!Back.Contains((i, c)) && clusterOf[i] != clusterOf[c]) feeds[clusterOf[c]].Add(clusterOf[i]);
                }
            }

            int looseAt = keys.IndexOf("loose");
            bool[] fed = new bool[k];
            foreach (HashSet<int> f in feeds) foreach (int c in f) fed[c] = true;
            List<int> order = [];
            bool[] seen = new bool[k];
            void Visit(int c)
            {
                Stack<(int Cluster, IEnumerator<int> Feeders)> stack = new();
                seen[c] = true;
                stack.Push((c, feeds[c].Order().GetEnumerator()));
                while (stack.Count > 0)
                {
                    (int cluster, IEnumerator<int> feeders) = stack.Peek();
                    if (feeders.MoveNext())
                    {
                        int f = feeders.Current;
                        if (seen[f] || f == looseAt) continue;
                        seen[f] = true;
                        stack.Push((f, feeds[f].Order().GetEnumerator()));
                        continue;
                    }

                    stack.Pop();
                    order.Add(cluster);
                }
            }

            for (int c = 0; c < k; c++) if (!fed[c] && c != looseAt && !seen[c]) Visit(c);
            for (int c = 0; c < k; c++) if (c != looseAt && !seen[c]) Visit(c);   // what is left lies on a loop
            if (looseAt >= 0) order.Add(looseAt);

            return [.. order.Select(c => byKey[keys[c]])];
        }
    }

    // a cluster laid out on its own, from (0, 0)
    private sealed record Piece(Dictionary<int, (double X, double Y)> At, double W, double H);

    // the layers of a cluster by depth (gaps in the depth are closed), each in an order that makes the links cross less
    private static List<List<int>> Layers(Board board, List<int> members)
    {
        HashSet<int> inside = [.. members];
        int[] depths = [.. members.Select(i => board.Depth[i]).Distinct().Order()];
        List<List<int>> layers = [.. depths.Select(_ => new List<int>())];
        foreach (int i in members) layers[Array.BinarySearch(depths, board.Depth[i])].Add(i);
        Dictionary<int, double> order = [];
        foreach (List<int> layer in layers) for (int r = 0; r < layer.Count; r++) order[layer[r]] = r;
        void Sweep(List<int> layer, List<int>[] neighbours)
        {
            double Score(int n)
            {
                double sum = 0;
                int count = 0;
                foreach (int m in neighbours[n])
                {
                    if (!inside.Contains(m)) continue;
                    sum += order[m];
                    count++;
                }

                return count > 0 ? sum / count : order[n];
            }

            List<int> sorted = [.. layer.OrderBy(Score).ThenBy(n => order[n]).ThenBy(n => n)];
            layer.Clear();
            layer.AddRange(sorted);
            for (int r = 0; r < layer.Count; r++) order[layer[r]] = r;
        }

        for (int round = 0; round < 4; round++)
        {
            for (int c = 1; c < layers.Count; c++) Sweep(layers[c], board.Parents);
            for (int c = layers.Count - 2; c >= 0; c--) Sweep(layers[c], board.Children);
        }

        return layers;
    }

    // a cluster in layers: a layer with more than maxRows blocks is split into columns side by side, more than bandLayers layers are folded into bands below each other
    private static Piece Layered(Board board, List<List<int>> layers, int maxRows, int bandLayers)
    {
        Dictionary<int, (double X, double Y)> at = [];
        double top = 0, width = 0;
        for (int start = 0; start < layers.Count; start += bandLayers)
        {
            List<List<List<int>>> band = [.. layers.Skip(start).Take(bandLayers).Select(layer => layer.Chunk(maxRows).Select(c => c.ToList()).ToList())];
            double tallest = band.SelectMany(l => l).Max(Height);
            double x = 0;
            foreach (List<List<int>> layer in band)
            {
                for (int s = 0; s < layer.Count; s++)
                {
                    List<int> column = layer[s];
                    double y = top + ((tallest - Height(column)) / 2);
                    foreach (int i in column)
                    {
                        at[i] = (x, y);
                        y += board.Nodes[i].H + RowGap;
                    }

                    x += column.Max(i => board.Nodes[i].W) + (s < layer.Count - 1 ? SubColumnGap : ColumnGap);
                }
            }

            width = Math.Max(width, x - ColumnGap);
            top += tallest + BandGap;
        }

        return new Piece(at, width, top - BandGap);

        double Height(List<int> column) => column.Sum(i => board.Nodes[i].H) + ((column.Count - 1) * RowGap);
    }

    // blocks without links between them: a grid of about the given shape
    private static Piece GridPiece(Board board, List<int> members, double aspect)
    {
        double cellW = members.Max(i => board.Nodes[i].W) + (ColumnGap / 2), cellH = members.Average(i => board.Nodes[i].H) + RowGap;
        int columns = Math.Clamp((int)Math.Round(Math.Sqrt(members.Count * aspect * cellH / cellW)), 1, members.Count);
        Dictionary<int, (double X, double Y)> at = [];
        double y = 0, width = 0;
        foreach (int[] row in members.Chunk(columns))
        {
            double x = 0;
            foreach (int i in row)
            {
                at[i] = (x, y);
                x += cellW;
            }

            width = Math.Max(width, x - (ColumnGap / 2));
            y += row.Max(i => board.Nodes[i].H) + RowGap;
        }

        return new Piece(at, width, y - RowGap);
    }

    private static Piece PieceOf(Board board, List<int> members, int maxRows, int bandLayers, double gridAspect)
    {
        bool linked = members.Any(i => board.Children[i].Any(members.Contains));
        if (!linked) return GridPiece(board, members, gridAspect);
        return Layered(board, Layers(board, members), maxRows, bandLayers);
    }

    // the clusters in rows no wider than the width that brings the whole closest to the shape of the view; in columns (lanes below each other, then the next column)
    // when the pieces are packed turned
    private static (Dictionary<int, (double X, double Y)> At, double W, double H) Pack(List<Piece> pieces, double aspect, bool columns = false)
    {
        List<Piece> given = pieces;
        if (columns)
        {
            pieces = [.. given.Select(p => new Piece(p.At, p.H, p.W))];
            aspect = 1 / aspect;
        }

        double widest = pieces.Max(p => p.W), total = pieces.Sum(p => p.W + ClusterGap) - ClusterGap;
        (List<(double X, double Y)> Places, double W, double H) Rows(double limit)
        {
            List<(double X, double Y)> places = [];
            double x = 0, y = 0, rowHeight = 0, width = 0;
            foreach (Piece p in pieces)
            {
                if (x > 0 && x + p.W > limit + 0.5)
                {
                    x = 0;
                    y += rowHeight + ClusterGap;
                    rowHeight = 0;
                }

                places.Add((x, y));
                width = Math.Max(width, x + p.W);
                x += p.W + ClusterGap;
                rowHeight = Math.Max(rowHeight, p.H);
            }

            return (places, width, y + rowHeight);
        }

        (List<(double X, double Y)> Places, double W, double H) best = Rows(total);
        double bestScore = double.PositiveInfinity;
        const int Steps = 64;
        for (int s = 0; s <= Steps; s++)
        {
            double limit = widest + ((total - widest) * s / Steps);
            var rows = Rows(limit);
            double score = Math.Abs(Math.Log(rows.W / Math.Max(1, rows.H) / aspect)) + (0.25 * Math.Log(rows.W * rows.H / Math.Max(1, pieces.Sum(p => p.W * p.H))));
            if (score < bestScore - 1e-9)
            {
                bestScore = score;
                best = rows;
            }
        }

        Dictionary<int, (double X, double Y)> at = [];
        for (int k = 0; k < given.Count; k++)
        {
            (double ox, double oy) = columns ? (best.Places[k].Y, best.Places[k].X) : best.Places[k];
            foreach ((int i, (double x, double y)) in given[k].At) at[i] = (ox + x, oy + y);
        }

        return columns ? (at, best.H, best.W) : (at, best.W, best.H);
    }

    // Fit to screen: tries a few ways to split tall layers and fold long chains, and keeps the one whose packed rows come closest to the shape of the view without much empty room
    private static Dictionary<int, (double X, double Y)> FitOf(Board board, double aspect)
    {
        int tallestLayer = 1, longest = 1;
        List<List<List<int>>?> layered = [];
        foreach (List<int> cluster in board.Clusters)
        {
            bool linked = cluster.Any(i => board.Children[i].Any(c => cluster.Contains(c)));
            List<List<int>>? layers = linked ? Layers(board, cluster) : null;
            layered.Add(layers);
            if (layers is null) continue;
            tallestLayer = Math.Max(tallestLayer, layers.Max(l => l.Count));
            longest = Math.Max(longest, layers.Count);
        }

        int[] rowsTried = [.. new[] { int.MaxValue, 24, 16, 12, 8, 6, 4, 3, 2 }.Where(r => r == int.MaxValue || r < tallestLayer)];
        int[] bandsTried = [.. new[] { int.MaxValue, 24, 16, 12, 8, 6, 4 }.Where(b => b == int.MaxValue || b < longest)];
        double blocksArea = board.Nodes.Sum(n => n.W * n.H);
        Dictionary<int, (double X, double Y)>? best = null;
        double bestScore = double.PositiveInfinity;
        int penalty = 0;
        foreach (int rows in rowsTried)
        {
            foreach (int bands in bandsTried)
            {
                List<Piece> pieces = [];
                for (int c = 0; c < board.Clusters.Count; c++)
                {
                    pieces.Add(layered[c] is { } layers ? Layered(board, layers, rows, bands) : GridPiece(board, board.Clusters[c], Math.Max(1, aspect)));
                }

                (Dictionary<int, (double X, double Y)> at, double w, double h) = Pack(pieces, aspect);
                double score = Math.Abs(Math.Log(w / Math.Max(1, h) / aspect)) + (0.25 * Math.Log(w * h / Math.Max(1, blocksArea))) + (0.01 * penalty);
                if (score < bestScore - 1e-9)
                {
                    bestScore = score;
                    best = at;
                }

                penalty++;
            }
        }

        return best!;
    }

    // By groups and buses: every cluster is one lane, left to right, the lanes below each other in signal order and in as many columns as make the shape of the view
    private static Dictionary<int, (double X, double Y)> LanesOf(Board board, double aspect) =>
        Pack([.. board.Clusters.Select(cluster => PieceOf(board, cluster, int.MaxValue, int.MaxValue, 8))], aspect, columns: true).At;

    // Compact grid: every block in one even grid, cluster by cluster and in each by depth, as many columns as make the shape of the view
    private static Dictionary<int, (double X, double Y)> GridOf(Board board, double aspect)
    {
        List<int> order = [.. board.Clusters.SelectMany(c => c.OrderBy(i => board.Depth[i]).ThenBy(i => i))];
        double cellW = board.Nodes.Max(n => n.W) + (ColumnGap / 2), cellH = board.Nodes.Max(n => n.H) + RowGap;
        int columns = Math.Clamp((int)Math.Round(Math.Sqrt(order.Count * aspect * cellH / cellW)), 1, order.Count);
        Dictionary<int, (double X, double Y)> at = [];
        for (int k = 0; k < order.Count; k++) at[order[k]] = ((k % columns) * cellW, (k / columns) * cellH);
        return at;
    }

    // New blocks only: a block without a layout line goes right of what feeds it (or left of what it feeds, or below everything), clear of every other block
    private static Dictionary<string, (double X, double Y)> NewOnly(
        IReadOnlyList<ArrangeNode> nodes, IReadOnlyList<(string From, string To)> links, HashSet<string> chosen, HashSet<string> fixedIds)
    {
        Dictionary<string, ArrangeNode> byId = new(StringComparer.Ordinal);
        foreach (ArrangeNode n in nodes) byId.TryAdd(n.Id, n);
        List<ArrangeNode> fresh = [.. nodes.Where(n => !n.Placed && chosen.Contains(n.Id) && !fixedIds.Contains(n.Id))];
        Dictionary<string, (double X, double Y)> result = new(StringComparer.Ordinal);
        if (fresh.Count == 0) return result;
        HashSet<string> freshIds = new(fresh.Select(n => n.Id), StringComparer.Ordinal);
        List<ArrangeNode> stay = [.. nodes.Where(n => !freshIds.Contains(n.Id))];
        double left = stay.Count > 0 ? stay.Min(n => n.X) : fresh.Min(n => n.X);
        double below = stay.Count > 0 ? stay.Max(n => n.Y + n.H) + ClusterGap : fresh.Min(n => n.Y);
        double gx = left;
        foreach (ArrangeNode n in fresh)
        {
            (double X, double Y)? Of(string id) =>
                result.TryGetValue(id, out var p) ? p : byId.TryGetValue(id, out ArrangeNode? o) && !freshIds.Contains(o.Id) ? (o.X, o.Y) : null;
            (double X, double Y)? feeder = links.Where(l => l.To == n.Id && l.From != n.Id).Select(l => Of(l.From)).FirstOrDefault(p => p is not null);
            (double X, double Y)? fed = links.Where(l => l.From == n.Id && l.To != n.Id).Select(l => Of(l.To)).FirstOrDefault(p => p is not null);
            if (feeder is { } f) result[n.Id] = (SnapTo(f.X + n.W + ColumnGap), SnapTo(f.Y));
            else if (fed is { } t) result[n.Id] = (SnapTo(t.X - n.W - ColumnGap), SnapTo(t.Y));
            else
            {
                result[n.Id] = (SnapTo(gx), SnapTo(below));
                gx += n.W + (ColumnGap / 2);
            }
        }

        return AutoArrange.ClearOf(result, stay, nodes);
    }
}
