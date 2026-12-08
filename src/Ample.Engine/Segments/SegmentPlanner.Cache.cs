using System.Globalization;
using Ample.Language;

namespace Ample.Engine.Segments;

internal sealed partial class SegmentPlanner
{
    /// <summary>
    /// What a block's SEGMENTS depend on, for this first step the whole-block identity (local-in-time keys are a later step): the chain identity (type, values, instrument,
    /// notes, input), the take's length (a reverse reads it), the song's bars and rate (the effects' timing) and, for the master, where its input sits on the song's time.
    /// </summary>
    public string SegmentKey(string name)
    {
        BlockNode block = Block(name);
        long shift = block.Type == "master" ? PlacedShift(block, Input(block)) : 0;
        return string.Create(CultureInfo.InvariantCulture, $"{ChainIdentity(name)}|len={Length(name)}|bars={songBars}|rate={Rate}|shift={shift}");
    }

    // a range of an effect or the master through the store: held segments serve what they cover, the gaps are made once per canonical segment and published when exact
    private short[][] Cached(PlanContext ctx, string name, long a, long b)
    {
        if (ledger is not null) return CachedLocal(ctx, name, a, b);
        SegmentStore store = StoreOf(ctx);
        SegmentRange span = store.Aligned(a, b);
        if (span.End > Length(name)) return Compute(ctx, name, a, b);   // a partial last bar is not on the grid: not cached in this step
        string key = SegmentKey(name);
        short[][] y = [new short[b - a], new short[b - a]];
        if (store.TryRead(key, a, b, y)) return y;
        long cursor = a;
        foreach (SegmentRange gap in store.Missing(key, span.Start, span.End))
        {
            long from = Math.Max(gap.Start, a), to = Math.Min(gap.End, b);
            if (from >= to) continue;
            if (cursor < from && !store.TryRead(key, cursor, from, y, (int)(cursor - a))) return Compute(ctx, name, a, b);   // evicted in between: just make it
            foreach (SegmentRange seg in store.Cover(gap.Start, gap.End))
            {
                short[][] made = store.GetOrMake(key, seg.Start, seg.End, () => MakeSegment(ctx, name, seg), ctx.Obsolete, ctx.Token);
                long lo = Math.Max(seg.Start, a), hi = Math.Min(seg.End, b);
                for (int c = 0; c < 2; c++)
                {
                    if (lo < hi) Array.Copy(made[c], lo - seg.Start, y[c], lo - a, hi - lo);
                }
            }

            cursor = to;
        }

        if (cursor < b && !store.TryRead(key, cursor, b, y, (int)(cursor - a))) return Compute(ctx, name, a, b);
        return y;
    }

    // exact only when no instrument and no effect under it started from a warm-up (Approximate, EffectsApproximate); what is not exact is returned but not stored
    // what this request did while it made the segment (its own counters, not a difference of the planner's totals, which other requests move too)
    private SegmentMade MakeSegment(PlanContext ctx, string name, SegmentRange seg)
    {
        long approximate = ctx.Approximations, frames = ctx.Frames;
        shared.Stats.MadeSegments.Add((name, (int)(seg.Start / Bar)));
        short[][] result = Compute(ctx, name, seg.Start, seg.End);
        return new SegmentMade(result, ctx.Frames - frames, ctx.Approximations == approximate);
    }
}
