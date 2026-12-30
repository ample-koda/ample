using System.Windows;
using System.Windows.Automation;
using System.Windows.Automation.Peers;
using System.Windows.Automation.Provider;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Threading;

namespace Ample.Serendipity.Tests;

/// <summary>
/// The Branches tab, the History graph, Compare and the history of the Outline, drawn in a window: what they show, what their controls ask of the window, and that the
/// newest choice wins.
/// </summary>
public sealed class HistoryViewsTests
{
    // studio: a, b, e; garage (current) from b: c, d; demo (dropped) from a: g
    private static readonly OutlineHistory Tree = new(
        "garage",
        [new("studio", "e", false), new("garage", "d", false), new("demo", "g", true)],
        [new("v1", "b", "the first mix")],
        [Node("a", null, "start"), Node("b", "a", "verse"), Node("c", "b", "try"), Node("g", "a", "old try"), Node("d", "c", "bass") with { Redux = 12 }, Node("e", "b", "mix")]);

    private static readonly HistoryModel Model = new(Tree);

    [Fact]
    public void The_branches_tab_draws_the_tree_and_its_buttons_ask_the_window() => Check((asked, host) =>
    {
        BranchesView view = new(host);
        Shown(view);
        view.Show(Model);
        Assert.Equal(["studio", "garage"], view.Shown);
        Assert.Equal("garage", view.Chosen);   // the current branch
        ListBoxItem garage = Named<ListBoxItem>(view, "Branch garage: bass");
        Assert.Equal("current", AutomationProperties.GetItemStatus(garage));

        Press(view, "Go to studio");
        Press(view, "Look only at studio");
        Press(view, "Drop garage");
        Assert.Null(Find<Button>(view, "Drop studio"));   // the root branch cannot go
        Press(view, "New branch under the chosen branch");
        Assert.Equal(["go line studio", "look e", "drop garage", "fork d False"], Taken(asked));

        Toggle<CheckBox>(view, "Show dropped");   // as a screen reader does it: no click
        Assert.Equal(3, view.Shown.Count);
        view.UpdateLayout();
        Assert.False(Named<Button>(view, "Go to demo").IsEnabled);   // bring it back first
        Press(view, "Bring back demo");
        Assert.Equal(["back demo"], Taken(asked));

        Press(view, "Fold studio");
        Assert.Equal(["studio"], view.Shown);
        view.Choose("garage");   // asked for from somewhere else: its parents open
        Assert.Contains("garage", view.Shown);
        Assert.Equal("garage", view.Chosen);
    });

    [Fact]
    public void The_keys_of_the_branches_tab_are_those_of_a_tree() => Check((asked, host) =>
    {
        BranchesView view = new(host);
        Shown(view);
        view.Show(Model);
        view.UpdateLayout();
        KeyDown(view, "Branch garage: bass", Key.Left);
        Assert.Equal("studio", view.Chosen);
        KeyDown(view, "Branch studio: mix", Key.Left);   // folds
        Assert.Equal(["studio"], view.Shown);
        KeyDown(view, "Branch studio: mix", Key.Right);
        Assert.Equal(["studio", "garage"], view.Shown);
        KeyDown(view, "Branch studio: mix", Key.Down);
        Assert.Equal("garage", view.Chosen);
        KeyDown(view, "Branch garage: bass", Key.Enter);
        Assert.Equal(["go line garage"], Taken(asked));
    });

    [Fact]
    public void A_search_marks_what_it_finds_and_a_new_history_keeps_the_choice() => Check((_, host) =>
    {
        BranchesView view = new(host);
        Shown(view);
        view.Show(Model);
        Named<TextBox>(view, "Search branches").Text = "mix";
        WpfThread.PumpUntil(() => Texts(view).Contains("1 of 2 branches match"), 0);
        Assert.Equal(1, Named<ListBoxItem>(view, "Branch studio: mix").Opacity);
        Assert.True(Named<ListBoxItem>(view, "Branch garage: bass").Opacity < 0.5);
        view.Choose("studio");
        view.Show(new HistoryModel(Tree with { Current = "studio" }));
        Assert.Equal("studio", view.Chosen);
        view.Show(null, "on a server");
        Assert.Contains("on a server", Texts(view));
        Assert.Empty(view.Shown);
    });

