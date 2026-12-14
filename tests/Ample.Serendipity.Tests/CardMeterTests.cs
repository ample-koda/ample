using System.Diagnostics;
using Ample.Serendipity.Playback;

namespace Ample.Serendipity.Tests;

/// <summary>F5.1: the meter on a card is live only while the block's meter of the tree that plays keeps running; an instance reads its output part.</summary>
public sealed class CardMeterTests
{
    private static readonly long Ms = Stopwatch.Frequency / 1000;

    private static BlockMeter Running(float peakOut, int gainQ15 = -1)
    {
        BlockMeter meter = new();
        meter.Set(peakOut, peakOut);
        if (gainQ15 >= 0) meter.Capture(new int[2], 1, 2, 44100, gainQ15);
        return meter;
    }

    [Fact]
    public void A_meter_that_runs_is_live_with_the_level_coming_out()
    {
        CardMeterState state = new();
        BlockMeter meter = Running(0.5f);
        Assert.False(state.Read("comp", meter, 0).Live);   // first sight: not known to run yet
        meter.Spent(1, 512);
        CardMeterReading reading = state.Read("comp", meter, 50 * Ms);
        Assert.True(reading.Live);
        Assert.Equal(LiveLevels.Db(0.5f), reading.LevelDb, 6);
        Assert.Null(reading.ReductionDb);
        Assert.StartsWith("meter live; out -6.0 dB", reading.Status, StringComparison.Ordinal);
    }

    [Fact]
    public void The_true_reduction_of_the_twin_is_shown_where_it_is_given()
    {
        CardMeterState state = new();
        BlockMeter meter = Running(0.25f, 16384);   // half the gain: 6 dB of reduction
        state.Read("comp", meter, 0);
        meter.Spent(1, 512);
        CardMeterReading reading = state.Read("comp", meter, 50 * Ms);
        Assert.True(reading.Live);
        Assert.Equal(6.02, reading.ReductionDb!.Value, 2);
        Assert.EndsWith("; reduction 6.0 dB", reading.Status, StringComparison.Ordinal);
    }

    [Fact]
    public void No_meter_or_a_meter_that_stood_still_is_idle_and_shows_no_old_value()
    {
        CardMeterState state = new();
        Assert.Equal(CardMeterReading.Idle, state.Read("comp", null, 0));
        BlockMeter meter = Running(0.9f);
        state.Read("comp", meter, 0);
        meter.Spent(1, 512);
        Assert.True(state.Read("comp", meter, 50 * Ms).Live);
        Assert.True(state.Read("comp", meter, 300 * Ms).Live);   // inside the quiet time: still live
        Assert.Equal(CardMeterReading.Idle, state.Read("comp", meter, 400 * Ms));   // stopped or paused: the peak it kept is not shown
        Assert.Equal("meter idle", state.Read("comp", meter, 400 * Ms).Status);
        Assert.Equal(CardMeterReading.Idle, state.Read("comp", null, 450 * Ms));   // the chain stopped: the host has no meter
    }

    [Fact]
    public void A_meter_of_another_tree_is_idle_until_it_runs_and_never_shows_the_old_level()
    {
        CardMeterState state = new();
        BlockMeter old = Running(0.9f);
        state.Read("comp", old, 0);
        old.Spent(1, 512);
        Assert.True(state.Read("comp", old, 50 * Ms).Live);

        BlockMeter made = Running(0.1f);   // the tree was made again: a new meter, already counted frames of its own
        made.Spent(1, 4096);
        Assert.False(state.Read("comp", made, 100 * Ms).Live);
        old.Spent(1, 512);   // the old tree still runs a moment while it fades: it is not read any more
        Assert.False(state.Read("comp", made, 150 * Ms).Live);
        made.Spent(1, 512);
        CardMeterReading reading = state.Read("comp", made, 200 * Ms);
        Assert.True(reading.Live);
        Assert.Equal(LiveLevels.Db(0.1f), reading.LevelDb, 6);
    }

    private static FusePlan Plan(string[] live, IReadOnlyDictionary<string, FusePlan>? inputs = null) => new("final", live[0], live, string.Empty, Inputs: inputs);

