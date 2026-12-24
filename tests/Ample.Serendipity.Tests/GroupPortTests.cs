using Ample.Docs;
using Ample.Language;

namespace Ample.Serendipity.Tests;

/// <summary>
/// The ports of a group card: an input reads "in1 · block", an output "block · out1", the block cut in its middle when long and named in full in the hover text;
/// collapsed ports are one input point and one output point that take no new link; a card glows while one of its blocks plays.
/// </summary>
public sealed class GroupPortTests
{
    private const string Song =
        "composition \"t\" { ample 1 tempo 100 master-seed 1 }\n\n"
        + "midi-clip c at 1 for 2 {\n  notes 1:0:1:60:96\n}\n\n"
        + "piano p at 1 for 2 {\n  from c.notes -> notes\n}\n\n"
        + "piano q at 1 for 2 {\n  from c.notes -> notes\n}\n\n"
        + "delay-llama d at 1 for 2 {\n  from p.audio -> audio\n}\n";

    private static SpecData? spec;

    private static SpecData Spec()
    {
        if (spec is not null) return spec;
        return spec = SpecRoot.At(global::Ample.Testing.RepoRoot.Folder).LoadSpecData();
    }

    private static BlockGraph Graph() => BlockGraph.From(Parser.Parse(Song, Spec(), new ParseOptions { RequireProjectLine = false }), Spec());

    private static readonly BoardGroup Pianos = new("g", "Pianos", ["p", "q"]);

    [Fact]
    public void An_input_names_its_port_then_the_block_inside_and_an_output_the_block_then_its_port()
    {
        GraphNode card = BlockGroups.Shown(Graph(), [Pianos], null).Nodes.Single(n => n.Name == "g");
        string input = Assert.Single(card.Inputs);
        Assert.Equal(("notes", "p +1"), (card.InputLabel(input), card.InputBlock(input)));   // one source feeds both pianos
        Assert.Equal("notes · p, q (from c)", card.InputTip(input));
        string output = Assert.Single(card.Outputs);
        Assert.Equal(("audio", "p"), (card.OutputLabel(output), card.OutputBlock(output)));
        Assert.Equal("p · audio (to d)", card.OutputTip(output));
    }

    [Fact]
    public void A_name_given_on_the_web_stands_alone_and_the_hover_text_keeps_the_blocks()
    {
        BoardGroup named = Pianos with { Labels = new Dictionary<string, string> { ["p:0"] = "Piano out" } };
        GraphNode card = BlockGroups.Shown(Graph(), [named], null).Nodes.Single(n => n.Name == "g");
        string output = Assert.Single(card.Outputs);
        Assert.Equal(("Piano out", string.Empty), (card.OutputLabel(output), card.OutputBlock(output)));
        Assert.Equal("Piano out: p · audio (to d)", card.OutputTip(output));
    }

    [Theory]
    [InlineData(new[] { "out" }, "out", "out")]                 // a single output stays as it is
    [InlineData(new[] { "out", "send" }, "out", "out1")]        // "out" among several: numbered by place, as inputs are
    [InlineData(new[] { "out", "send" }, "send", "send")]        // a name of its own stays
    [InlineData(new[] { "audio", "render" }, "audio", "audio")]
    [InlineData(new[] { "out1", "out2" }, "out2", "out2")]      // a number already there
    public void An_output_is_numbered_when_its_block_has_several(string[] outputs, string output, string shown)
    {
        GraphNode block = new("b", "x", 0, 0, 1, true, [], outputs, []);
        Assert.Equal(shown, PortLabels.OutputName(block, output, given: false));
        Assert.Equal(output, PortLabels.OutputName(block, output, given: true));
    }

    [Theory]
    [InlineData("kick_bus", 20, "kick_bus")]
    [InlineData("transition_riser_bus", 11, "trans…r_bus")]
    [InlineData("transition_riser_bus", 3, "t…s")]
    [InlineData("ab", 1, "ab")]
    public void A_long_block_name_loses_its_middle(string name, double room, string shown)
    {
        string cut = PortLabels.MiddleEllipsis(name, room, t => t.Length);
        Assert.Equal(shown, cut);
    }