    [Fact]
    public void A_merged_branch_says_where_it_went_and_keeps_room_for_its_own_name() => Check((_, host) =>
    {
        BranchesView view = new(host);
        Shown(view);
        OutlineNode merge = Node("m", "d", "Merged a-long-bass-idea into garage") with { Kind = "merge", OtherId = "i" };
        view.Show(new HistoryModel(Tree with
        {
            Lines = [new("studio", "e", false), new("garage", "m", false), new("a-long-bass-idea", "i", false), new("demo", "g", true)],
            Nodes = [.. Tree.Nodes, Node("i", "c", "idea"), merge],
        }));
        view.UpdateLayout();
        DialogParts.Picture(Window.GetWindow(view), "branch-merged");
        ListBoxItem box = Named<ListBoxItem>(view, "Branch a-long-bass-idea: idea");
        Assert.Equal("merged into garage", AutomationProperties.GetItemStatus(box));
        TextBlock name = All<TextBlock>(box).Single(t => t.Text == "a-long-bass-idea"), where = All<TextBlock>(box).Single(t => t.Text == "merged into garage");
        Assert.True(name.ActualWidth >= 60, $"the name has {name.ActualWidth}");
        Assert.True(name.TranslatePoint(new Point(name.ActualWidth, 0), box).X <= where.TranslatePoint(default, box).X, "the label lies over the name");
        Assert.DoesNotContain(All<ListBoxItem>(view).Except([box]), i => AutomationProperties.GetItemStatus(i).Contains("merged", StringComparison.Ordinal));
    });

    [Fact]
    public void The_graph_shows_a_revision_with_its_files_and_its_acts() => Check((asked, host) =>
    {
        HistoryGraphView view = new(host);
        Shown(view);
        view.Show(Model);
        Assert.Equal("d", view.Chosen);   // where the project is
        DialogParts.Picture(Window.GetWindow(view), "graph");
        Assert.DoesNotContain(view.Shown, s => s.Dropped);
        Assert.Contains("branch: garage (tip)", view.Facts);
        Assert.Contains("AMPLE Redux: AR-12", view.Facts);
        WpfThread.PumpUntil(() => view.Files.Count > 0, 0);
        Assert.Equal(["song.amplet changed", "same.txt"], view.Files);
        // a file: what this checkpoint changed in it comes first, now is the second choice
        ListBox files = Named<ListBox>(view, "Files of the checkpoint");
        files.SelectedIndex = 0;
        files.RaiseEvent(new MouseButtonEventArgs(Mouse.PrimaryDevice, 0, MouseButton.Left) { RoutedEvent = Control.MouseDoubleClickEvent });
        Press(view, "Changes");
        Choose(view.FileMenu()!, "Compare with now");
        Assert.Equal(["changes d song.amplet", "changes d ", "files d song.amplet"], Taken(asked));
        Press(view, "Show AR-12");
        Assert.True(view.Choose("e"));
        view.UpdateLayout();
        Press(view, "Switch to studio");
        Assert.Equal(["redux 12", "go node e"], Taken(asked));
        Assert.False(view.Choose("nowhere"));
        Toggle<ToggleButton>(view, "List view");   // as a screen reader does it: no click
        Assert.Equal("e", view.Shown[0].Node.NodeId);   // the newest first
        Assert.True(view.Choose("g"));   // of a dropped branch: every revision is shown then
        Assert.Contains(view.Shown, s => s.Dropped);
        Assert.Contains("id: g", view.Facts);
    });

    [Fact]
    public void The_name_of_a_branch_stands_beside_its_dots_in_a_high_window() => Check((_, host) =>
    {
        HistoryGraphView view = new(host);
        Shown(view);
        Window.GetWindow(view).Height = 900;
        view.Show(Model);
        view.UpdateLayout();
        foreach (string lane in view.Shown.Select(s => s.Branch!).Distinct())
        {
            TextBlock name = All<TextBlock>(view).First(t => t.Text == lane && t.ToolTip is string);
            RevisionCell cell = All<RevisionCell>(view).First(c => c.Slot?.Branch == lane);
            double dot = cell.TranslatePoint(new Point(0, RevisionCell.Top + (cell.Slot!.Lane * RevisionCell.LaneHeight)), view).Y;
            Assert.InRange(name.TranslatePoint(new Point(0, name.ActualHeight / 2), view).Y - dot, -12, 12);
        }
    });

