using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Shapes;

namespace Ample.Serendipity;

/// <summary>
/// The Branches tab (the native twin of the web's branch manager, <c>web/app/branchmgr.js</c>): every branch as a box in a tree, with the message and the latest
/// revisions of its tip. A click chooses a box and marks its path to the root, a double click goes to its tip, the menu and the buttons do the rest. The keys are
/// those of a tree: up and down, left and right to fold, unfold and step out and in, Enter to go, the menu key for the menu.
/// </summary>
public sealed class BranchesView : DockPanel
{
    private readonly HistoryHost host;
    private readonly FindField search;
    private readonly CheckBox dropped = new() { Content = "Show dropped", VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 10, 0) };
    private readonly Button fork = NeonParts.Small(string.Empty, "New branch under the chosen branch", "A new branch that starts at the tip of the chosen branch; you stay where you are");
    private readonly Controls.PathTextBlock status = NeonParts.PathLabel(string.Empty, "Muted", 11.5);
    private readonly ListBox list = HistoryLists.Make("Branches", rows: false);
    private readonly BranchLines lines = new();
    private readonly ScrollViewer scroll = new() { HorizontalScrollBarVisibility = ScrollBarVisibility.Auto, VerticalScrollBarVisibility = ScrollBarVisibility.Auto };
    private readonly Grid stage = new() { HorizontalAlignment = HorizontalAlignment.Left, VerticalAlignment = VerticalAlignment.Top };
    private readonly HashSet<string> folded = new(StringComparer.Ordinal);
    private HistoryModel? model;
    private BranchTree tree = new([], 0, 0);
    private string? chosen;
    private string query = string.Empty;
    private bool painting;

    /// <summary>Initializes a new instance of the <see cref="BranchesView"/> class.</summary>
    /// <param name="host">What the view can start in the window.</param>
    public BranchesView(HistoryHost host)
    {
        this.host = host ?? throw new ArgumentNullException(nameof(host));
        SetResourceReference(BackgroundProperty, "Panel");
        AutomationProperties.SetName(this, "Branches");
        AutomationProperties.SetName(dropped, "Show dropped");
        Grid box = NeonParts.SearchBox("Search branches and checkpoints...", "Search branches", typed =>
        {
            query = typed;
            Paint(rebuild: false);
            if (tree.Boxes.FirstOrDefault(b => b.Match == true) is { } hit) Reveal(hit.Line.Name);
        }, out search);
        box.Width = 240;
        box.Margin = new Thickness(0, 0, 10, 0);
        dropped.SetResourceReference(Control.ForegroundProperty, "Text");
        HistoryLists.OnToggled(dropped, () => Paint(rebuild: true));
        Button foldAll = NeonParts.Small("Fold all", "Fold all branches", "Show only the first level");
        Button unfoldAll = NeonParts.Small("Unfold all", "Unfold all branches", "Show every branch");
        foldAll.Click += (_, _) =>
        {
            if (model is not null) folded.UnionWith(BranchTree.Foldable(model, dropped.IsChecked == true));
            Paint(rebuild: true);
        };
        unfoldAll.Click += (_, _) =>
        {
            folded.Clear();
            Paint(rebuild: true);
        };
        fork.Click += (_, _) =>
        {
            if (model?.HeadOf(chosen) is { } head) host.Act(a => a.ForkFromAsync(head, andGo: false));
        };
        WrapPanel bar = new() { Margin = new Thickness(10, 8, 10, 6) };
        foreach (UIElement part in new UIElement[] { box, dropped, foldAll, unfoldAll, fork, status }) bar.Children.Add(part);
        SetDock(bar, Dock.Top);
        Children.Add(bar);

        list.ItemsPanel = new ItemsPanelTemplate(new FrameworkElementFactory(typeof(Canvas)));
        ScrollViewer.SetHorizontalScrollBarVisibility(list, ScrollBarVisibility.Disabled);
        ScrollViewer.SetVerticalScrollBarVisibility(list, ScrollBarVisibility.Disabled);
        list.SelectionChanged += (_, _) =>
        {
            if (painting || list.SelectedItem is not ListBoxItem { Tag: string name } || name == chosen) return;
            chosen = name;
            Paint(rebuild: false);
        };
        list.PreviewKeyDown += ListKeys;
        list.PreviewMouseWheel += (_, e) =>
        {
            // the list inside takes the wheel without scrolling; the tab around it scrolls (sideways with Shift)
            if (Keyboard.Modifiers == ModifierKeys.Shift) scroll.ScrollToHorizontalOffset(scroll.HorizontalOffset - e.Delta);
            else scroll.ScrollToVerticalOffset(scroll.VerticalOffset - e.Delta);
            e.Handled = true;
        };
        stage.Children.Add(lines);
        stage.Children.Add(list);
        scroll.Content = stage;
        Children.Add(scroll);
        Paint(rebuild: true);
    }

    /// <summary>Gets the branches that are drawn, from top to bottom.</summary>
    public IReadOnlyList<string> Shown => [.. tree.Boxes.Select(b => b.Line.Name)];

    /// <summary>Gets the chosen branch, or null.</summary>
    public string? Chosen => chosen;

    /// <summary>Shows a history: the first time the current branch is chosen, afterwards the choice stays while the branch is there.</summary>
    /// <param name="shown">The history, or null when there is none to show.</param>
    /// <param name="why">What is said when there is none.</param>
    public void Show(HistoryModel? shown, string? why = null)
    {
        model = shown;
        if (shown is null || shown.Line(chosen) is null) chosen = shown?.Line(shown.History.Current)?.Name;
        Paint(rebuild: true);
        if (shown is null || shown.Lines.Count == 0) status.Text = why ?? "This project has no history yet. Save all or make a checkpoint to begin.";
    }

    /// <summary>Chooses a branch and brings its box into view (its parents are unfolded).</summary>
    /// <param name="name">The branch.</param>
    public void Choose(string name)
    {
        if (model?.Line(name) is not { } line) return;
        if (line.Archived) dropped.IsChecked = true;
        folded.ExceptWith(model.Chain(name).Where(n => n != name));
        chosen = name;
        Paint(rebuild: true);
        Reveal(name);
        ItemOf(name)?.Focus();
    }

    private void Paint(bool rebuild)
    {
        bool focused = list.IsKeyboardFocusWithin;
        tree = model is null ? new BranchTree([], 0, 0) : BranchTree.Of(model, chosen, folded, dropped.IsChecked == true, query);
        painting = true;
        try
        {
            if (rebuild)
            {
                list.Items.Clear();
                foreach (BranchBox box in tree.Boxes) list.Items.Add(ItemFor(box));
                stage.Width = tree.Width;
                stage.Height = tree.Height;
            }

            foreach (BranchBox box in tree.Boxes) Mark(ItemOf(box.Line.Name)!, box);
            list.SelectedItem = ItemOf(chosen);
        }
        finally
        {
            painting = false;
        }

        lines.Show(tree);
        fork.Content = "+ New branch under " + (chosen ?? "-").Replace("_", "__", StringComparison.Ordinal);
        fork.IsEnabled = chosen is not null;
        int found = tree.Boxes.Count(b => b.Match == true);
        status.Text = query.Length > 0 ? $"{found} of {tree.Boxes.Count} branches match" : "Click a box to choose it, double-click to go to its tip, right-click for more.";
        if (rebuild && focused) ItemOf(chosen)?.Focus();
    }

    private ListBoxItem? ItemOf(string? name) => name is null ? null : list.Items.OfType<ListBoxItem>().FirstOrDefault(i => (string)i.Tag == name);

    private void Reveal(string name)
    {
        if (tree.Box(name) is not { } box) return;
        UpdateLayout();
        ItemOf(name)?.BringIntoView(new Rect(-20, -20, BranchTree.BoxWidth + 40, BranchTree.BoxHeight + 40));
        if (box.X < scroll.HorizontalOffset) scroll.ScrollToHorizontalOffset(Math.Max(0, box.X - 20));
    }

    private ListBoxItem ItemFor(BranchBox box)
    {
        OutlineLine line = box.Line;
        string message = box.Tip?.Message ?? string.Empty;
        DockPanel title = new() { Height = 22 };
        if (box.HasChildren)
        {
            Button fold = NeonParts.Small(box.Folded ? "▸" : "▾", (box.Folded ? "Unfold " : "Fold ") + line.Name, box.Folded ? "Show the branches forked from it" : "Hide the branches forked from it");
            fold.Padding = new Thickness(4, 0, 4, 0);
            fold.Click += (_, _) => Fold(line.Name);
            SetDock(fold, Dock.Left);
            title.Children.Add(fold);
        }

        if (line.Archived)
        {
            Border chip = NeonParts.Chip("dropped", "Muted");
            SetDock(chip, Dock.Right);
            title.Children.Add(chip);
        }
        else if (box.MergedInto is { } into)
        {
            Border chip = NeonParts.Chip("merged into " + into, "StatusGood");
            chip.MaxWidth = 130;   // room for the name of the branch itself
            chip.ToolTip = $"{into} has everything of {line.Name}. A new checkpoint on {line.Name} takes this away";
            SetDock(chip, Dock.Right);
            title.Children.Add(chip);
        }

        bool here = line.Name == model!.History.Current;
        string shown = (line.Name == "studio" ? "★ " : string.Empty) + (here ? "● " : string.Empty) + line.Name;
        title.Children.Add(NeonParts.Label(shown, line.Name == "studio" ? "Warning" : "Text", 12.5, bold: true));

        StackPanel dots = new() { Orientation = Orientation.Horizontal, Height = 16 };
        foreach (OutlineNode node in box.Dots) dots.Children.Add(Dot(node));
        StackPanel acts = new() { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 4, 0, 0) };
        Button go = NeonParts.Small("Go", "Go to " + line.Name, line.Archived ? "Bring this branch back first" : here ? "You are on this branch" : "Go to the newest checkpoint of this branch");
        go.IsEnabled = !line.Archived && !here;
        ToolTipService.SetShowOnDisabled(go, true);
        go.Click += (_, _) => host.Act(a => a.GoToLineAsync(line.Name));
        Button look = NeonParts.Small("Look only", "Look only at " + line.Name, "Look at the tip of this branch without changing anything");
        look.Click += (_, _) => host.LookOnly(line.Head);
        acts.Children.Add(go);
        if (host.Has(SourceControlFeatures.LookOnly)) acts.Children.Add(look);
        bool drops = host.Has(SourceControlFeatures.DropAndBringBack);
        if (line.Archived && drops)
        {
            Button back = NeonParts.Small("Bring back", "Bring back " + line.Name, "Undo the drop of this branch");
            back.Click += (_, _) => host.Act(a => a.BringBackAsync(line.Name));
            acts.Children.Add(back);
        }
        else if (line.Name != "studio" && drops)
        {
            Button drop = NeonParts.Small("Drop", "Drop " + line.Name, "Put this branch away; its checkpoints stay and it can be brought back");
            drop.IsEnabled = !here;
            drop.Click += (_, _) => host.Act(a => a.DropLineAsync(line.Name));
            acts.Children.Add(drop);
        }

        TextBlock note = NeonParts.Label(message, "Muted", 11.5);
        note.Height = 18;
        StackPanel content = new();
        foreach (UIElement part in new UIElement[] { title, note, dots, acts }) content.Children.Add(part);
        Border face = new() { Width = BranchTree.BoxWidth, Height = BranchTree.BoxHeight, Padding = new Thickness(9, 6, 9, 6), CornerRadius = new CornerRadius(6), Child = content };
        ListBoxItem item = new() { Content = face, Tag = line.Name, ToolTip = message.Length > 0 ? message : null };
        AutomationProperties.SetName(item, $"Branch {line.Name}: {message}");
        KodaTargets.SetItem(item, () => KodaHistory.Branch(line.Name, model?.History.Current ?? string.Empty));
        string? merged = !line.Archived && box.MergedInto is { } target ? "merged into " + target : null;
        string?[] states = [here ? "current" : null, line.Archived ? "dropped" : merged, box.Folded ? "folded" : null];
        AutomationProperties.SetItemStatus(item, string.Join(", ", states.OfType<string>()));
        Canvas.SetLeft(item, box.X - 1);   // the container has an edge of one for the keyboard focus
        Canvas.SetTop(item, box.Y - 1);
        item.MouseDoubleClick += (_, e) =>
        {
            if (e.ChangedButton != MouseButton.Left || line.Archived || InButton(e.OriginalSource)) return;
            e.Handled = true;
            host.Act(a => a.GoToLineAsync(line.Name));
        };
        HistoryMenus.Attach(item, () => MenuOf(line.Name));
        return item;
    }

    private Ellipse Dot(OutlineNode node)
    {
        bool here = node.NodeId == model!.HereId;
        Ellipse dot = new() { Width = 10, Height = 10, Margin = new Thickness(0, 0, 5, 0), StrokeThickness = here ? 2 : 1, Cursor = Cursors.Hand };
        dot.SetResourceReference(Shape.FillProperty, model.LineOf(node.NodeId) == "studio" ? "Warning" : "Accent");
        dot.SetResourceReference(Shape.StrokeProperty, here ? "Text" : "Line");
        dot.ToolTip = $"{HistoryModel.ShortId(node.NodeId)} {node.Message}{(here ? " (you are here)" : string.Empty)}. Click: show it in History";
        KodaTargets.SetItem(dot, () => KodaHistory.Revision(node, model?.LineOf(node.NodeId)));
        dot.MouseLeftButtonUp += (_, e) =>
        {
            e.Handled = true;
            host.ShowRevision(node.NodeId);
        };
        return dot;
    }

    // what changes with the choice and the search: the edge, the background and how strong the box is
    private void Mark(ListBoxItem item, BranchBox box)
    {
        Border face = (Border)item.Content;
        bool focus = box.Line.Name == chosen, hit = box.Match == true;
        face.BorderThickness = new Thickness(focus || hit ? 2 : 1);
        face.SetResourceReference(Border.BorderBrushProperty, focus || box.OnPath ? "Accent" : hit ? "Warning" : "Line");
        face.SetResourceReference(Border.BackgroundProperty, focus ? "Selection" : "ChipBack");
        item.Opacity = box.Match == false ? 0.35 : box.Line.Archived ? 0.7 : 1;
    }

    private void Fold(string name)
    {
        if (!folded.Remove(name)) folded.Add(name);
        chosen = name;
        Paint(rebuild: true);
        ItemOf(name)?.Focus();
    }

    private ContextMenu? MenuOf(string name)
    {
        if (model?.Line(name) is not { } line) return null;
        (string, Action)? fold = tree.Box(name) is { HasChildren: true } box ? (box.Folded ? "Unfold children" : "Fold children", () => Fold(name)) : null;
        return HistoryMenus.Branch(model, line, host, fold, inTree: true);
    }

    private void ListKeys(object sender, KeyEventArgs e)
    {
        if (e.OriginalSource is not ListBoxItem || Keyboard.Modifiers != ModifierKeys.None || chosen is null || tree.Box(chosen) is not { } box) return;   // a button in a box keeps its keys
        switch (e.Key)
        {
            case Key.Up: Step(BranchStep.Up); break;
            case Key.Down: Step(BranchStep.Down); break;
            case Key.Left when box is { HasChildren: true, Folded: false }: Fold(chosen); break;
            case Key.Left: Step(BranchStep.Out); break;
            case Key.Right when box.Folded: Fold(chosen); break;
            case Key.Right: Step(BranchStep.In); break;
            case Key.Enter when !box.Line.Archived: host.Act(a => a.GoToLineAsync(box.Line.Name)); break;
            default: return;
        }

        e.Handled = true;
    }

    private void Step(BranchStep step)
    {
        if (tree.Next(chosen, step) is not { } next) return;
        chosen = next;
        Paint(rebuild: false);
        Reveal(next);
        ItemOf(next)?.Focus();
    }

    private static bool InButton(object source)
    {
        for (DependencyObject? at = source as DependencyObject; at is Visual; at = VisualTreeHelper.GetParent(at))
        {
            if (at is Button or Ellipse) return true;
        }

        return false;
    }
}
