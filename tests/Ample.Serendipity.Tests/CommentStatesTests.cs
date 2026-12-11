using ICSharpCode.AvalonEdit.Document;

namespace Ample.Serendipity.Tests;

/// <summary>The block-comment state of each line after an edit: only the lines from the edit on are tokenized, and the states equal a whole recompute.</summary>
public class CommentStatesTests
{
    private static readonly string[] Pieces = ["/*", "*/", "\n", "\r\n", "x", "  // a /* b", "\"/*\"", "# c", "drums d {", "}", "\n\n"];

    private static bool[] Full(TextDocument document)
    {
        var states = new CodeEditor.CommentStates();
        states.Recompute(document);
        return [.. Enumerable.Range(1, document.LineCount).Select(states.StartsInComment)];
    }

    [Fact]
    public void Random_edits_give_the_states_of_a_whole_recompute()
    {
        var random = new Random(7);
        var document = new TextDocument("song s {\n/* one\ntwo */\nx\n}\n");
        var states = new CodeEditor.CommentStates();
        states.Recompute(document);
        document.Changed += (_, change) => states.Recompute(document, change);
        for (int step = 0; step < 3000; step++)
        {
            int offset = random.Next(document.TextLength + 1);
            int length = random.Next(3) == 0 ? Math.Min(random.Next(12), document.TextLength - offset) : 0;
            string text = random.Next(4) == 0 ? "" : Pieces[random.Next(Pieces.Length)];
            if (length == 0 && text.Length == 0) text = "y";
            document.Replace(offset, length, text);
            bool[] mine = [.. Enumerable.Range(1, document.LineCount).Select(states.StartsInComment)];
            Assert.True(Full(document).SequenceEqual(mine), $"step {step}: {document.Text.Replace("\n", "\\n")}");
        }
    }

    [Fact]
    public void A_key_in_a_long_song_tokenizes_only_its_line()
    {
        string song = string.Concat(Enumerable.Range(0, 5000).Select(i => i % 50 == 0 ? "/* a\nb */\n" : $"  x{i} 1\n"));
        var document = new TextDocument(song);
        var states = new CodeEditor.CommentStates();
        states.Recompute(document);
        long before = states.LinesTokenized;
        bool redraw = false;
        document.Changed += (_, change) => redraw |= states.Recompute(document, change);
        document.Insert(document.GetLineByNumber(2510).Offset, "y");
        Assert.InRange(states.LinesTokenized - before, 1, 2);
        Assert.False(redraw);
    }

    [Fact]
    public void Opening_a_comment_recolours_the_lines_below_until_it_closes()
    {
        var document = new TextDocument("a\nb\nc */\nd\ne\n");
        var states = new CodeEditor.CommentStates();
        states.Recompute(document);
        bool redraw = false;
        document.Changed += (_, change) => redraw |= states.Recompute(document, change);
        document.Insert(0, "/*");
        Assert.True(redraw);
        Assert.Equal([false, true, true, false, false, false], Enumerable.Range(1, document.LineCount).Select(states.StartsInComment));
    }
}
