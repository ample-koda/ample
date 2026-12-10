
namespace Ample.Core.Tests;

/// <summary>Phase 4 of plan/pulse/segments-on-demand.md: the exact segment store on its own (no song, no renderer), with samples that name the frame they belong to.</summary>
public sealed class SegmentStoreTests
{
    private const long Bar = 100;   // frames in a small test bar

    private static short Value(long frame, int channel, int tag) => unchecked((short)((frame * 31) + (channel * 7) + (tag * 1009)));

    // a segment whose every sample is a function of its absolute frame, so any slice can be checked
    private static short[][] Ramp(long start, long end, int tag = 0, int channels = 2)
    {
        short[][] x = new short[channels][];
        for (int c = 0; c < channels; c++)
        {
            x[c] = new short[end - start];
            for (long i = start; i < end; i++) x[c][i - start] = Value(i, c, tag);
        }

        return x;
    }

    private static void AssertRamp(short[][] got, long start, long end, int tag = 0)
    {
        Assert.Equal(2, got.Length);
        for (int c = 0; c < 2; c++)
        {
            Assert.Equal(end - start, got[c].LongLength);
            for (long i = start; i < end; i++) Assert.Equal(Value(i, c, tag), got[c][i - start]);
        }
    }

    private static short[][] Empty(long frames) => [new short[frames], new short[frames]];

    private static long Bytes(long bars) => bars * Bar * 2 * sizeof(short);

    [Fact]
    public void A_request_inside_a_larger_segment_is_a_slice_of_it()
    {
        SegmentStore store = new(Bytes(100), Bar);
        Assert.True(store.Publish("k", 0, 4 * Bar, Ramp(0, 4 * Bar), 4 * Bar));
        short[][] got = Empty(150);
        Assert.True(store.TryRead("k", Bar + 30, Bar + 180, got));
        AssertRamp(got, Bar + 30, Bar + 180);
        SegmentStoreStats s = store.Stats();
        Assert.Equal(1, s.Hits);
        Assert.Equal(150, s.FramesServed);
    }

    [Fact]
    public void A_request_over_several_smaller_segments_is_their_concatenation_at_the_destination_offset()
    {
        SegmentStore store = new(Bytes(100), Bar);
        Assert.True(store.Publish("k", 0, Bar, Ramp(0, Bar), Bar));
        Assert.True(store.Publish("k", Bar, 2 * Bar, Ramp(Bar, 2 * Bar), Bar));
        Assert.True(store.Publish("k", 2 * Bar, 4 * Bar, Ramp(2 * Bar, 4 * Bar), 2 * Bar));
        short[][] got = Empty(10 + (3 * Bar));
        Assert.True(store.TryRead("k", 50, 50 + (3 * Bar), got, 10));
        short[][] inner = [got[0][10..], got[1][10..]];
        AssertRamp(inner, 50, 50 + (3 * Bar));
        Assert.All(got, c => Assert.All(c[..10], v => Assert.Equal(0, v)));   // the offset is respected, nothing in front is written
    }

    [Fact]
    public void Overlapping_segments_are_harmless_and_a_contained_publish_is_skipped()
    {
        SegmentStore store = new(Bytes(100), Bar);
        Assert.True(store.Publish("k", 0, Bar, Ramp(0, Bar), Bar));
        Assert.True(store.Publish("k", 0, 2 * Bar, Ramp(0, 2 * Bar), 2 * Bar));   // overlaps the first
        Assert.False(store.Publish("k", Bar, 2 * Bar, Ramp(Bar, 2 * Bar), Bar));   // already inside the second
        SegmentStoreStats s = store.Stats();
        Assert.Equal(2, s.Segments);
        Assert.Equal(1, s.Duplicates);
        Assert.Equal(Bytes(3), s.BytesHeld);
        short[][] got = Empty(2 * Bar);
        Assert.True(store.TryRead("k", 0, 2 * Bar, got));
        AssertRamp(got, 0, 2 * Bar);
    }

