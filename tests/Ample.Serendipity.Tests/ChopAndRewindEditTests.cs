namespace Ample.Serendipity.Tests;

/// <summary>The rest of the special editors (plan/native-studio-gaps.md F9): the chop's pattern and cuts (twin of web/lib/clientside-chop.mjs) and the rewind's handles.</summary>
public sealed class ChopAndRewindEditTests
{
    [Fact]
    public void A_chop_pattern_is_read_as_the_web_reads_it()
    {
        (IReadOnlyList<ChopStep> steps, string? error) = ChopSteps.Parse("\"1 2 - 3*2 .\"", 3);
        Assert.Null(error);
        Assert.Equal([new ChopStep(0, 1), new ChopStep(1, 1), new ChopStep(-1, 1), new ChopStep(2, 2), new ChopStep(-1, 1)], steps);
        Assert.Equal("1 2 - 3*2 -", ChopSteps.Format(steps));
        Assert.Equal(4, ChopSteps.Parse(string.Empty, 4).Steps.Count);   // empty: every slice in order
        Assert.NotNull(ChopSteps.Parse("4", 3).Error);
        Assert.NotNull(ChopSteps.Parse("0", 3).Error);
        Assert.NotNull(ChopSteps.Parse("1*17", 3).Error);
        Assert.NotNull(ChopSteps.Parse("1*x", 3).Error);
        Assert.NotNull(ChopSteps.Parse("99999999999999999999", 3).Error);   // never an overflow
    }

    [Fact]
    public void A_step_cycles_through_the_slices_and_a_rest_and_its_repeat_one_to_four()
    {
        ChopStep[] steps = [new(0, 1), new(2, 1), new(-1, 1)];
        Assert.Equal("2 3 -", ChopSteps.Format(ChopSteps.Cycle(steps, 0, 3)));
        Assert.Equal("1 - -", ChopSteps.Format(ChopSteps.Cycle(steps, 1, 3)));
        Assert.Equal("1 3 1", ChopSteps.Format(ChopSteps.Cycle(steps, 2, 3)));
        Assert.Equal("1*2 3 -", ChopSteps.Format(ChopSteps.CycleTimes(steps, 0)));
        Assert.Equal("1 3 -", ChopSteps.Format(ChopSteps.CycleTimes([new ChopStep(0, 4), steps[1], steps[2]], 0)));
        Assert.Equal("1 3 -", ChopSteps.Format(ChopSteps.CycleTimes(steps, 2)));   // a rest stays a rest
    }

    [Fact]
    public void Cuts_are_seconds_added_and_taken_away_and_auto_starts_a_list()
    {
        Assert.Null(ChopSteps.Cuts("auto"));
        Assert.Null(ChopSteps.Cuts(string.Empty));
        Assert.Equal([0.3, 1.1, 1.9], ChopSteps.Cuts("\"1.1 0.3 1.9s\""));
        Assert.Equal([0, 0.5], ChopSteps.AddCut(null, 0.5));
        Assert.Equal([0.3, 0.8, 1.1], ChopSteps.AddCut([0.3, 1.1], 0.8));
        Assert.Equal([0.3, 1.1], ChopSteps.AddCut([0.3, 1.1], 1.12));   // too near another cut
        Assert.Equal([0.3, 1.9], ChopSteps.RemoveNearest([0.3, 1.1, 1.9], 1.0));
        Assert.Equal([0.3], ChopSteps.RemoveNearest([0.3], 0.3));         // the last cut stays
        Assert.Equal("0.3 1.123", ChopSteps.FormatCuts([1.12345, 0.3]));
    }

    [Fact]
    public void The_rewind_handles_set_the_scratch_and_the_jump_back()
    {
        Assert.Equal(0.05, EffectPanels.RewindScratch(-1));
        Assert.Equal(30, EffectPanels.RewindScratch(99));
        Assert.Equal(0.751, EffectPanels.RewindScratch(0.7512));
        Assert.Equal(2, EffectPanels.RewindBack(6, 4));
        Assert.Equal(-1, EffectPanels.RewindBack(6, 7));   // past the stop: it jumps forward
        Assert.Equal(6, EffectPanels.RewindBack(6, -3));
        RewindEvent edited = new(6, EffectPanels.RewindScratch(0.5), EffectPanels.RewindBack(6, 4));
        Assert.Equal("at 6s scratch 0.5s back 2s", EffectPanels.FormatRewind([edited]));
        (IReadOnlyList<RewindEvent> back, string? error) = EffectPanels.ParseRewind(EffectPanels.FormatRewind([edited]), 120, 4);
        Assert.Null(error);
        Assert.Equal(2, back[0].Back);
    }
}
