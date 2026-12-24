using Ample.Language;

namespace Ample.Engine.Segments;

// T11 step S2 (plan/pulse/parallel-planner.md 2.3 and 8): the parallel warm-up of a cold key. It is an ordering hint and nothing else: every task calls the same Entry the serial
// key pass would call, on its own front and its own PlanContext, so the chains, the ledger and the segments it makes are exactly the serial pass's, and the key asked afterwards finds them.
internal sealed partial class SegmentPlanner : IConcurrentPlanner
{
    /// <summary>One branch of a warm-up: bring the chain of a block up to a bar.</summary>
    /// <param name="Block">The block.</param>
    /// <param name="Bar">The bar whose state or key the range reads (its first bar in the block's own frames).</param>
    /// <param name="Level">0 for a block that reads no audio; one more than the highest level of what it reads.</param>
    /// <param name="Missing">How many bars of its chain are not worked out yet (at most Bar + 1).</param>
    internal sealed record WarmBranch(string Block, int Bar, int Level, int Missing);

    /// <summary>Gets how many branches this planner handed to a pool.</summary>
    public int WarmTasks => shared.Stats.WarmTasks;

    IConcurrentPlanner IConcurrentPlanner.Fork() => Fork();

    /// <inheritdoc/>
    public int WarmTo(string block, long start, long limit, PlanPool pool, PlanPriority priority, Func<bool>? isObsolete, int minBars, CancellationToken token)
    {
        ArgumentNullException.ThrowIfNull(pool);
        if (ledger is null) return 0;   // without a ledger the keys are whole-block identities: there is no chain to bring forward
        if (priority == PlanPriority.Foreground) _ = AheadBesideFollows(block, start, limit);   // the frames that wait for no follow, while the key waits
        int ticket = priority == PlanPriority.Foreground ? shared.Walk.NextTicket() : 0;   // the seek's generation, before the plan is worked out
        List<WarmBranch> plan;
        try
        {
            plan = WarmPlan(block, start, limit);
        }
        catch (Exception e) when (e is NotSupportedException or InvalidOperationException)
        {
            return 0;   // a shape the planner refuses: the serial key pass says so, in its own way
        }

        if (priority == PlanPriority.Foreground) SetWalkTarget(ticket, start, plan, isObsolete);   // a seek: the background walk works on these blocks first
        if (priority == PlanPriority.Foreground) PrefetchInstruments(plan, pool, priority, isObsolete, token);
        if (plan.Count < 2 || plan.Sum(b => b.Missing) < minBars) return 0;
        Action<Func<bool>>[] tasks = [.. plan.Select(b => (Action<Func<bool>>)(stopped => RunBranch(b, stopped, token)))];
        shared.Stats.AddWarm(tasks.Length);
        pool.Run(tasks, priority, isObsolete);
        return tasks.Length;
    }

    /// <summary>Gets the variable that turns the parallel prefetch of the instruments off ("0"), for comparisons.</summary>
    internal const string PrefetchVariable = "AMPLE_PULSE_PREFETCH";

    // an effect that keeps a state is brought forward one bar after the other, and asks for the sound under it as it goes: so one thread would make every instrument.
    // The instruments read no audio, so their segments up to the same bar are made first, all threads at once, bar by bar; the effect then finds them in the store
    private void PrefetchInstruments(List<WarmBranch> plan, PlanPool pool, PlanPriority priority, Func<bool>? isObsolete, CancellationToken token)
    {
        if (segments is null || Environment.GetEnvironmentVariable(PrefetchVariable) == "0") return;
        // only when an effect has bars to make: with its chain known (from this run or from disk) nothing asks for the sound of the whole way
        if (!plan.Any(b => !IsInstrument(b.Block) && b.Missing >= 2)) return;
        List<(string Block, int Bar)> made = [.. plan.Where(b => IsInstrument(b.Block))
            .SelectMany(b => Enumerable.Range(0, (int)Math.Min(b.Bar + 1, Length(b.Block) / Bar)).Select(k => (b.Block, k)))
            .OrderBy(x => x.k).ThenBy(x => x.Block, StringComparer.Ordinal)];
        if (made.Count < 2) return;
        pool.Run([.. made.Select(x => (Action<Func<bool>>)(stopped =>
        {
            try
            {
                _ = Fork().Range(new PlanContext(stopped, token: token), x.Block, x.Bar * (long)Bar, (x.Bar + 1) * (long)Bar);
            }
            catch (Exception e) when (e is NotSupportedException or InvalidOperationException)
            {
                // the pass that needs it says so
            }
        }))], priority, isObsolete);
    }