    [Fact]
    public void In_the_advanced_view_no_text_lies_over_another_and_a_new_branch_is_there() => Check((_, host) =>
    {
        OutlineNode[] nodes = [.. Enumerable.Range(0, 8).Select(i => Node("0123456789" + i, i == 0 ? null : "0123456789" + (i - 1), "Automatic checkpoint before going to idea"))];
        HistoryGraphView view = new(host, new HistoryViewSettings { Advanced = true });
        Shown(view);
        view.Show(new HistoryModel(new("wild-drop", [new("studio", "01234567897", false), new("wild-drop", "01234567897", false)], [new("mix", "01234567893", "")], nodes)));
        view.UpdateLayout();
        DialogParts.Picture(Window.GetWindow(view), "graph-advanced");
        Assert.Contains("branch wild-drop", view.Shown[^1].Labels);
        List<(string Text, Rect At)> texts = [];
        foreach (RevisionCell cell in All<RevisionCell>(view))
        {
            Point from = cell.TranslatePoint(default, view);
            texts.AddRange(cell.Texts.Select(t => (t.Text, Rect.Offset(t.At, from.X, from.Y))));
        }

        Assert.True(texts.Count >= 16, "the ids and the messages are drawn");
        foreach (((string one, Rect a), int i) in texts.Select((t, i) => (t, i)))
        {
            foreach ((string two, Rect b) in texts.Skip(i + 1))
            {
                Rect both = Rect.Intersect(a, b);
                Assert.False(!both.IsEmpty && both.Width > 0.5 && both.Height > 3, $"'{one}' {a} lies over '{two}' {b}");
            }
        }
    });

    [Theory]
    [InlineData("n30")]
    [InlineData("n59")]   // the last one has room of its own
    public void The_label_of_the_chosen_revision_is_in_sight(string chosen) => Check((_, host) =>
    {
        OutlineNode[] nodes = [.. Enumerable.Range(0, 60).Select(i => Node("n" + i, i == 0 ? null : "n" + (i - 1), "a message that is long"))];
        HistoryGraphView view = new(host, new HistoryViewSettings { Advanced = true });
        Shown(view);
        view.Show(new HistoryModel(new("studio", [new("studio", "n59", false)], [], nodes)));
        Assert.True(view.Choose(chosen));
        // the view goes to it after its layout, which takes longer than any fixed time on a busy machine
        WpfThread.PumpUntil(() => All<ListBoxItem>(view).Any(i => i.IsSelected && i.DataContext is GraphSlot), 100, what: chosen + " in the list");
        view.UpdateLayout();
        ListBoxItem place = All<ListBoxItem>(view).Single(i => i.IsSelected && i.DataContext is GraphSlot);
        ScrollViewer around = All<ScrollViewer>(view).First(s => s.IsAncestorOf(place));
        double left = place.TranslatePoint(default, around).X;
        Assert.InRange(left, 0, around.ViewportWidth - RevisionCell.Step - 90);
    });

    [Fact]
    public void The_files_of_the_revision_that_was_chosen_last_are_the_ones_that_are_listed() => Check((_, host) =>
    {
        Dictionary<string, TaskCompletionSource<IReadOnlyDictionary<string, string>>> reads = [];
        HistoryGraphView view = new(With(host, id =>
        {
            if (!reads.TryGetValue(id, out TaskCompletionSource<IReadOnlyDictionary<string, string>>? read)) reads[id] = read = new();
            return read.Task;
        }));
        Shown(view);
        view.Show(Model);   // asks for d
        view.Choose("a");   // asks for a, the first revision
        reads["a"].SetResult(new Dictionary<string, string> { ["first.amplet"] = "1" });
        WpfThread.PumpUntil(() => view.Files.Count > 0, 0);
        reads["d"].SetResult(new Dictionary<string, string> { ["late.amplet"] = "1" });
        if (reads.TryGetValue("c", out TaskCompletionSource<IReadOnlyDictionary<string, string>>? before)) before.SetResult(new Dictionary<string, string>());
        WpfThread.PumpUntil(() => reads.ContainsKey("c"), 0);
        reads["c"].TrySetResult(new Dictionary<string, string>());
        WpfThread.PumpUntil(() => true, 200);
        Assert.Equal(["first.amplet added"], view.Files);
    });

