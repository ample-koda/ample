using Ample.Serendipity;

namespace Ample.Storage.Tests;

/// <summary>The drawing of the Branches tab and of the history graph, worked out without a window (HistoryLayout.cs).</summary>
public sealed class HistoryLayoutTests
{
    // studio: a, b, e; garage from b: c, d; idea from c: f; demo (dropped) from a: g; kept from g: h (its parent branch was dropped); x is reached by nobody
    private static readonly OutlineHistory Tree = new(
        "garage",
        [
            new("studio", "e", false), new("garage", "d", false), new("idea", "f", false), new("demo", "g", true), new("kept", "h", false),
        ],
        [new("v1", "b", "")],
        [
            Node("a", null, "start"), Node("b", "a", "verse"), Node("c", "b", "try"), Node("g", "a", "old try"), Node("d", "c", "bass"),
            Node("e", "b", "mix"), Node("f", "c", "an idea with a very long message"), Node("h", "g", "kept one"), Node("x", "c", "left behind"),
        ]);

    private static readonly HistoryModel Model = new(Tree);
    private static readonly HashSet<string> None = [];

    [Fact]
    public void The_tree_has_a_row_per_branch_and_a_column_per_level()
    {
        BranchTree tree = BranchTree.Of(Model, "idea", None, withDropped: true, null);
        Assert.Equal(
            ["studio 20 20 -", "garage 280 150 studio", "idea 540 280 garage", "demo 280 410 studio", "kept 540 540 demo"],
            tree.Boxes.Select(b => FormattableString.Invariant($"{b.Line.Name} {b.X} {b.Y} {b.Parent ?? "-"}")));
        Assert.Equal(["studio", "garage", "idea"], tree.Boxes.Where(b => b.OnPath).Select(b => b.Line.Name));
        Assert.Equal(["c", "d"], tree.Box("garage")!.Dots.Select(n => n.NodeId));
        Assert.Equal("bass", tree.Box("garage")!.Tip!.Message);
        Assert.True(tree.Width >= 540 + BranchTree.BoxWidth && tree.Height >= 540 + BranchTree.BoxHeight, "every box fits in the drawing");
    }

    [Fact]
    public void A_branch_of_a_dropped_branch_hangs_under_the_nearest_one_that_is_shown()
    {
        BranchTree tree = BranchTree.Of(Model, "studio", None, withDropped: false, null);
        Assert.Null(tree.Box("demo"));
        Assert.Equal("studio", tree.Box("kept")!.Parent);
    }

    [Fact]
    public void Two_dropped_branches_in_a_row_are_both_passed_over()
    {
        HistoryModel model = new(new OutlineHistory(
            "studio",
            [new("studio", "a", false), new("one", "b", true), new("two", "c", true), new("young", "d", false)],
            [],
            [Node("a", null, "start"), Node("b", "a", "one"), Node("c", "b", "two"), Node("d", "c", "last")]));
        Assert.Equal("studio", BranchTree.Of(model, null, None, withDropped: false, null).Box("young")!.Parent);
        Assert.Equal("two", BranchTree.Of(model, null, None, withDropped: true, null).Box("young")!.Parent);
    }

    [Fact]
    public void A_folded_branch_hides_everything_below_it()
    {
        BranchTree tree = BranchTree.Of(Model, "studio", new HashSet<string> { "garage", "idea" }, withDropped: true, null);
        Assert.Equal(["studio", "garage", "demo", "kept"], tree.Boxes.Select(b => b.Line.Name));
        Assert.True(tree.Box("garage")!.Folded);
        Assert.Equal(["studio", "garage", "demo"], BranchTree.Foldable(Model, withDropped: true));
        Assert.False(BranchTree.Of(Model, null, new HashSet<string> { "idea" }, withDropped: true, null).Box("idea")!.Folded, "a branch without branches has nothing to fold");
    }

