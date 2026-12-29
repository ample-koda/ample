using System.IO;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using AvalonDock.Layout;
using static Ample.Serendipity.Tests.MainWindowRig;

namespace Ample.Serendipity.Tests;

/// <summary>
/// Look only in the real main window, on a real project with a history: what is shown, what is off, and that leaving it gives the open documents back exactly as they
/// were, with their unsaved text. The window reads a settings file and a project of the test.
/// </summary>
[Collection("Studio settings (process-wide AMPLE_STUDIO_SETTINGS)")]
public sealed class LookOnlyWindowTests
{
    [Fact]
    public void Leaving_gives_the_open_documents_back_with_their_unsaved_text_exactly() => Check(rig =>
    {
        SongDocument song = rig.Song;
        TextFileDocument notes = (TextFileDocument)Do(rig.Window.OpenFileAsync(rig.File("notes.txt")))!;
        notes.RestoreText("notes that are not saved", "typed");
        song.RestoreText(Edited, "typed");
        song.GoToLine(1, 14);
        Do(rig.Window.OpenFileAsync(rig.File("song.amplet")));
        IReadOnlyList<IStudioDocument> open = [.. rig.Window.OpenDocuments()];
        List<string> menus = MenuStates(rig.Window);

        Do(rig.Window.EnterLookOnlyAsync("tag:first"));

        SongDocument shown = Assert.IsType<SongDocument>(rig.Window.LookOnlyDocument);
        Assert.True(rig.Window.LookOnly);
        Assert.Equal(One, shown.Text);
        Assert.True(shown.IsReadOnly);
        Assert.Equal(Visibility.Visible, rig.Window.LookBanner.Visibility);
        string tagged = Do(rig.Session.ReadHistoryAsync()) is { } h ? h.Nodes.Single(n => n.NodeId == h.Tags.Single(t => t.Name == "first").NodeId).Message : string.Empty;
        Assert.StartsWith($"Read-only: {tagged}, branch ", rig.Window.LookBannerText.Text);   // its name, not its id
        Assert.True(rig.Window.ExitPreviewItem.IsEnabled);
        Assert.Equal(TransportRules.LookRest, rig.Window.Hints.RestText);
        Assert.Equal(open, rig.Window.OpenDocuments());   // the shown state is no document of the project
        Assert.All(open.OfType<UIElement>(), d => Assert.False(d.IsEnabled));
        shown.RestoreText(Two, "typed");
        Assert.Equal(One, shown.Text);

        rig.Window.LeaveLookOnly();

        Assert.False(rig.Window.LookOnly);
        Assert.Null(rig.Window.LookOnlyDocument);
        Assert.Equal(Visibility.Collapsed, rig.Window.LookBanner.Visibility);
        Assert.False(rig.Window.ExitPreviewItem.IsEnabled);   // there is nothing to leave
        Assert.StartsWith("Ready.", rig.Window.Hints.RestText);
        Assert.Equal(open, rig.Window.OpenDocuments());
        Assert.All(open.OfType<UIElement>(), d => Assert.True(d.IsEnabled));
        Assert.Equal(Edited, song.Text);
        Assert.True(song.Dirty);
        Assert.Equal(1, song.CaretLine);
        Assert.Equal("notes that are not saved", notes.Text);
        Assert.True(notes.Dirty);
        Assert.Equal(menus, MenuStates(rig.Window));
        Assert.Equal(Two, File.ReadAllText(rig.File("song.amplet")));   // nothing was written
        song.Undo();
        Assert.Equal(Two, song.Text);   // the steps of the document are all there
        song.Redo();
        Assert.Equal(Edited, song.Text);
    });