    [Fact]
    public void The_newest_pair_wins_in_Compare() => Check((_, _) =>
    {
        List<(string Pair, TaskCompletionSource<IReadOnlyList<ComparedFile>> Read)> reads = [];
        CompareView view = new((from, to, _) =>
        {
            TaskCompletionSource<IReadOnlyList<ComparedFile>> read = new();
            reads.Add(($"{from} > {to}", read));
            return read.Task;
        });
        Shown(view);
        view.Show(Model);
        view.Choose("tag:v1", "e");
        Assert.Equal(["line:studio > line:garage", "tag:v1 > e"], reads.Select(r => r.Pair));
        reads[1].Read.SetResult([new("song.amplet", "changed", "one\n", "two\n", false, new(1, 0, 0)), new("cover.png", "added", "", "\0", true, default)]);
        WpfThread.PumpUntil(() => view.Listed.Count > 0, 0);
        reads[0].Read.SetResult([new("late.amplet", "changed", "x\n", "y\n", false, new(1, 0, 0))]);   // the older question is answered last
        WpfThread.PumpUntil(() => true, 200);
        Assert.Equal(["song.amplet 1 line changed", "cover.png added, binary file"], view.Listed);
        Assert.Equal("2 files changed", view.Summary);
        Assert.Single(All<DiffView>(view));
        Named<ListBox>(view, "Changed files").SelectedIndex = 1;
        Assert.Equal("Binary file: line diff unavailable.", view.Note);
        Assert.Empty(All<DiffView>(view));
        Press(view, "Swap A and B");
        Assert.Equal(("e", "tag:v1"), view.Pair);
        Assert.Equal("e > tag:v1", reads[^1].Pair);
        reads[^1].Read.SetResult([]);
        WpfThread.PumpUntil(() => view.Summary == "No differences", 0);
        view.Choose("tag:v1", "d");
        reads[^1].Read.SetException(new InvalidOperationException("the revision is gone"));
        WpfThread.PumpUntil(() => view.Summary == "the revision is gone", 0);
    });

    [Fact]
    public void The_legend_of_a_narrow_comparison_goes_on_below() => Check((_, _) =>
    {
        DiffView view = new(("line dark-slow (saved tip)", "one"), ("line garage (saved tip)", "two")) { Width = 390 };
        Shown(view);
        TextBlock count = All<TextBlock>(view).Single(t => t.Text == "1 line changed");
        Assert.True(count.TranslatePoint(new Point(count.ActualWidth, 0), view).X <= 390);
    });

    [Fact]
    public void The_menus_offer_what_the_state_allows() => Check((asked, host) =>
    {
        ContextMenu here = HistoryMenus.Revision(Model, Model.Node("d")!, host);
        Assert.False(Item(here, "You are on this branch").IsEnabled);
        Choose(here, "Look only (read-only)");
        Choose(here, "Changes in this checkpoint");
        Choose(here, "Files and restore...");
        Choose(here, "Compare with here...");
        Choose(here, "Create branch from here...");
        Choose(here, "Tag...");
        Choose(here, "Show AR-12 in AMPLE Redux");
        Assert.Equal(["look d", "changes d ", "files d ", "compare d garage", "fork d False", "tag d", "redux 12"], Taken(asked));
        ContextMenu tagged = HistoryMenus.Revision(Model, Model.Node("b")!, host);
        Choose(tagged, "Create a branch here and switch...");
        Choose(tagged, "Move tag v1...");
        Choose(tagged, "Remove tag v1...");
        Assert.Equal(["go node b", "move v1", "remove v1"], Taken(asked));
        ContextMenu dropped = HistoryMenus.Branch(Model, Model.Line("demo")!, host);
        Assert.False(Item(dropped, "Go to tip").IsEnabled);
        Assert.DoesNotContain("Drop", Labels(dropped));
        Choose(dropped, "Bring back");
        Assert.False(Item(HistoryMenus.Branch(Model, Model.Line("garage")!, host), "Drop").IsEnabled);   // the branch that is open
        Choose(HistoryMenus.Branch(new HistoryModel(Tree with { Current = "studio" }), Model.Line("garage")!, host), "Drop");
        Assert.DoesNotContain("Drop", Labels(HistoryMenus.Branch(Model, Model.Line("studio")!, host)));
        Assert.Equal(["back demo", "drop garage"], Taken(asked));
        Choose(HistoryMenus.Tag(Model, Tree.Tags[0], host), "Show in History");
        Assert.Equal(["revision b"], Taken(asked));
    });

