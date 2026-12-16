using Ample.Docs;
using Ample.Language;

namespace Ample.Serendipity.Tests;

/// <summary>
/// The groups of the board as the web has them (web/app/graph.js containerView): at the song level a group is one card with ports for the links that cross its edge,
/// inside it its blocks show with an inputs card and an outputs card, and the groups are read from and written into the song's view block.
/// </summary>
[Collection(MeasuredAlone.Name)]
public sealed class GroupCardTests
{
    private const string Song =
        "composition \"t\" { ample 1 tempo 100 master-seed 1 }\n\n"
        + "midi-clip c at 1 for 2 {\n  notes 1:0:1:60:96\n}\n\n"
        + "piano p at 1 for 2 {\n  from c.notes -> notes\n}\n\n"
        + "piano q at 1 for 2 {\n  from c.notes -> notes\n}\n\n"
        + "delay-llama d at 1 for 2 {\n}\n";

    private static SpecData Spec()
    {
        return SpecRoot.At(global::Ample.Testing.RepoRoot.Folder).LoadSpecData();
    }

    private static BlockGraph Graph()
    {
        SpecData spec = Spec();
        return BlockGraph.From(Parser.Parse(Song, spec, new ParseOptions { RequireProjectLine = false }), spec);
    }

    [Fact]
    public void At_the_song_level_a_group_is_one_card_and_its_blocks_and_inner_links_are_not_shown()
    {
        BlockGraph graph = Graph();
        BlockGraph shown = BlockGroups.Shown(graph, [new BoardGroup("group-1", "Lead", ["c", "p"]) { X = 40, Y = 60 }], null);
        Assert.DoesNotContain(shown.Nodes, n => n.Name is "c" or "p");
        GraphNode card = Assert.Single(shown.Nodes, n => n.Name == "group-1");
        Assert.Equal(BlockGraph.GroupCardType, card.Type);
        Assert.Equal(("Lead", 40d, 60d), (card.Title, card.X, card.Y));
        Assert.Equal(["c", "p"], card.GroupMembers);
        Assert.False(card.HasAudio);   // a card has no player of its own
        Assert.Contains(shown.Nodes, n => n.Name is "d" or "q");
        GraphLink link = Assert.Single(shown.Links);   // c -> p is inside; c -> q leaves the group
        Assert.Equal(("group-1", "c.notes", "q", "notes"), (link.From, link.Output, link.To, link.Input));
        Assert.Equal("notes", card.OutputLabel("c.notes"));
    }

    [Fact]
    public void A_card_without_a_place_sits_at_the_middle_of_its_blocks()
    {
        BlockGraph graph = Graph();
        GraphNode card = BlockGroups.Shown(graph, [new BoardGroup("group-1", "Lead", ["c", "p"])], null).Nodes.Single(n => n.Name == "group-1");
        Assert.Equal(Math.Floor((graph.Nodes.Where(n => n.Name is "c" or "p").Average(n => n.X)) + 0.5), card.X);
    }

    [Fact]
    public void One_source_outside_that_feeds_two_blocks_inside_is_one_input_of_the_card_as_on_the_web()
    {
        BlockGraph shown = BlockGroups.Shown(Graph(), [new BoardGroup("group-1", "Pianos", ["p", "q"])], null);
        GraphNode card = shown.Nodes.Single(n => n.Name == "group-1");
        Assert.Equal("c.notes", Assert.Single(card.Inputs));
        Assert.Equal("notes", card.InputLabel("c.notes"));
        GraphLink link = Assert.Single(shown.Links);
        Assert.Equal(("c", "group-1"), (link.From, link.To));
    }

