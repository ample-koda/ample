using Ample.Stairway.Performance;

namespace Ample.Stairway.Tests;

/// <summary>B starts on a line that is still ahead of the mix clock (the frozen takeover of the DJ check).</summary>
public sealed class DeckStartLineTests
{
    private const long Bar = 80_000;

    private static long LineOf(int bar) => 10_000 + ((bar - 1) * Bar);

    [Fact]
    public void A_bar_whose_line_for_B_is_ahead_is_kept()
    {
        // bar 73's line for B (one bar before it) is 5,690,000; the clock is far before it
        Assert.Equal(73, DeckRunner.FirstBarAhead(73, Bar, 5_000_000, 24_000, LineOf));
    }

    [Fact]
    public void A_bar_whose_line_for_B_went_by_moves_to_the_next_bar_that_can_still_be_had()
    {
        // the case of the log: B's line 1.3 s in the past
        int bar = DeckRunner.FirstBarAhead(73, Bar, 5_713_440, 24_000, LineOf);
        Assert.True(LineOf(bar) - Bar >= 5_713_440 + 24_000);
        Assert.Equal(74, bar);
    }

    [Fact]
    public void A_line_far_behind_the_clock_moves_on_by_as_many_bars_as_needed()
    {
        int bar = DeckRunner.FirstBarAhead(10, Bar, 5_000_000, 24_000, LineOf);
        Assert.True(LineOf(bar) - Bar >= 5_024_000);
        Assert.True(LineOf(bar - 1) - Bar < 5_024_000);
    }
}
