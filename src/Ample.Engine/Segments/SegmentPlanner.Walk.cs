using System.Diagnostics;
using Ample.Language;

namespace Ample.Engine.Segments;

internal sealed partial class SegmentPlanner : IParallelWalkPlanner
{
    // how far the walk has come and which blocks it gave up on are on the ledger (StateLedger.WalkOf, shared.Walk): any front, and later any lane of the walk, reads the same numbers

    /// <summary>Gets how many bars (one block, one bar line) the background walk has taken.</summary>
    public int WalkedBars => shared.Stats.WalkedBars;

    /// <summary>Gets the transitions this planner found on disk (made by an earlier run) instead of rendering the bar.</summary>
    public int DiskTransitions => shared.Stats.DiskTransitions;

    /// <summary>Gets the blocks whose bars this planner took from the disk store (a test seam: a changed block must not be among them).</summary>
    internal IReadOnlyCollection<string> DiskSourcedBlocks => [.. shared.DiskSourced.Values.Distinct(StringComparer.Ordinal)];

    /// <summary>Gets how many instruments this planner did not have to make a twin of to know their channels, whether they seek and their longest hit (an earlier run wrote it down).</summary>
    public int DiskFacts => shared.Stats.DiskFacts;

    /// <summary>Gets how many block chains were found wrong after they came from disk, and made again from the start (a transition file that lied).</summary>
    public int ChainRepairs => shared.Stats.ChainRepairs;

    /// <summary>Gets the saved states this planner read from disk (each one checked against the hash of the ledger's chain).</summary>
    public int DiskStates => shared.Stats.DiskStates;

    /// <summary>Gets the blocks the background walk gave up on (a shape the twins cannot save), with nothing said about their sound.</summary>
    public IReadOnlyCollection<string> WalkFailed => shared.Walk.Failed;

    /// <summary>Gets the blocks the walk advances (stateful, under a master), inputs before what reads them.</summary>
    internal IReadOnlyList<string> WalkedBlocks => Graph().Blocks;

    /// <summary>Gets the bar a block's chain has reached.</summary>
    /// <param name="block">The block.</param>
    /// <returns>The bar (0 before the first step).</returns>
    internal int WalkFrontier(string block) => shared.Walk.Frontier(block);

    /// <inheritdoc/>
    public bool TargetPending
    {
        get
        {
            WalkTarget target = shared.Walk.Target;
            if (target.Needed.Count == 0) return false;
            WalkGraph graph = Graph();
            foreach ((string block, int need) in target.Needed)
            {
                if (graph.Last.TryGetValue(block, out int last) && !shared.Walk.HasFailed(block) && shared.Walk.Frontier(block) < Math.Min(need, last)) return true;
            }

            return false;
        }
    }

    /// <summary>Gets the walk's target now (epoch 0: no seek has set one).</summary>
    internal WalkTarget CurrentTarget => shared.Walk.Target;

    /// <inheritdoc/>
    public IReadOnlyList<string> WalkReads => Reach().Reads;

    /// <summary>Gets how many blocks under the masters save a state at the bar lines (the ones the walk makes checkpoints of).</summary>
    public int WalkBlocks => Reach().Blocks.Count;

    // the blocks under the masters, inputs before what reads them, and those among them that save a state at the bar lines; worked out once for the planner
    private (List<string> Reads, List<string> Blocks) Reach()
    {
        lock (shared.WalkGate)
        {
            if (shared.Reach is { } known) return known;
            List<string> order = [];
            HashSet<string> seen = new(StringComparer.Ordinal);
            void Visit(string name)
            {
                if (!seen.Add(name) || !doc.Blocks.Any(b => b.Name == name)) return;
                // a block that plays its take reads nothing under it: what is under it is not walked (the session may not even hold those takes)
                if (Takes is null || !Takes.ContainsKey(name))
                {
                    foreach (FromLine from in doc.Blocks.Single(b => b.Name == name).Froms) Visit(from.Block);
                }

                order.Add(name);
            }

            foreach (BlockNode master in doc.Blocks.Where(b => b.Type == "master")) Visit(master.Name);
            List<string> stateful = [];
            foreach (string name in order)
            {
                try
                {
                    if (IsStateful(name)) stateful.Add(name);
                }
                catch (Exception e) when (e is NotSupportedException or InvalidOperationException)
                {
                    shared.Walk.Fail(name);
                }
            }

            return (shared.Reach = (order, stateful)).Value;
        }
    }