    [Theory]
    [InlineData("GAR", "garage")]
    [InlineData("very long", "idea")]
    [InlineData("nothing of the kind", "")]
    public void The_search_finds_names_and_the_message_of_the_tip(string query, string found)
    {
        BranchTree tree = BranchTree.Of(Model, null, None, withDropped: false, query);
        Assert.Equal(found, string.Join(",", tree.Boxes.Where(b => b.Match == true).Select(b => b.Line.Name)));
        Assert.All(tree.Boxes, b => Assert.NotNull(b.Match));
        Assert.All(BranchTree.Of(Model, null, None, withDropped: false, " ").Boxes, b => Assert.Null(b.Match));
    }

    [Fact]
    public void The_arrow_keys_walk_through_the_tree()
    {
        BranchTree tree = BranchTree.Of(Model, null, None, withDropped: false, null);
        Assert.Equal("garage", tree.Next("studio", BranchStep.Down));
        Assert.Equal("studio", tree.Next("garage", BranchStep.Up));
        Assert.Equal("garage", tree.Next("idea", BranchStep.Out));
        Assert.Equal("idea", tree.Next("garage", BranchStep.In));
        Assert.Null(tree.Next("studio", BranchStep.Up));
        Assert.Null(tree.Next("kept", BranchStep.In));
        Assert.Equal("studio", tree.Next("folded away", BranchStep.Down));
    }

    [Fact]
    public void Every_revision_has_a_place_and_its_line_runs_to_its_parent()
    {
        foreach (bool newestFirst in new[] { false, true })
        {
            HistoryGraph graph = HistoryGraph.Of(Model, advanced: true, newestFirst);
            Assert.Equal(["studio", "garage", "demo", "idea", "kept", string.Empty], graph.Lanes);
            Assert.Equal(Tree.Nodes.Count, graph.Slots.Count);
            List<GraphSlot> slots = [.. graph.Slots];
            foreach (GraphSlot slot in slots.Where(s => s.Node.ParentId is not null))
            {
                int child = slots.IndexOf(slot), parent = slots.FindIndex(s => s.Node.NodeId == slot.Node.ParentId);
                Assert.Equal(newestFirst, child < parent);
                int lane = newestFirst ? slot.Lane : slots[parent].Lane;
                for (int at = Math.Min(child, parent); at < Math.Max(child, parent); at++)   // follow the line place by place
                {
                    RevisionLink link = Assert.Single(slots[at].Links, l => l.From == lane && l.Branch == (slot.Branch ?? string.Empty) && !l.Dashed);
                    lane = link.To;
                }

                Assert.Equal(newestFirst ? slots[parent].Lane : slot.Lane, lane);
            }
        }
    }

