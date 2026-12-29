using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Threading;

namespace Ample.Serendipity.Tests;

/// <summary>The Source Control panel drawn in a window: the start page while it is off, and what its parts ask of the window while it is on.</summary>
public sealed class SourceControlPanelTests
{
    private static readonly OutlineNode Newest = new("node:12345678abc", null, "bass", "2026-12-22T10:16:00", "checkpoint", 1);

    private static readonly SourceControlFacts Facts = new(
        "garage",
        ["studio", "garage"],
        [new("new.txt", WorkingChangeKind.Added, false), new("parts/old.txt", WorkingChangeKind.Deleted, false), new("song.amplet", WorkingChangeKind.Modified, true)],
        [Newest],
        SourceControlFeatures.Tags);

    [Fact]
    public void Off_is_a_start_page_that_says_why_and_opens_the_wizard() => Check((asked, panel) =>
    {
        Assert.True(panel.OnStartPage);
        Assert.Equal("Open a project first.", panel.StartText);
        Assert.False(Named<Button>(panel, "Turn on source control").IsEnabled);
        panel.ShowOff(SourceControlState.Off());
        Assert.Contains("off for this project", panel.StartText);
        Press(panel, "Turn on source control");
        panel.ShowOff(SourceControlState.Off("It is on a server.", canTurnOn: false));
        Assert.Equal("It is on a server.", panel.StartText);
        Assert.False(Named<Button>(panel, "Turn on source control").IsEnabled);
        Assert.Equal(["on"], asked);
    });

    [Fact]
    public void On_lists_the_changed_files_and_the_latest_revisions() => Check((asked, panel) =>
    {
        panel.ShowOn(null);
        Assert.Contains("being read", panel.Note);
        panel.ShowOn(Facts);
        Assert.False(panel.OnStartPage);
        Assert.Equal(["new.txt, added", "parts/old.txt, removed", "song.amplet, changed, not saved yet"], panel.Listed);
        Assert.Equal(["bass, 2026-12-22 10:16"], panel.LatestShown);
        Assert.Contains("CHANGES (3)", Texts(panel));
        Assert.Equal("garage", Named<ComboBox>(panel, "Current branch").SelectedItem);
        Enter(panel, "song.amplet, changed, not saved yet");
        Enter(panel, "new.txt, added");   // nothing to compare with: it is opened
        Enter(panel, "bass, 2026-12-22 10:16");
        Press(panel, "Show all checkpoints");
        Assert.Equal(["compare song.amplet", "open new.txt", "revision node:12345678abc", "revision"], asked);
        panel.ShowOn(Facts with { Changes = [], Problem = "not read" });
        Assert.Equal("not read", panel.Note);
    });

    [Fact]
    public void A_checkpoint_needs_a_message_and_empties_it_only_when_one_was_made() => Check((asked, panel) =>
    {
        panel.ShowOn(Facts);
        TextBox message = Named<TextBox>(panel, "Message of the checkpoint");
        Button checkpoint = Named<Button>(panel, "Checkpoint");
        Assert.False(checkpoint.IsEnabled);
        message.Text = " refused ";
        Assert.True(checkpoint.IsEnabled);
        Press(panel, "Checkpoint");
        WpfThread.PumpUntil(() => checkpoint.IsEnabled, 0);
        Assert.Equal(" refused ", message.Text);
        message.Text = "more bass";
        Press(panel, "Checkpoint and tag");
        WpfThread.PumpUntil(() => message.Text.Length == 0, 0);
        Assert.False(checkpoint.IsEnabled);
        Assert.Equal(["checkpoint refused False", "checkpoint more bass True"], asked);
        message.Text = "next";
        panel.ShowOn(Facts with { Changes = [] });
        Assert.False(checkpoint.IsEnabled);   // nothing changed
        panel.ShowOn(Facts, readOnly: true);
        Assert.False(checkpoint.IsEnabled);   // an older state is looked at
        Assert.False(Named<ComboBox>(panel, "Current branch").IsEnabled);
    });

    [Fact]
    public void Another_branch_is_asked_for_and_shown_only_once_the_switch_is_done() => Check((asked, panel) =>
    {
        panel.ShowOn(Facts);
        ComboBox branches = Named<ComboBox>(panel, "Current branch");
        branches.SelectedItem = "studio";
        Assert.Equal(["switch studio"], asked);
        Assert.Equal("garage", branches.SelectedItem);
        panel.ShowOn(Facts with { Branch = "studio" });
        Assert.Equal("studio", branches.SelectedItem);
        Assert.Single(asked);
    });

    [Fact]
    public void A_system_without_tags_has_no_tag_button_and_the_same_facts_keep_the_rows() => Check((_, panel) =>
    {
        panel.ShowOn(Facts);
        Assert.Equal(Visibility.Visible, Named<Button>(panel, "Checkpoint and tag").Visibility);
        ListBoxItem row = Named<ListBoxItem>(panel, "new.txt, added");
        row.IsSelected = true;
        panel.ShowOn(Facts);
        Assert.Same(row, Named<ListBoxItem>(panel, "new.txt, added"));
        panel.ShowOn(Facts with { Features = SourceControlFeatures.None });
        Assert.Equal(Visibility.Collapsed, Named<Button>(panel, "Checkpoint and tag").Visibility);
        Assert.True(Named<ListBoxItem>(panel, "new.txt, added").IsSelected);   // new rows, the same choice
    });