    // one task of the pool: its own front (restore points) and its own request, stopped when the batch is
    private void RunBranch(WarmBranch branch, Func<bool> stopped, CancellationToken token)
    {
        shared.Probe?.Invoke("warm");
        SegmentPlanner front = Fork();
        PlanContext ctx = new(stopped, token: token);
        try
        {
            front.Entry(ctx, branch.Block, branch.Bar);
        }
        catch (Exception e) when (e is NotSupportedException or InvalidOperationException)
        {
            // a block the planner cannot make: it was not asked for by this branch alone, the serial pass reports it where it needs it
        }
    }

    /// <summary>
    /// The branches of a cold key, in the order they should start. Walks the blocks under <paramref name="name"/> with the spans the key reads (the same rules as
    /// <see cref="LocalKey"/>, without the look-ahead, so a bar is never advanced that the key would not need) and keeps, per block, the latest bar any reader needs.
    /// A mixer or bus has no chain and a reverse is read mirrored (its input is needed up to the end of the span it mirrors); a block that plays its take ends the
    /// way down; every other block is one branch.
    /// </summary>
    internal List<WarmBranch> WarmPlan(string name, long a, long b)
    {
        Dictionary<string, int> bars = new(StringComparer.Ordinal), levels = new(StringComparer.Ordinal);
        HashSet<(string, long, long)> seen = [];
        int Visit(string block, long x, long y)
        {
            long length = Length(block);
            long from = Math.Max(0, x), to = Math.Min(y, length);
            if (from >= to) return -1;   // silence: the key reads nothing of it
            if (!seen.Add((block, from, to))) return levels.GetValueOrDefault(block, 0);
            int first = (int)(from / Bar), last = (int)((to + Bar - 1) / Bar);
            bars[block] = Math.Max(bars.GetValueOrDefault(block, 0), first);
            BlockNode node = Block(block);
            int level = 0;
            if (IsInstrument(block) || PlaysTake(block))
            {
                // reads no audio (a block that plays its take reads none of its inputs: with the pool on, an ample 3 song was rendered again under its takes)
            }
            else if (node.Type == "reverse")
            {
                string input = Input(node).Block;
                long n = Length(input);
                level = Math.Max(level, Visit(input, n - to, n - from) + 1);
            }
            else if (IsSumming(node))
            {
                RefuseMixShape(node);
                foreach (FromLine f in node.Froms.Where(f => !f.Disabled))
                {
                    long shift = ReadShift(node, f);
                    level = Math.Max(level, Visit(f.Block, (first * (long)Bar) - shift, (last * (long)Bar) - shift) + 1);
                }
            }
            else
            {
                long shift = Shift(node);
                long lo = (first * (long)Bar) - shift, hi = (last * (long)Bar) - shift;
                level = Math.Max(level, Visit(Input(node).Block, lo, hi) + 1);
                if (KeyOf(node) is { } key) level = Math.Max(level, Visit(key.Block, lo, hi) + 1);
            }

            levels[block] = Math.Max(levels.GetValueOrDefault(block, 0), level);
            return levels[block];
        }

        Visit(name, a, b);
        List<WarmBranch> plan = [];
        foreach ((string block, int bar) in bars)
        {
            BlockNode node = Block(block);
            if (node.Type == "reverse" || IsSumming(node) || PlaysTake(block)) continue;   // a reverse is keyed through its input; a mixer and a take keep no chain
            int held = Math.Max(shared.BarStates.TryGetValue(block, out HashChain? states) ? states.Count : 0, shared.ChainKeys.TryGetValue(block, out HashChain? keys) ? keys.Count : 0);
            if (held > bar) continue;   // already worked out
            plan.Add(new WarmBranch(block, bar, levels.GetValueOrDefault(block, 0), bar + 1 - held));
        }

        return [.. plan.OrderBy(p => p.Level).ThenByDescending(p => p.Missing).ThenBy(p => p.Block, StringComparer.Ordinal)];
    }
}
