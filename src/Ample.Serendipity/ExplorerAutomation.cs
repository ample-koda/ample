using System.Windows;
using System.Windows.Automation.Peers;
using System.Windows.Automation.Provider;
using System.Windows.Controls;

namespace Ample.Serendipity;

/// <summary>The rows of the Solution Explorer: a list that UI Automation reads as a list with a selection of several items.</summary>
public sealed class ExplorerList : StackPanel
{
    /// <summary>Gets or sets the panel the rows belong to.</summary>
    internal SolutionExplorerPanel? Owner { get; set; }

    /// <inheritdoc/>
    protected override AutomationPeer OnCreateAutomationPeer() => new ExplorerListPeer(this);
}

/// <summary>
/// One row of the Solution Explorer: for UI Automation a list item named after the file or folder (its automation id is its path in the project) that can be
/// chosen (SelectionItem, also several with AddToSelection, as Ctrl+click) and opened (Invoke, as a double click), so a test or a screen reader needs no mouse.
/// </summary>
/// <param name="owner">The panel.</param>
/// <param name="fullPath">The full path.</param>
/// <param name="name">The name shown.</param>
/// <param name="id">The path in the project (forward slashes), or <c>project</c> for the root.</param>
/// <param name="isFolder">True for a folder.</param>
public sealed class ExplorerRow(SolutionExplorerPanel owner, string fullPath, string name, string id, bool isFolder) : Border
{
    /// <summary>Gets the panel.</summary>
    internal SolutionExplorerPanel Owner { get; } = owner;

    /// <summary>Gets the full path.</summary>
    public string FullPath { get; } = fullPath;

    /// <summary>Gets the name shown.</summary>
    public string RowName { get; } = name;

    /// <summary>Gets the path in the project.</summary>
    public string RowId { get; } = id;

    /// <summary>Gets whether the row is a folder.</summary>
    public bool IsFolder { get; } = isFolder;

    /// <summary>Gets the parts of the row that UI Automation does not list (the arrow, the icon and the name, which the row's own name already says).</summary>
    internal HashSet<UIElement> Quiet { get; } = [];

    /// <inheritdoc/>
    protected override AutomationPeer OnCreateAutomationPeer() => new ExplorerRowPeer(this);
}

/// <summary>The automation face of the list of rows: a list whose selection can hold several rows.</summary>
/// <param name="list">The list.</param>
internal sealed class ExplorerListPeer(ExplorerList list) : FrameworkElementAutomationPeer(list), ISelectionProvider
{
    /// <inheritdoc/>
    public bool CanSelectMultiple => true;

    /// <inheritdoc/>
    public bool IsSelectionRequired => false;

    /// <inheritdoc/>
    public IRawElementProviderSimple[] GetSelection() =>
        [.. list.Children.OfType<ExplorerRow>().Where(r => list.Owner?.IsChosen(r.FullPath) == true)
            .Select(r => CreatePeerForElement(r)).OfType<AutomationPeer>().Select(ProviderFromPeer)];

    /// <summary>The provider of the list (the container of the rows).</summary>
    internal IRawElementProviderSimple Provider() => ProviderFromPeer(this);

    /// <inheritdoc/>
    public override object? GetPattern(PatternInterface patternInterface) => patternInterface == PatternInterface.Selection ? this : base.GetPattern(patternInterface);

    /// <inheritdoc/>
    protected override string GetClassNameCore() => "ExplorerList";

    /// <inheritdoc/>
    protected override AutomationControlType GetAutomationControlTypeCore() => AutomationControlType.List;
}

/// <summary>The automation face of a row: a list item that can be chosen and opened.</summary>
/// <param name="row">The row.</param>
internal sealed class ExplorerRowPeer(ExplorerRow row) : FrameworkElementAutomationPeer(row), ISelectionItemProvider, IInvokeProvider
{
    /// <inheritdoc/>
    public bool IsSelected => row.Owner.IsChosen(row.FullPath);

    /// <inheritdoc/>
    public IRawElementProviderSimple SelectionContainer =>
        VisualTreeParentList() is { } list && CreatePeerForElement(list) is ExplorerListPeer peer ? peer.Provider() : ProviderFromPeer(this);

    /// <inheritdoc/>
    public void Select() => row.Owner.ChooseFromAutomation(row.FullPath, add: false);

    /// <inheritdoc/>
    public void AddToSelection() => row.Owner.ChooseFromAutomation(row.FullPath, add: true);

    /// <inheritdoc/>
    public void RemoveFromSelection() => row.Owner.UnchooseFromAutomation(row.FullPath);

    /// <inheritdoc/>
    public void Invoke() => row.Owner.ActivateFromAutomation(row.FullPath);

    /// <inheritdoc/>
    public override object? GetPattern(PatternInterface patternInterface) => patternInterface switch
    {
        PatternInterface.SelectionItem => this,
        PatternInterface.Invoke => this,
        _ => base.GetPattern(patternInterface),
    };

    /// <inheritdoc/>
    protected override string GetNameCore() => row.RowName;

    // only the parts that say more than the row's name (the length of a sound, the play button): a client that reads the window walks every
    // peer after a layout, and three texts per row made the Solution Explorer 1374 of the window's 1585 peers (a pass of up to 3.4 s, 2026-12-18)
    /// <inheritdoc/>
    protected override List<AutomationPeer>? GetChildrenCore() =>
        base.GetChildrenCore()?.Where(p => p is not UIElementAutomationPeer { Owner: var owner } || !row.Quiet.Contains(owner)).ToList();

    /// <inheritdoc/>
    protected override string GetAutomationIdCore() => "file:" + row.RowId;

    /// <inheritdoc/>
    protected override string GetClassNameCore() => "ExplorerRow";

    /// <inheritdoc/>
    protected override string GetItemTypeCore() => row.IsFolder ? "folder" : "file";

    /// <inheritdoc/>
    protected override string GetItemStatusCore() => IsSelected ? "chosen" : string.Empty;

    /// <inheritdoc/>
    protected override AutomationControlType GetAutomationControlTypeCore() => AutomationControlType.ListItem;

    private ExplorerList? VisualTreeParentList()
    {
        for (DependencyObject? at = row; at is not null; at = System.Windows.Media.VisualTreeHelper.GetParent(at))
        {
            if (at is ExplorerList list) return list;
        }

        return null;
    }
}