    [Fact]
    public void Collapsed_ports_are_two_points_that_carry_every_link_and_take_no_new_one()
    {
        BlockGraph graph = Graph();
        BoardGroup shut = Pianos with { PortsCollapsed = true };
        BlockGraph shown = BlockGroups.Shown(graph, [shut], null);
        GraphNode card = shown.Nodes.Single(n => n.Name == "g");
        Assert.Equal([BlockGroups.InPoint], card.Inputs);
        Assert.Equal([BlockGroups.OutPoint], card.Outputs);
        Assert.Equal(("1 in", "1 out"), (card.InputLabels[0], card.OutputLabels[0]));
        int crossing = graph.Links.Count(l => (l.To is "p" or "q") != (l.From is "p" or "q"));
        List<GraphLink> cardLinks = [.. shown.Links.Where(l => l.From == "g" || l.To == "g")];
        Assert.Equal(crossing, cardLinks.Count);   // every link of the song that crosses the edge is a link on the board
        Assert.All(cardLinks, l => Assert.True(shown.RealLinks.ContainsKey(l)));
        Assert.All(cardLinks.Where(l => l.To == "g"), l => Assert.Equal(card.InputAt(BlockGroups.InPoint, 0, 0), card.InputAt(l.Input, 0, 0)));   // one point
        Assert.Equal(2, cardLinks.Count(l => l.To == "g"));   // c feeds both pianos: two links into the one point
        Assert.Contains(shown.LinkTips.Values, t => t == "c.notes → notes · q");
        Assert.False(BlockGraphView.TakesNewLinks(card));
        Assert.Contains("Show all ports to connect.", card.InputTips[0], StringComparison.Ordinal);

        GraphNode back = BlockGroups.Shown(graph, [shut with { PortsCollapsed = false }], null).Nodes.Single(n => n.Name == "g");
        Assert.True(BlockGraphView.TakesNewLinks(back));
        Assert.Equal("notes", back.InputLabel(Assert.Single(back.Inputs)));
        Assert.Equal("p", back.OutputBlock(Assert.Single(back.Outputs)));
    }

    [Fact]
    public void Collapsed_ports_are_kept_in_the_view_block()
    {
        string text = ViewEdits.CollapsePorts(Song + "\nview {\n  group g {\n    title \"Pianos\"\n    member p\n    member q\n  }\n}\n", "g", true).Text!;
        Assert.Contains("    collapsedPorts true\n", text, StringComparison.Ordinal);
        BoardGroup read = Assert.Single(BlockGroups.FromView(ViewLines.Parse(text)));
        Assert.True(read.PortsCollapsed);
        string open = ViewEdits.CollapsePorts(text, "g", false).Text!;
        Assert.Contains("    collapsedPorts false\n", open, StringComparison.Ordinal);
    }

    [Fact]
    public void A_card_glows_with_its_loudest_playing_block_and_stays_dark_when_none_plays()
    {
        BlockGraph shown = BlockGroups.Shown(Graph(), [Pianos], null);
        Dictionary<string, double> levels = new() { ["p"] = 0.3, ["q"] = 0.8 };
        Assert.Equal(0.8, BlockGroups.LitCards(shown, ["p", "q", "d"], levels)["g"]);
        Assert.Equal(0.5, BlockGroups.LitCards(shown, ["q"], new Dictionary<string, double>())["g"]);   // level not known: as a block's light
        Assert.Empty(BlockGroups.LitCards(shown, ["c", "d"], levels));
        Assert.Empty(BlockGroups.LitCards(shown, [], levels));
    }

    [Fact]
    public void A_line_of_a_card_that_stands_for_several_links_names_them_all()
    {
        BlockGraph shown = BlockGroups.Shown(Graph(), [Pianos], null);   // c feeds both pianos: one line into the card
        GraphLink line = shown.Links.Single(l => l.From == "c" && l.To == "g");
        Assert.False(shown.RealLinks.ContainsKey(line));
        Assert.Equal("2 links: c.notes → notes · p; c.notes → notes · q", shown.LinkTips[line]);
        Assert.Equal("8 links: a; a; a; a; a; a; …", BlockGroups.ManyTip([.. Enumerable.Repeat("a", 8)]));
    }