    /// <summary>
    /// What the walk knows of the graph, worked out once: the walked blocks (inputs before what reads them), the last bar of each (the state at the start of the block's last
    /// bar is the last one a key or a segment asks for), and for each the nearest stateful blocks it reads, through the blocks that keep no state. A dependency behind a
    /// <c>reverse</c> is <c>Full</c>: the reverse reads its input mirrored, so the input must be walked to its last bar first.
    /// </summary>
    /// <param name="Blocks">The walked blocks.</param>
    /// <param name="Last">Block to its last bar.</param>
    /// <param name="Deps">Block to the stateful blocks it reads.</param>
    internal sealed record WalkGraph(IReadOnlyList<string> Blocks, IReadOnlyDictionary<string, int> Last, IReadOnlyDictionary<string, (string Block, bool Full)[]> Deps);

    private WalkGraph Graph()
    {
        lock (shared.WalkGate)
        {
            if (shared.Graph is { } known) return known;
            List<string> blocks = Reach().Blocks;
            Dictionary<string, int> last = new(StringComparer.Ordinal);
            List<string> walked = [];
            foreach (string name in blocks)
            {
                try
                {
                    last[name] = (int)((Length(name) + Bar - 1) / Bar) - 1;
                    walked.Add(name);
                }
                catch (Exception e) when (e is NotSupportedException or InvalidOperationException)
                {
                    shared.Walk.Fail(name);
                }
            }

            HashSet<string> stateful = new(walked, StringComparer.Ordinal), names = new(doc.Blocks.Select(b => b.Name), StringComparer.Ordinal);
            Dictionary<string, (string, bool)[]> deps = new(StringComparer.Ordinal);
            foreach (string name in walked)
            {
                List<(string, bool)> found = [];
                HashSet<(string, bool)> seen = [];
                void Visit(string block, bool full)
                {
                    foreach (FromLine from in Block(block).Froms)
                    {
                        string u = from.Block;
                        if (!names.Contains(u)) continue;
                        bool through = full || Block(u).Type == "reverse";
                        if (!seen.Add((u, through))) continue;
                        if (stateful.Contains(u)) found.Add((u, through));
                        else Visit(u, through);
                    }
                }

                Visit(name, false);
                deps[name] = [.. found];
            }

            return shared.Graph = new WalkGraph(walked, last, deps);
        }
    }

    /// <summary>Gets how many bytes of samples the walk's own segment store may hold (the walk reads each input bar once or a few times in a row; nothing it makes is for playing).</summary>
    internal const long WalkStoreBytes = 192L << 20;

    // the store a request's segments go through: the main one, or for the walk its own small one
    private SegmentStore StoreOf(PlanContext ctx)
    {
        if (!ctx.Walking) return segments!;
        lock (shared.WalkGate) return shared.WalkStore ??= segments!.Scratch(WalkStoreBytes);
    }

    // is the block-bar ready: the block is not in flight and the blocks it reads have come far enough that advancing it does not make them inline (an ordering hint: a block
    // that was not ready is still correct, it is advanced under its chain gate by whoever needs it)
    private static bool WalkReady(WalkGraph graph, WalkProgress walk, string name, int at)
    {
        foreach ((string u, bool full) in graph.Deps[name])
        {
            if (walk.HasFailed(u) || !graph.Last.TryGetValue(u, out int lastU)) continue;
            if (walk.Frontier(u) < (full ? lastU : Math.Min(at + 1, lastU))) return false;
        }

        return true;
    }

