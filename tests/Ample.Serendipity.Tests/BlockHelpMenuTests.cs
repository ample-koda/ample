using System.IO;
using System.Windows;
using System.Windows.Controls;
using Ample.Language;

namespace Ample.Serendipity.Tests;

/// <summary>Help for a block stands in the menu of its card and of its row in the channel rack, with the name of its type.</summary>
[Collection(WorkflowAlone.Name)]
public sealed class BlockHelpMenuTests
{
    private const string Song = """
        ample 4
        composition "t" tempo 120 key C meter 4/4

        drums beat at 1 for 4 {
          kit ample-circuit
          pattern kick:x...x...x...x...
        }

        compressor squash {
          from beat.audio -> in
        }

        master out {
          from squash.audio -> in
        }
        """;

    [Fact]
    public Task The_menu_of_a_card_asks_for_the_help_of_its_type() => Run((doc, asked, spec) =>
    {
        GraphNode card = BlockGraph.From(doc.Parsed!, spec).Nodes.First(n => n.Name == "squash");
        (string header, _, Action run) = Assert.Single(doc.Board.MoreBlockItems!(card), i => i.Header.StartsWith("Help", StringComparison.Ordinal));
        Assert.Equal("Help for compressor", header);
        run();
        Assert.Equal(["compressor"], asked);
    });

    [Theory]
    [InlineData("beat")]
    [InlineData("kick")]   // a voice of the kit: the help of the block it is in
    public Task The_menu_of_a_row_in_the_rack_asks_for_the_help_of_its_block(string name) => Run((doc, asked, _) =>
    {
        SongDocument.SongRackPanel rack = new(doc);
        rack.Draw();
        ContextMenu menu = new();
        rack.FillMenu(rack.View.Rows.First(r => r.Block == "beat" && r.Name == name), menu);
        MenuItem help = Assert.Single(menu.Items.OfType<MenuItem>(), i => i.Header is string h && h.StartsWith("Help", StringComparison.Ordinal));
        Assert.Equal("Help for drums", help.Header);
        help.RaiseEvent(new RoutedEventArgs(MenuItem.ClickEvent));
        Assert.Equal(["drums"], asked);
    });

    [Fact]
    public Task A_type_that_is_not_in_the_manual_has_no_help_item() => Run((doc, _, _) =>
    {
        Assert.Empty(doc.HelpItems("my-component"));
        Assert.Empty(doc.HelpItems("a/b"));
    });

    private static async Task Run(Action<SongDocument, List<string>, SpecData> check)
    {
        string project = Path.Combine(Path.GetTempPath(), "ample-block-help-" + Guid.NewGuid().ToString("N")[..8]);
        try
        {
            using StudioSession session = await StudioSession.OpenAsync(project, StudioSession.FindAmpleRoot());
            WpfThread.Run(() =>
            {
                SongDocument doc = new(session, Path.Combine(project, "t.amplet"), Song);
                List<string> asked = [];
                doc.BlockHelpRequested += asked.Add;
                try
                {
                    WpfThread.PumpUntilChecked(doc);
                    check(doc, asked, session.Spec);
                }
                finally
                {
                    doc.Close();
                }
            });
        }
        finally
        {
            try { Directory.Delete(project, true); } catch (IOException) { }
        }
    }
}
