using System.IO;
using System.Windows;
using System.Windows.Automation;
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
        Do(rig.Session.PromoteAsync("garage", Now(rig).Lines.Single(l => l.Name == "garage").Head));   // no branch ends at the first revision any more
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
    public void Another_branch_than_garage_is_made_the_main_branch_while_studio_is_open() => Check(rig =>
    {
        Do(rig.Window.HistoryActs.GoToLineAsync("studio"));
        Assert.Equal(One, rig.Song.Text);
        Do(rig.Session.ForkAsync("idea", "garage"));
        rig.Expect("Make a branch the main branch", window =>
        {
            ListBox names = Named<ListBox>(window, "Make a branch the main branch");
            Assert.Equal(["garage", "idea"], names.Items.OfType<ListBoxItem>().Select(i => (string)i.Tag));
            names.SelectedIndex = 1;
            Invoke(Named<Button>(window, "Go on"));
        });
        rig.Expect("Make idea the main branch", window => Invoke(Named<Button>(window, "Make idea the main branch")));
        Do(rig.Window.HistoryActs.PromoteAsync());
        Assert.Contains("studio is now what idea was.", rig.Window.Status.Text);
        Assert.Equal(Two, rig.Song.Text);
        Assert.Equal(Two, System.IO.File.ReadAllText(rig.File("song.amplet")));
    });

    [Fact]
    public void A_branch_is_merged_block_by_block_and_a_block_that_both_changed_is_chosen() => Check(rig =>
    {
        Type(rig, Song("saw", "saw"));
        Do(rig.Session.CheckpointAsync("start"));
        Do(rig.Session.ForkAsync("idea", null));
        Type(rig, Song("square", "saw"));
        Do(rig.Session.CheckpointAsync("of garage"));
        Do(rig.Window.HistoryActs.GoToLineAsync("idea"));
        Type(rig, Song("triangle", "sine") + Synth("extra", "saw"));
        Do(rig.Session.CheckpointAsync("of idea"));
        Do(rig.Window.HistoryActs.GoToLineAsync("garage"));
        rig.Expect("Merge idea into garage", window =>
        {
            _ = Named<TextBlock>(window, "Comes from idea");
            Assert.Contains("bass", All<TextBlock>(window).Select(t => t.Text));
            Invoke(Named<Button>(window, "Merge"));
            Assert.Equal("Choose a branch for lead.", Named<TextBlock>(window, "Problem").Text);
            Named<RadioButton>(window, "lead (song.amplet): idea").IsChecked = true;
            Assert.False(Named<RadioButton>(window, "lead (song.amplet): garage").IsChecked);
            Assert.Equal(string.Empty, Named<TextBlock>(window, "Problem").Text);
            Named<Expander>(window, "What differs in lead (song.amplet)").IsExpanded = true;
            window.UpdateLayout();
            Assert.All(Assert.Single(All<DiffView>(window)).Panes, p => Assert.True(p.Editor.WordWrap));
            Assert.Equal(Math.Clamp(SystemParameters.WorkArea.Width - 60, 760, 1500), window.Width);   // room for the two texts side by side
            Picture(window, "merge");
            Invoke(Named<Button>(window, "Merge"));
        });
        Do(rig.Window.HistoryActs.MergeAsync("idea"));
        Assert.Contains("idea is merged into garage.", rig.Window.Status.Text);
        Assert.Equal(Song("triangle", "sine") + Synth("extra", "saw"), rig.Song.Text);
        Assert.Equal("Merged idea into garage", Now(rig).Nodes[^1].Message);
        Assert.Equal(Now(rig).Lines.Single(l => l.Name == "idea").Head, Now(rig).Nodes[^1].OtherId);   // the graph draws the line from there
        rig.Window.ShowHistoryGraph();
        WpfThread.PumpUntil(() => rig.Window.SourceControlView.Listed.Count == 0, 400);   // the merge is a checkpoint: nothing is left to keep
        Picture(rig.Window, "merge-graph");
        rig.Window.ShowBranches("garage");
        Do(rig.Window.RefreshHistoryAsync());
        rig.Window.UpdateLayout();
        BranchesView branches = All<BranchesView>(rig.Window).Single();
        ListBoxItem merged = All<ListBoxItem>(branches).Single(i => i.Tag as string == "idea");
        Assert.Equal("merged into garage", AutomationProperties.GetItemStatus(merged));
        Assert.Contains("merged into garage", All<TextBlock>(merged).Select(t => t.Text));
        Assert.DoesNotContain(All<ListBoxItem>(branches).Except([merged]), i => AutomationProperties.GetItemStatus(i).Contains("merged", StringComparison.Ordinal));
        Picture(rig.Window, "merge-branches");
        Do(rig.Window.HistoryActs.MergeAsync("idea"));
        Assert.Contains("garage has everything of idea already.", rig.Window.Status.Text);
    });

    [Fact]
    public void Another_branch_or_checkpoint_lists_no_change_that_is_not_there() => Check(rig =>
    {
        Do(rig.Window.RefreshChangesAsync());
        WpfThread.PumpUntil(() => rig.Window.SourceControlView.Listed.Count == 0, 0);
        List<string> seen = [];
        rig.Song.DirtyChanged += () => { if (!rig.Song.Dirty) seen.AddRange(rig.Window.SourceControlView.Listed); };
        Do(rig.Window.HistoryActs.GoToLineAsync("studio"));
        Assert.Equal(One, rig.Song.Text);
        Do(rig.Window.HistoryActs.GoToLineAsync("garage"));
        Assert.Equal(Two, rig.Song.Text);
        rig.Expect("Restore a checkpoint", window => Invoke(All<Button>(window).Single(b => b.Content as string == "Restore the checkpoint")));
        Do(rig.Window.HistoryActs.RestoreRevisionAsync(Now(rig).Nodes.Single(n => n.Message == "first snapshot").NodeId));
        Assert.Equal(One, rig.Song.Text);
        Assert.Empty(seen);   // the files are those of the branch: loading them is no save
    });

    [Fact]
    public void After_a_restore_the_history_shows_the_checkpoint_it_made() => Check(rig =>
    {
        string first = Now(rig).Nodes.Single(n => n.Message == "first snapshot").NodeId;
        rig.Window.ShowHistoryGraph(first);
        HistoryGraphView graph = All<HistoryGraphView>(rig.Window).Single();
        Do(rig.Window.RefreshHistoryAsync());
        Assert.Equal(first, graph.Chosen);   // a history that is read again keeps the choice
        rig.Expect("Restore a checkpoint", window => Invoke(All<Button>(window).Single(b => b.Content as string == "Restore the checkpoint")));
        Do(rig.Window.HistoryActs.RestoreRevisionAsync(first));
        Do(rig.Window.RefreshHistoryAsync());
        string made = Now(rig).Nodes[^1].NodeId;
        Assert.NotEqual(first, made);
        Assert.Equal(made, graph.Chosen);
        Do(rig.Session.CheckpointAsync("the next one"));
        Do(rig.Window.RefreshHistoryAsync());
        Assert.Equal(Now(rig).Lines.Single(l => l.Name == "garage").Head, graph.Chosen);   // it stood where the project is, and goes on with it
    });

    [Fact]
    public void The_undo_of_a_drop_moves_nothing_in_the_window() => Check(rig =>
    {
        Do(rig.Session.ForkAsync("idea", null));
        rig.Window.UpdateLayout();
        Rect before = Place(rig.Window.Dock);
        Do(rig.Window.HistoryActs.DropLineAsync("idea"));
        rig.Window.UpdateLayout();
        Assert.Equal(Visibility.Visible, rig.Window.HistoryNotice.Visibility);
        Assert.Equal(before, Place(rig.Window.Dock));
        Assert.True(before.Contains(Place(rig.Window.HistoryNotice)), "the notice lies in the window, over the documents");
        Picture(rig.Window, "drop-undo");

        Rect Place(FrameworkElement part) => part.TransformToAncestor(rig.Window).TransformBounds(new Rect(part.RenderSize));
    });

    private static void Type(MainWindowRig rig, string text)
    {
        rig.Song.RestoreText(text, "typed");
        Do(rig.Song.SaveAsync());
    }

    private static string Song(string lead, string bass) => "composition \"m\" { ample 4  tempo 120  master-seed 1 }\n\n" + Synth("lead", lead) + Synth("bass", bass);

    private static readonly string Many = string.Join(' ', Enumerable.Repeat("C4:1/32", 24));

    private static string Synth(string name, string wave) =>
        $"synth {name} at 1 for 1 {{\n  wave {wave}\n  notes {Many} {(wave == "triangle" ? "E" : "C")}4:1/4\n}}\n\n";

    [Fact]
    public void An_older_checkpoint_comes_back_as_a_new_one_and_what_was_on_the_disk_is_kept() => Check(rig =>
    {
        rig.Song.RestoreText(Edited, "typed");
        Do(rig.Song.SaveAsync());
        string first = Now(rig).Nodes.Single(n => n.Message == "first snapshot").NodeId;
        rig.Expect("Restore a checkpoint", window =>
        {
            Assert.Contains(All<TextBlock>(window), t => t.Text.Contains("as a new checkpoint on garage", StringComparison.Ordinal));
            Picture(window, "restore-checkpoint");
            Invoke(All<Button>(window).Single(b => b.Content as string == "Restore the checkpoint"));
        });
        Do(rig.Window.HistoryActs.RestoreRevisionAsync(first));
        Assert.Equal(One, rig.Song.Text);
        Assert.False(rig.Song.Dirty);
        HistorySnapshot now = Now(rig);
        Assert.Equal("garage", now.Current);
        Assert.Equal(["auto", "checkpoint"], now.Nodes.TakeLast(2).Select(n => n.Kind));
        Assert.Equal(Edited, Do(rig.Session.PeekAsync(now.Nodes[^2].NodeId))["song.amplet"]);
        rig.Song.Undo();
        Assert.Equal(Edited, rig.Song.Text);
    });

    [Fact]
    public void Making_garage_the_main_branch_shows_the_changes_first() => Check(rig =>
    {
        rig.Expect("Make garage the main branch", window => Invoke(Named<Button>(window, "Cancel")));
        Do(rig.Window.HistoryActs.PromoteAsync());
        Assert.DoesNotContain(Now(rig).Nodes, n => n.Kind == "promote");
        rig.Expect("Make garage the main branch", window =>
        {
            Assert.Contains("song.amplet", All<TextBlock>(window).Select(t => t.Text));
            Invoke(Named<Button>(window, "Make garage the main branch"));
        });
        Do(rig.Window.HistoryActs.PromoteAsync());
        Assert.Contains(Now(rig).Nodes, n => n.Kind == "promote");
        Assert.Contains("studio is now what garage was.", rig.Window.Status.Text);
    });

    [Fact]
    public void Dropping_a_branch_has_an_undo_and_moving_or_removing_a_tag_goes_through_the_dialog() => Check(rig =>
    {
        Do(rig.Session.ForkAsync("idea", null));
        Do(rig.Window.HistoryActs.DropLineAsync("idea"));   // no dialog: nothing is lost, and the notice has the way back
        Assert.True(Now(rig).Lines.Single(l => l.Name == "idea").Archived);
        Assert.Equal(Visibility.Visible, rig.Window.HistoryNotice.Visibility);
        Invoke(All<Button>(rig.Window.HistoryNotice).Single(b => b.Content as string == "Undo"));
        WpfThread.PumpUntil(() => !Now(rig).Lines.Single(l => l.Name == "idea").Archived, 0);

        string tip = Now(rig).Lines.Single(l => l.Name == "garage").Head;
        rig.Expect("Move a tag", window =>
        {
            All<ListBox>(window).Single().SelectedIndex = 0;
            Invoke(Named<Button>(window, "Go on"));
        });
        rig.Expect("Move the tag 'first'", window =>
        {
            Picture(window, "danger-move-tag");
            string[] shown = [.. All<TextBlock>(window).Select(t => t.Text)];
            Assert.Contains(shown, t => t.StartsWith("On now: first snapshot (", StringComparison.Ordinal));
            Assert.Contains(shown, t => t.StartsWith("Goes to: second (", StringComparison.Ordinal));
            Accept(window);
        });
        Do(rig.Window.HistoryActs.MoveTagAsync("first"));
        Assert.Equal(tip, Now(rig).Tags.Single(t => t.Name == "first").NodeId);
        rig.Expect("Remove the tag 'first'", Accept);
        Do(rig.Window.HistoryActs.RemoveTagAsync("first"));
        Assert.Empty(Now(rig).Tags);
        Assert.Contains("The checkpoint stays.", rig.Window.Status.Text);
    });

    [Fact]
    public void Cleaning_up_the_history_shows_what_goes_and_a_second_time_there_is_nothing() => Check(rig =>
    {
        Do(rig.Session.ForkAsync("idea", null));
        Do(rig.Session.GoAsync("idea"));
        WriteAsAnotherProgram(rig.File("song.amplet"), Edited);
        Do(rig.Session.CheckpointAsync("a dead end"));
        Do(rig.Session.GoAsync("garage"));
        Do(rig.Window.HistoryActs.DropLineAsync("idea"));
        string dead = Now(rig).Nodes.Single(n => n.Message == "a dead end").NodeId;
        rig.Expect("Clean up", window =>
        {
            Picture(window, "danger-clean-up");
            Assert.Contains(All<TextBlock>(window), t => t.Text.StartsWith("Dropped, archived first in .ample/history-archive: idea (", StringComparison.Ordinal));
            Accept(window);
        });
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
