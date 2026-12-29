using System.Text;
using System.Windows;
using Ample.Docs;
using Ample.Language;

namespace Ample.Serendipity.Tests;

/// <summary>The first look at a board that is too large for its window: there is a block to see, the chosen one or else the master.</summary>
[Collection(WorkflowAlone.Name)]
public sealed class BoardFirstLookTests
{
    [Theory]
    [InlineData(1700, 690)]
    [InlineData(700, 300)]
    public void A_board_that_does_not_fit_starts_at_the_chosen_block_or_at_the_master(double width, double height) => WpfThread.Run(() =>
    {
        using InTheme _ = new(StudioTheme.Metal);
        StringBuilder song = new("ample 4\nsong \"many\"\n\n");
        for (int i = 0; i < 40; i++) song.Append(System.Globalization.CultureInfo.InvariantCulture, $"synth s{i} {{\n}}\n\n");
        string from = "s0";
        for (int i = 0; i < 14; i++) (song, from) = (song.Append(System.Globalization.CultureInfo.InvariantCulture, $"volume v{i} {{\n  from {from}.audio -> audio\n}}\n\n"), $"v{i}");
        song.Append("master master {\n  from v13.audio -> audio\n}\n");
        SpecData spec = SpecRoot.At(global::Ample.Testing.RepoRoot.Folder).LoadSpecData();
        BlockGraph graph = BlockGraph.From(Parser.Parse(song.ToString(), spec, new ParseOptions { RequireProjectLine = false }), spec);
        BlockGraphView board = new() { Width = width, Height = height };
        board.Show(graph);
        board.Measure(new Size(width, height));
        board.Arrange(new Rect(0, 0, width, height));

        board.FitToRead();
        Assert.True(InView("master"), "the master is not in view");
        board.SelectBlock("s30");
        board.FitToRead();
        Assert.True(InView("s30"), "the chosen block is not in view");
        board.SelectBlock("s2");
        board.BringIntoView(["s2"]);
        Assert.True(InView("s2"), "the block that was chosen elsewhere is not in view");
        Assert.True(board.Zoom >= StudioSizes.LeastZoom - 1e-9);

        // the map shows what lies outside the view: it is there for this board, and not for one that is in view as a whole
        Assert.True(board.MapSeen);
        board.Show(BlockGraph.From(Parser.Parse("ample 4\nsong \"one\"\n\nsynth a {\n}\n", spec, new ParseOptions { RequireProjectLine = false }), spec));
        board.FitToRead();
        Assert.False(board.MapSeen);

        bool InView(string name)
        {
            GraphNode node = graph.Nodes.Single(n => n.Name == name);
            Point middle = board.ViewCentre;
            Rect view = new(middle.X - (width / 2 / board.Zoom), middle.Y - (height / 2 / board.Zoom), width / board.Zoom, height / board.Zoom);
            return view.Contains(new Rect(node.X, node.Y, BlockGraph.NodeWidth, node.Height));
        }
    });
}