    [Fact]
    public void Inside_a_group_its_blocks_show_with_an_inputs_card_and_an_outputs_card()
    {
        BlockGraph shown = BlockGroups.Shown(Graph(), [new BoardGroup("group-1", "Pianos", ["p", "q"])], "group-1");
        Assert.Equal([BlockGroups.InCard, BlockGroups.OutCard, "p", "q"], shown.Nodes.Select(n => n.Name));
        GraphNode ins = shown.Nodes[0];
        Assert.Equal((BlockGraph.GroupInType, "inputs"), (ins.Type, ins.Title));
        Assert.True(ins.X < shown.Nodes.Where(n => !n.IsGroupPart).Min(n => n.X));
        Assert.Equal(2, shown.Links.Count(l => l.From == BlockGroups.InCard && l.Output == "c.notes"));
    }

    [Fact]
    public void Two_groups_linked_to_each_other_have_one_link_between_their_cards()
    {
        BlockGraph shown = BlockGroups.Shown(Graph(), [new BoardGroup("g1", "Clip", ["c", "d"]), new BoardGroup("g2", "Pianos", ["p", "q"])], null);
        GraphLink link = Assert.Single(shown.Links);
        Assert.Equal(("g1", "c.notes", "g2", "c.notes"), (link.From, link.Output, link.To, link.Input));
    }

    [Fact]
    public void An_expanded_card_carries_a_picture_of_its_inside_and_a_closed_one_does_not()
    {
        IReadOnlyList<BoardGroup> groups = [new BoardGroup("g1", "Pianos", ["p", "q"], Expanded: true), new BoardGroup("g2", "Other", ["c", "d"])];
        BlockGraph shown = BlockGroups.Shown(Graph(), groups, null);
        GraphNode open = shown.Nodes.Single(n => n.Name == "g1"), shut = shown.Nodes.Single(n => n.Name == "g2");
        Assert.Equal(4, open.PreviewBoxes.Count);   // the inputs and outputs cards and two blocks
        Assert.Equal(BlockGroups.PreviewHeight, open.Height - shut.Height + (shut.Inputs.Count - open.Inputs.Count) * 0);
        Assert.Empty(shut.PreviewBoxes);
    }

    [Fact]
    public void The_view_block_of_the_song_gives_the_groups_and_a_write_touches_only_the_block()
    {
        string text = Song + "\nview {\n  section \"Intro\" at 1 for 8\n  group g00 {\n    title \"Motifs\"\n    member c\n    member p\n    x 20\n    y 10\n"
            + "    exposedOuts [{\"block\":\"p\",\"out\":0,\"name\":\"out\",\"type\":\"audio\"}]\n    label \"p:0\" \"Piano out\"\n  }\n  pin d\n}\n";
        BoardGroup g = Assert.Single(BlockGroups.FromView(ViewLines.Parse(text)));
        Assert.Equal(("g00", "Motifs", 20d, 10d, false), (g.Id, g.Title, g.X!.Value, g.Y!.Value, g.Expanded));
        Assert.Equal("Piano out", g.Labels["p:0"]);
        Assert.Equal(("p", 0), (g.ExposedOuts[0].Block, g.ExposedOuts[0].Out));
        Assert.Same(text, BlockGroups.Write(text, [g]));   // nothing changed: the same text, no step of Undo

        string renamed = BlockGroups.Write(text, BlockGroups.Rename([g], "g00", "Seeds").Groups!);
        Assert.Equal(ViewLines.WithoutViewText(text), ViewLines.WithoutViewText(renamed));
        Assert.Contains("    title \"Seeds\"\n", renamed, StringComparison.Ordinal);
        Assert.Contains("    exposedOuts [{\"block\":\"p\",\"out\":0,\"name\":\"out\",\"type\":\"audio\"}]\n    label \"p:0\" \"Piano out\"\n", renamed, StringComparison.Ordinal);
        Assert.Contains("  section \"Intro\" at 1 for 8\n", renamed, StringComparison.Ordinal);
        Assert.Contains("  pin d\n", renamed, StringComparison.Ordinal);

        string moved = BlockGroups.Write(renamed, BlockGroups.Move(BlockGroups.FromView(ViewLines.Parse(renamed)), "g00", 2800.4, 10.5));
        Assert.Contains("    x 2800\n    y 11\n", moved, StringComparison.Ordinal);

        string ungrouped = BlockGroups.Write(moved, BlockGroups.Ungroup(BlockGroups.FromView(ViewLines.Parse(moved)), "g00"));
        Assert.DoesNotContain("group g00", ungrouped, StringComparison.Ordinal);
        Assert.Contains("  pin d\n", ungrouped, StringComparison.Ordinal);
        Assert.Equal(ViewLines.WithoutViewText(text), ViewLines.WithoutViewText(ungrouped));
    }