    [Fact]
    public void A_board_that_gets_its_size_before_its_blocks_is_fitted_all_the_same() => Check(rig =>
    {
        const string Song = "composition \"far\" { ample 4  tempo 90  master-seed 1 }\n\nmidi-clip a {\n  notes C4:1/4\n}\n\nsynth b {\n  from a.notes -> notes\n}\n";
        SongDocument song = new(rig.Session, rig.File("far.amplet"), Song);
        Window window = new() { Content = song, Width = 900, Height = 700, ShowInTaskbar = false, ShowActivated = false };
        try
        {
            song.BeforeBoard = () =>
            {
                song.BeforeBoard = null;
                window.Show();   // the text is checked and the board has no blocks yet: a preview that opens on a busy computer
                window.UpdateLayout();
            };
            WpfThread.PumpUntil(() => song.BeforeBoard is null && song.ViewsAreCurrent, 300);
            Assert.NotEqual(1, DialogParts.All<BlockGraphView>(window).First().Zoom);
        }
        finally
        {
            window.Close();
            song.Close();
        }
    });

    [Fact]
    public void Build_save_checkpoint_promote_and_fork_do_nothing_while_an_older_state_is_shown() => Check(rig =>
    {
        rig.Song.RestoreText(Edited, "typed");
        HistorySnapshot before = Do(rig.Session.ReadHistoryAsync());
        Do(rig.Window.EnterLookOnlyAsync("tag:first"));
        foreach (string command in (string[])["build", "save", "save-all", "checkpoint", "new-branch", "tag-here", "promote", "clean-history", "undo", "export-audio"])
        {
            rig.Window.Status.Text = string.Empty;
            rig.Window.Run(command);
            Assert.Contains("read-only", rig.Window.Status.Text);
        }

        string first = before.Tags.Single(t => t.Name == "first").NodeId;
        Do(rig.Window.HistoryActs.CheckpointAsync());
        Do(rig.Window.HistoryActs.PromoteAsync());
        Assert.False(Do(rig.Window.HistoryActs.ForkFromAsync(first, andGo: false)));
        HistorySnapshot after = Do(rig.Session.ReadHistoryAsync());
        Assert.Equal(before.Nodes.Select(n => n.NodeId), after.Nodes.Select(n => n.NodeId));
        Assert.Equal(before.Lines, after.Lines);
        Assert.Equal(Two, File.ReadAllText(rig.File("song.amplet")));
        Assert.True(rig.Window.LookOnly);
        Dictionary<string, bool> items = MenuItems(rig.Window).ToDictionary(i => i.Path, i => i.Item.IsEnabled);
        Assert.False(items["_File/_Save"]);
        Assert.False(items["_Project/Check_point…"]);
        Assert.True(items["_Project/E_xit preview"]);
        Assert.True(items["_Project/_Compare two checkpoints"]);
        rig.Window.Status.Text = string.Empty;
        rig.Window.Tempo.Type();
        Assert.Contains("read-only", rig.Window.Status.Text);   // not a number that springs back without a word
        rig.Window.Run("exit-preview");
        Assert.False(rig.Window.LookOnly);
        Assert.Equal(Edited, rig.Song.Text);
    });

    [Fact]
    public void The_tempo_is_read_only_also_while_no_composition_line_is_read() => Check(rig =>
    {
        File.WriteAllText(rig.File("song.amplet"), "synth b {\n}\n");   // as a song whose text was not read yet: no composition line is known
        Do(rig.Session.CheckpointAsync("no composition line"));
        Do(rig.Window.EnterLookOnlyAsync("line:garage"));
        WpfThread.PumpUntilChecked((SongDocument)rig.Window.LookOnlyDocument!);
        rig.Window.Status.Text = string.Empty;
        rig.Window.Tempo.Type();
        Assert.Contains("read-only", rig.Window.Status.Text);
    });

