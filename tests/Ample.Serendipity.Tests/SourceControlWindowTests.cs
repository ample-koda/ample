using System.Windows;
using System.Windows.Controls;
using AvalonDock.Layout;
using static Ample.Serendipity.Tests.MainWindowRig;

namespace Ample.Serendipity.Tests;

/// <summary>
/// Source control in the real main window, on a real project with a history: what is there while it is off and while it is on, that turning it off takes everything away and
/// keeps the history, and that discarding the changes of a file is one change that Undo takes back.
/// </summary>
[Collection("Studio settings (process-wide AMPLE_STUDIO_SETTINGS)")]
public sealed class SourceControlWindowTests
{
    [Fact]
    public void Off_leaves_one_menu_item_and_no_history_and_on_brings_everything() => Check(
        rig =>
        {
            MainWindow window = rig.Window;
            Assert.Equal(["Turn on source control…"], MenuItems(window));
            Assert.True(window.SourceControlView.OnStartPage);
            Assert.Equal("Add to source control", window.SourceControlStatusText.Text);
            Assert.Equal(Visibility.Visible, window.SourceControlHint.Visibility);
            Assert.Contains("Source control is off.", window.OutlineView.BranchLabels.Concat(Labels(window.OutlineView)));
            window.ShowBranches();
            window.ShowHistoryGraph();
            window.ShowCompare();
            Assert.Empty(HistoryTabs(window));
            Assert.Contains("off for this project", window.Status.Text);

            TurnOn(rig);

            WpfThread.PumpUntil(() => window.SourceControlStatusText.Text == "garage", 0);
            Assert.False(window.SourceControlView.OnStartPage);
            Assert.Equal(["second", "first snapshot"], window.SourceControlView.LatestShown.Take(2).Select(l => l.Split(',')[0]));
            Assert.Equal(Visibility.Collapsed, window.SourceControlHint.Visibility);
            Assert.DoesNotContain("Turn on source control…", MenuItems(window));
            Assert.Contains("Make a branch the main branch…", MenuItems(window));
            window.ShowBranches();
            Assert.Equal(["Branches"], HistoryTabs(window));
        },
        sourceControl: false);

    [Fact]
    public void Without_a_first_checkpoint_the_branch_box_names_the_branch_as_the_status_bar_does() => Check(
        rig =>
        {
            MainWindow window = rig.Window;
            Do(window.RefreshChangesAsync());
            WpfThread.PumpUntil(() => window.SourceControlStatusText.Text.StartsWith("garage", StringComparison.Ordinal), 0);
            Assert.Empty(window.SourceControlView.LatestShown);
            Assert.Equal("garage", window.SourceControlView.CurrentBranch);
        },
        history: false);

    [Fact]
    public void Turning_it_off_closes_the_history_and_takes_the_marks_away() => Check(rig =>
    {
        MainWindow window = rig.Window;
        System.IO.File.WriteAllText(rig.File("notes.txt"), "other notes");
        Do(window.RefreshChangesAsync());
        WpfThread.PumpUntil(() => window.Explorer.ShownMarks.Count > 0, 0);
        window.ShowBranches();
        window.ShowCompare();
        Do(window.EnterLookOnlyAsync("tag:first"));

        rig.Session.TurnOffSourceControl();

        WpfThread.PumpUntil(() => window.SourceControlView.OnStartPage, 0);
        Assert.False(window.LookOnly);
        Assert.Empty(HistoryTabs(window));
        Assert.Empty(window.Explorer.ShownMarks);
        Assert.Equal(["Turn on source control…"], MenuItems(window));
        Assert.Equal(Visibility.Collapsed, window.SourceControlHint.Visibility);   // this project had it on, so the line has nothing to tell
        TurnOn(rig);
        WpfThread.PumpUntil(() => window.SourceControlView.LatestShown.Count > 1, 0);   // the history was kept
        Assert.StartsWith("second", window.SourceControlView.LatestShown[0]);
    });

