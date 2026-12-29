using System.Runtime.CompilerServices;
using Ample.Tracker;

namespace Ample.Audio.Tracker;

/// <summary>
/// A tracker block that begins in the middle without what sounded before: at the row that sounds at a frame, with the speed, the tempo, the volumes and the values of its plugins
/// as they are there. It is not the take (held notes, echoes, effect memories and volume slides from before are missing), but it is there at once, while the exact place is worked out.
/// </summary>
internal static class TrackerNear
{
    private static readonly ConditionalWeakTable<TrackerPlan, IReadOnlyList<TrackerRowTime>> Known = [];

    /// <summary>The block as it begins near a frame.</summary>
    /// <param name="block">The block.</param>
    /// <param name="frame">The frame, on the block's own time.</param>
    /// <returns>The block, or null when it is silent there or begins there anyway.</returns>
    public static TrackerPrepared? Of(TrackerPrepared block, long frame)
    {
        ArgumentNullException.ThrowIfNull(block);
        TrackerPlaces places = block.Places;
        int part = -1;
        for (int i = 0; i < places.Parts.Count && part < 0; i++)
        {
            if (frame < places.Parts[i].End) part = i;
        }

        TrackerPlan whole = block.PlanOf(part);
        TrackerPlayOptions options = whole.Options;
        if (part < 0 || !options.PlayPatterns) return null;
        (long start, long end) = places.Parts[part];
        long origin = places.Restart ? start : 0;   // the frame of the block that is frame 0 of the module
        if (RowAt(whole, Math.Max(frame, start) - origin) is not { Frame: > 0 } row) return null;
        TrackerPlayOptions from = options with
        {
            StartOrder = row.Order,
            StartRow = row.Row,
            MaxFrames = Math.Max(1, end - origin - row.Frame),
            TempoMap = TrackerTempoMap.From(options.TempoMap, row.Frame),
            Notes = [.. options.Notes.Where(n => n.Frame >= row.Frame).Select(n => n with { Frame = n.Frame - row.Frame })],
        };
        TrackerLoaded loaded = block.Loaded with
        {
            // what the rows before it left behind depends on the whole plan
            Identity = FormattableString.Invariant($"{block.Loaded.Identity}@{row.Frame} of {options.Identity}"),
        };
        // no token: a seek of a live twin (IStreamingInstrument gives none); the plan is made from the one that is there, not from the module
        TrackerPlan plan = TrackerPlanCache.GetFrom(loaded, whole, row.Frame, from, TrackerLimits.Default, CancellationToken.None);
        return block with
        {
            Loaded = loaded,
            Settings = block.Settings with { Options = from },
            Plan = plan,
            Plans = [],
            Places = TrackerPlaces.From(origin + row.Frame, end, places.Frames),
        };
    }

    /// <summary>The rows of a plan as they are played, worked out once per plan.</summary>
    /// <param name="plan">The plan.</param>
    /// <returns>The rows.</returns>
    // no token: the rows are kept for every reader of the plan, so the end of one may not take them from the others
    public static IReadOnlyList<TrackerRowTime> RowsOf(TrackerPlan plan) => Known.GetValue(plan, static p => TrackerTimeline.Rows(p, CancellationToken.None));

    private static TrackerRowTime? RowAt(TrackerPlan plan, long frame)
    {
        IReadOnlyList<TrackerRowTime> rows = RowsOf(plan);
        int low = 0, high = rows.Count - 1, found = -1;
        while (low <= high)
        {
            int middle = (low + high) / 2;
            if (rows[middle].Frame <= frame) (found, low) = (middle, middle + 1);
            else high = middle - 1;
        }

        return found < 0 ? null : rows[found];
    }
}