    [Fact]
    public void A_new_group_is_written_as_the_web_writes_it()
    {
        BoardGroup made = BlockGroups.Group([], ["c", "p", "q"], ["p", "q"], b => b == "p" ? (100, 50) : (301, 50)).Made!;
        string text = BlockGroups.Write(Song, [made]);
        Assert.EndsWith("\nview {\n  group group-1 {\n    title \"Group 1\"\n    member p\n    member q\n    expanded true\n    x 201\n    y 50\n  }\n}\n", text, StringComparison.Ordinal);
    }

    [Fact]
    public void Show_contents_and_the_place_of_the_inner_cards_are_kept_in_the_view_block()
    {
        BoardGroup g = new("g", "G", ["p", "q"]);
        string shown = BlockGroups.Write(Song, BlockGroups.SetExpanded([g], "g", true));
        Assert.True(Assert.Single(BlockGroups.FromView(ViewLines.Parse(shown))).Expanded);
        string hidden = BlockGroups.Write(shown, BlockGroups.SetExpanded(BlockGroups.FromView(ViewLines.Parse(shown)), "g", false));
        Assert.Contains("    expanded false\n", hidden, StringComparison.Ordinal);   // the web writes false too once it was set
        string placed = BlockGroups.Write(hidden, BlockGroups.MoveCard(BlockGroups.FromView(ViewLines.Parse(hidden)), "g", BlockGroups.InCard, -200, 10));
        Assert.Equal((-200d, 10d), Assert.Single(BlockGroups.FromView(ViewLines.Parse(placed))).ProxyIn);
    }

    [Fact]
    public void At_the_song_level_of_a_big_song_only_the_cards_and_the_free_blocks_are_shown()
    {
        // a stand-in of Transcendence: 340 blocks in chains of 20, 17 groups of 20; the board must not get the blocks of a group at the song level
        List<GraphNode> nodes = [];
        List<GraphLink> links = [];
        for (int i = 0; i < 340; i++)
        {
            nodes.Add(new GraphNode($"b{i}", "x", i % 20 * 250, i / 20 * 120, i + 1, true, ["in"], ["out"], []) { InputTypes = ["audio"], OutputTypes = ["audio"] });
            if (i % 20 != 0) links.Add(new GraphLink($"b{i - 1}", "out", $"b{i}", "in"));
        }

        for (int i = 0; i < 16; i++) links.Add(new GraphLink($"b{(i * 20) + 19}", "out", $"b{(i + 1) * 20}", "in"));   // chains linked to the next
        BlockGraph big = BlockGraph.Empty.With(nodes, links);
        List<BoardGroup> groups = [.. Enumerable.Range(0, 17).Select(g => new BoardGroup($"g{g:00}", $"G{g}", [.. Enumerable.Range(g * 20, 20).Select(i => $"b{i}")]))];
        System.Diagnostics.Stopwatch watch = System.Diagnostics.Stopwatch.StartNew();
        BlockGraph root = BlockGroups.Shown(big, groups, null);
        watch.Stop();
        Assert.Equal(17, root.Nodes.Count);
        Assert.Equal(16, root.Links.Count);
        Assert.True(watch.ElapsedMilliseconds < 500, $"{watch.ElapsedMilliseconds} ms to make the song level of 340 blocks");
        Assert.Equal(22, BlockGroups.Shown(big, groups, "g03").Nodes.Count);   // 20 blocks and the inputs and outputs cards
    }
}