    // Review of #3672, points 1 and 4: the mark of AMPLE Flux in the status bar and in the menus is there only while AMPLE Flux is the system that is on.
    [Fact]
    public void The_mark_of_Flux_shows_only_while_AMPLEs_own_source_control_is_on() => Check(rig =>
    {
        MainWindow window = rig.Window;
        WpfThread.PumpUntil(() => window.SourceControlFluxMark.Visibility == Visibility.Visible, 0);
        Assert.Equal(Visibility.Collapsed, window.SourceControlNeutralMark.Visibility);
        Assert.NotNull(window.HistoryMenu.Icon);
        Assert.NotNull(window.ViewFluxItem.Icon);

        rig.Session.TurnOffSourceControl();

        WpfThread.PumpUntil(() => window.SourceControlFluxMark.Visibility == Visibility.Collapsed, 0);
        Assert.Equal(Visibility.Visible, window.SourceControlNeutralMark.Visibility);
        Assert.Null(window.HistoryMenu.Icon);
        Assert.Null(window.ViewFluxItem.Icon);
        Assert.DoesNotContain("Flux", CommandPalette.Plain(window.HistoryMenu.Header as string), StringComparison.Ordinal);
        Assert.DoesNotContain("Flux", CommandPalette.Plain(window.ViewFluxItem.Header as string), StringComparison.Ordinal);
    });

    [Fact]
    public void A_changed_file_is_marked_everywhere_and_an_open_one_before_it_is_saved() => Check(rig =>
    {
        MainWindow window = rig.Window;
        System.IO.File.WriteAllText(rig.File("notes.txt"), "other notes");   // by another program: the watcher or the read below sees it
        System.IO.File.WriteAllText(rig.File("new.txt"), "new");
        Do(window.RefreshChangesAsync());
        WpfThread.PumpUntil(() => window.SourceControlStatusText.Text == "garage  •  2" && window.Explorer.ShownMarks.ContainsKey("new.txt"), 0);
        Assert.Equal(["new.txt, added", "notes.txt, changed"], window.SourceControlView.Listed);
        Assert.Equal("A", window.Explorer.ShownMarks["new.txt"]);
        Assert.Equal("M", window.Explorer.ShownMarks["notes.txt"]);
        rig.Song.RestoreText(Edited, "typed");
        Assert.Contains("song.amplet, not saved yet", window.SourceControlView.Listed);
        rig.Song.Undo();
        Assert.DoesNotContain(window.SourceControlView.Listed, l => l.StartsWith("song.amplet", StringComparison.Ordinal));
    });

    [Fact]
    public void A_saved_file_stays_in_the_list_until_the_disk_is_read_again() => Check(rig =>
    {
        MainWindow window = rig.Window;
        string first = rig.Song.Text;
        Do(window.RefreshChangesAsync());
        rig.Song.RestoreText(Edited, "typed");
        Assert.Contains("song.amplet, not saved yet", window.SourceControlView.Listed);
        System.IO.File.WriteAllText(rig.File("song.amplet"), Edited);
        rig.Song.MarkSaved(Edited);
        Assert.Contains("song.amplet, changed", window.SourceControlView.Listed);   // at once, before the disk was read
        Do(window.RefreshChangesAsync());
        WpfThread.PumpUntil(() => window.SourceControlView.Listed.Contains("song.amplet, changed"), 0);

        rig.Song.RestoreText(first, "typed");
        System.IO.File.WriteAllText(rig.File("song.amplet"), first);
        rig.Song.MarkSaved(first);
        Do(window.RefreshChangesAsync());
        WpfThread.PumpUntil(() => window.SourceControlView.Listed.Count == 0, 0);   // saved as it was in the checkpoint: the read takes the row away
    });

    [Fact]
    public void Discarding_puts_the_file_back_on_the_disk_and_one_undo_brings_the_changes_back() => Check(rig =>
    {
        SongDocument song = rig.Song;
        song.RestoreText(Edited, "typed");
        Do(song.SaveAsync());
        rig.Expect("Discard changes", d => Answer(d, "Cancel"));
        Do(rig.Window.DiscardChangesAsync(new ChangeRow("song.amplet", WorkingChangeKind.Modified, false)));
        Assert.Equal(Edited, song.Text);   // asked first
        rig.Expect("Discard changes", d => Answer(d, "Discard the changes"));
        Do(rig.Window.DiscardChangesAsync(new ChangeRow("song.amplet", WorkingChangeKind.Modified, false)));
        Assert.Equal(Two, song.Text);
        Assert.False(song.Dirty);
        Assert.Equal(Two, System.IO.File.ReadAllText(rig.File("song.amplet")));
        song.Undo();
        Assert.Equal(Edited, song.Text);
    });

    [Fact]
    public void A_removed_file_comes_back_and_a_new_file_stays() => Check(rig =>
    {
        System.IO.File.Delete(rig.File("notes.txt"));
        rig.Expect("Discard changes", d => Answer(d, "Put it back"));
        Do(rig.Window.DiscardChangesAsync(new ChangeRow("notes.txt", WorkingChangeKind.Deleted, false)));
        Assert.Equal("saved notes", System.IO.File.ReadAllText(rig.File("notes.txt")));
        System.IO.File.WriteAllText(rig.File("new.txt"), "new");
        Do(rig.Window.DiscardChangesAsync(new ChangeRow("new.txt", WorkingChangeKind.Added, false)));   // no question: it says why
        Assert.Equal("new", System.IO.File.ReadAllText(rig.File("new.txt")));
    });

