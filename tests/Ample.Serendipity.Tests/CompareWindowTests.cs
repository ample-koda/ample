using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using AvalonDock.Layout;
using static Ample.Serendipity.Tests.MainWindowRig;

namespace Ample.Serendipity.Tests;

/// <summary>
/// Compare in the real main window: what one checkpoint changed, a checkpoint next to the open text, and putting a file back from there. The project has two checkpoints:
/// "first snapshot" (song One, notes) and "second" (song Two).
/// </summary>
[Collection("Studio settings (process-wide AMPLE_STUDIO_SETTINGS)")]
public sealed class CompareWindowTests
{
    [Fact]
    public void A_checkpoint_is_shown_next_to_the_one_before_it() => Check(rig =>
    {
        (OutlineNode first, OutlineNode second) = Checkpoints(rig);
        HistoryHost host = rig.Window.HistoryHostNow();
        rig.Song.RestoreText(Edited, "typed");   // what is open now is no part of it
        host.ShowChanges(second, null);
        CompareView view = Ready(rig);
        Assert.Equal((first.NodeId, second.NodeId), view.Pair);
        Assert.Equal(["song.amplet 1 line changed"], view.Listed);
        Assert.Equal((One.TrimEnd(), Two.TrimEnd()), Texts(view));

        host.ShowChanges(second, "notes.txt");   // a file that this checkpoint left alone
        WpfThread.PumpUntil(() => view.Note.Length > 0, 0);
        Assert.Equal("notes.txt is the same in both.", view.Note);

        host.ShowChanges(first, "notes.txt");   // the first one has none before it
        WpfThread.PumpUntil(() => view.Listed.Count == 2, 0);
        Assert.Equal((CompareModel.Nothing, first.NodeId), view.Pair);
        Assert.Equal(["notes.txt added, 1 line", "song.amplet added, 1 line"], view.Listed);
        Assert.Equal((string.Empty, "saved notes"), Texts(view));
        Assert.False(Button(view, "Restore this file").IsVisible);   // neither side is now
    });

    [Fact]
    public void Now_is_the_open_text_and_a_restore_is_one_change_that_undo_takes_back() => Check(rig =>
    {
        (OutlineNode first, _) = Checkpoints(rig);
        rig.Song.RestoreText(Edited, "typed");   // not saved
        rig.Window.HistoryHostNow().ShowFiles([first], "song.amplet");
        CompareView view = Ready(rig);
        Assert.True(view.ShowsNow);
        Assert.Equal((One.TrimEnd(), Edited.TrimEnd()), Texts(view));   // the older one is left
        WpfThread.PumpUntil(() => true, 300);   // the tab is laid out
        DialogParts.Picture(rig.Window, "compare-now");

        (string Caption, string)[] asked = [];
        rig.Expect("Restore song.amplet", d =>
        {
            DiffView question = DialogParts.All<DiffView>(d).Single();
            asked = [.. question.Panes.Select(p => (System.Windows.Automation.AutomationProperties.GetName(p), p.Text))];
            Answer(d, "Cancel");
        });
        DialogParts.Invoke(Button(view, "Restore this file"));
        WpfThread.PumpUntil(() => asked.Length > 0 && Button(view, "Restore this file").IsEnabled, 0);
        Assert.Equal(Edited, rig.Song.Text);   // asked first
        Assert.Equal([One.TrimEnd(), Edited.TrimEnd()], asked.Select(a => a.Item2));   // the older one is left there too
        Assert.Equal("Now", asked[1].Caption);

        rig.Expect("Restore song.amplet", d => Answer(d, "Restore"));
        DialogParts.Invoke(Button(view, "Restore this file"));
        WpfThread.PumpUntil(() => view.Summary == "No differences", 0, what: "Compare reads the text again after a restore");
        Assert.Equal(One, rig.Song.Text);
        Assert.False(Button(view, "Restore this file").IsEnabled);
        rig.Song.Undo();
        Assert.Equal(Edited, rig.Song.Text);
        Do(rig.Window.RefreshChangesAsync());   // what comes after a save, and when the tab or the window comes to the front
        WpfThread.PumpUntil(() => view.Listed.Count == 1, 0);
        Assert.Equal((One.TrimEnd(), Edited.TrimEnd()), Texts(view));
    });

    [Fact]
    public void A_removed_file_comes_back_and_a_new_one_has_nothing_to_go_back_to() => Check(rig =>
    {
        (OutlineNode first, _) = Checkpoints(rig);
        System.IO.File.Delete(rig.File("notes.txt"));
        System.IO.File.WriteAllText(rig.File("new.txt"), "new");
        rig.Window.HistoryHostNow().ShowFiles([first], "new.txt");
        CompareView view = Ready(rig);
        Assert.Equal(["new.txt added, 1 line", "notes.txt removed, 1 line", "song.amplet 1 line changed"], view.Listed);
        Assert.False(Button(view, "Restore this file").IsEnabled);
        rig.Expect("Restore notes.txt", d => Answer(d, "Restore"));
        Named<ListBox>(view, "Changed files").SelectedIndex = 1;
        DialogParts.Invoke(Button(view, "Restore this file"));
        WpfThread.PumpUntil(() => view.Listed.Count == 2, 0);
        Assert.Equal("saved notes", System.IO.File.ReadAllText(rig.File("notes.txt")));
    });

