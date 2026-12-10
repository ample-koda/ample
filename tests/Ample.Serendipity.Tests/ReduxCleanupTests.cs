using Ample.Storage.BlackBox;
using Ample.Storage.Projects;

namespace Ample.Serendipity.Tests;

/// <summary>What the cleanup says before anything goes, and when the size warns.</summary>
public sealed class ReduxCleanupTests
{
    private static readonly BlackBoxSettings Rules = new(10L * 1024 * 1024 * 1024, 90, 365);

    [Theory]
    [InlineData(0, "0 B")]
    [InlineData(1023, "1023 B")]
    [InlineData(1024, "1.0 KB")]
    [InlineData(1536 * 1024, "1.5 MB")]
    [InlineData(10L * 1024 * 1024 * 1024, "10 GB")]
    [InlineData(-5, "0 B")]
    public void Sizes_read_as_windows_shows_them(long bytes, string text) => Assert.Equal(text, ReduxCleanup.Size(bytes));

    [Theory]
    [InlineData(0, 1000, false)]
    [InlineData(199, 1000, false)]
    [InlineData(200, 1000, true)]
    [InlineData(500, 0, false)]
    public void The_size_warns_from_a_fifth_of_the_budget(long bytes, long budget, bool warns) => Assert.Equal(warns, ReduxCleanup.Warns(bytes, budget));

    [Fact]
    public void A_young_black_box_has_nothing_to_clean_up_and_says_so()
    {
        CompactionPreview none = new(0, 0, 0, 4096, 4096, Rules.BudgetBytes, 12);
        Assert.False(ReduxCleanup.HasWork(none));
        string text = ReduxCleanup.Describe(none, Rules);
        Assert.Contains("Nothing to clean up", text, StringComparison.Ordinal);
        Assert.Contains("younger than 90 days", text, StringComparison.Ordinal);
        Assert.Contains("Size now 4.0 KB", text, StringComparison.Ordinal);
    }

    [Fact]
    public void A_cleanup_says_what_becomes_a_summary_what_goes_and_what_it_means_for_restoring()
    {
        CompactionPreview work = new(3, 1200, 2, 5L * 1024 * 1024 * 1024, 1024 * 1024 * 1024, Rules.BudgetBytes, 99, 1, 2048);
        Assert.True(ReduxCleanup.HasWork(work));
        string text = ReduxCleanup.Describe(work, Rules);
        Assert.Contains("1200 records older than 90 days become one summary line per hour and kind", text, StringComparison.Ordinal);
        Assert.Contains("can no longer be found, compared or restored", text, StringComparison.Ordinal);
        Assert.Contains("2 summaries older than 365 days are removed", text, StringComparison.Ordinal);
        Assert.Contains("1 old part (2.0 KB) stay", text, StringComparison.Ordinal);
        Assert.Contains("after the cleanup 1.0 GB", text, StringComparison.Ordinal);
        Assert.DoesNotContain("Even after", text, StringComparison.Ordinal);
    }

    [Fact]
    public void A_black_box_that_stays_big_after_the_cleanup_warns()
    {
        CompactionPreview big = new(1, 10, 0, 4L * 1024 * 1024 * 1024, 3L * 1024 * 1024 * 1024, Rules.BudgetBytes, 5);
        Assert.Contains("Even after the cleanup", ReduxCleanup.Describe(big, Rules), StringComparison.Ordinal);
        Assert.EndsWith("(consider a cleanup)", ReduxCleanup.SizeLine(3L * 1024 * 1024 * 1024, Rules.BudgetBytes), StringComparison.Ordinal);
    }
}