    [Fact]
    public void Discard_all_puts_every_older_file_back_and_undo_discard_brings_the_changes_back() => Check(rig =>
    {
        MainWindow window = rig.Window;
        rig.Song.RestoreText(Edited, "typed");   // open and not saved
        System.IO.File.Delete(rig.File("notes.txt"));
        System.IO.File.WriteAllText(rig.File("new.txt"), "new");
        rig.Expect("Discard all changes", d => Answer(d, "Cancel"));
        Do(window.DiscardAllChangesAsync());
        Assert.Equal(Edited, rig.Song.Text);   // asked first
        Assert.False(System.IO.File.Exists(rig.File("notes.txt")));

        rig.Expect("Discard all changes", d =>
        {
            string asked = string.Join('\n', DialogParts.All<TextBlock>(d).Select(t => t.Text));
            Assert.Contains("2 files go back to the newest checkpoint.", asked);
            Assert.Contains("notes.txt\nremoved\nsong.amplet\nchanged", asked);
            Assert.EndsWith("•\nnew.txt", asked.TrimEnd());
            DialogParts.Picture(d, "discard-all");
            Answer(d, "Discard the changes");
        });
        Do(window.DiscardAllChangesAsync());
        Assert.Equal((Two, false), (rig.Song.Text, rig.Song.Dirty));
        Assert.Equal(Two, System.IO.File.ReadAllText(rig.File("song.amplet")));
        Assert.Equal("saved notes", System.IO.File.ReadAllText(rig.File("notes.txt")));
        Assert.Equal("new", System.IO.File.ReadAllText(rig.File("new.txt")));

        Button undo = DialogParts.Named<Button>(window.SourceControlView, "Undo discard");
        WpfThread.PumpUntil(() => undo.Visibility == Visibility.Visible, 0);
        System.IO.File.WriteAllText(rig.File("notes.txt"), "written since");   // this one is not overwritten, and not removed
        Do(window.UndoDiscardAllAsync());
        Assert.Equal(Edited, rig.Song.Text);
        Assert.Equal("written since", System.IO.File.ReadAllText(rig.File("notes.txt")));
        Assert.Contains("notes.txt", window.Status.Text);
        WpfThread.PumpUntil(() => undo.Visibility == Visibility.Collapsed, 0);   // nothing left that a click could bring back
        System.IO.File.WriteAllText(rig.File("notes.txt"), "saved notes");
        Do(window.RefreshChangesAsync());
        WpfThread.PumpUntil(() => undo.Visibility == Visibility.Visible, 0);
        Do(window.UndoDiscardAllAsync());
        Assert.False(System.IO.File.Exists(rig.File("notes.txt")));   // it was removed before
        Assert.Equal(Visibility.Collapsed, undo.Visibility);
    });

    [Fact]
    public void Undo_discard_goes_away_while_the_song_is_another_one() => Check(rig =>
    {
        MainWindow window = rig.Window;
        rig.Song.RestoreText(Edited, "typed");
        rig.Expect("Discard all changes", d => Answer(d, "Discard the changes"));
        Do(window.DiscardAllChangesAsync());
        Button undo = DialogParts.Named<Button>(window.SourceControlView, "Undo discard");
        WpfThread.PumpUntil(() => undo.Visibility == Visibility.Visible, 0);
        Assert.True(undo.Margin.Top > 0);   // it wraps under the other buttons
        rig.Song.RestoreText(Edited + "// more", "typed");
        WpfThread.PumpUntil(() => undo.Visibility == Visibility.Collapsed, 0);
        rig.Song.RestoreText(Two, "typed");
        WpfThread.PumpUntil(() => undo.Visibility == Visibility.Visible, 0);
        Do(window.UndoDiscardAllAsync());
        Assert.Equal(Edited, rig.Song.Text);
        Assert.Equal(Visibility.Collapsed, undo.Visibility);
    });

    [Fact]
    public void A_checkpoint_of_some_files_leaves_the_others_in_the_list() => Check(rig =>
    {
        System.IO.File.WriteAllText(rig.File("notes.txt"), "other notes");
        System.IO.File.WriteAllText(rig.File("new.txt"), "new");
        Assert.True(Do(rig.Window.SourceControlView.Host!.Checkpoint("only new", ["new.txt"], false)));
        Do(rig.Window.RefreshChangesAsync());
        WpfThread.PumpUntil(() => rig.Window.SourceControlView.Listed.Count == 1, 0);
        Assert.Equal(["notes.txt, changed"], rig.Window.SourceControlView.Listed);
    });