    [Fact]
    public void A_request_that_is_not_fully_covered_is_a_miss_that_copies_nothing_and_Missing_names_the_gaps()
    {
        SegmentStore store = new(Bytes(100), Bar);
        store.Publish("k", 0, Bar, Ramp(0, Bar), Bar);
        store.Publish("k", 2 * Bar, 3 * Bar, Ramp(2 * Bar, 3 * Bar), Bar);
        short[][] got = Empty(3 * Bar);
        Assert.False(store.TryRead("k", 0, 3 * Bar, got));   // the gap in the middle
        Assert.All(got, c => Assert.All(c, v => Assert.Equal(0, v)));
        Assert.False(store.TryRead("k", 10 * Bar, 11 * Bar, Empty(Bar)));   // nothing there at all
        Assert.False(store.TryRead("other", 0, Bar, Empty(Bar)));
        SegmentStoreStats s = store.Stats();
        Assert.Equal(0, s.Hits);
        Assert.Equal(1, s.PartialHits);
        Assert.Equal(2, s.Misses);
        Assert.Equal(0, s.FramesServed);
        Assert.Equal([new SegmentRange(Bar, 2 * Bar), new SegmentRange(3 * Bar, 5 * Bar)], store.Missing("k", 0, 5 * Bar));
        Assert.Empty(store.Missing("k", 20, Bar - 5));
        Assert.Equal([new SegmentRange(0, 50)], store.Missing("other", 0, 50));
    }

    [Fact]
    public void Different_content_keys_over_the_same_frames_are_never_mixed()
    {
        SegmentStore store = new(Bytes(100), Bar);
        store.Publish("before", 0, Bar, Ramp(0, Bar, tag: 1), Bar);
        store.Publish("after", 0, Bar, Ramp(0, Bar, tag: 2), Bar);
        short[][] a = Empty(Bar), b = Empty(Bar);
        Assert.True(store.TryRead("before", 0, Bar, a));
        Assert.True(store.TryRead("after", 0, Bar, b));
        AssertRamp(a, 0, Bar, 1);
        AssertRamp(b, 0, Bar, 2);
    }

    [Fact]
    public void Only_segments_on_the_dyadic_grid_of_bars_can_be_published()
    {
        SegmentStore store = new(Bytes(100), Bar, maxSegmentBars: 8);
        Assert.ThrowsAny<ArgumentException>(() => store.Publish("k", Bar, 3 * Bar, Ramp(Bar, 3 * Bar), 0));   // 2 bars at an odd bar
        Assert.ThrowsAny<ArgumentException>(() => store.Publish("k", 0, 3 * Bar, Ramp(0, 3 * Bar), 0));   // 3 bars is not 2^j
        Assert.ThrowsAny<ArgumentException>(() => store.Publish("k", 0, 16 * Bar, Ramp(0, 16 * Bar), 0));   // over the maximum
        Assert.ThrowsAny<ArgumentException>(() => store.Publish("k", 50, Bar + 50, Ramp(50, Bar + 50), 0));   // not on a bar line
        Assert.ThrowsAny<ArgumentException>(() => store.Publish("k", 0, Bar, Ramp(0, Bar - 1), 0));   // the wrong number of samples
        Assert.ThrowsAny<ArgumentException>(() => store.Publish("k", 0, Bar, [], 0));   // no channel
        Assert.True(store.Publish("k", 4 * Bar, 8 * Bar, Ramp(4 * Bar, 8 * Bar), 0));
        Assert.Equal(1, store.Stats().Segments);
    }