    [Fact]
    public void The_outline_leads_to_the_views() => Check((asked, host) =>
    {
        OutlinePanel panel = new() { Host = host };
        Shown(panel);
        panel.ShowHistory(Tree);
        panel.UpdateLayout();
        FrameworkElement row = All<DockPanel>(panel).First(d => AutomationProperties.GetName(d).Contains("garage", StringComparison.Ordinal));
        row.RaiseEvent(new MouseButtonEventArgs(Mouse.PrimaryDevice, 0, MouseButton.Left) { RoutedEvent = UIElement.MouseLeftButtonDownEvent });
        Assert.Equal(["branch garage"], Taken(asked));
        Assert.NotNull(row.ContextMenu);
    });

    [Fact]
    public void Every_view_is_drawn_as_a_graph_and_as_a_list() => Check((_, host) =>
    {
        FrameworkElement[] views =
        [
            Ready(new BranchesView(host)), Ready(new HistoryGraphView(host)), Ready(new HistoryGraphView(host, new HistoryViewSettings { List = true, Advanced = true })),
        ];
        foreach (FrameworkElement view in views)
        {
            Shown(view);
            view.UpdateLayout();
            System.Windows.Media.Imaging.RenderTargetBitmap picture = new(900, 600, 96, 96, PixelFormats.Pbgra32);
            picture.Render(view);
            uint[] pixels = new uint[900 * 600];
            picture.CopyPixels(pixels, 900 * 4, 0);
            Assert.True(pixels.Distinct().Count() > 20, view.GetType().Name + " is drawn");
        }

        static FrameworkElement Ready(FrameworkElement view)
        {
            (view as BranchesView)?.Show(Model);
            (view as HistoryGraphView)?.Show(Model);
            return view;
        }
    });

    private static OutlineNode Node(string id, string? parent, string message) => new(id, parent, message, "2026-12-22T10:00:00Z", "checkpoint", 1);

    private const SourceControlFeatures Everything = SourceControlFeatures.Promote | SourceControlFeatures.DropAndBringBack | SourceControlFeatures.CleanUp | SourceControlFeatures.LookOnly
        | SourceControlFeatures.Tags | SourceControlFeatures.MoveTags | SourceControlFeatures.ReduxLinks
        | SourceControlFeatures.RestoreRevision | SourceControlFeatures.RenameBranch | SourceControlFeatures.Samples | SourceControlFeatures.Merge;

    [Fact]
    public void Any_branch_but_studio_can_be_made_the_main_one_and_its_own_branches_renamed() => Check((asked, host) =>
    {
        HistoryModel model = new(new OutlineHistory(
            "garage", [new("studio", "a", false), new("garage", "a", false), new("idea", "a", false), new("gone", "a", true)], [], [Node("a", null, "first")]));
        string[] both = ["Make this the main branch...", "Rename..."];
        string into = "Merge into garage...";   // not the open branch and not a dropped one
        Assert.Equal(["studio", "idea"], model.Lines.Where(l => Labels(HistoryMenus.Branch(model, l, host)).Contains(into)).Select(l => l.Name));
        Assert.Equal(["studio", "garage", "gone", "idea"], model.Lines.Select(l => l.Name));
        Assert.Equal(["", both[0], "", string.Join(' ', both)], model.Lines.Select(
            line => string.Join(' ', Labels(HistoryMenus.Branch(model, line, host)).Intersect(both))));
        ContextMenu idea = HistoryMenus.Branch(model, model.Line("idea")!, host);
        Choose(idea, into);
        Choose(idea, both[0]);
        Choose(idea, both[1]);
        Choose(HistoryMenus.Revision(model, model.Node("a")!, host), "Restore this checkpoint...");
        Assert.Equal(["merge idea", "promote idea", "rename idea", "restore a"], Taken(asked));
    });

