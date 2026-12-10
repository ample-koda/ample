using System.IO;
using Ample.Docs;
using Ample.Language;

namespace Ample.Serendipity.Tests;

/// <summary>B4: a collapsed group is one card on the board, and the groups keep their collapsed state.</summary>
public sealed class GroupCardTests
{
    private const string Song =
        "composition \"t\" { ample 1 tempo 100 master-seed 1 }\n\n"
        + "midi-clip c at 1 for 2 {\n  notes 1:0:1:60:96\n}\n\n"
        + "piano p at 1 for 2 {\n  from c.notes -> notes\n}\n\n"
        + "delay-llama d at 1 for 2 {\n}\n";

    private static BlockGraph Graph()
    {
        string? dir = AppContext.BaseDirectory;
        while (dir is not null && !Directory.Exists(Path.Combine(dir, "spec"))) dir = Path.GetDirectoryName(dir);
        SpecData spec = SpecRoot.At(dir ?? throw new DirectoryNotFoundException("spec")).LoadSpecData();
        return BlockGraph.From(Parser.Parse(Song, spec, new ParseOptions { RequireProjectLine = false }), spec);
    }

    [Fact]
    public void A_collapsed_group_replaces_its_blocks_with_one_card_and_hides_the_links_inside()
    {
        BlockGraph graph = Graph();
        BlockGraph shown = BlockGroups.WithCards(graph, [new BoardGroup("group-1", "Lead", ["c", "p"], true)]);
        Assert.DoesNotContain(shown.Nodes, n => n.Name is "c" or "p");
        GraphNode card = Assert.Single(shown.Nodes, n => n.Name == "group-1");
        Assert.Equal(BlockGraph.GroupCardType, card.Type);
        Assert.Equal("Lead", card.Title);
        Assert.Equal(graph.Nodes.Where(n => n.Name is "c" or "p").Min(n => n.X), card.X);
        Assert.Empty(shown.Links);
        Assert.Contains(shown.Nodes, n => n.Name == "d");
    }

    [Fact]
    public void A_link_from_outside_ends_at_a_port_of_the_card_named_after_the_block_behind_it()
    {
        BlockGraph shown = BlockGroups.WithCards(Graph(), [new BoardGroup("group-1", "Piano", ["p"], true)]);
        GraphLink link = Assert.Single(shown.Links);
        Assert.Equal(("c", "group-1"), (link.From, link.To));
        Assert.Equal("p.notes", link.Input);
        Assert.Contains("p.notes", shown.Nodes.Single(n => n.Name == "group-1").Inputs);
    }

    [Fact]
    public void A_group_that_is_not_collapsed_leaves_the_graph_alone()
    {
        BlockGraph graph = Graph();
        Assert.Same(graph, BlockGroups.WithCards(graph, [new BoardGroup("group-1", "Lead", ["c", "p"])]));
    }

    [Fact]
    public void Collapse_and_expand_change_only_that_group()
    {
        IReadOnlyList<BoardGroup> two = [new("group-1", "A", ["a", "b"]), new("group-2", "B", ["c", "d"])];
        IReadOnlyList<BoardGroup> next = BlockGroups.SetCollapsed(two, "group-2", true);
        Assert.False(next[0].Collapsed);
        Assert.True(next[1].Collapsed);
        Assert.False(BlockGroups.SetCollapsed(next, "group-2", false)[1].Collapsed);
    }

    [Fact]
    public void The_collapsed_state_is_kept_on_disk_and_a_file_without_it_reads_as_expanded()
    {
        string folder = Path.Combine(Path.GetTempPath(), "ample-groupcard-" + Guid.NewGuid().ToString("N"));
        try
        {
            GroupStore store = new(folder);
            Assert.True(store.Save("songs/a.amplet", [new BoardGroup("group-1", "A", ["x", "y"], true)]));
            Assert.True(store.Load("songs/a.amplet")[0].Collapsed);
            string file = Directory.GetFiles(folder).Single();
            File.WriteAllText(file, "[{\"Id\":\"group-1\",\"Title\":\"A\",\"Members\":[\"x\",\"y\"]}]");
            Assert.False(store.Load("songs/a.amplet")[0].Collapsed);
        }
        finally
        {
            if (Directory.Exists(folder)) Directory.Delete(folder, true);
        }
    }
}
