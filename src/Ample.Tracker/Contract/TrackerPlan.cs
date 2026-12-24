namespace Ample.Tracker;

/// <summary>How a song ends.</summary>
public enum TrackerEnd
{
    /// <summary>The order list ends.</summary>
    Finished,
    /// <summary>It jumps back to a place it has played.</summary>
    LoopsBack,
    /// <summary>An effect stops it.</summary>
    StopEffect,
    /// <summary>It was cut at a limit.</summary>
    LimitReached,
}

/// <summary>Where a state can be saved.</summary>
public enum TrackerCheckpoints
{
    /// <summary>At every frame.</summary>
    Anywhere,
    /// <summary>Nowhere: a plugin gives no state, so a seek plays from the start.</summary>
    FromStart,
}

/// <summary>What a plan needs and can do.</summary>
public sealed record TrackerCapabilities(
    TrackerCheckpoints Checkpoints,
    bool Exact,
    int MostVoices,
    bool VoiceLimitHit,
    bool UsesOpl,
    bool UsesPaula,
    bool UsesBuiltInPlugins,
    bool UsesHostPlugins,
    int LatencyFrames);

/// <summary>A module, how it is played, and what a walk through it gave: lengths, end, loop. Immutable; shared by any number of
/// players.</summary>
public sealed partial record TrackerPlan(
    TrackerModule Module,
    TrackerPlayOptions Options,
    long LengthFrames,
    long SongFrames,
    long LoopStartFrame,
    TrackerEnd End,
    IReadOnlyList<TrackerIssue> Issues,
    TrackerCapabilities Capabilities)
{
    /// <summary>The first frame (a tick start) whose sound or state may differ between two plans: 0 when the options differ,
    /// long.MaxValue when nothing does.</summary>
    /// <param name="before">One plan.</param>
    /// <param name="after">The other plan.</param>
    /// <returns>The frame.</returns>
    public static partial long SameUntil(TrackerPlan before, TrackerPlan after);
}

/// <summary>A place in the song. Channels, instruments and samples count from 1, the rest from 0.</summary>
public readonly record struct TrackerPosition(
    long Frame,
    int Sequence,
    int Order,
    int Pattern,
    int Row,
    int Tick,
    int Pass,
    int Speed,
    int TempoTenThousandths);

/// <summary>Told about every row, inside Render: it must not allocate, wait or lock.</summary>
public interface ITrackerEvents
{
    /// <summary>A row starts.</summary>
    /// <param name="position">Its place and frame.</param>
    void Row(in TrackerPosition position);
}

/// <summary>The start of one played row.</summary>
public readonly record struct TrackerRowTime(long Frame, int Order, int Pattern, int Row, int Pass, int Speed, int TempoTenThousandths);

/// <summary>The times of a plan, for rulers and previews.</summary>
public static partial class TrackerTimeline
{
    /// <summary>Every played row in order.</summary>
    /// <param name="plan">The plan.</param>
    /// <param name="token">Stops the work.</param>
    /// <returns>The rows.</returns>
    public static partial IReadOnlyList<TrackerRowTime> Rows(TrackerPlan plan, CancellationToken token);
}
