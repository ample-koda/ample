namespace Ample.Serendipity.Tests;

/// <summary>Auto format of the board, with the same cases as web/lib/test/auto-arrange.test.mjs.</summary>
public sealed class AutoArrangeTests
{
    private static ArrangeNode Node(string id, double x, double y, double w = 300, double h = 100) => new(id, x, y, w, h);

    private static (string, string) L(string from, string to) => (from, to);

    [Fact]
    public void What_feeds_a_block_is_left_of_it_and_the_group_keeps_its_top_left_corner()
    {
        ArrangeNode[] nodes = [Node("c", 500, 40), Node("a", 900, 300), Node("b", 10, 800)];
        var at = AutoArrange.Arrange(nodes, [L("a", "b"), L("b", "c")], ["a", "b", "c"]);
        Assert.True(at["a"].X < at["b"].X && at["b"].X < at["c"].X);
        Assert.Equal(10, at.Values.Min(p => p.X));
        Assert.Equal(40, at.Values.Min(p => p.Y));
    }

    [Fact]
    public void Two_blocks_that_feed_one_block_share_a_column()
    {
        ArrangeNode[] nodes = [Node("a", 0, 0), Node("b", 0, 400), Node("m", 0, 200), Node("x", 0, 0), Node("y", 0, 0)];
        var at = AutoArrange.Arrange(nodes, [L("a", "m"), L("b", "m"), L("m", "x"), L("m", "y")], ["a", "b", "m", "x", "y"]);
        Assert.Equal(at["a"].X, at["b"].X);
        Assert.Equal(at["x"].X, at["y"].X);
        Assert.True(at["m"].X > at["a"].X && at["x"].X > at["m"].X);
    }

    [Fact]
    public void Loose_blocks_go_in_a_grid_below_and_unselected_blocks_stay_out()
    {
        ArrangeNode[] nodes = [Node("a", 0, 0), Node("b", 0, 0), Node("l1", 50, 50), Node("l2", 60, 60), Node("far", 5000, 5000)];
        var at = AutoArrange.Arrange(nodes, [L("a", "b")], ["a", "b", "l1", "l2"]);
        Assert.True(at["l1"].Y > at["a"].Y + 100);
        Assert.Equal(at["l1"].Y, at["l2"].Y);
        Assert.False(at.ContainsKey("far"));
    }

    [Fact]
    public void A_loop_does_not_hang_and_one_block_is_left_alone()
    {
        ArrangeNode[] nodes = [Node("a", 0, 0), Node("b", 0, 0)];
        Assert.Equal(2, AutoArrange.Arrange(nodes, [L("a", "b"), L("b", "a")], ["a", "b"]).Count);
        Assert.Empty(AutoArrange.Arrange(nodes, [], ["a"]));
    }

    [Fact]
    public void The_master_ends_in_the_last_column()
    {
        ArrangeNode[] nodes = [Node("in1", 0, 0), Node("fx", 0, 0), Node("out2", 0, 0), Node("master", 0, 0) with { Last = true }, Node("in2", 0, 0)];
        var at = AutoArrange.Arrange(nodes, [L("in1", "fx"), L("fx", "out2"), L("in2", "master"), L("out2", "master")], nodes.Select(n => n.Id));
        Assert.Equal(at.Values.Max(p => p.X), at["master"].X);
        Assert.Equal(at["in1"].X, at["in2"].X);
    }

    [Fact]
    public void Rows_are_ordered_so_the_links_do_not_cross()
    {
        ArrangeNode[] nodes = [Node("a", 0, 0), Node("b", 0, 200), Node("c", 0, 400), Node("x", 0, 0), Node("y", 0, 200), Node("z", 0, 400)];
        var at = AutoArrange.Arrange(nodes, [L("a", "z"), L("b", "y"), L("c", "x")], nodes.Select(n => n.Id));
        Assert.True(at["a"].Y < at["b"].Y && at["b"].Y < at["c"].Y);
        Assert.True(at["z"].Y < at["y"].Y && at["y"].Y < at["x"].Y);
    }

