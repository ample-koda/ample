using Ample.Tracker.Notes;

namespace Ample.Tracker;

public static partial class TrackerNotes
{
    public static partial TrackerProjection Project(TrackerPlan plan, TrackerNoteOptions options, CancellationToken token)
    {
        ArgumentNullException.ThrowIfNull(plan);
        ArgumentNullException.ThrowIfNull(options);
        return Projection.Of(plan, options, token);
    }

    /// <summary>The notes as clip texts, from the notes that <see cref="Events"/> gave for the same plan: they are not worked out a second time.</summary>
    /// <param name="plan">The plan.</param>
    /// <param name="options">The form of the text.</param>
    /// <param name="events">The notes of this plan.</param>
    /// <param name="token">Stops the work.</param>
    /// <returns>Tracks, tempo and losses.</returns>
    public static TrackerProjection Project(TrackerPlan plan, TrackerNoteOptions options, IReadOnlyList<TrackerNoteEvent> events, CancellationToken token)
    {
        ArgumentNullException.ThrowIfNull(plan);
        ArgumentNullException.ThrowIfNull(options);
        ArgumentNullException.ThrowIfNull(events);
        return Projection.Of(plan, options, events, token);
    }

    public static partial IReadOnlyList<TrackerNoteEvent> Events(TrackerPlan plan, CancellationToken token)
    {
        ArgumentNullException.ThrowIfNull(plan);
        return NoteTimeline.Of(plan, token);
    }

    public static partial IReadOnlyList<(long Frame, int Value)> Controls(TrackerPlan plan, TrackerControlSource source, CancellationToken token)
    {
        ArgumentNullException.ThrowIfNull(plan);
        List<(long Frame, int Value)> steps = [];
        foreach (ControlStep step in ControlTimeline.Of(plan, source, token)) steps.Add((step.Frame, step.Value));
        return steps;
    }
}
