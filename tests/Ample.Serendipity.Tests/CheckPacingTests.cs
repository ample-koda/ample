namespace Ample.Serendipity.Tests;

/// <summary>The wait before a song is checked again grows with the cost of the last check.</summary>
public sealed class CheckPacingTests
{
    [Theory]
    [InlineData(0, 400)]
    [InlineData(-5, 400)]
    [InlineData(double.NaN, 400)]
    [InlineData(double.PositiveInfinity, 400)]
    [InlineData(5, 400)]
    [InlineData(100, 400)]      // 3 x 100 ms = 300 ms: held at the minimum
    [InlineData(130, 400)]
    [InlineData(200, 600)]
    [InlineData(500, 1500)]
    [InlineData(5000, 3000)]    // held at the maximum
    public void The_wait_is_three_times_the_last_check_between_its_limits(double lastMs, int expected) => Assert.Equal(expected, CheckPacing.DelayMs(lastMs));

    [Fact]
    public void A_bigger_song_never_waits_less_than_a_smaller_one()
    {
        int previous = 0;
        for (double ms = 0; ms <= 4000; ms += 25)
        {
            int delay = CheckPacing.DelayMs(ms);
            Assert.True(delay >= previous, $"{ms} ms gave {delay} after {previous}");
            previous = delay;
        }
    }

    [Fact]
    public void A_check_is_skipped_only_for_the_same_text()
    {
        Assert.True(CheckPacing.IsUpToDate("abc", "abc"));
        Assert.False(CheckPacing.IsUpToDate("abc", "abd"));
        Assert.False(CheckPacing.IsUpToDate("abc", null));
        Assert.False(CheckPacing.IsUpToDate("ABC", "abc"));
    }
}
