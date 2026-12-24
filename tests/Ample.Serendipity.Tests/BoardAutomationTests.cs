using System.Windows.Automation;
using System.Windows.Automation.Peers;
using System.Windows.Automation.Provider;
using Ample.Docs;
using Ample.Language;

namespace Ample.Serendipity.Tests;

/// <summary>The board lists its block cards for UI Automation, and a card can be chosen through the SelectionItem pattern (Z29: UI tests without real keys).</summary>
public sealed class BoardAutomationTests
{
    private static readonly SpecData Spec = LoadSpec();

    private static SpecData LoadSpec()
    {
        return SpecRoot.At(global::Ample.Testing.RepoRoot.Folder).LoadSpecData();
    }

    private static BlockGraph Graph(string blocks) =>
        BlockGraph.From(Parser.Parse("composition \"t\" { ample 1 tempo 100 master-seed 1 }\n\n" + blocks, Spec, new ParseOptions { RequireProjectLine = false }), Spec);

    private static void OnSta(Action body)
    {
        Exception? failure = null;
        WpfThread.Run(() =>
        {
            try { body(); }
            catch (Exception exception) { failure = exception; }
        });
        if (failure is not null) throw new InvalidOperationException("The check on the STA thread failed.", failure);
    }

    [Fact]
    public void The_board_lists_one_list_item_per_block_and_follows_a_new_graph() => OnSta(() =>
    {
        BlockGraphView board = new();
        board.Show(Graph("reverb a {\n  mix 25\n}\n\nreverb b {\n  mix 30\n}\n"));
        AutomationPeer peer = UIElementAutomationPeer.CreatePeerForElement(board);
        List<AutomationPeer> cards = peer.GetChildren() ?? [];
        Assert.Equal(["a", "b"], cards.Select(c => c.GetName()).Order(StringComparer.Ordinal));
        Assert.All(cards, c => Assert.Equal(AutomationControlType.ListItem, c.GetAutomationControlType()));
        board.Show(Graph("reverb a {\n  mix 25\n}\n"));
        Assert.Equal(["a"], (peer.GetChildren() ?? []).Select(c => c.GetName()));
    });

    [Fact]
    public void A_card_with_errors_says_the_count_in_its_status_and_the_messages_in_its_help() => OnSta(() =>
    {
        AmpleDocument doc = Parser.Parse(
            "composition \"t\" { ample 1 tempo 100 master-seed 1 }\n\nreverb a {\n  mix 25\n}\n\nreverb b {\n  mix 30\n}\n", Spec, new ParseOptions { RequireProjectLine = false });
        int bodyOfB = doc.Blocks.Single(x => x.Name == "b").Line + 2;
        Diagnostic[] said =
        [
            new("AMP1126", Severity.Error, bodyOfB, 1, 2, "too many osc sections", string.Empty, null, null),
            new("AMP5501", Severity.Error, bodyOfB, 1, 2, "file not found", string.Empty, null, null),
        ];
        BlockGraphView board = new();
        board.Show(BlockGraph.From(doc, Spec).WithBadges(doc.Blocks, said));
        AutomationPeer peer = UIElementAutomationPeer.CreatePeerForElement(board);
        AutomationPeer b = (peer.GetChildren() ?? []).Single(c => c.GetName() == "b");
        AutomationPeer a = (peer.GetChildren() ?? []).Single(c => c.GetName() == "a");
        Assert.Equal("2 errors", b.GetItemStatus());
        Assert.Equal("2 errors\nAMP1126: too many osc sections\nAMP5501: file not found", b.GetHelpText());
        Assert.DoesNotContain("error", a.GetItemStatus(), StringComparison.Ordinal);
        ((ISelectionItemProvider)b.GetPattern(PatternInterface.SelectionItem)!).Select();
        Assert.Equal("chosen; 2 errors", b.GetItemStatus());
    });