    [Fact]
    public void The_rack_marks_the_steps_that_are_different_now() => Check(rig =>
    {
        const string Kick = "\ndrums beat at 1 for 4 {\n  pattern kick:x...x...x...x... snare:....x.......x...\n}\n";
        File.WriteAllText(rig.File("song.amplet"), Two + Kick);
        Do(rig.Session.CheckpointAsync("four kicks"));
        SongDocument now = rig.Song;
        now.RestoreText(Two + Kick.Replace("kick:x...x...", "kick:x...9.x."), "typed");   // step 5 is louder now, step 7 is new
        WpfThread.PumpUntilChecked(now);
        Do(rig.Window.EnterLookOnlyAsync("line:garage"));
        SongDocument older = (SongDocument)rig.Window.LookOnlyDocument!;
        WpfThread.PumpUntilChecked(older);
        SongDocument.SongRackPanel panel = new(older) { Width = 700, Height = 160 };   // the window of this test has no lanes, so neither song has a rack yet
        panel.Draw();
        SongRackView rack = panel.View;
        DialogParts.PictureOf(panel, "look-only-rack");
        RackRow kick = rack.Rows.Single(r => r.Name == "kick"), snare = rack.Rows.Single(r => r.Name == "snare");
        Assert.Equal([4, 6], Enumerable.Range(0, 16).Where(kick.Differs));
        Assert.DoesNotContain(true, Enumerable.Range(0, 16).Select(snare.Differs));
        Assert.Equal("Here on, strength 7. Now on, strength 9.", SongRackView.NowTip(kick, 4));
        Assert.Equal("Here off. Now on, strength 7.", SongRackView.NowTip(kick, 6));
        Assert.Null(SongRackView.NowTip(kick, 0));
        rig.Window.Run("exit-preview");
        SongDocument.SongRackPanel mine = new(now);
        mine.Draw();
        Assert.NotEmpty(mine.View.Rows);
        Assert.DoesNotContain(mine.View.Rows, r => r.Now is not null);   // the song of now has no marks
    });

    [Fact]
    public void The_bar_names_the_samples_that_are_not_as_in_the_checkpoint() => Check(rig =>
    {
        Directory.CreateDirectory(rig.File("samples"));
        File.WriteAllBytes(rig.File("samples/kick.wav"), new byte[10]);
        File.WriteAllBytes(rig.File("samples/bass.wav"), new byte[10]);
        File.WriteAllText(rig.File("song.amplet"), Two + "\naudio k {\n  file samples/kick.wav\n}\naudio b {\n  file samples/bass.wav\n}\n");
        Do(rig.Session.CheckpointAsync("two samples"));
        Do(rig.Window.EnterLookOnlyAsync("line:garage"));
        Assert.Equal(Visibility.Collapsed, rig.Window.LookBannerSamples.Visibility);
        rig.Window.LeaveLookOnly();
        File.Delete(rig.File("samples/kick.wav"));
        File.WriteAllBytes(rig.File("samples/bass.wav"), new byte[20]);
        Do(rig.Window.EnterLookOnlyAsync("line:garage"));
        Assert.Equal(Visibility.Visible, rig.Window.LookBannerSamples.Visibility);
        Assert.Equal("Not as in that checkpoint: samples/bass.wav is another file, samples/kick.wav is missing.", rig.Window.LookBannerSamples.Text);
        DialogParts.Picture(rig.Window, "look-only-samples");
        Do(rig.Window.EnterLookOnlyAsync("tag:first"));   // names no samples
        Assert.Equal(Visibility.Collapsed, rig.Window.LookBannerSamples.Visibility);
    });

    [Fact]
    public void Another_state_replaces_the_one_that_is_shown_and_a_late_one_does_not_open_after_leaving() => Check(rig =>
    {
        Do(rig.Window.EnterLookOnlyAsync("tag:first"));
        Do(rig.Window.EnterLookOnlyAsync("line:garage"));
        Assert.Equal(Two, rig.Window.LookOnlyDocument!.Text);
        Task late = rig.Window.EnterLookOnlyAsync("tag:first");
        rig.Window.LeaveLookOnly();   // before the read is over
        Do(late);
        Assert.False(rig.Window.LookOnly);
        Task older = rig.Window.EnterLookOnlyAsync("line:garage");
        Task newer = rig.Window.EnterLookOnlyAsync("tag:first");
        Do(Task.WhenAll(older, newer));
        Assert.Equal(One, rig.Window.LookOnlyDocument!.Text);   // the newest choice wins
        rig.Window.LeaveLookOnly();
        Assert.True(rig.Song.IsEnabled);
    });