    [Fact]
    public void Cover_splits_a_bar_range_into_the_largest_aligned_segments()
    {
        SegmentStore store = new(Bytes(100), Bar, maxSegmentBars: 8);
        Assert.Equal([new SegmentRange(Bar, 2 * Bar), new SegmentRange(2 * Bar, 4 * Bar), new SegmentRange(4 * Bar, 6 * Bar), new SegmentRange(6 * Bar, 7 * Bar)], store.Cover(Bar, 7 * Bar));
        Assert.Equal([new SegmentRange(0, 8 * Bar), new SegmentRange(8 * Bar, 16 * Bar)], store.Cover(0, 16 * Bar));
        Assert.Equal([new SegmentRange(20 * Bar, 21 * Bar)], store.Cover(20 * Bar, 21 * Bar));
        Assert.Empty(store.Cover(3 * Bar, 3 * Bar));
        Assert.Equal(new SegmentRange(2 * Bar, 5 * Bar), store.Aligned((2 * Bar) + 5, (4 * Bar) + 1));
        Assert.Equal(new SegmentRange(2 * Bar, 4 * Bar), store.Aligned(2 * Bar, 4 * Bar));
        Assert.ThrowsAny<ArgumentException>(() => store.Cover(5, Bar));
        foreach (SegmentRange r in store.Cover(Bar, 63 * Bar))
        {
            long bars = r.Length / Bar;
            Assert.Equal(0, bars & (bars - 1));
            Assert.Equal(0, r.Start % r.Length);
        }
    }

    [Fact]
    public void The_budget_evicts_the_least_recently_used_segment_and_the_bytes_never_pass_it()
    {
        SegmentStore store = new(Bytes(3), Bar);
        store.Publish("a", 0, Bar, Ramp(0, Bar), 11);
        store.Publish("b", 0, Bar, Ramp(0, Bar), 22);
        store.Publish("c", 0, Bar, Ramp(0, Bar), 33);
        Assert.Equal(Bytes(3), store.Stats().BytesHeld);
        Assert.True(store.TryRead("a", 0, Bar, Empty(Bar)));   // a is now the newest, b the oldest
        Assert.True(store.Publish("d", 0, Bar, Ramp(0, Bar), 44));
        SegmentStoreStats s = store.Stats();
        Assert.Equal(1, s.Evictions);
        Assert.Equal(Bytes(3), s.BytesHeld);
        Assert.Equal(Bytes(3), s.PeakBytes);
        Assert.Equal(3, s.Segments);
        Assert.Equal(11 + 22 + 33 + 44, s.CostFramesPublished);
        Assert.False(store.TryRead("b", 0, Bar, Empty(Bar)));   // b went
        Assert.True(store.TryRead("a", 0, Bar, Empty(Bar)));
        Assert.True(store.TryRead("c", 0, Bar, Empty(Bar)));
        Assert.True(store.TryRead("d", 0, Bar, Empty(Bar)));
        // a segment larger than the whole budget is refused and evicts nothing
        Assert.False(store.Publish("big", 0, 4 * Bar, Ramp(0, 4 * Bar), 1));
        Assert.Equal(1, store.Stats().TooLarge);
        Assert.Equal(1, store.Stats().Evictions);
        // a bigger one evicts as many as it needs
        SegmentStore two = new(Bytes(3), Bar);
        two.Publish("a", 0, Bar, Ramp(0, Bar), 1);
        two.Publish("b", 0, Bar, Ramp(0, Bar), 1);
        two.Publish("c", 0, Bar, Ramp(0, Bar), 1);
        Assert.True(two.Publish("w", 0, 2 * Bar, Ramp(0, 2 * Bar), 1));
        Assert.Equal(2, two.Stats().Evictions);
        Assert.Equal(Bytes(3), two.Stats().BytesHeld);
    }

    [Fact]
    public void Invalidate_drops_one_key_and_leaves_the_others()
    {
        SegmentStore store = new(Bytes(100), Bar);
        store.Publish("old", 0, Bar, Ramp(0, Bar), 1);
        store.Publish("old", Bar, 2 * Bar, Ramp(Bar, 2 * Bar), 1);
        store.Publish("keep", 0, Bar, Ramp(0, Bar, 5), 1);
        Assert.Equal(Bytes(2), store.Invalidate("old"));
        Assert.Equal(0, store.Invalidate("old"));
        SegmentStoreStats s = store.Stats();
        Assert.Equal(Bytes(1), s.BytesHeld);
        Assert.Equal(1, s.Segments);
        Assert.Equal(2, s.Invalidated);
        Assert.False(store.TryRead("old", 0, Bar, Empty(Bar)));
        short[][] got = Empty(Bar);
        Assert.True(store.TryRead("keep", 0, Bar, got));
        AssertRamp(got, 0, Bar, 5);
    }

