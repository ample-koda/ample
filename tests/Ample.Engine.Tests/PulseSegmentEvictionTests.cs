using Xunit.Abstractions;
using P = Ample.Core.Tests.PulseSegmentPlannerTests;

namespace Ample.Core.Tests;

/// <summary>
/// Phase 4: the eviction policy of the segment store under a budget that is too small for the working set, on the test planner with real chains. The same sequence of
/// requests (a loop of 4 bars, seeks to three other places, the loop again, ...) runs with a least recently used store and with a cost-aware one, and every range is compared
/// bit for bit with Build's take; the frames that had to be made again, the hits and the evictions are printed. Only exactness and the budget are asserted: which policy wins
/// is a measurement of this song, not a rule.
/// </summary>
[Collection("Performance")]   // alone: it takes gigabytes
public sealed class PulseSegmentEvictionTests(ITestOutputHelper output)
{
    private const int Bars = 32;
    private static readonly int[] Chains = [0, 2, 3, 5, 6, 7];   // reverb and delay chains, a reverse, a compressor: different costs per byte

    private sealed record Outcome(long Recomputed, long Hits, long Partial, long Misses, long Evictions, long EvictedCost, long Peak);

    private Outcome Run(string label, PulseSegmentCacheTests.Song song, Checkpoints checkpoints, long budget, SegmentEviction policy, (string Label, long A, long B)[] steps)
    {
        SegmentStore store = new(budget, P.Bar, eviction: policy);
        Planner planner = new(EngineRig.Spec, song.Doc, song.Notes, Bars, P.FromStart, Start.Checkpoint, checkpoints, store);
        foreach ((string step, long a, long b) in steps)
        {
            foreach (int c in Chains) Assert.Equal(0, P.Differ(planner.Range(song.Ends[c], a, b), song.Wanted[c], a, b));
            Assert.True(store.Stats().BytesHeld <= budget);
        }

        SegmentStoreStats s = store.Stats();
        Outcome result = new(planner.Frames, s.Hits, s.PartialHits, s.Misses, s.Evictions, s.EvictedCostFrames, s.PeakBytes);
        output.WriteLine($"{label}: recomputed {result.Recomputed} frames; hits {result.Hits}, partial {result.Partial}, misses {result.Misses}; evictions {result.Evictions} "
            + $"(cost {result.EvictedCost} frames); peak {result.Peak / 1048576.0:0.0} MiB of a {budget / 1048576.0:0.0} MiB budget; all {steps.Length * Chains.Length} ranges bit for bit");
        return result;
    }

    [Fact]
    [Trait("Speed", "Slow")]
    public async Task A_loop_and_seeks_under_half_the_needed_budget_with_least_recently_used_and_with_cost_aware_eviction_stay_exact()
    {
        using EngineRig rig = await EngineRig.CreateAsync();
        PulseSegmentCacheTests.Song song = await PulseSegmentCacheTests.BuildAsync(rig, PulseSegmentCacheTests.TwentyChains("Am F C G", out List<string> ends), ends);
        string[] blocks = [.. Chains.SelectMany(c => new[] { $"i{c}" }.Concat(song.Doc.Blocks.Where(b => b.Name.StartsWith($"c{c}e", StringComparison.Ordinal)).Select(b => b.Name)))];
        Checkpoints checkpoints = PulseSegmentCacheTests.MakeAll(song, blocks);
        long loopA = P.Bar * 20L, loopB = P.Bar * 24L;
        (string, long, long)[] steps =
        [
            ("loop", loopA, loopB), ("seek bar 5", P.Bar * 4L, P.Bar * 5L), ("seek bar 13", P.Bar * 12L, P.Bar * 13L), ("seek bar 29", P.Bar * 28L, P.Bar * 29L),
            ("loop", loopA, loopB), ("seek bar 5", P.Bar * 4L, P.Bar * 5L), ("seek bar 13", P.Bar * 12L, P.Bar * 13L), ("seek bar 29", P.Bar * 28L, P.Bar * 29L),
            ("loop", loopA, loopB), ("seek bar 13", P.Bar * 12L, P.Bar * 13L), ("loop", loopA, loopB),
        ];

        Outcome all = Run("unlimited budget (what the sequence needs)", song, checkpoints, 2L << 30, SegmentEviction.LeastRecentlyUsed, steps);
        long budget = all.Peak / 2;
        Assert.Equal(0, all.Evictions);
        Outcome lru = Run("half of it, least recently used", song, checkpoints, budget, SegmentEviction.LeastRecentlyUsed, steps);
        Outcome cost = Run("half of it, cost aware", song, checkpoints, budget, SegmentEviction.CostAware, steps);
        Assert.True(lru.Evictions > 0 && cost.Evictions > 0, "the budget is tight enough to evict");
        Assert.True(lru.Recomputed >= all.Recomputed && cost.Recomputed >= all.Recomputed, "a smaller budget never makes less");
        output.WriteLine($"cost aware against least recently used: {cost.Recomputed - lru.Recomputed:+#;-#;0} recomputed frames, {cost.Hits - lru.Hits:+#;-#;0} hits, "
            + $"{cost.Evictions - lru.Evictions:+#;-#;0} evictions");
    }
}
