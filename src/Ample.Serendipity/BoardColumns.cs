namespace Ample.Serendipity;

/// <summary>
/// The places of the closed groups on the board of AMPLE Metal: in columns, each group one column before what it goes into, so that the whole song is in view at a size that can be read.
/// It is only how the board looks: nothing is written, and a group that the person moved stays where it was put. Pure.
/// </summary>
internal static class BoardColumns
{
    /// <summary>The most cards in one column; more go into a second one beside it.</summary>
    public const int Most = 7;

    private const double Between = 90, Beside = 56, Under = 22;

    /// <summary>Gives the groups without a place of their own a place in a column.</summary>
    /// <param name="board">The board as it is shown at the level of the song.</param>
    /// <param name="groups">The groups of the song.</param>
    /// <returns>The board with the new places; the same one when there is nothing to place.</returns>
    public static BlockGraph Place(BlockGraph board, IReadOnlyList<BoardGroup> groups)
    {
        ArgumentNullException.ThrowIfNull(board);
        ArgumentNullException.ThrowIfNull(groups);
        HashSet<string> free = [.. groups.Where(g => g.X is null && g.Y is null).Select(g => g.Id)];
        List<GraphNode> cards = [.. board.Nodes.Where(n => n.Type == BlockGraph.GroupCardType && free.Contains(n.Name))];
        if (cards.Count < 2) return board;

        Dictionary<string, int> depth = Depths(board);
        Dictionary<string, (double X, double Y)> places = new(StringComparer.Ordinal);
        double right = 0;
        foreach (IGrouping<int, GraphNode> column in cards.GroupBy(c => depth[c.Name]).OrderBy(g => g.Key))
        {
            // the first cards of a column that is cut in two stand at the left
            foreach (GraphNode[] part in column.Chunk((int)Math.Ceiling(column.Count() / Math.Ceiling(column.Count() / (double)Most))).Reverse())
            {
                double high = part.Sum(n => n.Height) + (Under * (part.Length - 1)), y = -high / 2;
                foreach (GraphNode node in part)
                {
                    places[node.Name] = (right - BlockGraph.NodeWidth, y);
                    y += node.Height + Under;
                }

                right -= BlockGraph.NodeWidth + Beside;
            }

            right -= Between - Beside;
        }

        // beside the blocks that stand on their own, at their middle; without any, from the corner on
        List<GraphNode> others = [.. board.Nodes.Where(n => !places.ContainsKey(n.Name))];
        double left = places.Values.Min(p => p.X), top = places.Values.Min(p => p.Y);
        double moveX = others.Count > 0 ? others.Min(n => n.X) - Between : -left;
        double moveY = others.Count > 0 ? (others.Min(n => n.Y) + others.Max(n => n.Y + n.Height)) / 2 : -top;
        List<GraphNode> nodes = [.. board.Nodes.Select(n => places.TryGetValue(n.Name, out (double X, double Y) at) ? n with { X = Math.Round(at.X + moveX), Y = Math.Round(at.Y + moveY) } : n)];
        return board.With(nodes, board.Links, board.RealLinks, board.LinkTips);
    }

    // how many links the longest way from a card to the end has; a circle ends where it began
    private static Dictionary<string, int> Depths(BlockGraph board)
    {
        ILookup<string, string> next = board.Links.Where(l => l.From != l.To).ToLookup(l => l.From, l => l.To, StringComparer.Ordinal);
        Dictionary<string, int> depth = new(StringComparer.Ordinal);
        HashSet<string> open = new(StringComparer.Ordinal);
        foreach (GraphNode node in board.Nodes) Of(node.Name);
        return depth;

        int Of(string name)
        {
            if (depth.TryGetValue(name, out int known)) return known;
            if (!open.Add(name)) return 0;
            int most = 0;
            foreach (string to in next[name].Distinct(StringComparer.Ordinal)) most = Math.Max(most, Of(to) + 1);
            open.Remove(name);
            return depth[name] = most;
        }
    }
}