    [Fact]
    public void The_store_keeps_its_own_copy_and_gives_out_copies()
    {
        SegmentStore store = new(Bytes(100), Bar);
        short[][] source = Ramp(0, Bar);
        store.Publish("k", 0, Bar, source, 1);
        source[0][5] = 12345;   // the producer reuses its buffer
        short[][] first = store.GetOrMake("k", 0, Bar, () => throw new InvalidOperationException("held"));
        AssertRamp(first, 0, Bar);
        first[1][7] = 999;   // the consumer changes what it got
        AssertRamp(store.GetOrMake("k", 0, Bar, () => throw new InvalidOperationException("held")), 0, Bar);
    }

    [Fact]
    public void A_result_that_is_not_exact_is_returned_but_never_stored()
    {
        SegmentStore store = new(Bytes(100), Bar);
        int made = 0;
        for (int i = 0; i < 2; i++)
        {
            short[][] got = store.GetOrMake("k", 0, Bar, () =>
            {
                made++;
                return new SegmentMade(Ramp(0, Bar), Bar, Exact: false);
            });
            AssertRamp(got, 0, Bar);
        }

        Assert.Equal(2, made);
        SegmentStoreStats s = store.Stats();
        Assert.Equal(2, s.NotExact);
        Assert.Equal(0, s.Segments);
        Assert.Equal(0, s.FramesPublished);
        Assert.Equal([new SegmentRange(0, Bar)], store.Missing("k", 0, Bar));
    }

    [Fact]
    public void GetOrMake_serves_from_smaller_held_segments_without_making_anything()
    {
        SegmentStore store = new(Bytes(100), Bar);
        store.Publish("k", 0, Bar, Ramp(0, Bar), 1);
        store.Publish("k", Bar, 2 * Bar, Ramp(Bar, 2 * Bar), 1);
        short[][] got = store.GetOrMake("k", 0, 2 * Bar, () => throw new InvalidOperationException("covered by two halves"));
        AssertRamp(got, 0, 2 * Bar);
        Assert.Equal(1, store.Stats().Hits);
    }

    [Fact]
    public async Task Producers_of_the_same_range_in_parallel_make_it_once()
    {
        SegmentStore store = new(Bytes(100), Bar);
        int made = 0, started = 0;
        // Every producer is on a thread of its own and the one that makes waits until all eight have started, so the other seven are at the claim (or about to be) while the
        // segment is still unpublished. A fixed sleep was not enough on a loaded machine: a late producer found the published segment on its fast path and no one counted a wait.
        Task<short[][]>[] tasks = [.. Enumerable.Range(0, 8).Select(_ => Task.Factory.StartNew(() =>
        {
            Interlocked.Increment(ref started);
            return store.GetOrMake("k", 0, 2 * Bar, () =>
            {
                Interlocked.Increment(ref made);
                SpinWait.SpinUntil(() => Volatile.Read(ref started) == 8, TimeSpan.FromSeconds(30));
                Thread.Sleep(300);   // the last producers get from the counter to the claim
                return new SegmentMade(Ramp(0, 2 * Bar), 2 * Bar, true);
            });
        }, TaskCreationOptions.LongRunning))];
        short[][][] results = await Task.WhenAll(tasks);
        Assert.Equal(1, made);
        foreach (short[][] r in results) AssertRamp(r, 0, 2 * Bar);
        SegmentStoreStats s = store.Stats();
        Assert.Equal(2 * Bar, s.FramesPublished);
        Assert.True(s.SharedWaits >= 1, "somebody waited for the claim");
        Assert.Equal(0, store.ClaimCount);   // no claim is left behind
    }