    [Fact]
    public void A_checkpoint_from_the_panel_saves_the_open_files_and_ends_the_list() => Check(rig =>
    {
        rig.Song.RestoreText(Edited, "typed");
        Assert.True(Do(rig.Window.SourceControlView.Host!.Checkpoint("from the panel", null, false)));
        Assert.False(rig.Song.Dirty);
        WpfThread.PumpUntil(() => rig.Window.SourceControlView.LatestShown.Any(l => l.StartsWith("from the panel", StringComparison.Ordinal)), 0);
        WpfThread.PumpUntil(() => rig.Window.SourceControlView.Listed.Count == 0, 0);
        Assert.Equal("garage", rig.Window.SourceControlStatusText.Text);
    });

    [Fact]
    public void The_branch_that_is_open_has_no_Go_and_no_Drop() => Check(rig =>
    {
        TurnOn(rig);
        rig.Window.ShowBranches();
        BranchesView view = rig.Window.Dock.Layout.Descendents().OfType<LayoutDocument>().Select(d => d.Content).OfType<BranchesView>().Single();
        Button Of(string name) => DialogParts.All<Button>(view).Single(b => System.Windows.Automation.AutomationProperties.GetName(b) == name);
        WpfThread.PumpUntil(() => DialogParts.All<Button>(view).Any(b => System.Windows.Automation.AutomationProperties.GetName(b) == "Go to garage"), 0);
        Assert.Equal((false, true, false), (Of("Go to garage").IsEnabled, Of("Go to studio").IsEnabled, Of("Drop garage").IsEnabled));
    });

    [Fact]
    public void Checkpoint_and_tag_tags_the_checkpoint_it_made() => Check(rig =>
    {
        // another view reads the history again while the checkpoint is being tagged: what the window knows is then from before the checkpoint
        rig.Session.HistoryChanged += () => rig.Window.Dispatcher.BeginInvoke(() => rig.Window.ShowBranches(), System.Windows.Threading.DispatcherPriority.Background);
        for (int i = 1; i <= 3; i++)
        {
            rig.Song.RestoreText(Edited + "// " + i, "typed");
            string name = "t" + i;
            rig.Expect("Tag a checkpoint", d =>
            {
                DialogParts.All<TextBox>(d).First(b => System.Windows.Automation.AutomationProperties.GetName(b) == "Tag name").Text = name;
                Answer(d, "Tag it");
            });
            Assert.True(Do(rig.Window.SourceControlView.Host!.Checkpoint("step " + i, null, true)));
            HistorySnapshot now = Do(Task.Run(() => rig.Session.ReadHistoryAsync()));
            string tagged = now.Tags.Single(t => t.Name == name).NodeId;
            Assert.Equal("step " + i, now.Nodes.Single(n => n.NodeId == tagged).Message);
        }
    });

    [Fact]
    public void The_line_about_it_comes_at_every_opening_until_it_is_clicked_away() => Check(
        rig =>
        {
            MainWindow window = rig.Window;
            string root = rig.Session.ProjectRoot;
            Assert.Equal(Visibility.Visible, window.SourceControlHint.Visibility);
            Do(window.OpenProjectAsync(root));
            Assert.Equal(Visibility.Visible, window.SourceControlHint.Visibility);   // it was seen, not clicked away
            DialogParts.Invoke(DialogParts.All<Button>(window.SourceControlHint).Single(b => b.Content as string == "Don't show again"));
            Assert.Equal(Visibility.Collapsed, window.SourceControlHint.Visibility);
            Assert.True(StudioSettings.Load(StudioSettings.DefaultPath).SourceControlHint.IsAway(root));   // also for the next start of the Studio
            Do(window.OpenProjectAsync(root));
            Assert.Equal(Visibility.Collapsed, window.SourceControlHint.Visibility);

            string other = System.IO.Path.Combine(System.IO.Path.GetDirectoryName(root)!, "other");
            Do(window.OpenProjectAsync(other));   // another project has its own
            Assert.Equal(Visibility.Visible, window.SourceControlHint.Visibility);
            TurnOn(rig);
            WpfThread.PumpUntil(() => !window.SourceControlView.OnStartPage, 0);
            rig.Session.TurnOffSourceControl();
            WpfThread.PumpUntil(() => window.SourceControlView.OnStartPage, 0);
            Assert.Equal(Visibility.Collapsed, window.SourceControlHint.Visibility);   // who turned it off knows where it is
        },
        sourceControl: false);