    [Fact]
    public void A_search_shows_the_checkpoints_that_match_as_a_list_and_gives_way_to_one_that_is_asked_for() => Check((_, host) =>
    {
        HistoryGraphView view = new(host);
        Shown(view);
        view.Show(Model);
        int all = Model.History.Nodes.Count;
        string message = Model.History.Nodes[0].Message;
        TextBox field = Named<TextBox>(view, "Search the history");
        field.Text = message;
        WpfThread.PumpUntil(() => All<TextBlock>(view).Any(t => t.Text.EndsWith($"of {all} checkpoints match", StringComparison.Ordinal)), 0, what: "the matches");
        Assert.InRange(view.Shown.Count, 1, all - 1);
        Assert.All(view.Shown, s => Assert.Contains(message, s.Node.Message, StringComparison.OrdinalIgnoreCase));
        Assert.Contains(view.Shown, s => s.Node.NodeId == view.Chosen);
        DialogParts.Picture(Window.GetWindow(view)!, "search-history");
        field.Text = "no such words";
        WpfThread.PumpUntil(() => view.Shown.Count == 0, 0);
        Assert.Contains(All<TextBlock>(view), t => t.Text == $"0 of {all} checkpoints match");
        string last = Model.History.Nodes[^1].NodeId;
        Assert.True(view.Choose(last));
        Assert.Equal(string.Empty, field.Text);
        Assert.Contains(view.Shown, s => s.Node.NodeId == last);
    });

    [Fact]
    public void A_system_without_tags_drops_and_look_only_shows_none_of_them() => Check(
        (asked, host) =>
        {
            BranchesView branches = new(host);
            Shown(branches);
            branches.Show(Model);
            Assert.Null(Find<Button>(branches, "Drop garage"));
            Assert.Null(Find<Button>(branches, "Look only at studio"));
            Press(branches, "Go to studio");
            HistoryGraphView graph = new(host);
            Shown(graph);
            graph.Show(Model);
            Assert.Null(Find<Button>(graph, "Look only"));
            Assert.Null(Find<Button>(graph, "Tag..."));
            Assert.Null(Find<Button>(graph, "Show AR-12"));
            Assert.NotNull(Find<Button>(graph, "Compare..."));
            string[] kept = ["Look only (read-only)", "Tag...", "Tag tip...", "Drop", "Bring back", "Move tag v1...", "Remove tag v1...", "Show AR-12 in AMPLE Redux",
                "Restore this checkpoint...", "Make this the main branch...", "Rename..."];
            Assert.Empty(Labels(HistoryMenus.Revision(Model, Model.Node("b")!, host)).Intersect(kept));
            Assert.Empty(Labels(HistoryMenus.Revision(Model, Model.Node("d")!, host)).Intersect(kept));
            Assert.Empty(Labels(HistoryMenus.Branch(Model, Model.Line("garage")!, host)).Intersect(kept));
            Assert.Empty(Labels(HistoryMenus.Branch(Model, Model.Line("demo")!, host)).Intersect(kept));
            Assert.Empty(Labels(HistoryMenus.Tag(Model, Model.History.Tags[0], host)).Intersect(kept));
            Assert.Equal(["go line studio"], Taken(asked));
        },
        SourceControlFeatures.PartialCommit);

    private static void Check(Action<List<string>, HistoryHost> body, SourceControlFeatures features = Everything) => WpfThread.Run(() =>
    {
        SynchronizationContext.SetSynchronizationContext(new DispatcherSynchronizationContext());
        List<string> asked = [];
        Acts acts = new(asked);
        body(asked, new HistoryHost
        {
            Act = act => act(acts).GetAwaiter().GetResult(),
            LookOnly = id => asked.Add("look " + id),
            Compare = (from, to) => asked.Add($"compare {from} {to}"),
            ShowRevision = id => asked.Add("revision " + id),
            ShowBranch = name => asked.Add("branch " + name),
            ShowFiles = (nodes, file) => asked.Add($"files {string.Join(' ', nodes.Select(n => n.NodeId))} {file}"),
            ShowChanges = (node, file) => asked.Add($"changes {node.NodeId} {file}"),
            ShowRedux = record => asked.Add("redux " + record),
            Features = () => features,
            FilesOf = id => Task.FromResult<IReadOnlyDictionary<string, string>>(new Dictionary<string, string> { ["song.amplet"] = id, ["same.txt"] = "1" }),
        });
    });

