using System.Runtime.ExceptionServices;
using Ample.Language;

namespace Ample.Engine.Segments;

/// <summary>
/// The inputs of a summing block worked out side by side: a mixer's inputs are chains that meet only in its sum (whole numbers, so any order gives the same sum) and
/// in its key (built in their order afterwards), so each can go to a front of its own. Only on an exact request of a planner that may use threads (AheadThreads).
/// </summary>
internal sealed partial class SegmentPlanner
{
    // what each input of lines gives (work gets the front, the context and the index), in the order of lines; side by side on fronts of their own while the
    // planner's thread budget has room (shared by every front and every depth, so a mixer under a mixer takes what is left), one after the other otherwise
    private T[] EachInput<T>(PlanContext ctx, FromLine[] lines, Func<SegmentPlanner, PlanContext, int, T> work)
    {
        T[] made = new T[lines.Length];
        int extra = ctx.Adaptive is null && lines.Length > 1 ? Reserve(lines.Length - 1) : 0;
        if (extra == 0)
        {
            for (int i = 0; i < lines.Length; i++) made[i] = work(this, ctx, i);
            return made;
        }

        PlanContext[] subs = new PlanContext[lines.Length];
        Exception?[] failed = new Exception?[lines.Length];
        try
        {
            Parallel.For(0, lines.Length, new ParallelOptions { MaxDegreeOfParallelism = extra + 1 }, i =>
            {
                PlanContext sub = subs[i] = new PlanContext(ctx.Obsolete, ctx.Walking, ctx.Token) { Depth = ctx.Depth };
                try
                {
                    made[i] = work(Fork(), sub, i);
                }
                catch (Exception e)
                {
                    failed[i] = e;
                }
            });
        }
        finally
        {
            Interlocked.Add(ref shared.SideBySideThreads, -extra);
            foreach (PlanContext? sub in subs)
            {
                if (sub is null) continue;
                ctx.Approximate += sub.Approximate;
                ctx.EffectsApproximate += sub.EffectsApproximate;
                ctx.InstrumentFrames += sub.InstrumentFrames;
                ctx.EffectFrames += sub.EffectFrames;
            }
        }

        // the failure one after the other would have met first: the first input's, a cancellation only when no input failed otherwise
        if ((failed.FirstOrDefault(e => e is not null and not OperationCanceledException) ?? failed.FirstOrDefault(e => e is not null)) is { } first)
        {
            ExceptionDispatchInfo.Capture(first).Throw();
        }

        shared.Probe?.Invoke("side by side");
        return made;
    }

    // takes up to wanted threads from the budget (AheadThreads - 1 beside the caller's), or none
    private int Reserve(int wanted)
    {
        int budget = AheadThreads - 1;
        if (budget < 1) return 0;
        while (true)
        {
            int used = Volatile.Read(ref shared.SideBySideThreads), take = Math.Min(wanted, budget - used);
            if (take <= 0) return 0;
            if (Interlocked.CompareExchange(ref shared.SideBySideThreads, used + take, used) == used) return take;
        }
    }
}
