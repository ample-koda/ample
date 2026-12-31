using System.Windows;
using System.Windows.Input;
using Ample.Docs;
using Ample.Language;

namespace Ample.Serendipity.Tests;

/// <summary>What is chosen in the arrangement while the song is read again.</summary>
public sealed class TimelineViewTests
{
    private static AmpleDocument Song(string more) => Parser.Parse(
        "composition \"t\" { ample 3 tempo 120 master-seed 1 }\n\nmidi-clip a at 1 for 4 {\n  notes 1:0:1:50:90\n}\n" + more,
        SpecRoot.At(global::Ample.Testing.RepoRoot.Folder).LoadSpecData());

    // "Sequence contains no matching element": the lane of a control was looked for between the lanes with clips
    [Fact]
    public void A_chosen_control_stays_chosen_when_the_song_changes_and_goes_with_its_block() => WpfThread.Run(() =>
    {
        TimelineView view = new();
        view.Measure(new Size(800, 400));
        view.Arrange(new Rect(0, 0, 800, 400));
        view.Show(Song(string.Empty), ["wob"]);
        for (double y = 0; y < 400 && view.SelectedBlock != "wob"; y += 4) view.PressHeader(y);
        Assert.Equal("wob", view.SelectedBlock);
        view.Show(Song("\nsynth lead {\n}\n"), ["wob"]);
        Assert.Equal("wob", view.SelectedBlock);
        view.Show(Song(string.Empty), []);
        Assert.Null(view.SelectedBlock);
    });

    private static AmpleDocument Clips(string clips) => Song($"\nsynth lead at {clips} {{\n  from a.notes -> notes\n}}\n");

    // The clip is held by its lane and its number: another clip that had that number by then was moved
    [Theory]
    [InlineData("1 for 2, 3 for 1, 13 for 4", true)]
    [InlineData("1 for 4", true)]
    [InlineData("1 for 4", false)]
    [InlineData("1 for 2, 3 for 1, 13 for 4", false)]   // changed, and not read by the view yet
    public void A_drag_that_is_let_go_after_the_song_changed_changes_nothing_and_says_so_once(string clips, bool read) => WpfThread.Run(() =>
    {
        (TimelineView view, List<string> asked, List<string> told) = View();
        DragWhile(view, clips, read);
        Assert.Empty(asked);
        Assert.Equal([PlaylistView.SongChanged], told);
    });

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void A_change_somewhere_else_during_a_drag_does_not_refuse_it(bool read) => WpfThread.Run(() =>
    {
        (TimelineView view, List<string> asked, List<string> told) = View();
        DragWhile(view, "1 for 4, 5 for 4, 25 for 4", read);
        Assert.Single(asked);
        Assert.Empty(told);
    });

    // the text changes while the second clip is dragged, and the view reads it (as after a check) or not yet
    private static void DragWhile(TimelineView view, string clips, bool read)
    {
        long revision = 0;
        view.TextRevision = () => revision;
        view.ReadNow = () => view.Show(Clips(clips));
        Point at = Middle(view);
        view.HoldClip(at);
        view.DragClip(at + new Vector(200, 0));
        revision++;
        if (read) view.Show(Clips(clips));
        view.DropClip();
    }

    [Fact]
    public void A_drag_is_made_when_the_same_song_is_read_again_and_right_after_another_drag() => WpfThread.Run(() =>
    {
        (TimelineView view, List<string> asked, List<string> told) = View();
        view.TextRevision = () => asked.Count;   // every edit is made
        Point at = Middle(view);
        view.HoldClip(at);
        view.Show(Clips("1 for 4, 5 for 4"));
        view.DragClip(at + new Vector(200, 0));
        view.DropClip();
        string first = Assert.Single(asked);
        // the next drag begins before the song of the first one is read, which happens while the clip is held
        at = Middle(view);
        view.HoldClip(at);
        view.Show(Clips($"1 for 4, {first} for 4"));
        view.DragClip(at + new Vector(200, 0));
        view.DropClip();
        Assert.Equal(2, asked.Count);
        Assert.Empty(told);
    });

    [Theory]
    [InlineData(0.5, true)]
    [InlineData(0.01, false)]
    [InlineData(0.99, false)]
    public void A_clip_says_whether_it_was_moved_or_its_edge_was_dragged(double grip, bool moved) => WpfThread.Run(() =>
    {
        (TimelineView view, _, _) = View();
        List<bool> how = [];
        view.PartChanged += (_, _, _, _, m) => how.Add(m);
        Rect box = view.ClipBox(1, 1);
        Point at = new(box.Left + (box.Width * grip), box.Top + (box.Height / 2));
        view.HoldClip(at);
        view.DragClip(at + new Vector(200, 0));
        view.DropClip();
        Assert.Equal([moved], how);
    });

    // the text has the clip where the first key put it, and the check has not come yet: the second key goes on from there (PV-7 of plan/open-followups.md)
    [Theory]
    [InlineData("1 for 4, 9 for 4", "arr-move-later", "10")]
    [InlineData("1 for 4, 9 for 4", "arr-longer", "9")]
    public void A_key_counts_from_the_song_as_its_text_is_now(string clips, string command, string asked) => WpfThread.Run(() =>
    {
        (TimelineView view, List<string> made, _) = View();
        view.ChooseClip((1, 1));
        AmpleDocument now = Clips(clips);
        view.SongNow = () => now;
        view.ReadNow = () => view.Show(now);
        Assert.True(view.ClipCommand(command));
        Assert.Equal([asked], made);
    });

    // Delete lets go of the choice: a second one does nothing, also before the check; the arrows begin where the clip was
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void A_second_delete_takes_no_other_clip(bool read) => WpfThread.Run(() =>
    {
        (TimelineView view, List<string> made, _) = View();
        AmpleDocument now = Clips("1 for 3, 5 for 3, 9 for 3");
        view.Show(now);
        view.SongNow = () => now;
        view.ReadNow = () => view.Show(now);
        List<int> removed = [];
        long revision = 0;
        view.TextRevision = () => revision;
        view.PartRemoveRequested += (_, part) => { removed.Add(part); revision++; };
        view.ChooseClip((1, 1));
        view.DeleteChosen();
        now = Clips("1 for 3, 9 for 3");
        if (read) view.Show(now);
        view.DeleteChosen();
        Assert.Equal([1], removed);
        Assert.True(view.KeyboardSelect(Key.Right, ModifierKeys.None));
        Assert.True(view.ClipCommand("arr-longer"));
        Assert.Equal(["9"], made);
    });

    // the second clip of the second lane
    private static Point Middle(TimelineView view)
    {
        Rect box = view.ClipBox(1, 1);
        return new Point(box.Left + (box.Width / 2), box.Top + (box.Height / 2));
    }

    private static (TimelineView View, List<string> Asked, List<string> Told) View()
    {
        TimelineView view = new();
        view.Measure(new Size(1200, 400));
        view.Arrange(new Rect(0, 0, 1200, 400));
        List<string> asked = [], told = [];
        view.PartChanged += (_, _, at, _, _) => asked.Add(at.ToString(System.Globalization.CultureInfo.InvariantCulture));
        view.Said += told.Add;
        view.Show(Clips("1 for 4, 5 for 4"));
        return (view, asked, told);
    }
}