    [Fact]
    public void A_pinned_block_stays_and_the_others_are_placed_around_it()
    {
        ArrangeNode[] nodes = [Node("a", 0, 0), Node("b", 0, 300), Node("c", 0, 600), Node("p", 400, 0)];
        var at = AutoArrange.Arrange(nodes, [L("a", "b"), L("b", "c")], nodes.Select(n => n.Id), ["p"]);
        Assert.False(at.ContainsKey("p"));
        foreach (string id in new[] { "a", "b", "c" })
        {
            ArrangeNode n = nodes.First(x => x.Id == id);
            (double x, double y) = at[id];
            bool hit = x < 400 + 300 + 20 && 400 < x + n.W + 20 && y < 0 + 100 + 20 && 0 < y + n.H + 20;
            Assert.False(hit, id + " lies on the pinned block");
        }
    }

    [Fact]
    public void With_a_pin_the_others_are_still_arranged_and_without_movable_blocks_nothing_happens()
    {
        ArrangeNode[] nodes = [Node("a", 0, 0), Node("b", 500, 500), Node("p", 900, 0)];
        Assert.Equal(2, AutoArrange.Arrange(nodes, [L("a", "b")], ["a", "b", "p"], ["p"]).Count);
        Assert.Empty(AutoArrange.Arrange(nodes, [], ["p", "a"], ["p", "a"]));
    }

    [Fact]
    public void A_link_that_jumps_over_blocks_gets_a_lane_of_its_own()
    {
        ArrangeNode Box(string id, double x) => new(id, x, 100, 220, 120);
        ArrangeNode[] nodes = [Box("rewind", 0), Box("echo", 300), Box("filter", 600), Box("merge", 900)];
        var placed = AutoArrange.Arrange(nodes, [L("rewind", "echo"), L("echo", "filter"), L("filter", "merge"), L("rewind", "merge")], nodes.Select(n => n.Id));
        foreach (string id in new[] { "echo", "filter" }) Assert.True(placed[id].Y >= placed["rewind"].Y + 120, id + " is below the jumped link");
        Assert.Equal(placed["merge"].Y, placed["rewind"].Y);
    }

    [Fact]
    public void Top_to_bottom_puts_what_feeds_a_block_above_it()
    {
        ArrangeNode[] nodes = [Node("c", 500, 40), Node("a", 900, 300), Node("b", 10, 800)];
        var at = AutoArrange.Arrange(nodes, [L("a", "b"), L("b", "c")], ["a", "b", "c"], [], ArrangeMode.TopToBottom);
        Assert.True(at["a"].Y < at["b"].Y && at["b"].Y < at["c"].Y);
        Assert.Equal(at["a"].X, at["b"].X);
        Assert.Equal(10, at.Values.Min(p => p.X));
        Assert.Equal(40, at.Values.Min(p => p.Y));
    }

    [Fact]
    public void In_rows_a_long_chain_folds_into_bands()
    {
        string[] ids = [.. Enumerable.Range(0, 8).Select(i => "n" + i)];
        ArrangeNode[] nodes = [.. ids.Select(id => Node(id, 0, 0, 300, 100))];
        (string, string)[] links = [.. ids.Skip(1).Select((id, i) => L(ids[i], id))];
        var flat = AutoArrange.Arrange(nodes, links, ids);
        var wrapped = AutoArrange.Arrange(nodes, links, ids, [], ArrangeMode.Wrap);
        static double Width(Dictionary<string, (double X, double Y)> m) => m.Values.Max(p => p.X) - m.Values.Min(p => p.X);
        Assert.True(Width(wrapped) < Width(flat));
        Assert.True(wrapped.Values.Max(p => p.Y) > flat.Values.Max(p => p.Y));
        Assert.Equal(8, wrapped.Values.Select(p => $"{p.X},{p.Y}").Distinct().Count());
    }
}