    [Fact]
    public void The_history_views_open_once_each_and_follow_the_history() => Check(rig =>
    {
        foreach (string command in (string[])["branches", "history-graph", "compare", "branches"]) Assert.True(rig.Window.Run(command));
        BranchesView branches = Assert.Single(Tabs(rig.Window).OfType<BranchesView>());
        HistoryGraphView graph = Assert.Single(Tabs(rig.Window).OfType<HistoryGraphView>());
        Assert.Single(Tabs(rig.Window).OfType<CompareView>());
        WpfThread.PumpUntil(() => branches.Shown.Count == 2 && graph.Shown.Count > 0, 0);
        Do(rig.Session.ForkAsync("idea", null));
        WpfThread.PumpUntil(() => branches.Shown.Contains("idea"), 0);
        Assert.Contains("idea", rig.Window.OutlineView.BranchLabels.Select(l => l.Split(' ')[0]).Concat(rig.Window.OutlineView.BranchLabels.SelectMany(l => l.Split(' '))));
    });

    [Fact]
    public void A_revision_leads_to_its_Redux_record_and_a_Redux_step_to_its_revision() => Check(rig =>
    {
        HistorySnapshot history = Do(rig.Session.ReadHistoryAsync());
        string tip = history.Lines.Single(l => l.Name == "garage").Head;
        long made = history.Nodes.Single(n => n.NodeId == tip).ReduxSequence ?? throw new InvalidOperationException("The checkpoint names no Redux record.");
        HistoryHost host = rig.Window.HistoryHostNow();
        host.ShowRedux(made);
        ReduxView redux = Assert.Single(Tabs(rig.Window).OfType<ReduxView>());
        Button Link() => Descendants(redux).OfType<Button>().Single(b => AutomationProperties.GetName(b).StartsWith("Show checkpoint ", StringComparison.Ordinal));
        WpfThread.PumpUntil(() => Descendants(redux).OfType<Button>().Any(b => (b.Content as string) == "Show checkpoint " + HistoryModel.ShortId(tip)), 0);
        Link().RaiseEvent(new RoutedEventArgs(System.Windows.Controls.Primitives.ButtonBase.ClickEvent));
        HistoryGraphView graph = Assert.Single(Tabs(rig.Window).OfType<HistoryGraphView>());
        Assert.Equal(tip, graph.Chosen);

        host.ShowRedux(made - 1);   // a step before it: the checkpoint holds what it changed
        WpfThread.PumpUntil(() => Descendants(redux).OfType<Button>().Any(b => (b.Content as string) == $"Show checkpoint {HistoryModel.ShortId(tip)} (the next one)"), 0);
    });

    private static IEnumerable<DependencyObject> Descendants(DependencyObject root)
    {
        foreach (object child in LogicalTreeHelper.GetChildren(root))
        {
            if (child is not DependencyObject at) continue;
            yield return at;
            foreach (DependencyObject below in Descendants(at)) yield return below;
        }
    }

    private static IEnumerable<object> Tabs(MainWindow window) =>
        window.Dock.Layout.Descendents().OfType<LayoutDocument>().Select(d => d.Content);

    private static List<string> MenuStates(MainWindow window) => [.. MenuItems(window).Select(i => $"{i.Path} {i.Item.IsEnabled}")];

    private static IEnumerable<(string Path, MenuItem Item)> MenuItems(MainWindow window) =>
        window.MainMenu.Items.OfType<MenuItem>().SelectMany(top => MainWindow.ItemsUnder(top).Where(i => i.Header is string).Select(i => ($"{top.Header}/{i.Header}", i)))
            .DistinctBy(i => i.Item1);
}