    [Fact]
    public async Task Claims_are_per_range_so_two_different_ranges_make_at_the_same_time()
    {
        SegmentStore store = new(Bytes(100), Bar);
        using Barrier meet = new(2);
        Task<short[][]> Make(string key, long start) => Task.Run(() => store.GetOrMake(key, start, start + Bar, () =>
        {
            // both producers must be inside make() together; a global lock would leave the second one outside and the barrier would time out
            Assert.True(meet.SignalAndWait(TimeSpan.FromSeconds(10)), "the other producer never started");
            return new SegmentMade(Ramp(start, start + Bar), Bar, true);
        }));
        Task<short[][]>[] tasks = [Make("k", 0), Make("k", Bar)];
        short[][][] results = await Task.WhenAll(tasks);
        AssertRamp(results[0], 0, Bar);
        AssertRamp(results[1], Bar, 2 * Bar);
    }

    [Fact]
    public void A_waiting_claim_can_be_cancelled_and_leaves_nothing_behind()
    {
        SegmentStore store = new(Bytes(100), Bar);
        IDisposable held = store.Claim("k", 0, Bar);
        using CancellationTokenSource stop = new(100);
        Assert.ThrowsAny<OperationCanceledException>(() => store.Claim("k", 0, Bar, stop.Token));
        held.Dispose();
        held.Dispose();   // twice is nothing
        Assert.Equal(0, store.ClaimCount);
        using (store.Claim("k", 0, Bar)) Assert.Equal(1, store.ClaimCount);
        Assert.Equal(0, store.ClaimCount);
    }

    [Fact]
    public void Readers_writers_and_invalidation_in_parallel_never_break_the_budget_or_a_sample()
    {
        SegmentStore store = new(Bytes(6), Bar);
        long end = 0;
        Parallel.For(0, 8, new ParallelOptions { MaxDegreeOfParallelism = 8 }, worker =>
        {
            Random random = new(worker);
            for (int i = 0; i < 400; i++)
            {
                long bar = random.Next(0, 8);
                string key = "k" + random.Next(0, 3);
                int tag = key[1] - '0';
                switch (random.Next(0, 4))
                {
                    case 0:
                        store.Publish(key, bar * Bar, (bar + 1) * Bar, Ramp(bar * Bar, (bar + 1) * Bar, tag), Bar);
                        break;
                    case 1:
                        store.Invalidate(key);
                        break;
                    default:
                        short[][] got = Empty(Bar);
                        if (store.TryRead(key, (bar * Bar) + 0, (bar + 1) * Bar, got)) AssertRamp(got, bar * Bar, (bar + 1) * Bar, tag);
                        break;
                }

                Interlocked.Increment(ref end);
                Assert.True(store.Stats().BytesHeld <= Bytes(6));
            }
        });
        Assert.Equal(3200, end);
        Assert.True(store.Stats().PeakBytes <= Bytes(6));
    }

    private static SegmentStore Tight(SegmentEviction policy) => new(Bytes(2), Bar, eviction: policy);

    private static bool Held(SegmentStore store, long bar) => store.Missing("k", bar * Bar, (bar + 1) * Bar).Count == 0;

    [Theory]
    [InlineData(SegmentEviction.LeastRecentlyUsed, 0, 1)]   // the older segment goes, whatever it cost
    [InlineData(SegmentEviction.CostAware, 1, 0)]   // the cheap one goes, although it is younger
    public void Under_a_tight_budget_the_policy_decides_between_an_expensive_old_and_a_cheap_new_segment(SegmentEviction policy, long evictedBar, long keptBar)
    {
        SegmentStore store = Tight(policy);
        store.Publish("k", 0, Bar, Ramp(0, Bar), 5000);   // expensive, older
        store.Publish("k", Bar, 2 * Bar, Ramp(Bar, 2 * Bar), 10);   // cheap, newer, the same size
        store.Publish("k", 2 * Bar, 3 * Bar, Ramp(2 * Bar, 3 * Bar), 10);
        Assert.False(Held(store, evictedBar));
        Assert.True(Held(store, keptBar));
        Assert.True(Held(store, 2));
        SegmentStoreStats s = store.Stats();
        Assert.Equal(1, s.Evictions);
        Assert.Equal(policy == SegmentEviction.CostAware ? 10 : 5000, s.EvictedCostFrames);
    }

