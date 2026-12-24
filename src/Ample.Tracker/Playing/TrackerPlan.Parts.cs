using Ample.Tracker.Playing;

namespace Ample.Tracker;

// What the walk of Prepare found and the players need; it is not part of the public plan.

public sealed partial record TrackerPlan
{
    /// <summary>The module and the options as the engine reads them, or null in a plan that a person made.</summary>
    internal Score? Score { get; init; }

    /// <summary>The frames where the song starts again.</summary>
    internal long[] Passes { get; init; } = [];

    /// <summary>The first frames of all ticks, as far as they were kept.</summary>
    internal int[] Ticks { get; init; } = [];

    /// <summary>Gets the bytes this plan holds beside its module.</summary>
    public long KeptBytes => 4096 + (8L * Passes.Length) + (4L * Ticks.Length);

    public static partial long SameUntil(TrackerPlan before, TrackerPlan after)
    {
        ArgumentNullException.ThrowIfNull(before);
        ArgumentNullException.ThrowIfNull(after);
        return Sameness.Until(before, after);
    }
}