    [Fact]
    public void An_instance_reads_the_meter_of_its_part_heard_last_and_a_plain_block_its_own()
    {
        BlockMeter dry = new(), wet = new(), lead = new();
        Dictionary<string, BlockMeter> meters = new(StringComparer.Ordinal) { ["verb__dry"] = dry, ["verb__wet"] = wet, ["lead"] = lead };
        FusePlan plan = Plan(["lead", "verb__dry", "verb__wet", "verbose"]);
        Assert.Same(wet, FuseChainHost.MeterIn(meters, new FuseChainHost.PlanParts(plan), "verb"));
        Assert.Same(lead, FuseChainHost.MeterIn(meters, new FuseChainHost.PlanParts(plan), "lead"));
        Assert.Null(FuseChainHost.MeterIn(meters, new FuseChainHost.PlanParts(plan), "verbose"));   // live, but no meter
        Assert.Null(FuseChainHost.MeterIn(meters, null, "verb"));   // no plan plays
        Assert.Null(FuseChainHost.MeterIn(meters, new FuseChainHost.PlanParts(plan), "ver"));   // a prefix of the instance is not the instance
    }

    [Fact]
    public void An_instance_on_a_mixer_input_reads_the_meter_of_its_part_in_that_branch()
    {
        // the master's chain is the mixer; the instance plays on its second input, a branch of its own (the meters of branches are in the same set)
        BlockMeter wet = new(), comp = new();
        Dictionary<string, BlockMeter> meters = new(StringComparer.Ordinal) { ["verb__dry"] = new BlockMeter(), ["verb__wet"] = wet, ["comp"] = comp };
        Dictionary<string, FusePlan> inputs = new(StringComparer.Ordinal)
        {
            ["in1"] = Plan(["lead", "comp"]),
            ["in2"] = Plan(["pad", "verb__dry", "verb__wet"]),
        };
        FusePlan plan = Plan(["mix"], inputs);
        Assert.Same(wet, FuseChainHost.MeterIn(meters, new FuseChainHost.PlanParts(plan), "verb"));
        Assert.Same(comp, FuseChainHost.MeterIn(meters, new FuseChainHost.PlanParts(plan), "comp"));
        Assert.Equal("verb__wet", ComponentParts.Output(plan, "verb"));
        Assert.Null(ComponentParts.Output(plan, "lead"));   // a plain block is no instance
    }

    [Fact]
    public void The_part_nearest_the_target_wins_over_a_part_in_a_branch()
    {
        // an instance with a mixer inside: its inner parts are a branch, its mixer part is in the chain that reaches the target
        Dictionary<string, FusePlan> inputs = new(StringComparer.Ordinal) { ["in1"] = Plan(["fx__src", "fx__tone"]) };
        FusePlan plan = Plan(["fx__mix", "glue"], inputs);
        Assert.Equal("fx__mix", ComponentParts.Output(plan, "fx"));
    }

    [Fact]
    public void Reading_a_card_of_an_instance_in_a_branch_makes_no_garbage_once_the_block_was_seen()
    {
        CardMeterState state = new();
        BlockMeter meter = Running(0.5f);
        Dictionary<string, BlockMeter> meters = new(StringComparer.Ordinal) { ["verb__wet"] = meter };
        Dictionary<string, FusePlan> inputs = new(StringComparer.Ordinal) { ["in1"] = Plan(["lead"]), ["in2"] = Plan(["verb__dry", "verb__wet"]) };
        FuseChainHost.PlanParts parts = new(Plan(["mix"], inputs));   // the lookup Meter uses, with its cache per plan
        state.Read("verb", FuseChainHost.MeterIn(meters, parts, "verb"), 0);
        state.Read("lead", FuseChainHost.MeterIn(meters, parts, "lead"), 0);   // a plain block without a meter: asked once too
        Assert.Same(meter, FuseChainHost.MeterIn(meters, parts, "verb"));
        long before = GC.GetAllocatedBytesForCurrentThread();
        for (int i = 1; i <= 100; i++)
        {
            meter.Spent(1, 512);
            state.Read("verb", FuseChainHost.MeterIn(meters, parts, "verb"), i * 50 * Ms);
            state.Read("lead", FuseChainHost.MeterIn(meters, parts, "lead"), i * 50 * Ms);
        }

        Assert.Equal(0, GC.GetAllocatedBytesForCurrentThread() - before);
    }
}