    [Fact]
    public void Cost_aware_eviction_still_prefers_the_older_segment_when_the_costs_are_equal_and_a_read_refreshes_one()
    {
        SegmentStore store = Tight(SegmentEviction.CostAware);
        store.Publish("k", 0, Bar, Ramp(0, Bar), 100);
        store.Publish("k", Bar, 2 * Bar, Ramp(Bar, 2 * Bar), 100);
        Assert.True(store.TryRead("k", 0, Bar, Empty(Bar)));   // bar 0 is now the younger
        store.Publish("k", 2 * Bar, 3 * Bar, Ramp(2 * Bar, 3 * Bar), 100);
        Assert.True(Held(store, 0));
        Assert.False(Held(store, 1));
        Assert.Equal(100, store.Stats().EvictedCostFrames);
    }

    [Fact]
    public void An_expensive_segment_that_nobody_reads_any_more_does_not_stay_for_ever()
    {
        SegmentStore store = Tight(SegmentEviction.CostAware);
        store.Publish("k", 0, Bar, Ramp(0, Bar), 200);   // twice the cost of its neighbour
        store.Publish("k", Bar, 2 * Bar, Ramp(Bar, 2 * Bar), 100);
        store.Publish("k", 2 * Bar, 3 * Bar, Ramp(2 * Bar, 3 * Bar), 100);   // the cheap one goes first while both are young
        Assert.True(Held(store, 0));
        Assert.False(Held(store, 1));
        for (int i = 0; i < 6; i++) Assert.True(store.TryRead("k", 2 * Bar, 3 * Bar, Empty(Bar)));   // only the newer one is used
        store.Publish("k", 3 * Bar, 4 * Bar, Ramp(3 * Bar, 4 * Bar), 100);
        Assert.False(Held(store, 0));   // its age has halved its weight below the cheap one that is in use
        Assert.True(Held(store, 2));
    }

    [Fact]
    public void A_segment_of_zero_cost_goes_first_and_equal_scores_fall_back_to_the_oldest()
    {
        SegmentStore store = Tight(SegmentEviction.CostAware);
        store.Publish("k", 0, Bar, Ramp(0, Bar), 0);
        store.Publish("k", Bar, 2 * Bar, Ramp(Bar, 2 * Bar), 0);
        store.Publish("k", 2 * Bar, 3 * Bar, Ramp(2 * Bar, 3 * Bar), 0);
        Assert.False(Held(store, 0));
        Assert.True(Held(store, 1));
        Assert.True(Held(store, 2));
    }

    [Fact]
    public void The_counters_add_up()
    {
        SegmentStore store = new(Bytes(2), Bar);
        store.Publish("k", 0, Bar, Ramp(0, Bar), 70);
        store.Publish("k", Bar, 2 * Bar, Ramp(Bar, 2 * Bar), 30);
        store.TryRead("k", 0, 2 * Bar, Empty(2 * Bar));   // hit, 200 frames
        store.TryRead("k", 10, 60, Empty(50));   // hit, 50 frames
        store.TryRead("k", Bar, 3 * Bar, Empty(2 * Bar));   // partial
        store.TryRead("z", 0, Bar, Empty(Bar));   // miss
        store.Publish("k", 2 * Bar, 3 * Bar, Ramp(2 * Bar, 3 * Bar), 5);   // evicts one
        SegmentStoreStats s = store.Stats();
        Assert.Equal((2, 1, 1), (s.Hits, s.PartialHits, s.Misses));
        Assert.Equal(250, s.FramesServed);
        Assert.Equal(3 * Bar, s.FramesPublished);
        Assert.Equal(105, s.CostFramesPublished);
        Assert.Equal(1, s.Evictions);
        Assert.Equal(Bytes(2), s.BytesHeld);
        Assert.Equal(Bytes(2), s.PeakBytes);
    }
}
