using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;

namespace Ample.Serendipity;

/// <summary>What the history views (Branches, History, Compare, the Outline) can start in the window. A view draws and asks; the window acts.</summary>
public sealed class HistoryHost
{
    /// <summary>Gets what runs an act of the history (a checkpoint, a switch, a fork, a tag, a drop).</summary>
    public required Action<Func<IHistoryActions, Task>> Act { get; init; }

    /// <summary>Gets what opens a revision read-only.</summary>
    public required Action<string> LookOnly { get; init; }

    /// <summary>Gets what opens Compare with two states chosen (null: the usual ones).</summary>
    public required Action<string?, string?> Compare { get; init; }

    /// <summary>Gets what shows a revision in the history graph.</summary>
    public required Action<string> ShowRevision { get; init; }

    /// <summary>Gets what shows a branch in the Branches tab.</summary>
    public required Action<string> ShowBranch { get; init; }

    /// <summary>Gets what compares the first of some revisions with now, to restore a file; the others can be chosen there (the revisions, the file to choose or null).</summary>
    public required Action<IReadOnlyList<OutlineNode>, string?> ShowFiles { get; init; }

    /// <summary>Gets what shows what a revision changed: the revision before it next to it (the revision, the file to choose or null).</summary>
    public required Action<OutlineNode, string?> ShowChanges { get; init; }

    /// <summary>Gets what shows an AMPLE Redux record.</summary>
    public required Action<long> ShowRedux { get; init; }

    /// <summary>Gets what the source control system can do: an act it does not have is not shown.</summary>
    public required Func<SourceControlFeatures> Features { get; init; }

    /// <summary>Whether the source control system has something.</summary>
    /// <param name="feature">What is asked for.</param>
    /// <returns>True when it has it.</returns>
    public bool Has(SourceControlFeatures feature) => (Features() & feature) == feature;

    /// <summary>Gets what reads the files of a revision with the id of their content.</summary>
    public required Func<string, Task<IReadOnlyDictionary<string, string>>> FilesOf { get; init; }
}

/// <summary>The context menus of a revision, a branch and a tag, the same in every view (the web's <c>histMenu</c> and the menu of its branch manager).</summary>
internal static class HistoryMenus
{
    /// <summary>What restoring a whole checkpoint does.</summary>
    internal const string RestoreTip = "All files as in this checkpoint, as a new checkpoint on the open branch";

    /// <summary>The menu of a revision.</summary>
    /// <param name="model">The history.</param>
    /// <param name="node">The revision.</param>
    /// <param name="host">The window.</param>
    /// <returns>The menu.</returns>
    public static ContextMenu Revision(HistoryModel model, OutlineNode node, HistoryHost host)
    {
        ContextMenu menu = New($"{HistoryModel.ShortId(node.NodeId)} {node.Message}");
        HistoryGo go = model.GoTargets(node.NodeId);
        (string label, string tip, bool enabled) = RevisionDetail.Go(go);
        Add(menu, label, () => host.Act(a => a.GoToNodeAsync(node.NodeId)), enabled).ToolTip = tip;
        if (host.Has(SourceControlFeatures.LookOnly)) Add(menu, "Look only (read-only)", () => host.LookOnly(node.NodeId));
        Add(menu, "Changes in this checkpoint", () => host.ShowChanges(node, null));
        Add(menu, "Compare with here...", () => host.Compare(node.NodeId, model.History.Current));
        Add(menu, "Files and restore...", () => host.ShowFiles([node], null));
        if (host.Has(SourceControlFeatures.RestoreRevision))
        {
            Add(menu, "Restore this checkpoint...", () => host.Act(a => a.RestoreRevisionAsync(node.NodeId)), !node.Reclaimed).ToolTip = RestoreTip;
        }

        menu.Items.Add(new Separator());
        Add(menu, "Create branch from here...", () => host.Act(a => a.ForkFromAsync(node.NodeId, andGo: false)));
        if (host.Has(SourceControlFeatures.Tags)) Add(menu, "Tag...", () => host.Act(a => a.TagAsync(node.NodeId)));
        foreach (string tag in model.TagsAt(node.NodeId)) AddTag(menu, tag, host);
        if (node.Redux is long record && host.Has(SourceControlFeatures.ReduxLinks))
        {
            menu.Items.Add(new Separator());
            Add(menu, $"Show {node.ReduxRef} in AMPLE Redux", () => host.ShowRedux(record));
        }

        return menu;
    }

