using System.IO;
using System.Windows;
using System.Windows.Controls;
using static Ample.Serendipity.Tests.DialogParts;
using static Ample.Serendipity.Tests.MainWindowRig;

namespace Ample.Serendipity.Tests;

/// <summary>
/// The acts of the history the way a person does them: in the real main window, on a real project, with the real dialogs. What the tabs show, what is on the disk and
/// what the history holds are read afterwards.
/// </summary>
[Collection("Studio settings (process-wide AMPLE_STUDIO_SETTINGS)")]
public sealed class HistoryActsWindowTests
{
    [Fact]
    public void Going_to_another_branch_asks_about_unsaved_work_and_the_open_tab_follows() => Check(rig =>
    {
        SongDocument song = rig.Song;
        song.RestoreText(Edited, "typed");
        rig.Expect("Unsaved changes", window =>
        {
            Assert.Contains("song.amplet", string.Join("\n", All<TextBlock>(window).Select(t => t.Text)));
            Invoke(Named<Button>(window, "Cancel"));
        });
        Do(rig.Window.HistoryActs.GoToLineAsync("studio"));
        Assert.Equal((Edited, true, "garage"), (song.Text, song.Dirty, Now(rig).Current));
        Assert.Equal(Two, File.ReadAllText(rig.File("song.amplet")));

        rig.Expect("Unsaved changes", window => Invoke(Named<Button>(window, "Discard them")));
        Do(rig.Window.HistoryActs.GoToLineAsync("studio"));
        Assert.Equal((One, false, "studio"), (song.Text, song.Dirty, Now(rig).Current));
        Assert.Equal(One, File.ReadAllText(rig.File("song.amplet")));
        Assert.Contains("On studio.", rig.Window.Status.Text);
        Assert.Same(song, rig.Song);   // the tab stays, with its steps
        song.Undo();
        song.Undo();
        Assert.Equal((Edited, true), (song.Text, song.Dirty));

        rig.Expect("Unsaved changes", window => Invoke(Named<Button>(window, "Save first")));
        Do(rig.Window.HistoryActs.GoToLineAsync("garage"));
        Assert.Equal((Two, false), (song.Text, song.Dirty));
        Do(rig.Window.HistoryActs.GoToLineAsync("studio"));
        Assert.Equal(Edited, song.Text);   // what was saved first is on the branch that was left
    });

    [Fact]
    public void Go_here_on_an_older_revision_makes_a_branch_with_the_name_that_was_typed_and_leaves_look_only() => Check(rig =>
    {
        string first = Now(rig).Tags.Single(t => t.Name == "first").NodeId;
        Do(rig.Session.PromoteAsync(Now(rig).Lines.Single(l => l.Name == "garage").Head));   // no branch ends at the first revision any more
        Do(rig.Window.EnterLookOnlyAsync("tag:first"));
        rig.Expect("Create a branch", window =>
        {
            Named<TextBox>(window, "Branch name").Text = "idea";
            Invoke(Named<Button>(window, "Create the branch"));
        });
        Do(rig.Window.HistoryActs.GoToNodeAsync(first));
        Assert.False(rig.Window.LookOnly);
        Assert.Equal(("idea", first), (Now(rig).Current, Now(rig).Lines.Single(l => l.Name == "idea").Head));
        Assert.Equal((One, false), (rig.Song.Text, rig.Song.Dirty));
    });

    [Fact]
    public void Save_all_work_and_checkpoint_writes_the_open_files_and_takes_the_revision() => Check(rig =>
    {
        rig.Song.RestoreText(Edited, "typed");
        rig.Expect("Checkpoint", window =>
        {
            Named<TextBox>(window, "Checkpoint name").Text = "chorus";
            Invoke(Named<Button>(window, "Save all work and checkpoint"));
        });
        Do(rig.Window.HistoryActs.CheckpointAsync());
        Assert.Equal((Edited, false), (File.ReadAllText(rig.File("song.amplet")), rig.Song.Dirty));
        Assert.Contains(Now(rig).Nodes, n => n.Message == "chorus");
        rig.Expect("Checkpoint", window =>
        {
            Named<TextBox>(window, "Checkpoint name").Text = "chorus works";
            Invoke(Named<Button>(window, "Saved files only"));
        });
        rig.Expect("Nothing changed", window => Invoke(Named<Button>(window, "Tag it")));
        Do(rig.Window.HistoryActs.CheckpointAsync());
        Assert.Contains(Now(rig).Tags, t => t.Name == "chorus works");
    });