    [Fact]
    public void A_closed_group_card_says_the_summed_counts_in_its_status_and_the_hint_in_its_help() => OnSta(() =>
    {
        string song = "composition \"t\" { ample 1 tempo 100 master-seed 1 }\n\nreverb s {\n  mix 25\n}\n\nreverb hook {\n  mix 30\n}\n\n"
            + "master m {\n  from s.audio -> audio\n  from hook.audio -> audio\n}\n";
        AmpleDocument doc = Parser.Parse(song, Spec, new ParseOptions { RequireProjectLine = false });
        int Body(string block) => doc.Blocks.Single(x => x.Name == block).Line + 2;
        Diagnostic[] said =
        [
            new("AMP1126", Severity.Error, Body("s"), 1, 2, "too many osc sections", string.Empty, null, null),
            new("AMP5501", Severity.Error, Body("hook"), 1, 2, "file not found", string.Empty, null, null),
        ];
        BlockGraph graph = BlockGraph.From(doc, Spec).WithBadges(doc.Blocks, said);
        BlockGraphView board = new();
        board.Show(BlockGroups.Shown(graph, [new BoardGroup("g1", "Lead", ["s", "hook"])], null));
        AutomationPeer peer = UIElementAutomationPeer.CreatePeerForElement(board);
        AutomationPeer group = (peer.GetChildren() ?? []).Single(c => c.GetName() == "g1");
        Assert.Equal("2 errors", group.GetItemStatus());
        Assert.Equal("2 errors\ns: 1 error\nhook: 1 error\nAMP1126: too many osc sections\nAMP5501: file not found", group.GetHelpText());
        Assert.Equal(string.Empty, (peer.GetChildren() ?? []).Single(c => c.GetName() == "m").GetItemStatus());
    });

    [Fact]
    public void Choosing_a_card_chooses_the_block_and_says_it_in_the_item_status() => OnSta(() =>
    {
        BlockGraphView board = new();
        board.Show(Graph("reverb a {\n  mix 25\n}\n\nreverb b {\n  mix 30\n}\n"));
        AutomationPeer peer = UIElementAutomationPeer.CreatePeerForElement(board);
        AutomationPeer b = (peer.GetChildren() ?? []).Single(c => c.GetName() == "b");
        ISelectionItemProvider item = (ISelectionItemProvider)b.GetPattern(PatternInterface.SelectionItem)!;
        Assert.False(item.IsSelected);
        item.Select();
        Assert.Equal("b", board.SelectedBlock);
        Assert.True(item.IsSelected);
        Assert.Equal("block b", AutomationProperties.GetItemStatus(board));
        ISelectionProvider list = (ISelectionProvider)peer.GetPattern(PatternInterface.Selection)!;
        Assert.Single(list.GetSelection());
        item.RemoveFromSelection();
        Assert.Null(board.SelectedBlock);
        Assert.Empty(list.GetSelection());
    });

    // a screen reader or a UI test chooses several blocks without Ctrl+A (the group test of the VM run, B4)
    [Fact]
    public void Cards_added_to_the_selection_are_all_chosen_and_one_can_be_taken_out() => OnSta(() =>
    {
        BlockGraphView board = new();
        board.Show(Graph("reverb a {\n  mix 25\n}\n\nreverb b {\n  mix 30\n}\n\nreverb c {\n  mix 35\n}\n"));
        AutomationPeer peer = UIElementAutomationPeer.CreatePeerForElement(board);
        ISelectionItemProvider Item(string name) =>
            (ISelectionItemProvider)(peer.GetChildren() ?? []).Single(c => c.GetName() == name).GetPattern(PatternInterface.SelectionItem)!;
        ISelectionProvider list = (ISelectionProvider)peer.GetPattern(PatternInterface.Selection)!;
        Assert.True(list.CanSelectMultiple);
        Item("a").AddToSelection();
        Item("b").AddToSelection();
        Assert.Equal(["a", "b"], board.SelectedBlocks);
        Assert.Equal("a", board.SelectedBlock);
        Assert.Equal(2, list.GetSelection().Length);
        Assert.True(Item("b").IsSelected);
        Assert.False(Item("c").IsSelected);
        Item("a").RemoveFromSelection();
        Assert.Equal(["b"], board.SelectedBlocks);
        Assert.Equal("b", board.SelectedBlock);
        Item("c").Select();   // a plain choice keeps one block, as a click does
        Assert.Equal(["c"], board.SelectedBlocks);
    });
}