    /// <summary>The menu of a branch.</summary>
    /// <param name="model">The history.</param>
    /// <param name="line">The branch.</param>
    /// <param name="host">The window.</param>
    /// <param name="fold">Folds or unfolds its branches with the text of that item, or null where nothing folds.</param>
    /// <param name="inTree">Whether the menu belongs to the Branches tab itself (it then leaves out "Show in Branches").</param>
    /// <returns>The menu.</returns>
    public static ContextMenu Branch(HistoryModel model, OutlineLine line, HistoryHost host, (string Label, Action Run)? fold = null, bool inTree = false)
    {
        ContextMenu menu = New(line.Name);
        Add(menu, "Go to tip", () => host.Act(a => a.GoToLineAsync(line.Name)), !line.Archived && line.Name != model.History.Current);   // a dropped branch is brought back first
        if (host.Has(SourceControlFeatures.LookOnly)) Add(menu, "Look only (read-only)", () => host.LookOnly(line.Head));
        Add(menu, "Compare with current...", () => host.Compare("line:" + line.Name, "line:" + model.History.Current));
        menu.Items.Add(new Separator());
        Add(menu, "New branch from tip...", () => host.Act(a => a.ForkFromAsync(line.Head, andGo: false)));
        if (host.Has(SourceControlFeatures.Tags)) Add(menu, "Tag tip...", () => host.Act(a => a.TagAsync(line.Head)));
        if (host.Has(SourceControlFeatures.Merge) && !line.Archived && line.Name != model.History.Current)
        {
            Add(menu, $"Merge into {model.History.Current}...", () => host.Act(a => a.MergeAsync(line.Name)));
        }

        if (host.Has(SourceControlFeatures.Promote) && line is { Archived: false, Name: not "studio" })
        {
            Add(menu, "Make this the main branch...", () => host.Act(a => a.PromoteAsync(line.Name)));
        }

        if (host.Has(SourceControlFeatures.RenameBranch) && line is { Archived: false, Name: not ("studio" or "garage") })
        {
            Add(menu, "Rename...", () => host.Act(a => a.RenameLineAsync(line.Name)));
        }

        menu.Items.Add(new Separator());
        if (!inTree) Add(menu, "Show in Branches", () => host.ShowBranch(line.Name));
        Add(menu, "Show tip in History", () => host.ShowRevision(line.Head));
        Add(menu, "Files and restore...", () => host.ShowFiles(OutlineModel.LineRevisions(model.History, line.Name), null));
        if (fold is { } f) Add(menu, f.Label, f.Run);
        if (!host.Has(SourceControlFeatures.DropAndBringBack)) return menu;
        if (line.Archived)
        {
            menu.Items.Add(new Separator());
            Add(menu, "Bring back", () => host.Act(a => a.BringBackAsync(line.Name)));
        }
        else if (line.Name != "studio")
        {
            menu.Items.Add(new Separator());
            Add(menu, "Drop", () => host.Act(a => a.DropLineAsync(line.Name)), line.Name != model.History.Current);
        }

        return menu;
    }

    /// <summary>The menu of a tag.</summary>
    /// <param name="model">The history.</param>
    /// <param name="tag">The tag.</param>
    /// <param name="host">The window.</param>
    /// <returns>The menu.</returns>
    public static ContextMenu Tag(HistoryModel model, OutlineTag tag, HistoryHost host)
    {
        ContextMenu menu = New("tag " + tag.Name);
        Add(menu, "Show in History", () => host.ShowRevision(tag.NodeId));
        if (host.Has(SourceControlFeatures.LookOnly)) Add(menu, "Look only (read-only)", () => host.LookOnly(tag.NodeId));
        Add(menu, "Compare with current...", () => host.Compare("tag:" + tag.Name, "line:" + model.History.Current));
        Add(menu, "Files and restore...", () => host.ShowFiles(OutlineModel.TagRevisions(model.History, tag.NodeId), null));
        menu.Items.Add(new Separator());
        Add(menu, RevisionDetail.Go(model.GoTargets(tag.NodeId)).Label, () => host.Act(a => a.GoToNodeAsync(tag.NodeId)), model.GoTargets(tag.NodeId).Kind != HistoryGoKind.Current);
        AddTag(menu, tag.Name, host);
        return menu;
    }

    /// <summary>Gives an element a menu that is made when it is asked for (a right click, the menu key or Shift+F10).</summary>
    /// <param name="element">The element.</param>
    /// <param name="make">Makes the menu, or null for none.</param>
    public static void Attach(FrameworkElement element, Func<ContextMenu?> make)
    {
        element.ContextMenu = new ContextMenu();   // there has to be one for the opening event to come
        element.ContextMenuOpening += (_, e) =>
        {
            e.Handled = true;
            Open(element, make());
        };
    }

    /// <summary>Opens a menu at an element.</summary>
    /// <param name="at">The element.</param>
    /// <param name="menu">The menu, or null for none.</param>
    public static void Open(FrameworkElement at, ContextMenu? menu)
    {
        if (menu is null) return;
        menu.PlacementTarget = at;
        if (!at.IsMouseOver) menu.Placement = System.Windows.Controls.Primitives.PlacementMode.Bottom;   // asked for with the keyboard
        ThingMenu.Open(menu, "plain");
    }

    private static void AddTag(ContextMenu menu, string tag, HistoryHost host)
    {
        if (!host.Has(SourceControlFeatures.MoveTags)) return;
        Add(menu, $"Move tag {tag}...", () => host.Act(a => a.MoveTagAsync(tag)));
        Add(menu, $"Remove tag {tag}...", () => host.Act(a => a.RemoveTagAsync(tag)));
    }

    /// <summary>Makes a menu with its subject at the top.</summary>
    /// <param name="head">The subject.</param>
    /// <returns>The menu.</returns>
    public static ContextMenu New(string head)
    {
        ContextMenu menu = new();
        AutomationProperties.SetName(menu, head);
        menu.Items.Add(new MenuItem { Header = Plain(head), IsEnabled = false });
        menu.Items.Add(new Separator());
        return menu;
    }

    /// <summary>Adds an item.</summary>
    /// <param name="menu">The menu.</param>
    /// <param name="label">Its text.</param>
    /// <param name="run">What it does.</param>
    /// <param name="enabled">Whether it can be chosen.</param>
    /// <returns>The item.</returns>
    public static MenuItem Add(ContextMenu menu, string label, Action run, bool enabled = true)
    {
        MenuItem item = new() { Header = Plain(label), IsEnabled = enabled };
        AutomationProperties.SetName(item, label);
        item.Click += (_, _) => run();
        menu.Items.Add(item);
        return item;
    }

    // a branch or a message may hold an underscore, which a menu would take for an access key
    private static string Plain(string text) => text.Replace("_", "__", StringComparison.Ordinal);
}