    [Fact]
    public void Making_garage_the_main_branch_shows_the_changes_first() => Check(rig =>
    {
        rig.Expect("Make garage the main branch", window => Invoke(Named<Button>(window, "Cancel")));
        Do(rig.Window.HistoryActs.PromoteAsync());
        Assert.DoesNotContain(Now(rig).Nodes, n => n.Kind == "promote");
        rig.Expect("Make garage the main branch", window =>
        {
            Assert.Contains("• song.amplet: changed", All<TextBlock>(window).Select(t => t.Text));
            Invoke(Named<Button>(window, "Make garage the main branch"));
        });
        Do(rig.Window.HistoryActs.PromoteAsync());
        Assert.Contains(Now(rig).Nodes, n => n.Kind == "promote");
        Assert.Contains("studio is now what garage was.", rig.Window.Status.Text);
    });

    [Fact]
    public void Dropping_a_branch_and_moving_and_removing_a_tag_go_through_the_one_dialog() => Check(rig =>
    {
        Do(rig.Session.ForkAsync("idea", null));
        rig.Expect("Drop the line 'idea'", window => Invoke(Named<Button>(window, "Cancel")));
        Do(rig.Window.HistoryActs.DropLineAsync("idea"));
        Assert.False(Now(rig).Lines.Single(l => l.Name == "idea").Archived);
        rig.Expect("Drop the line 'idea'", Accept);
        Do(rig.Window.HistoryActs.DropLineAsync("idea"));
        Assert.True(Now(rig).Lines.Single(l => l.Name == "idea").Archived);
        Do(rig.Window.HistoryActs.BringBackAsync("idea"));
        Assert.False(Now(rig).Lines.Single(l => l.Name == "idea").Archived);

        string tip = Now(rig).Lines.Single(l => l.Name == "garage").Head;
        rig.Expect("Move a tag", window =>
        {
            All<ListBox>(window).Single().SelectedIndex = 0;
            Invoke(Named<Button>(window, "Go on"));
        });
        rig.Expect("Move the tag 'first'", Accept);
        Do(rig.Window.HistoryActs.MoveTagAsync("first"));
        Assert.Equal(tip, Now(rig).Tags.Single(t => t.Name == "first").NodeId);
        rig.Expect("Remove the tag 'first'", Accept);
        Do(rig.Window.HistoryActs.RemoveTagAsync("first"));
        Assert.Empty(Now(rig).Tags);
        Assert.Contains("The revision stays.", rig.Window.Status.Text);
    });

    [Fact]
    public void Cleaning_up_the_history_shows_what_goes_and_a_second_time_there_is_nothing() => Check(rig =>
    {
        Do(rig.Session.ForkAsync("idea", null));
        Do(rig.Session.GoAsync("idea"));
        WriteAsAnotherProgram(rig.File("song.amplet"), Edited);
        Do(rig.Session.CheckpointAsync("a dead end"));
        Do(rig.Session.GoAsync("garage"));
        rig.Expect("Drop the line 'idea'", Accept);
        Do(rig.Window.HistoryActs.DropLineAsync("idea"));
        string dead = Now(rig).Nodes.Single(n => n.Message == "a dead end").NodeId;
        rig.Expect("Clean up", Accept);
        Do(rig.Window.HistoryActs.CleanupAsync());
        Assert.True(Now(rig).Nodes.All(n => n.NodeId != dead || n.Reclaimed));
        Assert.Equal((Two, Two), (File.ReadAllText(rig.File("song.amplet")), rig.Song.Text));
    });

    // after a switch the Studio looks at the files it wrote, in the background, for some milliseconds: a program that writes then is refused and tries again
    private static void WriteAsAnotherProgram(string file, string text) => WpfThread.PumpUntil(
        () =>
        {
            try
            {
                File.WriteAllText(file, text);
                return true;
            }
            catch (IOException)
            {
                return false;
            }
        },
        0,
        10_000,
        file + " is free to write");

    private static HistorySnapshot Now(MainWindowRig rig) => Do(rig.Session.ReadHistoryAsync());

    // types what the dialog asks for, gives a reason and does it
    private static void Accept(Window window)
    {
        Assert.False(Named<Button>(window, "Do it").IsEnabled);
        Named<TextBox>(window, "Type the text exactly").Text = Named<TextBlock>(window, "What to type").Text["Type exactly: ".Length..];
        Named<TextBox>(window, "Reason").Text = "a check";
        Invoke(Named<Button>(window, "Do it"));
    }
}