    [Fact]
    public void A_line_over_revisions_that_are_left_out_is_dashed()
    {
        List<OutlineNode> nodes = [Node("n0", null, "first")];
        for (int i = 1; i < 30; i++) nodes.Add(Node($"n{i}", $"n{i - 1}", $"step {i}"));
        HistoryModel model = new(new OutlineHistory("studio", [new("studio", "n29", false)], [], nodes));
        HistoryGraph graph = HistoryGraph.Of(model, advanced: false, newestFirst: false);
        Assert.Equal("n0", graph.Slots[0].Node.NodeId);
        Assert.True(Assert.Single(graph.Slots[0].Links).Dashed);
        Assert.All(graph.Slots.Skip(1).SkipLast(1), s => Assert.False(Assert.Single(s.Links).Dashed));
        Assert.Empty(graph.Slots[^1].Links);
        Assert.Same(graph.Slots[^1], Assert.Single(graph.Slots, s => s.Last));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void A_merge_has_a_line_of_its_own_from_the_other_branch(bool newestFirst)
    {
        // c of idea is brought into garage at f, after two more revisions of garage
        HistoryModel model = new(new OutlineHistory(
            "garage",
            [new("studio", "a", false), new("garage", "f", false), new("idea", "c", false)],
            [],
            [
                Node("a", null, "start"), Node("b", "a", "drums"), Node("c", "a", "bass"), Node("d", "b", "mine"), Node("e", "d", "more"),
                Node("f", "e", "Merged idea into garage") with { OtherId = "c" },
            ]));
        HistoryGraph graph = HistoryGraph.Of(model, advanced: true, newestFirst);
        List<GraphSlot> slots = [.. graph.Slots];
        GraphSlot merge = Assert.Single(slots, s => s.Merged is not null);
        Assert.Equal(("f", "c", "e"), (merge.Node.NodeId, merge.Merged, merge.Parent));
        int at = slots.IndexOf(merge), other = slots.FindIndex(s => s.Node.NodeId == "c");
        int lane = slots[Math.Min(at, other)].Lane;
        for (int i = 0; i < slots.Count; i++)
        {
            if (i < Math.Min(at, other) || i >= Math.Max(at, other))
            {
                Assert.DoesNotContain(slots[i].Links, l => l.Merge);
                continue;
            }

            RevisionLink link = Assert.Single(slots[i].Links, l => l.Merge);   // without a gap, in the colour of idea
            Assert.Equal((lane, "idea", false), (link.From, link.Branch, link.Dashed));
            lane = link.To;
        }

        Assert.Equal(slots[Math.Max(at, other)].Lane, lane);
    }

    [Fact]
    public void A_place_says_what_its_revision_is()
    {
        HistoryGraph graph = HistoryGraph.Of(Model, advanced: true, newestFirst: false);
        GraphSlot Slot(string id) => graph.Slots.Single(s => s.Node.NodeId == id);
        Assert.Equal(["d"], graph.Slots.Where(s => s.Here).Select(s => s.Node.NodeId));
        Assert.Equal(["e"], graph.Slots.Where(s => s.Studio).Select(s => s.Node.NodeId));
        Assert.Equal(["g"], graph.Slots.Where(s => s.Dropped).Select(s => s.Node.NodeId));
        Assert.Equal(["verse", "tag v1"], Slot("b").Labels);
        Assert.Equal(["an idea with a very …"], Slot("f").Labels);
        Assert.Equal("Checkpoint x: left behind (no branch)", Slot("x").Name);
        string time = HistoryModel.TimeText(Slot("d").Node.At);   // the time of this computer
        Assert.Equal("d  garage · here  ·  " + time, Slot("d").Meta);
        Assert.Equal("e  studio · ★ studio · AR-7  ·  " + time, HistoryGraph.Of(
            new HistoryModel(Tree with { Nodes = [.. Tree.Nodes.Select(n => n.NodeId == "e" ? n with { Redux = 7 } : n)] }), advanced: true, newestFirst: true)
            .Slots.Single(s => s.Node.NodeId == "e").Meta);
    }

    [Fact]
    public void The_recent_view_leaves_dropped_branches_out()
    {
        HistoryGraph graph = HistoryGraph.Of(Model, advanced: false, newestFirst: false);
        Assert.DoesNotContain("demo", graph.Lanes);
        Assert.DoesNotContain(graph.Slots, s => s.Dropped);
    }

    [Fact]
    public void The_details_name_the_branch_the_state_and_the_ids_only_when_advanced()
    {
        Dictionary<string, string> facts = RevisionDetail.Facts(Model, Model.Node("d")!, advanced: false).ToDictionary(f => f.Name, f => f.Value);
        Assert.Equal("garage (tip)", facts["branch"]);
        Assert.Equal("here", facts["is"]);
        Assert.Equal("1 source file", facts["files"]);
        Assert.Equal("-", facts["AMPLE Redux"]);
        Assert.DoesNotContain("id", facts.Keys);
        facts = RevisionDetail.Facts(Model, Model.Node("g")!, advanced: true).ToDictionary(f => f.Name, f => f.Value);
        Assert.Equal("demo (tip) (dropped)", facts["branch"]);
        Assert.Equal("a", facts["parent"]);
        Assert.Equal("v1", RevisionDetail.Facts(Model, Model.Node("b")!, advanced: false).Single(f => f.Name == "tags").Value);
    }

    [Fact]
    public void The_go_button_says_where_it_goes()
    {
        Assert.Equal(("You are on this branch", false), Short("d"));
        Assert.Equal(("Switch to studio", true), Short("e"));
        Assert.Equal(("Create a branch here and switch...", true), Short("b"));
        (string Label, bool Enabled) Short(string id)
        {
            (string label, _, bool enabled) = RevisionDetail.Go(Model.GoTargets(id));
            return (label, enabled);
        }
    }

    [Fact]
    public void The_files_say_what_happened_since_the_revision_before()
    {
        Dictionary<string, string> before = new() { ["a.amplet"] = "1", ["gone.txt"] = "2", ["same.txt"] = "3" };
        Dictionary<string, string> now = new() { ["a.amplet"] = "9", ["new.txt"] = "4", ["same.txt"] = "3" };
        Assert.Equal([("a.amplet", "changed"), ("gone.txt", "removed"), ("new.txt", "added"), ("same.txt", "")], RevisionDetail.Files(now, before));
        Assert.All(RevisionDetail.Files(now, null), f => Assert.Equal("added", f.Change));
    }

    [Fact]
    public void A_Redux_step_belongs_to_the_first_revision_that_was_made_after_it()
    {
        HistoryModel model = new(new OutlineHistory("studio", [new("studio", "c", false)], [], [
            Node("a", null, "start") with { Redux = 5 }, Node("b", "a", "next") with { Redux = 9 }, Node("c", "b", "no record"),
        ]));
        Assert.Equal(("a", true), model.RevisionOf(5));
        Assert.Equal(("a", false), model.RevisionOf(1));
        Assert.Equal(("b", false), model.RevisionOf(6));
        Assert.Null(model.RevisionOf(10));   // not in a revision yet
    }

    [Fact]
    public void A_revision_whose_content_was_removed_says_so()
    {
        OutlineNode gone = Node("g", "a", "old try") with { Reclaimed = true };
        Assert.Equal("1 source file (their content was removed by a clean-up)", RevisionDetail.Facts(Model, gone, advanced: false).Single(f => f.Name == "files").Value);
    }

    [Fact]
    public void A_second_read_that_says_the_same_is_recognised()
    {
        OutlineHistory again = new(Tree.Current, [.. Tree.Lines], [.. Tree.Tags], [.. Tree.Nodes.Select(n => n with { })]);
        Assert.True(Tree.SameAs(again));
        Assert.False(Tree.SameAs(null));
        Assert.False(Tree.SameAs(again with { Current = "studio" }));
        Assert.False(Tree.SameAs(again with { Tags = [] }));
        Assert.False(Tree.SameAs(again with { Lines = [.. Tree.Lines.Select(l => l with { Archived = true })] }));
        Assert.False(Tree.SameAs(again with { Nodes = [.. Tree.Nodes.Select(n => n with { Reclaimed = true })] }));   // a clean-up changes no id
    }

    [Fact]
    public void A_binary_file_is_one_on_either_side()
    {
        Dictionary<string, string> data = new() { ["cover.png"] = "a\0b" }, none = [];
        Assert.True(Assert.Single(CompareModel.Files([new("cover.png", "removed")], data, none)).Binary);
        Assert.True(Assert.Single(CompareModel.Files([new("cover.png", "added")], none, data)).Binary);
    }

    [Fact]
    public void A_file_of_which_only_the_line_ends_differ_is_recognised()
    {
        Assert.True(Compared("one\r\ntwo\r\n", "one\ntwo\n").OnlyLineEnds);
        Assert.True(Compared("one\ntwo", "one\ntwo\n").OnlyLineEnds);
        Assert.Equal("line ends changed", Compared("one\ntwo", "one\ntwo\n").What);
        Assert.False(Compared("one\ntwo", "one\nthree").OnlyLineEnds);
        Assert.False(Compared("one", "one").OnlyLineEnds);
        static ComparedFile Compared(string before, string after) => new("a.txt", "changed", before, after, false, DiffTable.CountOf(before, after));
    }

    [Theory]
    [InlineData(double.NaN, 360)]
    [InlineData(12, 220)]
    [InlineData(5000, 900)]
    [InlineData(400, 400)]
    public void The_kept_width_of_the_details_stays_in_its_limits(double written, double used)
    {
        HistoryViewSettings settings = new() { DetailWidth = written };
        settings.Normalize();
        Assert.Equal(used, settings.DetailWidth);
    }

    private static OutlineNode Node(string id, string? parent, string message) => new(id, parent, message, "2026-12-22T10:00:00Z", "checkpoint", 1);
}