    private static HistoryHost With(HistoryHost host, Func<string, Task<IReadOnlyDictionary<string, string>>> files) => new()
    {
        Act = host.Act,
        LookOnly = host.LookOnly,
        Compare = host.Compare,
        ShowRevision = host.ShowRevision,
        ShowBranch = host.ShowBranch,
        ShowFiles = host.ShowFiles,
        ShowChanges = host.ShowChanges,
        ShowRedux = host.ShowRedux,
        Features = host.Features,
        FilesOf = files,
    };

    private static void Shown(FrameworkElement view)
    {
        new Window { Content = view, Width = 900, Height = 600, ShowInTaskbar = false, ShowActivated = false }.Show();
        view.UpdateLayout();
    }

    private static List<string> Taken(List<string> asked)
    {
        List<string> taken = [.. asked];
        asked.Clear();
        return taken;
    }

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

    private static IEnumerable<string> Texts(DependencyObject root) => All<TextBlock>(root).Select(t => t.Text);

    private static T? Find<T>(FrameworkElement view, string name)
        where T : FrameworkElement
    {
        view.UpdateLayout();
        return All<T>(view).FirstOrDefault(e => AutomationProperties.GetName(e) == name);
    }

    private static T Named<T>(FrameworkElement view, string name)
        where T : FrameworkElement => Find<T>(view, name) ?? throw new InvalidOperationException($"No {typeof(T).Name} named '{name}'.");

    private static void Press(FrameworkElement view, string name) => Named<Button>(view, name).RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent));

    private static void Toggle<T>(FrameworkElement view, string name)
        where T : FrameworkElement => ((IToggleProvider)UIElementAutomationPeer.CreatePeerForElement(Named<T>(view, name)).GetPattern(PatternInterface.Toggle)).Toggle();

    private static void KeyDown(FrameworkElement view, string name, Key key)
    {
        ListBoxItem item = Named<ListBoxItem>(view, name);
        PresentationSource source = PresentationSource.FromVisual(item) ?? throw new InvalidOperationException("The view is in no window.");
        item.RaiseEvent(new KeyEventArgs(Keyboard.PrimaryDevice, source, 0, key) { RoutedEvent = UIElement.PreviewKeyDownEvent });
        view.UpdateLayout();
    }

    private static IEnumerable<string> Labels(ContextMenu menu) => menu.Items.OfType<MenuItem>().Select(AutomationProperties.GetName);

    private static MenuItem Item(ContextMenu menu, string label) => menu.Items.OfType<MenuItem>().Single(i => AutomationProperties.GetName(i) == label);

    private static void Choose(ContextMenu menu, string label)
    {
        MenuItem item = Item(menu, label);
        Assert.True(item.IsEnabled, label);
        item.RaiseEvent(new RoutedEventArgs(MenuItem.ClickEvent));
    }

    // writes down what a view asks for
    private sealed class Acts(List<string> asked) : IHistoryActions
    {
        public Task CheckpointAsync() => Note("checkpoint");

        public Task RestoreRevisionAsync(string nodeId) => Note("restore " + nodeId);

        public Task RenameLineAsync(string line) => Note("rename " + line);

        public Task<bool> CheckpointWithAsync(string message, IReadOnlyList<string>? paths = null)
        {
            asked.Add("checkpoint " + message);
            return Task.FromResult(true);
        }

        public Task GoToNodeAsync(string nodeId) => Note("go node " + nodeId);

        public Task GoToLineAsync(string line) => Note("go line " + line);

        public Task<bool> ForkFromAsync(string nodeId, bool andGo)
        {
            asked.Add($"fork {nodeId} {andGo}");
            return Task.FromResult(true);
        }

        public Task<bool> ForkHereAsync() => throw new InvalidOperationException("no view asks for it");

        public Task TagHereAsync() => throw new InvalidOperationException("no view asks for it");

        public Task TagAsync(string nodeId) => Note("tag " + nodeId);

        public Task MoveTagAsync(string tag) => Note("move " + tag);

        public Task RemoveTagAsync(string tag) => Note("remove " + tag);

        public Task MergeAsync(string? line = null) => Note("merge " + line);

        public Task PromoteAsync(string? line = null) => Note("promote " + line);

        public Task DropLineAsync(string line) => Note("drop " + line);

        public Task BringBackAsync(string line) => Note("back " + line);

        public Task CleanupAsync() => Note("clean up");

        private Task Note(string what)
        {
            asked.Add(what);
            return Task.CompletedTask;
        }
    }
}
