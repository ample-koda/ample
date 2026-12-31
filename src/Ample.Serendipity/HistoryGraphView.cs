using System.IO;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Data;
using System.Windows.Input;
using System.Windows.Threading;

namespace Ample.Serendipity;

/// <summary>
/// The History tab (the native twin of the web's project history, <c>renderHistory</c> and <c>renderDetail</c> in <c>web/app/history.js</c>): the revisions of all
/// branches as a graph with a lane per branch, or as a list with the newest first; the recent ones, or all of them with their ids (Advanced view); and beside it
/// what the chosen revision is, its files and what can be done with it. Only the places in view are drawn, so a long history stays quick.
/// </summary>
public sealed partial class HistoryGraphView : DockPanel
{
    private readonly HistoryHost host;
    private readonly ToggleButton asList = Toggle("List view", "The checkpoints below each other, the newest first");
    private readonly ToggleButton advanced = Toggle("Advanced view", "All checkpoints, also of dropped branches, with their ids");
    private readonly FindField search;
    private readonly Controls.PathTextBlock hint = NeonParts.PathLabel(string.Empty, "Muted", 11.5);
    private readonly ListBox list = HistoryLists.Make("Checkpoints", rows: false);
    private readonly ItemsControl lanes = new() { Focusable = false };
    private readonly DockPanel graphArea = new();
    private readonly StackPanel facts = new();
    private readonly WrapPanel acts = new() { Margin = new Thickness(0, 6, 0, 6) };
    private readonly ListBox files = HistoryLists.Make("Files of the checkpoint", rows: true);
    private readonly Controls.PathTextBlock filesHead = NeonParts.PathLabel(string.Empty, "Muted", 11.5);
    private readonly ColumnDefinition detailColumn = new() { Width = new GridLength(360), MinWidth = 220 };
    private HistoryModel? model;
    private HistoryGraph graph = new([], []);
    private string? chosen;
    private string? leaving;   // the project goes on from here: the next place it is at is chosen
    private string? lookAt;
    private string? filesOf;
    private int filesTicket;
    private string query = string.Empty;
    private HistorySearch? index;       // of the history that is shown, made when something is searched for
    private IReadOnlySet<string>? hits;   // null: nothing is searched for
    private int searchTicket;
    private bool painting;
    private bool choosing;

