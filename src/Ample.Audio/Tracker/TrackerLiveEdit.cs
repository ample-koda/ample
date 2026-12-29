using System.Collections.Immutable;
using Ample.Audio.Engine;
using Ample.Audio.Streaming;
using Ample.Core.Abstractions;
using Ample.Tracker;

namespace Ample.Audio.Tracker;

/// <summary>What came of an edit of a tracker block that plays.</summary>
/// <param name="Outcome">Whether it plays the new music.</param>
/// <param name="Shift">The frames that the place that sounds moved by (an order was put in before it): the song goes on that much later or earlier; 0 when it stays.</param>
public readonly record struct TrackerLiveEditResult(TrackerEditOutcome Outcome, long Shift);

/// <summary>New music for a tracker block that plays (plan/tracker/PRODUCT-ENGINE.md section 7): what is heard goes on, and from the hand-over on it is the build of the new text.</summary>
public static class TrackerLiveEdit
{
    /// <summary>Hands the music of a twin that was just made to the players of the one that plays. Never for the audio thread: it walks to the place.</summary>
    /// <param name="playing">The twin that plays; every other output of the block that shares its players goes over at the same frame.</param>
    /// <param name="fresh">The twin of the block after the edit; it is only read.</param>
    /// <param name="token">Ends the work; the old music plays on.</param>
    /// <returns>What came of it.</returns>
    public static TrackerLiveEditResult Take(IStreamingInstrument playing, IStreamingInstrument fresh, CancellationToken token)
    {
        if (Of(playing) is not { } now || Of(fresh) is not { } next) return new TrackerLiveEditResult(TrackerEditOutcome.Other, 0);
        TrackerPrepared before = now.Tiles.Prepared, after = next.Tiles.Prepared;
        if (!now.Tiles.Follows(after)) return new TrackerLiveEditResult(TrackerEditOutcome.Other, 0);
        long at = Math.Clamp(playing.Position, 0, now.LengthFrames), there = OnlyTicks(before, after) ? at : PlaceOf(before, after, at);
        if (there != at)
        {
            now.Tiles.Prepare(after, there, token);
            return new TrackerLiveEditResult(TrackerEditOutcome.Taken, there - at);
        }

        return new TrackerLiveEditResult(now.Tiles.Change(after, token), 0);
    }

    // Another length of a tick moves every place by part of a frame per tick: milliseconds, not a pattern. A jump along with it makes the whole live tree again, which is silent
    // for half a second, so the player takes it where it stands; that place of the song is then the one of the build.
    private static bool OnlyTicks(TrackerPrepared before, TrackerPrepared after) =>
        before.Plan.Options.Ticks != after.Plan.Options.Ticks
            && TrackerPlanCache.Key(before.Loaded, before.Plan.Options with { Ticks = after.Plan.Options.Ticks }) == after.Key;

    /// <summary>Whether two twins play from the same players (the outputs of one block in one tree).</summary>
    /// <param name="a">One twin.</param>
    /// <param name="b">Another.</param>
    /// <returns>True when an edit of one is an edit of both.</returns>
    public static bool Shared(IStreamingInstrument a, IStreamingInstrument b) => Of(a) is { } x && Of(b) is { } y && ReferenceEquals(x.Tiles, y.Tiles);

    private static TrackerStream? Of(IStreamingInstrument twin) => ChannelFold.Inside(twin) as TrackerStream;

    /// <summary>Whether a twin was made from a file.</summary>
    /// <param name="twin">The twin.</param>
    /// <param name="path">The file, from the project, with <c>/</c>.</param>
    /// <returns>True when it reads the file, or would if it were there.</returns>
    public static bool Reads(IStreamingInstrument twin, string path) =>
        Of(twin) is { } tracker && (tracker.Tiles.Prepared.Loaded.Files.Any(f => string.Equals(f.Path, path, StringComparison.OrdinalIgnoreCase))
            || tracker.Tiles.Prepared.Loaded.Passed.Contains(path, StringComparer.OrdinalIgnoreCase)
            || tracker.Tiles.Prepared.Loaded.Missing.Any(m => path.EndsWith(m.Name.Replace('\\', '/'), StringComparison.OrdinalIgnoreCase)));

    /// <summary>Why a block has no twin: the refusal of the build, as a sentence with its code.</summary>
    /// <param name="block">The block.</param>
    /// <param name="projectRoot">The folder of the project.</param>
    /// <param name="token">Ends the wait: a newer edit came.</param>
    /// <returns>The reason, or null when its music can be read.</returns>
    public static string? Refusal(Ample.Language.BlockNode block, string projectRoot, CancellationToken token = default)
    {
        ArgumentNullException.ThrowIfNull(block);
        try
        {
            TrackerLoadResult read = TrackerFiles.TryLoad(BuildFiles.Of(projectRoot, null), block, TrackerLimits.Default, token);
            return read.Loaded is null ? $"{read.Message ?? "its music cannot be read"} ({read.Code ?? "AMP5810"})" : null;
        }
        catch (Exception ex) when (ex is AmpleException or IOException or UnauthorizedAccessException)
        {
            return ex.Message;
        }
    }