    // takes the next block-bar for a lane (and claims the block): the blocks the target needs first, the one with the longest way to go first; then the others, the furthest behind first
    private string? PickWalk(out int at, out bool finished)
    {
        WalkGraph graph = Graph();
        WalkProgress walk = shared.Walk;
        at = 0;
        finished = true;
        lock (walk.PickLock)
        {
            WalkTarget target = walk.Target;
            string? best = null;
            int bestTier = 2, bestRank = 0, bestAt = 0;
            foreach (string name in graph.Blocks)
            {
                if (walk.HasFailed(name)) continue;
                int frontier = walk.Frontier(name);
                if (frontier >= graph.Last[name]) continue;
                finished = false;
                if (walk.IsInFlight(name) || !WalkReady(graph, walk, name, frontier)) continue;
                int tier = 1, rank = frontier;
                if (target.Needed.TryGetValue(name, out int need) && frontier < need)
                {
                    tier = 0;
                    rank = frontier - need;   // the longest way to go first
                }

                if (best is null || tier < bestTier || (tier == bestTier && (rank < bestRank || (rank == bestRank && string.CompareOrdinal(name, best) < 0))))
                {
                    best = name;
                    bestTier = tier;
                    bestRank = rank;
                    bestAt = frontier;
                }
            }

            if (best is not null)
            {
                walk.Claim(best);
                at = bestAt;
            }

            return best;
        }
    }

    // one bar of a claimed block on this front; the claim is let go at the end
    private bool AdvanceWalk(string name, int at, Func<bool>? isObsolete, CancellationToken cancel)
    {
        WalkProgress walk = shared.Walk;
        try
        {
            shared.Probe?.Invoke("walk:" + name);
            BarState(new PlanContext(isObsolete, walking: true, token: cancel), name, at + 1);
            shared.Stats.AddWalkedBar();
            return true;
        }
        catch (Exception e) when (e is NotSupportedException or InvalidOperationException)
        {
            walk.Fail(name);   // the planner refuses this shape (as its keys do): the others go on
            return false;
        }
        finally
        {
            walk.Release(name);
        }
    }

    /// <inheritdoc/>
    public bool WalkOne(Func<bool>? isObsolete, CancellationToken cancel)
    {
        if (ledger is null || segments is null) throw new InvalidOperationException("a checkpoint walk needs a ledger and a segment store");
        string? name = PickWalk(out int at, out bool finished);
        if (name is null)
        {
            if (!finished) Thread.Sleep(1);   // blocks are left but a lane of another front has them in hand
            return !finished;
        }

        AdvanceWalk(name, at, isObsolete, cancel);
        return true;
    }

    /// <inheritdoc/>
    public int WalkLane(Func<bool> drop, Func<bool> pause, TimeSpan slice, CancellationToken cancel, out bool finished)
    {
        if (ledger is null || segments is null) throw new InvalidOperationException("a checkpoint walk needs a ledger and a segment store");
        finished = false;
        SegmentPlanner front = Fork();   // restore points of its own; the chains, the ledger and the claims are the shared ones
        long end = Stopwatch.GetTimestamp() + (long)(slice.TotalSeconds * Stopwatch.Frequency);
        int taken = 0;
        while (!drop() && !pause() && Stopwatch.GetTimestamp() < end)
        {
            string? name = PickWalk(out int at, out bool done);
            if (name is null)
            {
                finished = done;
                break;
            }

            if (front.AdvanceWalk(name, at, drop, cancel)) taken++;
        }

        return taken;
    }

    /// <inheritdoc/>
    public int Retarget(string block, long start, long limit)
    {
        if (ledger is null) return 0;
        int ticket = shared.Walk.NextTicket();   // before the plan is worked out: a request that began later is the newer one
        try
        {
            return SetWalkTarget(ticket, start, WarmPlan(block, start, limit), null);
        }
        catch (Exception e) when (e is NotSupportedException or InvalidOperationException)
        {
            return 0;   // a shape the planner refuses: the serial key pass says so, in its own way
        }
    }

    // the blocks of a cold key's plan, each with the bar its key reads, become the walk's target unless a newer request published first or nobody waits for this one any more;
    // the playhead goes there too, so eviction keeps the neighbourhood of the target
    private int SetWalkTarget(int ticket, long start, List<WarmBranch> plan, Func<bool>? isObsolete)
    {
        // an empty plan is a target too: the newest seek has nothing missing, so an older one that is waited for no more must not go on
        if (ledger is null || (isObsolete is not null && isObsolete())) return 0;
        int bar = (int)(start / Bar);
        shared.Probe?.Invoke("target");
        if (!shared.Walk.SetTarget(ticket, bar, plan.ToDictionary(b => b.Block, b => b.Bar, StringComparer.Ordinal))) return 0;
        ledger.Playhead = bar;
        return ticket;
    }
}
