using System.Globalization;

namespace Ample.Engine.Engine;

/// <summary>Where the time of a build went: the wall time from Build to done, the work of the blocks (which overlaps) and the slowest blocks.</summary>
/// <param name="ElapsedSeconds">Wall time of the build.</param>
/// <param name="BlockWorkSeconds">The seconds the blocks that rendered worked, added up; blocks run side by side, so this can be more than the wall time.</param>
/// <param name="Slowest">The blocks that worked longest, longest first.</param>
public sealed record BuildTimingSummary(double ElapsedSeconds, double BlockWorkSeconds, IReadOnlyList<(string Block, double Seconds)> Slowest)
{
    /// <summary>Of the block work: reading inputs, rendering, storing takes (they overlap like the work does).</summary>
    public double LoadSeconds { get; init; }

    /// <inheritdoc cref="LoadSeconds"/>
    public double RenderSeconds { get; init; }

    /// <inheritdoc cref="LoadSeconds"/>
    public double StoreSeconds { get; init; }

    /// <summary>The seconds the writer spent on the takes written behind the build (plan D step 6); they overlap the rendering, not the block work.</summary>
    public double WriteSeconds { get; init; }

    /// <summary>The seconds the build waited at its end for the writer.</summary>
    public double WriteWaitSeconds { get; init; }

    /// <summary>One line for the build log: also for a build that only read the cache.</summary>
    public string Describe()
    {
        static string S(double seconds) => seconds.ToString("0.0", CultureInfo.InvariantCulture) + " s";
        if (Slowest.Count == 0)
        {
            return $"Build took {S(ElapsedSeconds)} from start to done; no block had to render (planning, cache lookups and the take bank).";
        }

        string slowest = string.Join(", ", Slowest.Select(b => $"{b.Block} {S(b.Seconds)}"));
        string phases = $" Of that work: reading inputs {S(LoadSeconds)}, rendering {S(RenderSeconds)}, storing takes {S(StoreSeconds)}."
            + (WriteSeconds > 0 ? $" The writer stored the takes in {S(WriteSeconds)} beside the rendering; the build waited {S(WriteWaitSeconds)} for it at the end." : string.Empty);
        return $"Build took {S(ElapsedSeconds)} from start to done. The blocks worked {S(BlockWorkSeconds)} in total (they overlap, so that can be more than the wall time).{phases} Slowest: {slowest}.";
    }
}

/// <summary>Makes the timing summary of a build report.</summary>
public static class BuildTimings
{
    /// <summary>The wall time of the report, the work of the blocks that rendered and the slowest ones.</summary>
    /// <param name="report">The report of a build.</param>
    /// <param name="slowest">How many of the slowest blocks to name.</param>
    public static BuildTimingSummary Summarize(BuildReport report, int slowest = 3)
    {
        ArgumentNullException.ThrowIfNull(report);
        (string Block, double Seconds)[] worked = [.. report.Blocks.Where(b => b.Seconds is > 0).Select(b => (b.Block, b.Seconds!.Value)).OrderByDescending(b => b.Item2).ThenBy(b => b.Block, StringComparer.Ordinal)];
        return new BuildTimingSummary(report.ElapsedSeconds, worked.Sum(b => b.Seconds), [.. worked.Take(Math.Max(0, slowest))])
        {
            LoadSeconds = report.Blocks.Sum(b => b.LoadSeconds ?? 0),
            RenderSeconds = report.Blocks.Sum(b => b.RenderSeconds ?? 0),
            StoreSeconds = report.Blocks.Sum(b => b.StoreSeconds ?? 0),
            WriteSeconds = report.Blocks.Sum(b => b.WriteSeconds ?? 0),
            WriteWaitSeconds = report.WriteWaitSeconds,
        };
    }
}