    [Fact]
    public void The_cursor_says_that_a_collapsed_point_takes_no_link_and_an_open_one_does()
    {
        BlockGraph graph = BlockGraph.From(Parser.Parse(Song, Spec(), new ParseOptions { RequireProjectLine = false }), Spec());
        System.Windows.Input.Cursor? Over(bool collapsed, bool empty = false)
        {
            BlockGraph shown = BlockGroups.Shown(graph, [Pianos with { PortsCollapsed = collapsed }], null);
            System.Windows.Input.Cursor? cursor = null;
            WpfThread.Run(() =>
            {
                BlockGraphView board = new();
                board.Measure(new System.Windows.Size(900, 700));
                board.Arrange(new System.Windows.Rect(0, 0, 900, 700));
                board.Show(shown);
                GraphNode card = shown.Nodes.Single(n => n.Name == "g");
                System.Windows.Rect box = board.CardRect("g")!.Value;
                (double x, double y) = card.OutputAt(card.Outputs[0], box.X, box.Y)!.Value;
                board.UpdateHover(empty ? new System.Windows.Point(3000, 3000) : board.BoardTransform.Transform(new System.Windows.Point(x, y)));
                cursor = board.Cursor;
            });
            return cursor;
        }

        Assert.Equal(System.Windows.Input.Cursors.No, Over(collapsed: true));
        Assert.Equal(System.Windows.Input.Cursors.Hand, Over(collapsed: false));
        Assert.Null(Over(collapsed: true, empty: true));
    }

    private static readonly double[] Fractions = [0.5, 0.3, 0.7, 0.2, 0.8];

    [Fact]
    public void A_mouse_move_tests_only_the_curves_of_links_with_a_hover_text()
    {
        BlockGraph graph = BlockGraph.From(
            Parser.Parse(Song + "\ndelay-llama e at 1 for 2 {\n  from d.audio -> audio\n}\n", Spec(), new ParseOptions { RequireProjectLine = false }), Spec());
        BlockGraph shown = BlockGroups.Shown(graph, [Pianos with { PortsCollapsed = true }], null);
        Exception? failure = null;
        WpfThread.Run(() =>
        {
            System.Windows.Window? win = null;
            try
            {
                BlockGraphView board = new();
                win = new System.Windows.Window { Width = 900, Height = 700, Content = board, ShowActivated = false, Left = -3000, Top = -3000 };
                win.Show();
                WpfThread.PumpUntil(() => board.ActualWidth > 0, leastMs: 0, limitMs: 10_000);
                board.Show(shown);
                win.UpdateLayout();
                System.Windows.Point Middle(GraphLink l, double at = 0.5)
                {
                    System.Windows.Media.Geometry curve = board.LinkCurve(l.From, l.Output, l.To, l.Input) ?? throw new InvalidOperationException("no curve");
                    System.Windows.Media.PathGeometry.CreateFromGeometry(curve).GetPointAtFractionLength(at, out System.Windows.Point p, out _);
                    return board.BoardTransform.Transform(p);
                }

                int before = board.LinkCurveTests;
                board.UpdateHover(Middle(shown.Links.Single(l => l.From == "d" && l.To == "e")));   // a plain link: no hover text, its curve is never looked at
                Assert.Equal(before, board.LinkCurveTests);
                Assert.Null(board.HoverLinkText);
                board.UpdateHover(new System.Windows.Point(3000, 3000));   // far from every link: no curve either
                Assert.Equal(before, board.LinkCurveTests);
                GraphLink bundled = shown.Links.Single(l => l.From == "g" && l.To == "d");
                foreach (double at in Fractions)
                {
                    board.UpdateHover(Middle(bundled, at));   // a point of the line that no card covers
                    if (board.HoverLinkText is not null) break;
                }

                string where = $"{Middle(bundled)} g {board.CardRect("g")} d {board.CardRect("d")} m {board.BoardTransform}";
                Assert.True(board.LinkCurveTests - before is >= 1 and <= 5 * 3, where + " tests " + (board.LinkCurveTests - before));
                Assert.Equal(shown.LinkTips[bundled], board.HoverLinkText);
            }
            catch (Exception exception) { failure = exception; }
            finally { win?.Close(); }
        });
        if (failure is not null) throw new InvalidOperationException("The check on the STA thread failed.", failure);
    }
}
