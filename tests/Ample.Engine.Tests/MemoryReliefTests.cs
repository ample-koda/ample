using Ample.Audio.Engine;
using Ample.Engine.Engine;

namespace Ample.Core.Tests;

[Trait("Category", "Engine")]
[Collection("Scratch pool (one static pool)")]
public sealed class MemoryReliefTests
{
    private const long Mb = 1024L * 1024;
    private static readonly ReliefRule Rule = new(1000 * Mb, 300 * Mb, TimeSpan.FromMinutes(1), PrivateBytes: true, GiveBack: true, Scratch: false, TrackerCaches: false);

    [Theory]
    [InlineData(999, false)]
    [InlineData(1000, true)]
    public void It_collects_from_the_limit_on(long size, bool collects)
    {
        FakeMemory memory = new() { PrivateBytes = size * Mb, After = 200 * Mb };
        ReliefReport? done = new MemoryRelief(memory, new Clock()).CollectWhenLarge(Rule);
        Assert.Equal(collects, done is not null);
        Assert.Equal(collects ? 1 : 0, memory.Collections);
        Assert.Equal(collects ? size * Mb : null, done?.PrivateBefore);
        Assert.Equal(collects ? 200 * Mb : null, done?.PrivateAfter);
        Assert.Equal(collects, memory.GaveBack);
    }

    [Fact]
    public void Memory_that_stayed_after_a_collection_is_not_collected_again_until_the_program_grew()
    {
        Clock clock = new();
        FakeMemory memory = new() { PrivateBytes = 2000 * Mb, After = 1500 * Mb };   // 1500 MB is in use
        MemoryRelief relief = new(memory, clock);
        Assert.NotNull(relief.CollectWhenLarge(Rule));
        clock.Now += TimeSpan.FromHours(1);
        memory.PrivateBytes = 1799 * Mb;
        Assert.Null(relief.CollectWhenLarge(Rule));
        memory.PrivateBytes = 1800 * Mb;
        Assert.NotNull(relief.CollectWhenLarge(Rule));
    }

    [Fact]
    public void Something_that_starts_while_the_caches_are_let_go_stops_the_pause_and_the_next_look_may_collect()
    {
        Clock clock = new();
        FakeMemory memory = new() { PrivateBytes = 2000 * Mb, After = 200 * Mb };
        MemoryRelief relief = new(memory, clock);
        Assert.Null(relief.CollectWhenLarge(Rule, () => false));   // a note came in after the look before it
        Assert.Equal(0, memory.Collections);
        Assert.NotNull(relief.CollectWhenLarge(Rule, () => true));   // no wait of the rule's minute: nothing was collected
        Assert.Equal(1, memory.Collections);
    }

    [Fact]
    public void Two_collections_are_the_time_of_the_rule_apart()
    {
        Clock clock = new();
        FakeMemory memory = new() { PrivateBytes = 2000 * Mb, After = 200 * Mb };
        MemoryRelief relief = new(memory, clock);
        Assert.NotNull(relief.CollectWhenLarge(Rule));
        memory.PrivateBytes = 2000 * Mb;
        clock.Now += TimeSpan.FromSeconds(59);
        Assert.Null(relief.CollectWhenLarge(Rule));
        clock.Now += TimeSpan.FromSeconds(1);
        Assert.NotNull(relief.CollectWhenLarge(Rule));
    }

    [Fact]
    public void The_rules_of_the_server_read_the_managed_heap_and_keep_its_numbers()
    {
        Clock clock = new();
        FakeMemory memory = new() { PrivateBytes = 9000 * Mb, HeapBytes = 511 * Mb, After = 100 * Mb };
        MemoryRelief relief = new(memory, clock);
        Assert.Null(relief.CollectWhenLarge(ReliefRule.ServerAfterWork));
        memory.HeapBytes = 512 * Mb;
        Assert.Null(relief.CollectWhenLarge(ReliefRule.ServerWatch));   // from 1024 MB
        Assert.NotNull(relief.CollectWhenLarge(ReliefRule.ServerAfterWork));
        Assert.False(memory.GaveBack);
        memory.HeapBytes = 1024 * Mb;
        clock.Now += TimeSpan.FromSeconds(14);
        Assert.Null(relief.CollectWhenLarge(ReliefRule.ServerWatch));
        clock.Now += TimeSpan.FromSeconds(1);
        Assert.NotNull(relief.CollectWhenLarge(ReliefRule.ServerWatch));
    }

    [Fact]
    public void The_scratch_pool_is_emptied_only_by_a_rule_that_says_so()
    {
        ScratchPool.Return(ScratchPool.Rent<long>(1 << 20));
        FakeMemory memory = new() { PrivateBytes = 2000 * Mb, After = 200 * Mb };
        ReliefReport kept = new MemoryRelief(memory, new Clock()).CollectWhenLarge(Rule)!.Value;
        Assert.Equal(0, kept.ScratchFreed);
        memory.PrivateBytes = 2000 * Mb;
        ScratchPool.Return(ScratchPool.Rent<long>(1 << 20));
        ReliefReport emptied = new MemoryRelief(memory, new Clock()).CollectWhenLarge(Rule with { Scratch = true })!.Value;
        Assert.True(emptied.ScratchFreed >= 8 * Mb, $"{emptied.ScratchFreed} bytes");
    }

    private sealed class FakeMemory : IReliefMemory
    {
        public long PrivateBytes { get; set; }

        public long HeapBytes { get; set; }

        public long After { get; set; }

        public int Collections { get; private set; }

        public bool GaveBack { get; private set; }

        public void Collect(bool giveBack)
        {
            Collections++;
            GaveBack = giveBack;
            PrivateBytes = HeapBytes = After;
        }
    }

    private sealed class Clock : TimeProvider
    {
        public DateTimeOffset Now { get; set; } = new(2026, 1, 1, 0, 0, 0, TimeSpan.Zero);

        public override DateTimeOffset GetUtcNow() => Now;
    }
}
