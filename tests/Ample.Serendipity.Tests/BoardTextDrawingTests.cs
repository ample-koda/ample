using System.Windows;
using System.Windows.Media;
using Ample.Docs;
using Ample.Language;

namespace Ample.Serendipity.Tests;

/// <summary>
/// The board draws a text it has laid out before as the same glyphs, not laid out again at every frame
/// (owner 2026-12-18: the board lagged; 98 % of a frame of a big board was text layout).
/// </summary>
public sealed class BoardTextDrawingTests
{
    private static readonly SpecData Spec = SpecRoot.At(global::Ample.Testing.RepoRoot.Folder).LoadSpecData();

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

    private static List<GlyphRun> Runs(Drawing drawing)
    {
        List<GlyphRun> runs = [];
        void Walk(Drawing d)
        {
            if (d is GlyphRunDrawing g) runs.Add(g.GlyphRun);
            else if (d is DrawingGroup group) foreach (Drawing child in group.Children) Walk(child);
        }

        Walk(drawing);
        return runs;
    }

    [Fact]
    public void A_second_frame_draws_the_texts_of_the_first_without_laying_them_out_again() => OnSta(() =>
    {
        BlockGraphView board = new();
        board.Show(Graph("reverb space {\n  mix 25\n}\n\ndelay echo {\n  mix 30\n}\n"));
        board.Measure(new Size(1200, 800));
        board.Arrange(new Rect(0, 0, 1200, 800));
        List<GlyphRun> first = Runs(board.DrawToDrawing());
        List<GlyphRun> second = Runs(board.DrawToDrawing());
        Assert.True(first.Count >= 4, "the cards have texts: " + first.Count);
        HashSet<GlyphRun> seen = new(first, ReferenceEqualityComparer.Instance);
        List<GlyphRun> cards = second.Where(r => seen.Contains(r)).ToList();
        Assert.True(cards.Count >= 4, "texts drawn again from their glyphs: " + cards.Count + " of " + second.Count);
    });
}
