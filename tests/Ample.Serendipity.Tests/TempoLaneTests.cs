using System.IO;
using System.Windows;
using System.Windows.Automation.Peers;
using System.Windows.Automation.Provider;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Threading;
using Ample.Language;

namespace Ample.Serendipity.Tests;

/// <summary>The tempo lane, the meter flags and the tempo box of the Studio (T-21, T-22, T-23): each change is one edit of the song and one step of Undo.</summary>
public sealed class TempoLaneTests
{
    private static async Task Run(Action<SongDocument, TempoLane> body)
    {
        string project = Path.Combine(Path.GetTempPath(), "ample-tempo-" + Guid.NewGuid().ToString("N")[..8]);
        using StudioSession session = await StudioSession.OpenAsync(project, StudioSession.FindAmpleRoot());
        WpfThread.Run(() =>
        {
            // the check of a song goes on where it began: on the thread of the views
            SynchronizationContext.SetSynchronizationContext(new DispatcherSynchronizationContext(Dispatcher.CurrentDispatcher));
            SongDocument doc = new(session, Path.Combine(project, "lane.amplet"), SongMapStudioTests.Song);
            WpfThread.PumpUntil(() => doc.TempoLanes[0].Chips.Count == 4, 0, 60_000);
            body(doc, doc.TempoLanes[0]);
        });
    }

    private static TempoChip Chip(TempoLane lane, bool meter, int? bar) => lane.Chips.Single(c => c.Item.IsMeter == meter && c.Item.Entry?.Bar == bar);

    private static void Same(string expected, SongDocument doc) => Assert.Equal(expected, doc.Text.Replace("\r\n", "\n", StringComparison.Ordinal));

    [Fact]
    [Trait("Tracker", "T-21")]
    public Task The_lane_shows_the_start_and_every_later_tempo_and_meter() => Run((_, lane) =>
    {
        Assert.Equal(["120", "4/4", "90", "3/4"], lane.Chips.Select(c => (string)c.Content));
        Assert.Equal("90 BPM from bar 5.", Chip(lane, false, 5).Item.Tip);
    });

    [Fact]
    [Trait("Tracker", "T-21")]
    public Task A_new_tempo_a_moved_one_and_a_deleted_one_are_each_one_edit_and_one_undo() => Run((doc, lane) =>
    {
        lane.Asker = (_, _, start, check) =>
        {
            Assert.Equal("tempo 90 at 17", start);
            Assert.NotNull(check("tempo 9000 at 17"));
            Assert.Null(check("tempo 140 at 17 over 4"));
            return "tempo 140 at 17 over 4";
        };
        lane.New(false, 17);
        Assert.Contains("  tempo 140 at 17 over 4  ", doc.Text, StringComparison.Ordinal);   // the song keeps its composition on one line
        doc.Undo();
        Same(SongMapStudioTests.Song, doc);
        Assert.True(lane.EntryChange!(Chip(lane, false, 5).Item.Entry, TempoLaneItems.Moved(Chip(lane, false, 5).Item.Entry!, 7)));
        Same(SongMapStudioTests.Song.Replace("tempo 90 at 5", "tempo 90 at 7", StringComparison.Ordinal), doc);
        doc.Undo();
        Same(SongMapStudioTests.Song, doc);
        Assert.True(lane.EntryChange!(Chip(lane, false, 5).Item.Entry, null));
        Assert.DoesNotContain("tempo 90", doc.Text, StringComparison.Ordinal);
        doc.Undo();
        Same(SongMapStudioTests.Song, doc);
    });

    [Fact]
    [Trait("Tracker", "T-21")]
    public Task What_the_song_cannot_have_is_refused_and_changes_nothing() => Run((doc, lane) =>
    {
        Assert.True(lane.EntryChange!(null, TimelineEntry.OfTempo(7, Ample.Tracker.Rational.One, 100)));
        string text = doc.Text;
        Assert.False(lane.EntryChange!(null, TimelineEntry.OfTempo(7, Ample.Tracker.Rational.One, 110)));   // two tempos at one place
        Assert.Equal(text, doc.Text);
        Assert.False(lane.EntryChange!(TimelineEntry.OfTempo(30, Ample.Tracker.Rational.One, 100), null));   // not in the song
        Assert.Equal(text, doc.Text);
    });

    [Fact]
    [Trait("Tracker", "T-22")]
    public Task The_tempo_box_changes_the_tempo_in_force_at_the_cursor_and_says_which() => Run((doc, lane) =>
    {
        Assert.Contains("the tempo the song starts with", (string)lane.TempoBox!.ToolTip, StringComparison.Ordinal);
        doc.SetLoop(LoopRange.Of(20, 21));
        TextBox box = lane.TempoBox!;
        Assert.Equal("90", box.Text);
        Assert.Equal("The tempo in bar 20: this changes \"tempo 90 at 5\".", box.ToolTip);
        Enter(box, "9000");   // refused: the song stays
        Same(SongMapStudioTests.Song, doc);
        Enter(box, "95");
        Same(SongMapStudioTests.Song.Replace("tempo 90 at 5", "tempo 95 at 5", StringComparison.Ordinal), doc);
        doc.Undo();
        Same(SongMapStudioTests.Song, doc);
    });

    [Fact]
    [Trait("Tracker", "T-23")]
    public Task A_meter_flag_changes_the_meter_and_the_width_of_the_bars_after_it() => Run((doc, lane) =>
    {
        lane.Asker = (_, _, start, _) => start.Replace("3/4", "2/4", StringComparison.Ordinal);
        Chip(lane, true, 9).RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent));
        Same(SongMapStudioTests.Song.Replace("meter 3/4 at 9", "meter 2/4 at 9", StringComparison.Ordinal), doc);
        WpfThread.PumpUntil(() => lane.Chips.Any(c => (string)c.Content == "2/4"), 0, 60_000);
        BarAxis axis = new(doc.Parsed!.Project);
        Assert.Equal(0.5, axis.Measures(9) - axis.Measures(8), 6);
        lane.Asker = (_, _, start, _) => start == "4/4" ? "7/8" : start;
        Chip(lane, true, null).RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent));
        Assert.Contains("meter 7/8", doc.Text, StringComparison.Ordinal);
    });

    // a value set by UI Automation is an entry of the box, as Enter is
    private static void Enter(TextBox box, string text)
    {
        ((IValueProvider)UIElementAutomationPeer.CreatePeerForElement(box).GetPattern(PatternInterface.Value)).SetValue(text);
        WpfThread.PumpUntil(() => true, 100, 5_000);
    }
}
