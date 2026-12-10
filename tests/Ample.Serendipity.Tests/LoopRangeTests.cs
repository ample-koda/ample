namespace Ample.Serendipity.Tests;

/// <summary>The loop range of whole bars and when playback has to jump back to its start.</summary>
public sealed class LoopRangeTests
{
    [Theory]
    [InlineData(3, 5, 3, 5)]
    [InlineData(5, 3, 3, 5)]
    [InlineData(0, 2, 1, 2)]
    [InlineData(-4, -1, 1, 1)]
    public void A_range_has_the_lower_bar_first_and_never_starts_before_bar_one(int a, int b, int start, int end) =>
        Assert.Equal(new LoopRange(start, end), LoopRange.Of(a, b));

    [Fact]
    public void The_times_follow_the_tempo_and_the_meter()
    {
        LoopRange range = new(2, 3);   // bars 2 and 3 at 120 bpm in 4/4: a bar lasts 2 seconds
        Assert.Equal(TimeSpan.FromSeconds(2), range.From(120, 4));
        Assert.Equal(TimeSpan.FromSeconds(6), range.To(120, 4));
        Assert.Equal(TimeSpan.FromSeconds(1.5), new LoopRange(2, 2).From(120, 3));
    }

    [Fact]
    public void Playback_wraps_at_the_end_of_the_last_bar_and_not_before()
    {
        LoopRange range = new(1, 2);
        Assert.False(range.ShouldWrap(TimeSpan.FromSeconds(3.99), 120, 4));
        Assert.True(range.ShouldWrap(TimeSpan.FromSeconds(4), 120, 4));
        Assert.True(range.ShouldWrap(TimeSpan.FromSeconds(9), 120, 4));
    }

    [Fact]
    public void A_bad_tempo_gives_zero_times_instead_of_dividing_by_zero()
    {
        LoopRange range = new(1, 4);
        Assert.Equal(TimeSpan.Zero, range.To(0, 4));
        Assert.Equal(TimeSpan.Zero, range.From(120, 0));
    }
}
