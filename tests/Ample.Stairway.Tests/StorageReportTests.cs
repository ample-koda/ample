using Ample.Storage.Takes;
namespace Ample.Stairway.Tests;

/// <summary>M5: the lines of the storage window.</summary>
public sealed class StorageReportTests
{
    private static StorageOverview Overview(bool over = false, bool low = false) =>
        new(5_000_000, 12, 3_000_000, 2_000_000, 100, 200, 300, 10_000_000_000, 100_000_000_000, 1.5, over, low, [], [], 0, "data");

    private static StorageCleanPlan Plan(int takes, long bytes) =>
        new([.. Enumerable.Range(0, takes).Select(i => "t" + i)], [], bytes, [new StorageLine("superseded", takes, bytes)], [], 0, 0, 0, [], 0, "fp");

    [Fact]
    public void The_lines_say_what_is_used_protected_and_reclaimable()
    {
        IReadOnlyList<string> lines = StorageReport.Lines(Overview(), Plan(2, 1_000_000));
        Assert.Contains(lines, l => l.StartsWith("Takes: 12", StringComparison.Ordinal));
        Assert.Contains(lines, l => l.StartsWith("Protected", StringComparison.Ordinal));
        Assert.Contains(lines, l => l.StartsWith("Could be given back", StringComparison.Ordinal));
        Assert.Contains(lines, l => l.Contains("would remove 2 take(s)", StringComparison.Ordinal));
        Assert.Contains(lines, l => l.Contains("superseded: 2 take(s)", StringComparison.Ordinal));
    }

    [Fact]
    public void An_empty_plan_says_it_removes_nothing_and_the_warnings_show()
    {
        IReadOnlyList<string> lines = StorageReport.Lines(Overview(over: true, low: true), Plan(0, 0));
        Assert.Contains("A clean-up would remove nothing.", lines);
        Assert.Contains(lines, l => l.Contains("soft limit", StringComparison.Ordinal));
        Assert.Contains(lines, l => l.EndsWith("(low)", StringComparison.Ordinal));
    }
}
