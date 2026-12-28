using System.Windows;
using System.Windows.Controls;
using Ample.Language;

namespace Ample.Serendipity;

/// <summary>The tempo lane of the arrangement and of the playlist: the later tempos and meters of the song. Each change is one edit of the text, so Undo and Redux get it.</summary>
public sealed partial class SongDocument
{
    private readonly List<TempoLane> tempoLanes = [];

    /// <summary>Gets the tempo lanes, that of the arrangement first, for a test.</summary>
    internal IReadOnlyList<TempoLane> TempoLanes => tempoLanes;

    // a view with the lane on top of it
    private DockPanel WithTempoLane<TView>(TView view)
        where TView : FrameworkElement, IBarView, IRowScroll
    {
        TempoLane lane = new(view)
        {
            EntryChange = ChangeTimeline,
            TempoHereChange = (bar, tempo) => TimelineEdit(
                (doc, spec) => Ample.Language.TimelineEdits.TempoAt(doc, spec, bar, tempo), $"The tempo in bar {bar} is {TempoLaneItems.Number(tempo)} now."),
            StartTempoChange = tempo => TimelineEdit(
                (doc, spec) => Ample.Language.TimelineEdits.TempoAt(doc, spec, 1, tempo), $"The song starts at {TempoLaneItems.Number(tempo)} BPM now."),
            StartMeterChange = (top, bottom) => TimelineEdit(
                (doc, spec) => Ample.Language.TimelineEdits.MeterAt(doc, spec, 1, top, bottom), $"The song starts in {top}/{bottom} now."),
            CursorBar = TempoCursor,
        };
        tempoLanes.Add(lane);
        DockPanel page = new() { LastChildFill = true };
        DockPanel.SetDock(lane, Dock.Top);
        page.Children.Add(lane);
        page.Children.Add(RowScrollBar.Beside(view));
        return page;
    }

    // the bar the tempo box is about: the bar that plays, else the first bar of the loop range, else the start of the song
    private int TempoCursor() => lastPlayBar is { } playing ? Math.Max(1, (int)Math.Floor(playing + 1e-9)) : Loop?.Start ?? 1;

    private void ShowTempoLanes(AmpleDocument doc)
    {
        foreach (TempoLane lane in tempoLanes) lane.Show(doc.Project, doc.Spec ?? session.Spec);
        ShowTempoRow();
    }

    private bool tempoAsked;

    /// <summary>Shows the tempo changes above the arrangement, as the menu of the tempo asks. AMPLE Metal keeps the row away from a song that has none.</summary>
    internal void AskTempoRow()
    {
        tempoAsked = true;
        ShowTempoRow();
    }

    private void ShowTempoRow()
    {
        if (!StudioMaterials.On || tempoLanes.Count == 0) return;
        tempoLanes[0].Visibility = tempoAsked || tempoLanes[0].Chips.Any(c => c.Item.Entry is not null) ? Visibility.Visible : Visibility.Collapsed;
    }

    private void FollowTempoLanes()
    {
        int bar = TempoCursor();
        foreach (TempoLane lane in tempoLanes) lane.Follow(bar);
    }

    private bool ChangeTimeline(TimelineEntry? old, TimelineEntry? next) => TimelineEdit(
        (doc, spec) =>
        {
            // the entry of the text as it is now: what the chip was drawn from can be a check old
            TimelineEntry? now = old is null ? null : doc.Project?.Timeline?.Entries.FirstOrDefault(e => e.ToString() == old.ToString());
            return old is not null && now is null
                ? new EditResult([], $"\"{old}\" is not in the song any more.")
                : Ample.Language.TimelineEdits.Change(doc, spec, now, next);
        },
        old is null ? $"Added {next}." : next is null ? $"Removed {old}." : $"{old} is {next} now.");

    // one edit of the later tempos and meters; false when it was refused (the reason is in the status line)
    private bool TimelineEdit(Func<AmpleDocument, SpecData, EditResult> edit, string done)
    {
        long before = Revision;
        ApplyEdit(
            (doc, text) =>
            {
                EditResult made = edit(doc, doc.Spec ?? session.Spec);
                return made.Ok ? (Edits.Apply(text, made.Edits), null) : (null, made.Error);
            },
            done);
        return Revision != before;
    }
}
