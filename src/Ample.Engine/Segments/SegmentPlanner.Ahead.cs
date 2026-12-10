using System.Runtime.ExceptionServices;
using Ample.Language;

namespace Ample.Engine.Segments;

/// <summary>
/// Before a range is made, the segments it will read are made level by level through the graph: blocks that do not feed each other at the same time. The range is then
/// made as always and finds them in the store, so what is made and how is unchanged; only the order and the threads differ.
/// </summary>
internal sealed partial class SegmentPlanner
{
    /// <summary>Gets how many blocks are made at once ahead of a request (below 2: none, everything is made where it is read).</summary>
    public int AheadThreads { get; init; }

    private void MakeAhead(string name, long a, long b, Func<bool>? obsolete, CancellationToken token)
    {
        foreach (IGrouping<int, (string Block, int Bar, int Level)> level in ReadsOf(name, a, b).Where(r => r.Block != name).GroupBy(r => r.Level).OrderBy(g => g.Key))
        {
            // one block's bars stay on one thread and in order: its state goes on from bar to bar
            var blocks = level.GroupBy(r => r.Block, StringComparer.Ordinal).ToArray();
            try
            {
                Parallel.ForEach(blocks, new ParallelOptions { MaxDegreeOfParallelism = AheadThreads, CancellationToken = token }, block =>
                {
                    SegmentPlanner front = Fork();
                    PlanContext ctx = new(obsolete, token: token);
                    foreach ((string _, int bar, int _) in block.OrderBy(r => r.Bar))
                    {
                        try
                        {
                            _ = front.Range(ctx, block.Key, bar * (long)Bar, (bar + 1) * (long)Bar);
                        }
                        catch (Exception e) when (e is NotSupportedException or InvalidOperationException)
                        {
                            return;   // the request itself comes to it and says so
                        }
                    }
                });
            }
            catch (AggregateException e) when (e.InnerExceptions.Count > 0)
            {
                ExceptionDispatchInfo.Capture(e.InnerExceptions[0]).Throw();   // as the same failure in the request itself would be
            }
        }
    }

    // every whole bar of every block that making [a, b) of a block reads, by the same rules as LocalKey (look-ahead included), with the block's level in the graph
    private List<(string Block, int Bar, int Level)> ReadsOf(string name, long a, long b)
    {
        Dictionary<string, int> levels = new(StringComparer.Ordinal);
        HashSet<(string Block, int Bar)> bars = [];
        int Visit(string block, long x, long y)
        {
            long length = Length(block);
            long from = Math.Max(0, x), to = Math.Min(y, length);
            int level = levels.GetValueOrDefault(block, 0);
            if (from >= to) return level - 1;
            BlockNode node = Block(block);
            for (int bar = (int)(from / Bar); bar <= (int)((to - 1) / Bar); bar++)
            {
                if (!bars.Add((block, bar)) || IsInstrument(block)) continue;
                long first = bar * (long)Bar, last = first + Bar;
                if (node.Type == "reverse")
                {
                    long n = Length(Input(node).Block);
                    level = Math.Max(level, Visit(Input(node).Block, n - last, n - first) + 1);
                }
                else if (IsSumming(node))
                {
                    foreach (FromLine f in node.Froms.Where(f => !f.Disabled))
                    {
                        long shift = ReadShift(node, f);
                        level = Math.Max(level, Visit(f.Block, first - shift, last - shift) + 1);
                    }
                }
                else
                {
                    long shift = Shift(node), end = last - shift + LatencyOf(block);
                    level = Math.Max(level, Visit(Input(node).Block, first - shift, end) + 1);
                    if (KeyOf(node) is { } key) level = Math.Max(level, Visit(key.Block, first - shift, end) + 1);
                }
            }

            levels[block] = Math.Max(levels.GetValueOrDefault(block, 0), level);
            return levels[block];
        }

        Visit(name, a, b);
        return [.. bars.Where(r => (r.Bar + 1) * (long)Bar <= Length(r.Block)).Select(r => (r.Block, r.Bar, levels.GetValueOrDefault(r.Block, 0)))];
    }
}