    [Fact]
    public void Nothing_is_put_back_while_an_older_state_is_looked_at() => Check(rig =>
    {
        Do(rig.Window.EnterLookOnlyAsync("tag:first"));
        rig.Window.Status.Text = string.Empty;
        Do(rig.Window.RestoreHistoryFileAsync("song.amplet", One, "first"));   // no question
        Assert.Contains("read-only", rig.Window.Status.Text);
        rig.Window.LeaveLookOnly();
        Assert.Equal(Two, rig.Song.Text);
    });

    [Fact]
    public void A_path_from_the_history_never_leads_out_of_the_project() => Check(rig =>
    {
        foreach (string path in (string[])["../outside.txt", "..\\outside.txt", "C:\\outside\\x.txt", "/etc/passwd", ".ample/project.json", "a/../.AMPLE/project.json"])
        {
            rig.Window.Status.Text = string.Empty;
            Do(rig.Window.RestoreHistoryFileAsync(path, "x", "first"));   // no question
            Assert.StartsWith("This file cannot be restored", rig.Window.Status.Text);
        }

        Assert.False(System.IO.File.Exists(rig.File("../outside.txt")));
    });

    [Fact]
    public void The_checkpoints_of_a_branch_can_be_chosen_and_B_can_be_compared_with_now() => Check(rig =>
    {
        (OutlineNode first, OutlineNode second) = Checkpoints(rig);
        rig.Window.HistoryHostNow().ShowFiles([second, first], null);
        CompareView view = Ready(rig);
        Assert.Equal((second.NodeId, CompareModel.Now), view.Pair);
        Assert.Equal("No differences", view.Summary);
        CompareRef older = Named<ComboBox>(view, "A (before)").Items.OfType<CompareRef>().Single(r => r.Reference == first.NodeId);
        Assert.Contains(HistoryModel.TimeText(first.At), older.Label);
        Named<ComboBox>(view, "A (before)").SelectedItem = older;
        WpfThread.PumpUntil(() => view.Listed.Count == 1, 0);
        Assert.True(Button(view, "Restore this file").IsEnabled);

        rig.Window.HistoryHostNow().ShowChanges(second, null);
        WpfThread.PumpUntil(() => view.Listed.Count == 1 && !view.ShowsNow, 0);
        DialogParts.Invoke(Button(view, "Compare B with now"));
        Assert.Equal((second.NodeId, CompareModel.Now), view.Pair);
    });

    [Fact]
    public void F7_in_the_tab_of_a_comparison_goes_to_a_change_whatever_the_keys_say() => Check(rig =>
    {
        const string Three = "composition \"two\" { ample 4  tempo 90  master-seed 1 }\n# a\n# b\n# c\n";
        rig.Song.RestoreText(Three, "typed");
        (OutlineNode first, _) = Checkpoints(rig);
        rig.Window.HistoryHostNow().ShowFiles([first], null);
        DiffView shown = Ready(rig).Comparison!;
        shown.Panes[^1].Editor.TextArea.Caret.Line = 4;
        KeyEventArgs back = new(Keyboard.PrimaryDevice, PresentationSource.FromVisual(rig.Window)!, 0, Key.F7) { RoutedEvent = UIElement.PreviewKeyDownEvent };
        Assert.True(rig.Window.ShortcutFrom(back));
        rig.Window.Dock.Layout.Descendents().OfType<LayoutDocument>().Single(d => d.Content is SongDocument).IsActive = true;
        Assert.False(rig.Window.ShortcutFrom(back));   // the song is in front: the key is free
    });

    private static (OutlineNode First, OutlineNode Second) Checkpoints(MainWindowRig rig)
    {
        OutlineHistory history = MainWindow.HistoryRecordsOf(Do(rig.Session.ReadHistoryAsync()));
        return (history.Nodes.Single(n => n.Message == "first snapshot"), history.Nodes.Single(n => n.Message == "second"));
    }

    private static CompareView Ready(MainWindowRig rig)
    {
        CompareView view = rig.Window.Dock.Layout.Descendents().OfType<LayoutDocument>().Select(d => d.Content).OfType<CompareView>().Single();
        WpfThread.PumpUntil(() => view.Summary.Length > 0 && view.Summary != "Reading...", 0, what: "the comparison is read");
        view.UpdateLayout();
        return view;
    }

    private static (string Old, string New) Texts(CompareView view)
    {
        DiffView shown = view.Comparison ?? throw new InvalidOperationException("No comparison is shown.");
        if (shown.IsUnified) DialogParts.Named<ToggleButton>(view, "Side by side").RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent));
        return (shown.Panes[0].Text, shown.Panes[1].Text);
    }

    private static T Named<T>(DependencyObject root, string name)
        where T : FrameworkElement => DialogParts.Named<T>(root, name);

    private static Button Button(CompareView view, string name) => Named<Button>(view, name);

    private static void Answer(Window dialog, string answer) => DialogParts.Invoke(DialogParts.All<Button>(dialog).Single(b => b.Content as string == answer));
}