    /// <summary>Initializes a new instance of the <see cref="HistoryGraphView"/> class.</summary>
    /// <param name="host">What the view can start in the window.</param>
    /// <param name="settings">How the view was left; it is changed as the person changes the view.</param>
    /// <param name="changed">Told when <paramref name="settings"/> changed (they are saved then).</param>
    public HistoryGraphView(HistoryHost host, HistoryViewSettings? settings = null, Action? changed = null)
    {
        this.host = host ?? throw new ArgumentNullException(nameof(host));
        HistoryViewSettings kept = settings ?? new HistoryViewSettings();
        SetResourceReference(BackgroundProperty, "Panel");
        AutomationProperties.SetName(this, "History");
        asList.IsChecked = kept.List;
        advanced.IsChecked = kept.Advanced;
        detailColumn.Width = new GridLength(Math.Clamp(kept.DetailWidth, 220, 900));
        HistoryLists.OnToggled(asList, () =>
        {
            kept.List = asList.IsChecked == true;
            changed?.Invoke();
            Paint();
        });
        HistoryLists.OnToggled(advanced, () =>
        {
            if (choosing) return;
            kept.Advanced = advanced.IsChecked == true;
            changed?.Invoke();
            Paint();
        });
        Button branches = NeonParts.Small("Branches", "Show the branches", "The tree of branches");
        branches.Click += (_, _) => host.ShowBranch(model?.LineOf(chosen) ?? model?.History.Current ?? string.Empty);
        Button compare = NeonParts.Small("Compare...", "Compare two checkpoints", "Compare any two branches, tags or checkpoints");
        compare.Click += (_, _) => host.Compare(null, null);
        Button checkpoint = NeonParts.Small("Checkpoint...", "Make a checkpoint", "Make a checkpoint of the source files on the current branch");
        checkpoint.Click += (_, _) => host.Act(a => a.CheckpointAsync());
        Button clean = NeonParts.Small("Clean up...", "Clean up the history", "Remove the content of checkpoints that no branch and no tag reaches");
        clean.Click += (_, _) => host.Act(a => a.CleanupAsync());
        Grid searchBox = NeonParts.SearchBox("Search message, branch, tag, file...", "Search the history", typed =>
        {
            query = typed;
            Search();
        }, out search);
        searchBox.Width = 230;
        searchBox.Margin = new Thickness(0, 0, 10, 0);
        WrapPanel bar = new() { Margin = new Thickness(10, 8, 10, 6) };
        hint.Margin = new Thickness(0, 4, 0, 0);
        foreach (UIElement part in new UIElement[] { searchBox, asList, advanced, checkpoint, compare, branches, clean, hint }) bar.Children.Add(part);
        SetDock(bar, Dock.Top);
        Children.Add(bar);

        VirtualizingPanel.SetIsVirtualizing(list, true);
        VirtualizingPanel.SetVirtualizationMode(list, VirtualizationMode.Recycling);
        VirtualizingPanel.SetCacheLength(list, new VirtualizationCacheLength(1));
        VirtualizingPanel.SetCacheLengthUnit(list, VirtualizationCacheLengthUnit.Page);
        list.SelectionChanged += (_, _) =>
        {
            if (painting || list.SelectedItem is not GraphSlot slot) return;
            chosen = slot.Node.NodeId;
            PaintDetail();
        };
        list.PreviewKeyDown += ListKeys;
        list.MouseDoubleClick += (_, e) =>
        {
            if (e.ChangedButton != MouseButton.Left || (e.OriginalSource as FrameworkElement)?.DataContext is not GraphSlot slot) return;
            e.Handled = true;
            Go(slot);
        };
        HistoryMenus.Attach(list, () => model is not null && list.SelectedItem is GraphSlot slot ? HistoryMenus.Revision(model, slot.Node, host) : null);
        SetDock(lanes, Dock.Left);
        graphArea.Children.Add(lanes);
        graphArea.Children.Add(list);

        Grid body = new() { Margin = new Thickness(10, 0, 10, 8) };
        body.ColumnDefinitions.Add(new ColumnDefinition { MinWidth = 200 });
        body.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(6) });
        body.ColumnDefinitions.Add(detailColumn);
        GridSplitter splitter = new() { HorizontalAlignment = HorizontalAlignment.Stretch, Background = System.Windows.Media.Brushes.Transparent, KeyboardIncrement = 20 };
        AutomationProperties.SetName(splitter, "Width of the details");
        void Keep()
        {
            kept.DetailWidth = Math.Round(detailColumn.ActualWidth);
            changed?.Invoke();
        }

        splitter.DragCompleted += (_, _) => Keep();
        splitter.KeyUp += (_, e) =>
        {
            if (e.Key is Key.Left or Key.Right) Keep();
        };
        Grid.SetColumn(splitter, 1);
        DockPanel detail = Detail();
        Grid.SetColumn(detail, 2);
        body.Children.Add(graphArea);
        body.Children.Add(splitter);
        body.Children.Add(detail);
        Children.Add(body);
        Paint();
    }

    /// <summary>Gets the revisions that are drawn, in their order.</summary>
    public IReadOnlyList<GraphSlot> Shown => graph.Slots;

    /// <summary>Gets the chosen revision, or null.</summary>
    public string? Chosen => chosen;

    /// <summary>Gets the facts that the details show ("branch: garage (tip)").</summary>
    public IReadOnlyList<string> Facts => [.. facts.Children.OfType<FrameworkElement>().Select(AutomationProperties.GetName).Where(n => n.Length > 0)];

    /// <summary>Gets the files that the details list ("song.amplet changed").</summary>
    public IReadOnlyList<string> Files => [.. files.Items.OfType<ListBoxItem>().Select(AutomationProperties.GetName)];

    /// <summary>
    /// Shows a history: the first time the revision the project is at is chosen, afterwards the choice stays while the revision is there. A choice of where the
    /// project is goes along with the project.
    /// </summary>
    /// <param name="shown">The history, or null when there is none to show.</param>
    /// <param name="why">What is said when there is none.</param>
    public void Show(HistoryModel? shown, string? why = null)
    {
        bool along = chosen is not null && chosen == model?.HereId;
        model = shown;
        if (along || shown?.Node(chosen) is null) chosen = shown?.HereId;
        MoveOn();
        filesOf = null;   // the files are read again: a clean-up may have removed them
        index = null;
        if (hits is null) Paint();
        else Search();
        if (shown is null || shown.History.Nodes.Count == 0) hint.Text = why ?? "This project has no history yet. Save all or make a checkpoint to begin.";
    }

    /// <summary>Chooses the revision the project is at, as soon as that is another one than it was: a restore made a new checkpoint.</summary>
    /// <param name="from">The revision the project was at.</param>
    public void ShowWhereItIs(string? from)
    {
        leaving = from;
        if (MoveOn()) Paint();
    }

    private bool MoveOn()
    {
        if (leaving is null || model?.HereId is not { } here || here == leaving) return false;
        (chosen, leaving) = (here, null);
        return true;
    }

    /// <summary>Chooses a revision and brings it into view; the advanced view goes on when it is not among the recent ones.</summary>
    /// <param name="nodeId">The revision.</param>
    /// <returns>True when it is in the history.</returns>
    public bool Choose(string nodeId)
    {
        if (model?.Node(nodeId) is null) return false;
        chosen = nodeId;
        if (hits?.Contains(nodeId) == false)
        {
            // it was asked for by its own name: the search gives way, now and not when the box has waited for more typing
            (query, hits) = (string.Empty, null);
            searchTicket++;
            search.Clear();
        }

        if (advanced.IsChecked != true && model.VisibleNodes(advanced: false).All(n => n.NodeId != nodeId))
        {
            choosing = true;   // for this revision only: how the person left the view stays kept
            try { advanced.IsChecked = true; }
            finally { choosing = false; }
        }

        Paint();
        return true;
    }

    /// <summary>Marks the revision that is looked at read-only.</summary>
    /// <param name="nodeId">The revision, or null when nothing is.</param>
    public void LookAt(string? nodeId)
    {
        if (lookAt == nodeId) return;
        lookAt = nodeId;
        Paint();
    }

    private static ToggleButton Toggle(string text, string tip)
    {
        ToggleButton button = new() { Content = text, ToolTip = tip, Padding = new Thickness(7, 1, 7, 1), Margin = new Thickness(0, 0, 4, 0), VerticalAlignment = VerticalAlignment.Center };
        AutomationProperties.SetName(button, text);
        return button;
    }

    private DockPanel Detail()
    {
        DockPanel detail = new() { Margin = new Thickness(6, 0, 0, 0) };
        SetDock(facts, Dock.Top);
        SetDock(acts, Dock.Top);
        TextBlock scope = NeonParts.Label(RevisionDetail.Scope, "Muted", 11.5);
        scope.TextWrapping = TextWrapping.Wrap;
        SetDock(scope, Dock.Bottom);
        scope.Margin = new Thickness(0, 6, 0, 0);
        filesHead.Margin = new Thickness(0, 4, 0, 4);
        SetDock(filesHead, Dock.Top);
        files.MouseDoubleClick += (_, _) => OpenFile();
        files.KeyDown += (_, e) =>
        {
            if (e.Key != Key.Enter) return;
            e.Handled = true;
            OpenFile();
        };
        files.ToolTip = "Double-click or Enter: what this checkpoint changed in the file. Right-click: compare it with now, and restore it";
        HistoryMenus.Attach(files, FileMenu);
        foreach (UIElement part in new UIElement[] { facts, acts, filesHead, scope, files }) detail.Children.Add(part);
        return detail;
    }

    // the files of the revisions are in memory with the history; the changed ones of each are worked out once, off the UI thread
    private async void Search()
    {
        int mine = ++searchTicket;
        string wanted = query;
        if (model is not { } searched || wanted.Trim().Length == 0)
        {
            hits = null;
            Paint();
            return;
        }

        try
        {
            if (index is null)
            {
                Dictionary<string, IReadOnlyDictionary<string, string>> states = new(StringComparer.Ordinal);
                foreach (OutlineNode node in searched.History.Nodes) states[node.NodeId] = await host.FilesOf(node.NodeId);
                HistorySearch made = await Task.Run(() => new HistorySearch(searched, states));
                if (!ReferenceEquals(model, searched)) return;   // another history came: it searches again
                index = made;
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidOperationException or Ample.Core.Abstractions.AmpleException)
        {
            if (mine == searchTicket) hint.Text = "The history could not be searched: " + ex.Message;
            return;
        }

        if (mine != searchTicket) return;   // something else was typed meanwhile
        hits = index.Find(wanted);
        if (hits.Count > 0 && (chosen is null || !hits.Contains(chosen))) chosen = searched.History.Nodes.Last(n => hits.Contains(n.NodeId)).NodeId;
        Paint();
    }

    private void Paint()
    {
        bool row = asList.IsChecked == true || hits is not null, all = advanced.IsChecked == true, focused = list.IsKeyboardFocusWithin;
        graph = model is null ? new HistoryGraph([], []) : HistoryGraph.Of(model, all, newestFirst: row, hits);
        painting = true;
        try
        {
            list.ItemsSource = null;
            FrameworkElementFactory panel = new(typeof(VirtualizingStackPanel));
            panel.SetValue(VirtualizingStackPanel.OrientationProperty, row ? Orientation.Vertical : Orientation.Horizontal);
            list.ItemsPanel = new ItemsPanelTemplate(panel);
            ScrollViewer.SetCanContentScroll(list, true);
            VirtualizingPanel.SetScrollUnit(list, ScrollUnit.Pixel);
            ScrollViewer.SetHorizontalScrollBarVisibility(list, row ? ScrollBarVisibility.Disabled : ScrollBarVisibility.Auto);
            ScrollViewer.SetVerticalScrollBarVisibility(list, ScrollBarVisibility.Auto);
            Style container = HistoryLists.Style(rows: row);
            container.Setters.Add(new Setter(AutomationProperties.NameProperty, new Binding(nameof(GraphSlot.Name))));
            container.Setters.Add(new Setter(ToolTipProperty, new Binding(nameof(GraphSlot.Meta))));
            list.ItemContainerStyle = container;
            list.ItemTemplate = RevisionCell.Template(row, graph.Lanes.Count, new RevisionMarks(all, lookAt));
            list.ItemsSource = graph.Slots;
            list.SelectedItem = graph.Slots.FirstOrDefault(s => s.Node.NodeId == chosen);
        }
        finally
        {
            painting = false;
        }

        PaintLanes(row);
        hint.Text = hits is not null ? FormattableString.Invariant($"{hits.Count} of {model?.History.Nodes.Count ?? 0} checkpoints match")
            : row ? "Newest first. Click to choose, double-click or Enter to go, right-click or the menu key for more."
            : all ? "All checkpoints, dropped branches, ids. Click to choose, double-click or Enter to go, right-click for more."
            : "Recent checkpoints and what matters (tips, studio, here, tags); Advanced view shows everything.";
        PaintDetail();
        // after the layout: the containers do not exist yet
        Dispatcher.BeginInvoke(
            () =>
            {
                if (list.SelectedItem is null) return;
                Reveal(list.SelectedItem);
                if (focused) (list.ItemContainerGenerator.ContainerFromItem(list.SelectedItem) as ListBoxItem)?.Focus();
            },
            DispatcherPriority.Loaded);
    }

    // the names of the lanes stand still at the left while the graph scrolls sideways
    private void PaintLanes(bool row)
    {
        lanes.Visibility = row ? Visibility.Collapsed : Visibility.Visible;
        lanes.Items.Clear();
        if (row) return;
        StackPanel names = new() { Margin = new Thickness(0, RevisionCell.Top - (RevisionCell.LaneHeight / 2), 6, 0), MaxWidth = 160 };
        foreach (string lane in graph.Lanes)
        {
            TextBlock name = NeonParts.Label(lane.Length > 0 ? lane : "(no branch)", lane == "studio" ? "Warning" : "Muted", 12, bold: lane == model?.History.Current);
            name.ToolTip = lane.Length > 0 ? lane : "Checkpoints that no branch reaches any more";
            Border cell = new() { Height = RevisionCell.LaneHeight, Child = name, Background = System.Windows.Media.Brushes.Transparent };
            if (model?.Line(lane) is { } line) HistoryMenus.Attach(cell, () => HistoryMenus.Branch(model, line, host));
            names.Children.Add(cell);
        }

        lanes.Items.Add(names);
    }

    private void PaintDetail()
    {
        facts.Children.Clear();
        acts.Children.Clear();
        if (model?.Node(chosen) is not { } node)
        {
            files.Items.Clear();
            filesHead.Text = string.Empty;
            filesOf = null;
            filesTicket++;
            return;
        }

        string id = HistoryModel.ShortId(node.NodeId);
        TextBlock head = NeonParts.Label("Checkpoint " + id, "Text", 13.5, bold: true);
        head.Margin = new Thickness(0, 0, 0, 6);
        facts.Children.Add(head);
        foreach ((string name, string value) in RevisionDetail.Facts(model, node, advanced.IsChecked == true)) facts.Children.Add(Fact(name, value));
        HistoryGo go = model.GoTargets(node.NodeId);
        (string label, string tip, bool enabled) = RevisionDetail.Go(go);
        AddAct(label, tip, () => host.Act(a => a.GoToNodeAsync(node.NodeId)), enabled);
        if (host.Has(SourceControlFeatures.LookOnly)) AddAct("Look only", "Look at this checkpoint read-only; nothing is changed or switched", () => host.LookOnly(node.NodeId));
        AddAct("Changes", "What this checkpoint changed, file by file", () => host.ShowChanges(node, null));
        AddAct("Compare...", "Compare this checkpoint with the current branch", () => host.Compare(node.NodeId, model.History.Current));
        if (host.Has(SourceControlFeatures.RestoreRevision))
        {
            AddAct("Restore this checkpoint...", HistoryMenus.RestoreTip, () => host.Act(a => a.RestoreRevisionAsync(node.NodeId)), !node.Reclaimed);
        }

        AddAct("Create branch from here...", "A new branch that starts at this checkpoint. You stay where you are and open work is left alone.",
            () => host.Act(a => a.ForkFromAsync(node.NodeId, andGo: false)));
        if (host.Has(SourceControlFeatures.Tags)) AddAct("Tag...", "Give this checkpoint a name that stays", () => host.Act(a => a.TagAsync(node.NodeId)));
        if (node.Redux is long record && host.Has(SourceControlFeatures.ReduxLinks)) AddAct("Show " + node.ReduxRef, "Show the AMPLE Redux record of this checkpoint", () => host.ShowRedux(record));
        ReadFiles(node);
    }

    private static Grid Fact(string name, string value)
    {
        Grid row = new() { Margin = new Thickness(0, 1, 0, 1) };
        row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(92) });
        row.ColumnDefinitions.Add(new ColumnDefinition());
        TextBlock left = NeonParts.Label(name, "Muted", 12), right = NeonParts.Label(value, "Text", 12);
        left.VerticalAlignment = VerticalAlignment.Top;
        right.TextWrapping = TextWrapping.Wrap;
        Grid.SetColumn(right, 1);
        row.Children.Add(left);
        row.Children.Add(right);
        AutomationProperties.SetName(row, $"{name}: {value}");
        return row;
    }

    private void AddAct(string label, string tip, Action run, bool enabled = true)
    {
        Button button = NeonParts.Small(label.Replace("_", "__", StringComparison.Ordinal), label, tip);
        button.Margin = new Thickness(0, 0, 4, 4);
        button.IsEnabled = enabled;
        button.Click += (_, _) => run();
        acts.Children.Add(button);
    }

    private async void ReadFiles(OutlineNode node)
    {
        if (filesOf == node.NodeId) return;   // the same revision is chosen again
        filesOf = node.NodeId;
        int mine = ++filesTicket;
        files.Items.Clear();
        filesHead.Text = "Reading the files...";
        try
        {
            IReadOnlyDictionary<string, string> now = await host.FilesOf(node.NodeId);
            IReadOnlyDictionary<string, string>? before = model?.Node(node.ParentId) is { } parent ? await host.FilesOf(parent.NodeId) : null;
            if (mine != filesTicket) return;   // another revision was chosen meanwhile
            IReadOnlyList<(string Path, string Change)> found = RevisionDetail.Files(now, before);
            int changed = found.Count(f => f.Change.Length > 0);
            filesHead.Text = before is null ? "Files (the first checkpoint)" : $"Files ({changed} changed since the checkpoint before)";
            foreach ((string path, string change) in found.OrderBy(f => f.Change.Length == 0).ThenBy(f => f.Path, StringComparer.Ordinal)) files.Items.Add(FileRow(path, change));
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidOperationException or Ample.Core.Abstractions.AmpleException
            or Microsoft.Data.Sqlite.SqliteException)
        {
            if (mine != filesTicket) return;
            filesOf = null;
            filesHead.Text = "The files could not be read: " + ex.Message;
        }
    }

    private static ListBoxItem FileRow(string path, string change)
    {
        DockPanel row = new() { Margin = new Thickness(6, 2, 6, 2) };
        TextBlock what = NeonParts.Label(change, "TabActiveText", 11.5);
        SetDock(what, Dock.Right);
        row.Children.Add(what);
        row.Children.Add(NeonParts.Label(path, change.Length > 0 ? "Text" : "Muted", 12));
        ListBoxItem item = new() { Content = row, Tag = (path, change), HorizontalContentAlignment = HorizontalAlignment.Stretch };
        AutomationProperties.SetName(item, change.Length > 0 ? path + " " + change : path);
        return item;
    }

    private void OpenFile()
    {
        if (model?.Node(chosen) is { } node && files.SelectedItem is ListBoxItem { Tag: (string path, string) }) host.ShowChanges(node, path);
    }

    /// <summary>The menu of the chosen file.</summary>
    /// <returns>The menu, or null when no file is chosen.</returns>
    internal ContextMenu? FileMenu()
    {
        if (model?.Node(chosen) is not { } node || files.SelectedItem is not ListBoxItem { Tag: (string path, string change) }) return null;
        ContextMenu menu = HistoryMenus.New(path);
        HistoryMenus.Add(menu, "Changes in this checkpoint", () => host.ShowChanges(node, path));
        // a file that this revision removed is in the revision before it
        OutlineNode holder = change == "removed" && model.Node(node.ParentId) is { } parent ? parent : node;
        HistoryMenus.Add(menu, "Compare with now", () => host.ShowFiles([holder], path));
        return menu;
    }

    private void Go(GraphSlot slot)
    {
        if (model?.GoTargets(slot.Node.NodeId).Kind != HistoryGoKind.Current) host.Act(a => a.GoToNodeAsync(slot.Node.NodeId));
    }

    private void ListKeys(object sender, KeyEventArgs e)
    {
        if (Keyboard.Modifiers != ModifierKeys.None || list.SelectedItem is not GraphSlot slot) return;
        if (e.Key == Key.Enter)
        {
            e.Handled = true;
            Go(slot);
            return;
        }

        if (asList.IsChecked == true || hits is not null || e.Key is not (Key.Up or Key.Down)) return;
        // in the graph up and down go to the nearest revision in the lane above or below
        e.Handled = true;
        int at = graph.Slots.ToList().IndexOf(slot), side = e.Key == Key.Up ? -1 : 1;
        GraphSlot? next = graph.Slots.Select((s, i) => (Slot: s, Place: i)).Where(p => (p.Slot.Lane - slot.Lane) * side > 0)
            .OrderBy(p => Math.Abs(p.Slot.Lane - slot.Lane)).ThenBy(p => Math.Abs(p.Place - at)).Select(p => p.Slot).FirstOrDefault();
        if (next is null) return;
        list.SelectedItem = next;
        Reveal(next);
        (list.ItemContainerGenerator.ContainerFromItem(next) as ListBoxItem)?.Focus();
    }

    // a label in the graph runs over the two places after its dot, so those come into sight first
    private void Reveal(object slot)
    {
        if (asList.IsChecked != true && hits is null)
        {
            int at = graph.Slots.ToList().IndexOf((GraphSlot)slot);
            list.ScrollIntoView(graph.Slots[Math.Min(at + 2, graph.Slots.Count - 1)]);
            list.UpdateLayout();
        }

        list.ScrollIntoView(slot);
        list.UpdateLayout();
    }
}