    /// <summary>The frame of the block after an edit where the same place of the music sounds: the order (as it is counted now), the row and the time in the row.</summary>
    /// <param name="before">The block before the edit.</param>
    /// <param name="after">The block after it.</param>
    /// <param name="frame">The frame of the block.</param>
    /// <returns>The frame; the same one when the place did not move, or is not played any more.</returns>
    public static long PlaceOf(TrackerPrepared before, TrackerPrepared after, long frame)
    {
        ArgumentNullException.ThrowIfNull(before);
        ArgumentNullException.ThrowIfNull(after);
        long module = TrackerTiles.ModuleFrame(before.Places, frame), origin = frame - module;
        if (module >= before.PlanAt(frame).LengthFrames) return frame;
        long there = origin + PlaceOf(before.PlanAt(frame), after.PlanAt(frame), module);
        // a placement that begins the module again ends where it ends: a place behind it is not heard there
        return TrackerTiles.ModuleFrame(after.Places, there) == there - origin && there < after.Places.Frames ? there : frame;
    }

    /// <summary>The frame of a module after an edit where the same place of the music sounds.</summary>
    /// <param name="before">The plan before the edit.</param>
    /// <param name="after">The plan after it.</param>
    /// <param name="module">The frame of the module.</param>
    /// <returns>The frame; the same one when the place did not move, or is not played any more.</returns>
    public static long PlaceOf(TrackerPlan before, TrackerPlan after, long module)
    {
        ArgumentNullException.ThrowIfNull(before);
        ArgumentNullException.ThrowIfNull(after);
        if (module <= TrackerPlan.SameUntil(before, after) || !before.Options.PlayPatterns || !after.Options.PlayPatterns) return module;
        IReadOnlyList<TrackerRowTime> old = TrackerNear.RowsOf(before), rows = TrackerNear.RowsOf(after);
        int at = Last(old, module);
        if (at < 0 || module >= before.LengthFrames) return module;
        TrackerRowTime row = old[at];
        int order = OrderOf(OrdersOf(before), OrdersOf(after), row.Order);
        if (order < 0) return module;
        // the same visit of the place: a pattern that is played twice is told apart by how often it came before
        int visit = 0;
        for (int i = 0; i < at; i++)
        {
            if (old[i].Order == row.Order && old[i].Row == row.Row) visit++;
        }

        int found = -1;
        for (int i = 0; i < rows.Count; i++)
        {
            if (rows[i].Order != order || rows[i].Row != row.Row) continue;
            found = i;
            if (visit-- == 0) break;
        }

        if (found < 0) return module;
        long into = module - row.Frame, end = found + 1 < rows.Count ? rows[found + 1].Frame : after.LengthFrames;
        return rows[found].Frame + Math.Clamp(into, 0, Math.Max(0, end - rows[found].Frame - 1));
    }

    /// <summary>The number of an order after orders were put in, taken out or replaced: what is the same at the front and at the back stays the same order.</summary>
    /// <param name="before">The list before.</param>
    /// <param name="after">The list after.</param>
    /// <param name="order">An order of the list before.</param>
    /// <returns>Its number now, or -1 when it was taken out.</returns>
    internal static int OrderOf(ReadOnlySpan<ushort> before, ReadOnlySpan<ushort> after, int order)
    {
        int head = 0, tail = 0, least = Math.Min(before.Length, after.Length);
        while (head < least && before[head] == after[head]) head++;
        while (tail < least - head && before[^(tail + 1)] == after[^(tail + 1)]) tail++;
        if (order < 0 || order >= before.Length) return -1;
        // the same pattern several times in a row: the copy that was put in cannot be told from the others, so the place moves with the back
        if (order >= before.Length - tail) return order + after.Length - before.Length;
        if (order < head) return order;
        return after.Length == before.Length ? order : -1;
    }

    private static ReadOnlySpan<ushort> OrdersOf(TrackerPlan plan)
    {
        ImmutableArray<TrackerSequence> all = plan.Module.Sequences;
        int sequence = plan.Options.Sequence;
        return sequence < all.Length ? all[sequence].Orders.AsSpan() : [];
    }

    private static int Last(IReadOnlyList<TrackerRowTime> rows, long frame)
    {
        int low = 0, high = rows.Count - 1, found = -1;
        while (low <= high)
        {
            int middle = (low + high) / 2;
            if (rows[middle].Frame <= frame) (found, low) = (middle, middle + 1);
            else high = middle - 1;
        }

        return found;
    }
}
