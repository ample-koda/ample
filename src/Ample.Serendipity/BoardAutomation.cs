using System.Windows;
using System.Windows.Automation.Peers;
using System.Windows.Automation.Provider;

namespace Ample.Serendipity;

/// <summary>
/// The UI Automation face of the block board (remark Z29): the board as before (a pane found by its name, its item status says what is chosen), and one list
/// item per block card that a screen reader can walk and a UI test can choose with the SelectionItem pattern, so no real key or click is needed to choose a block.
/// </summary>
/// <param name="board">The board.</param>
internal sealed class BoardPeer(BlockGraphView board) : FrameworkElementAutomationPeer(board), ISelectionProvider
{
    private readonly Dictionary<string, BlockCardPeer> cards = new(StringComparer.Ordinal);

    /// <inheritdoc/>
    public bool CanSelectMultiple => true;   // as Ctrl+click and Ctrl+A on the board

    /// <inheritdoc/>
    public bool IsSelectionRequired => false;

    /// <inheritdoc/>
    public IRawElementProviderSimple[] GetSelection() =>
        [.. Chosen().Select(Card).OfType<BlockCardPeer>().Select(ProviderFromPeer)];

    // the chosen blocks: the ones of a multiple choice, else the one block
    private IEnumerable<string> Chosen() =>
        board.SelectedBlocks.Count > 0 ? board.SelectedBlocks : board.SelectedBlock is { } one ? [one] : [];

    /// <summary>The provider of the board itself (the container of the cards).</summary>
    internal IRawElementProviderSimple Provider() => ProviderFromPeer(this);

    /// <inheritdoc/>
    public override object? GetPattern(PatternInterface patternInterface) => patternInterface == PatternInterface.Selection ? this : base.GetPattern(patternInterface);

    /// <inheritdoc/>
    protected override string GetClassNameCore() => "BlockGraphView";

    /// <inheritdoc/>
    protected override AutomationControlType GetAutomationControlTypeCore() => AutomationControlType.Pane;

    /// <inheritdoc/>
    protected override bool IsKeyboardFocusableCore() => true;

    /// <inheritdoc/>
    protected override List<AutomationPeer> GetChildrenCore()
    {
        List<AutomationPeer> children = [];
        HashSet<string> names = new(StringComparer.Ordinal);
        foreach (string name in board.BlockNames)
        {
            names.Add(name);
            children.Add(Card(name)!);
        }

        foreach (string gone in cards.Keys.Where(k => !names.Contains(k)).ToList()) cards.Remove(gone);
        return children;
    }

    // one peer per block name, kept while the block is on the board (UI Automation keeps references to it)
    private BlockCardPeer? Card(string name)
    {
        if (!board.BlockNames.Contains(name)) return null;
        if (!cards.TryGetValue(name, out BlockCardPeer? peer)) cards[name] = peer = new BlockCardPeer(board, this, name);
        return peer;
    }
}

/// <summary>A block card on the board for UI Automation: a list item named after the block that can be chosen (as Tab or a click would choose it).</summary>
/// <param name="board">The board.</param>
/// <param name="container">The peer of the board.</param>
/// <param name="name">The block.</param>
internal sealed class BlockCardPeer(BlockGraphView board, BoardPeer container, string name) : AutomationPeer, ISelectionItemProvider
{
    /// <summary>Gets the block.</summary>
    public string Block => name;

    /// <inheritdoc/>
    public bool IsSelected => board.SelectedBlock == name || board.SelectedBlocks.Contains(name);

    /// <inheritdoc/>
    public IRawElementProviderSimple SelectionContainer => container.Provider();

    /// <inheritdoc/>
    public void Select() => board.SelectBlock(name);

    /// <inheritdoc/>
    public void AddToSelection() => board.AddToSelection(name);

    /// <inheritdoc/>
    public void RemoveFromSelection()
    {
        if (IsSelected) board.RemoveFromSelection(name);
    }

    /// <inheritdoc/>
    public override object? GetPattern(PatternInterface patternInterface) => patternInterface == PatternInterface.SelectionItem ? this : null;

    /// <inheritdoc/>
    protected override string GetAcceleratorKeyCore() => string.Empty;

    /// <inheritdoc/>
    protected override string GetAccessKeyCore() => string.Empty;

    /// <inheritdoc/>
    protected override AutomationControlType GetAutomationControlTypeCore() => AutomationControlType.ListItem;

    /// <inheritdoc/>
    protected override string GetAutomationIdCore() => "block:" + name;

    /// <inheritdoc/>
    protected override Rect GetBoundingRectangleCore()
    {
        if (board.CardRectInView(name) is not { } card || PresentationSource.FromVisual(board) is null) return Rect.Empty;
        return new Rect(board.PointToScreen(card.TopLeft), board.PointToScreen(card.BottomRight));
    }

    /// <inheritdoc/>
    protected override List<AutomationPeer>? GetChildrenCore() => null;

    /// <inheritdoc/>
    protected override string GetClassNameCore() => "BlockCard";

    /// <inheritdoc/>
    protected override Point GetClickablePointCore()
    {
        Rect box = GetBoundingRectangleCore();
        return box.IsEmpty ? new Point(double.NaN, double.NaN) : new Point(box.X + (box.Width / 2), box.Y + (box.Height / 2));
    }

    /// <inheritdoc/>
    protected override string GetHelpTextCore() => board.ProblemsOf(name)?.Text ?? string.Empty;   // the badge's hint: the counts and the messages

    /// <inheritdoc/>
    protected override string GetItemStatusCore()   // "chosen", the counts of the badge ("2 errors"), and the card's meter while the block runs live (F5.1)
    {
        string chosen = IsSelected ? "chosen" : string.Empty;
        string problems = board.ProblemsOf(name)?.Summary ?? string.Empty;
        string meter = board.CardMeterStatus?.Invoke(name) ?? string.Empty;
        return string.Join("; ", new[] { chosen, problems, meter }.Where(s => s.Length > 0));
    }

    /// <inheritdoc/>
    protected override string GetItemTypeCore() => "block";

    /// <inheritdoc/>
    protected override AutomationPeer? GetLabeledByCore() => null;

    /// <inheritdoc/>
    protected override string GetLocalizedControlTypeCore() => "block";

    /// <inheritdoc/>
    protected override string GetNameCore() => name;

    /// <inheritdoc/>
    protected override AutomationOrientation GetOrientationCore() => AutomationOrientation.None;

    /// <inheritdoc/>
    protected override bool HasKeyboardFocusCore() => false;

    /// <inheritdoc/>
    protected override bool IsContentElementCore() => true;

    /// <inheritdoc/>
    protected override bool IsControlElementCore() => true;

    /// <inheritdoc/>
    protected override bool IsEnabledCore() => true;

    /// <inheritdoc/>
    protected override bool IsKeyboardFocusableCore() => false;

    /// <inheritdoc/>
    protected override bool IsOffscreenCore() => board.CardRectInView(name) is null;

    /// <inheritdoc/>
    protected override bool IsPasswordCore() => false;

    /// <inheritdoc/>
    protected override bool IsRequiredForFormCore() => false;

    /// <inheritdoc/>
    protected override void SetFocusCore() => board.Focus();
}