    [Fact]
    public void The_panel_is_a_tab_beside_the_solution_explorer_which_stays_in_front() => Check(rig =>
    {
        LayoutAnchorable[] left = Beside(rig.Window, "explorer");
        Assert.Equal(["explorer", "source-control", "sounds", "toolbox", "templates", "outline"], left.Select(p => p.ContentId));
        Assert.True(left[0].IsSelected);
        Assert.Equal(["properties"], Beside(rig.Window, "properties").Select(p => p.ContentId));
        rig.Window.ShowSourceControlPanel();
        Assert.True(Beside(rig.Window, "explorer")[1].IsSelected);
    });

    [Fact]
    public void The_palette_and_the_shortcuts_follow_whether_it_is_on() => Check(
        rig =>
        {
            MainWindow window = rig.Window;
            string[] ids = [.. KeyMap.Commands.Select(c => c.Id).Where(SourceControlModel.Owns)];
            Assert.Equal(["source-control", "source-control-on"], Palette(window));
            foreach (string id in ids.Except(["source-control", "source-control-on"]))
            {
                window.Status.Text = string.Empty;
                Assert.True(window.Run(id));   // the key is taken: it must not type in the song
                Assert.StartsWith("Not done (", window.Status.Text);
                Assert.Contains("off for this project", window.Status.Text);
            }

            Assert.Empty(HistoryTabs(window));
            Assert.True(Beside(window, "source-control").Single(p => p.ContentId == "source-control").IsSelected);   // where it is turned on

            TurnOn(rig);

            WpfThread.PumpUntil(() => !window.SourceControlView.OnStartPage, 0);
            // no older state is shown: there is no preview to leave, and the palette leaves out what cannot run
            Assert.Equal(ids.Except(["source-control-on", "exit-preview"]).Order(StringComparer.Ordinal), Palette(window));
            Assert.True(window.Run("branches"));
            Assert.True(window.Run("compare"));
            Assert.Equal(["Branches", "Compare"], HistoryTabs(window).Order(StringComparer.Ordinal));
            Assert.True(window.Run("source-control-on"));
            Assert.Equal("Source control is on already for this project.", window.Status.Text);

            rig.Session.TurnOffSourceControl();

            WpfThread.PumpUntil(() => window.SourceControlView.OnStartPage, 0);
            Assert.Equal(["source-control", "source-control-on"], Palette(window));
        },
        sourceControl: false);

    // the commands of source control that the palette offers, by their id, each once
    private static IReadOnlyList<string> Palette(MainWindow window) =>
        [.. window.PaletteEntries()
            .Select(e => e.Target as string ?? ((e.Target as MenuItem)?.Tag is string tag && tag.StartsWith("keys:", StringComparison.Ordinal) ? tag[5..] : null))
            .Where(SourceControlModel.Owns).Select(id => id!).Distinct().Order(StringComparer.Ordinal)];

    private static LayoutAnchorable[] Beside(MainWindow window, string panel) =>
        [.. window.Dock.Layout.Descendents().OfType<LayoutAnchorable>().Single(p => p.ContentId == panel).Parent.Children.OfType<LayoutAnchorable>()];

    private static void Answer(Window dialog, string answer) => DialogParts.Invoke(DialogParts.All<Button>(dialog).Single(b => b.Content as string == answer));

    private static void TurnOn(MainWindowRig rig) => Do(rig.Session.TurnOnSourceControlAsync(new SourceControlSetup(SourceControlProviders.Shipped.All[0], "Start", true, null, null)));

    private static IReadOnlyList<string> MenuItems(MainWindow window) =>
        [.. window.HistoryMenu.Items.OfType<MenuItem>().Where(i => i.Visibility == Visibility.Visible).Select(i => CommandPalette.Plain(i.Header as string))];

    private static IReadOnlyList<string> HistoryTabs(MainWindow window) =>
        [.. window.Dock.Layout.Descendents().OfType<LayoutDocument>().Where(d => d.Content is BranchesView or HistoryGraphView or CompareView or ChangeView).Select(d => d.Title)];

    private static IEnumerable<string> Labels(DependencyObject root)
    {
        foreach (object child in LogicalTreeHelper.GetChildren(root))
        {
            if (child is TextBlock text) yield return text.Text;
            if (child is not DependencyObject below) continue;
            foreach (string label in Labels(below)) yield return label;
        }
    }
}