    [Fact]
    public void The_chosen_files_go_into_the_checkpoint_and_the_choice_stays_while_the_list_is_read_again() => Check((asked, panel) =>
    {
        SourceControlFacts facts = Facts with { Features = SourceControlFeatures.PartialCommit };
        panel.ShowOn(Facts);
        Assert.Empty(All<CheckBox>(panel));   // a system that cannot do it has no boxes
        panel.ShowOn(facts);
        TextBox message = Named<TextBox>(panel, "Message of the checkpoint");
        message.Text = "all";
        Press(panel, "Checkpoint");
        WpfThread.PumpUntil(() => message.Text.Length == 0, 0);
        Named<CheckBox>(panel, "song.amplet in the checkpoint").IsChecked = false;
        Assert.Contains("CHANGES (2 of 3 chosen)", Texts(panel));
        panel.ShowOn(facts with { Changes = [.. facts.Changes, new("zebra.txt", WorkingChangeKind.Added, false)] });
        panel.UpdateLayout();
        Assert.Equal([true, true, false, true], All<CheckBox>(panel).Select(b => b.IsChecked == true));   // a new change is in it
        DialogParts.Picture(Window.GetWindow(panel)!, "panel-some-files");
        message.Text = "some";
        Press(panel, "Checkpoint");
        WpfThread.PumpUntil(() => message.Text.Length == 0, 0);
        Assert.Equal(["checkpoint all False", "checkpoint some False: new.txt, parts/old.txt, zebra.txt"], asked);
        message.Text = "none";
        panel.ShowOn(facts);
        panel.UpdateLayout();
        foreach (CheckBox box in All<CheckBox>(panel).ToList()) box.IsChecked = false;
        Assert.False(Named<Button>(panel, "Checkpoint").IsEnabled);
        Assert.Equal("Choose at least one file.", Named<Button>(panel, "Checkpoint").ToolTip);
        PressKey(panel, "new.txt, added", Key.Space);
        Assert.True(Named<CheckBox>(panel, "new.txt in the checkpoint").IsChecked);
        Assert.True(Named<Button>(panel, "Checkpoint").IsEnabled);
    });

    [Fact]
    public void Undo_discard_is_there_only_when_there_is_something_to_bring_back() => Check((asked, panel) =>
    {
        panel.ShowOn(Facts);
        Button undo = Named<Button>(panel, "Undo discard");
        Assert.Equal(Visibility.Collapsed, undo.Visibility);
        panel.ShowUndoDiscard(true);
        Assert.Equal(Visibility.Visible, undo.Visibility);
        Press(panel, "Undo discard");
        Assert.Equal(["undo discard"], asked);
    });

    private static void Check(Action<List<string>, SourceControlPanel> body) => WpfThread.Run(() =>
    {
        SynchronizationContext.SetSynchronizationContext(new DispatcherSynchronizationContext());
        List<string> asked = [];
        SourceControlPanel panel = new()
        {
            Host = new SourceControlHost
            {
                TurnOn = () => asked.Add("on"),
                TurnOff = () => asked.Add("off"),
                Checkpoint = (message, paths, tag) =>
                {
                    asked.Add($"checkpoint {message} {tag}" + (paths is null ? string.Empty : ": " + string.Join(", ", paths)));
                    return Task.FromResult(message != "refused");
                },
                Switch = branch => asked.Add("switch " + branch),
                NewBranch = () => asked.Add("new branch"),
                Compare = row => asked.Add("compare " + row.Path),
                Open = row => asked.Add("open " + row.Path),
                Discard = row => asked.Add("discard " + row.Path),
                DiscardAll = () => asked.Add("discard all"),
                UndoDiscardAll = () => asked.Add("undo discard"),
                CopyPath = row => asked.Add("copy " + row.Path),
                ShowRevision = id => asked.Add(("revision " + id).TrimEnd()),
                ShowBranches = () => asked.Add("branches"),
                ShowCompare = () => asked.Add("compare"),
                Refresh = () => asked.Add("refresh"),
            },
        };
        Window window = new() { Content = panel, Width = 340, Height = 700, ShowInTaskbar = false, ShowActivated = false };
        window.Show();
        try
        {
            body(asked, panel);
        }
        finally
        {
            window.Close();
        }
    });

    private static void Enter(FrameworkElement view, string name) => PressKey(view, name, Key.Enter);

    private static void PressKey(FrameworkElement view, string name, Key key)
    {
        ListBoxItem item = Named<ListBoxItem>(view, name);
        item.IsSelected = true;
        PresentationSource source = PresentationSource.FromVisual(item) ?? throw new InvalidOperationException("The view is in no window.");
        KeyEventArgs down = new(Keyboard.PrimaryDevice, source, 0, key) { RoutedEvent = UIElement.PreviewKeyDownEvent };
        item.RaiseEvent(down);
        if (!down.Handled) item.RaiseEvent(new KeyEventArgs(Keyboard.PrimaryDevice, source, 0, key) { RoutedEvent = UIElement.KeyDownEvent });
    }

    private static void Press(FrameworkElement view, string name) => Named<Button>(view, name).RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent));

    private static T Named<T>(FrameworkElement view, string name)
        where T : FrameworkElement
    {
        view.UpdateLayout();
        return All<T>(view).FirstOrDefault(e => AutomationProperties.GetName(e) == name) ?? throw new InvalidOperationException($"No {typeof(T).Name} named '{name}'.");
    }

    private static IEnumerable<string> Texts(DependencyObject root) => All<TextBlock>(root).Select(t => t.Text);

    private static IEnumerable<T> All<T>(DependencyObject root)
        where T : DependencyObject
    {
        for (int i = 0; i < VisualTreeHelper.GetChildrenCount(root); i++)
        {
            DependencyObject child = VisualTreeHelper.GetChild(root, i);
            if (child is T found) yield return found;
            foreach (T below in All<T>(child)) yield return below;
        }
    }
}
