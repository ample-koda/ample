using Ample.Core.Abstractions;
using Ample.Tracker;

namespace Ample.Audio.Tracker;

/// <summary>
/// The plans that were made: the length of a module is asked by Build, the live twins, Pulse, the checks and the editors, and the walk through a long one takes a while. A plan is
/// found by the music, the options and the revision of the core, so it never answers for another sound, and by the limits it was made with, so it
/// never answers for a caller that allows less or more.
/// </summary>
public static class TrackerPlanCache
{
    /// <summary>The most plans kept.</summary>
    public const int Most = 32;

    /// <summary>The most bytes kept. A plan holds on to its module, so the module counts in it.</summary>
    public const long MostBytes = 512L << 20;

    private static readonly Lock Gate = new();
    private static readonly TrackerKept<TrackerPlan> Kept = new(Most, MostBytes);
    private static long cleared;
    private static long made;

    /// <summary>Gets how many plans were really made (a test).</summary>
    public static long Made => Interlocked.Read(ref made);

    /// <summary>Gets the bytes the kept plans take with their modules (nothing shows it yet). A module that the module cache keeps too is counted in both.</summary>
    public static long Bytes
    {
        get
        {
            lock (Gate) return Kept.Bytes;
        }
    }

    /// <summary>The key of a plan: what makes its sound.</summary>
    /// <param name="loaded">The music.</param>
    /// <param name="options">How it is played.</param>
    /// <returns>The key.</returns>
    public static string Key(TrackerLoaded loaded, TrackerPlayOptions options)
    {
        ArgumentNullException.ThrowIfNull(loaded);
        ArgumentNullException.ThrowIfNull(options);
        return $"{TrackerPlayer.EngineRevision}\n{loaded.Identity}\n{options.Identity}";
    }

    /// <summary>The plan of a module with these options.</summary>
    /// <param name="loaded">The music.</param>
    /// <param name="options">How it is played.</param>
    /// <param name="limits">What it may cost.</param>
    /// <param name="token">Ends the work.</param>
    /// <returns>The plan.</returns>
    /// <exception cref="AmpleException">AMP5813: the module goes on longer than one render may take. AMP5810: an option the core refuses.</exception>
    public static TrackerPlan Get(TrackerLoaded loaded, TrackerPlayOptions options, TrackerLimits limits, CancellationToken token)
    {
        ArgumentNullException.ThrowIfNull(loaded);
        return Get(Place(loaded, options, limits), options, loaded.Sent, () => TrackerPlayer.Prepare(loaded.Module, options, limits, token), token);
    }

    /// <summary>The plan of a module that begins at a row of another plan, with the values that the rows before it set.</summary>
    /// <param name="loaded">The music, with an identity that says from where in which plan it begins.</param>
    /// <param name="whole">The plan from the start, made with the same limits.</param>
    /// <param name="frame">The frame of that plan where the row starts.</param>
    /// <param name="options">How it is played from there.</param>
    /// <param name="limits">What it may cost.</param>
    /// <param name="token">Ends the work.</param>
    /// <returns>The plan.</returns>
    /// <exception cref="AmpleException">As <see cref="Get(TrackerLoaded, TrackerPlayOptions, TrackerLimits, CancellationToken)"/>.</exception>
    internal static TrackerPlan GetFrom(
        TrackerLoaded loaded, TrackerPlan whole, long frame, TrackerPlayOptions options, TrackerLimits limits, CancellationToken token) =>
        Get(Place(loaded, options, limits), options, loaded.Sent, () => TrackerPlayer.PrepareFrom(whole, frame, options, limits, token), token);

    // a plan holds its module, and that names its sample files: the same music with other paths (another project, another visitor) has a plan of its own
    private static string Place(TrackerLoaded loaded, TrackerPlayOptions options, TrackerLimits limits) => string.Join(
        '\n', [Key(loaded, options), loaded.Sent ? "sent" : "here", Cost(limits), .. loaded.Module.Samples.Select(s => s.TextPath).Where(p => p.Length > 0)]);

    // what a plan and its players work with; the other limits only count while a module is read
    private static string Cost(TrackerLimits limits) =>
        FormattableString.Invariant($"{limits.MaxTicks},{limits.MaxVoices},{limits.MaxStateBytes},{limits.MaxMutatedBytes},{limits.MaxIssues}");

    private static TrackerPlan Get(string key, TrackerPlayOptions options, bool sent, Func<TrackerPlan> make, CancellationToken token)
    {
        token.ThrowIfCancellationRequested();
        long before;
        lock (Gate)
        {
            if (Kept.Find(key) is { } known) return known;
            before = cleared;
        }

        TrackerPlan plan;
        try
        {
            Interlocked.Increment(ref made);
            plan = make();
        }
        catch (ArgumentException ex)
        {
            throw new AmpleException("AMP5810", $"The module cannot be played this way: {ex.Message}");
        }

        if (plan.End == TrackerEnd.LimitReached && options.Repeats >= 0)
        {
            throw new AmpleException(
                "AMP5813",
                FormattableString.Invariant($"The module goes on longer than one render may take ({plan.LengthFrames / options.SampleRate / 60} minutes). ")
                + "Write a stop, or end loop with a length.");
        }

        long size = TrackerSize.Of(plan) + (2L * key.Length);
        lock (Gate)
        {
            if (before == cleared) Kept.Keep(key, plan, size, sent);
        }

        return plan;
    }

    /// <summary>Lets go of every plan (the memory runs low). A plan that is being made goes to who asked for it and is not kept.</summary>
    public static void Clear()
    {
        lock (Gate)
        {
            Kept.Clear();
            cleared++;
        }
    }
}
