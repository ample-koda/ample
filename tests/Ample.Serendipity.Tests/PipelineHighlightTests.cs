using System.Windows.Media;
using Ample.Language.Highlighting;

namespace Ample.Serendipity.Tests;

/// <summary>What the code editor adds to the shared lexer (AmpleHighlighterTests): the state of each line of the document, and the brushes.</summary>
public sealed class PipelineHighlightTests
{
    [Fact]
    public void A_call_that_goes_over_several_lines_is_known_at_the_start_of_each_line()
    {
        var states = States("midi-clip c {\n  notes merge(\n    light(x.notes, 1)\n    , Note(at=0beat)\n  )\n}\nsynth s {");
        Assert.Equal([0, 0, 1, 1, 1, 0, 0], Enumerable.Range(1, 7).Select(line => states.StateAt(line).Depth));
        Assert.Equal([0, 1, 1, 1, 1, 1, 0], Enumerable.Range(1, 7).Select(line => states.StateAt(line).Block));
    }

    [Fact]
    public void An_unclosed_parenthesis_ends_at_a_line_at_column_0()
    {
        var states = States("midi-clip c {\n  notes foo(\nsynth b {\n  from a.b -> c\n}");
        Assert.Equal(1, states.StateAt(3).Depth);
        Assert.Equal(0, states.StateAt(4).Depth);
    }

    /// <summary>The colours of the web editor in every theme of the Studio (owner, 2026-12-22).</summary>
    [Fact]
    public void Every_kind_has_the_colour_of_the_token_table()
    {
        for (int i = 0; i < HighlightTable.Count; i++)
        {
            Color colour = HighlightBrushes.Of((HighlightKind)i).Color;
            Assert.Equal(HighlightTable.Look((HighlightKind)i).Rgb, (colour.R << 16) | (colour.G << 8) | colour.B);
        }
    }

    private static CodeEditor.CommentStates States(string text)
    {
        var states = new CodeEditor.CommentStates();
        states.Recompute(new ICSharpCode.AvalonEdit.Document.TextDocument(text));
        return states;
    }
}
