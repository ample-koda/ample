using System.IO;
using Ample.Docs;
using Ample.Language;

namespace Ample.Serendipity.Tests;

/// <summary>The hover of a value in the source editor of the Studio (owner request 2026-12-08): the text at a place of a song.</summary>
public sealed class ValueHoverTipTests
{
    private static readonly SpecData Spec = SpecRoot.At(FindRoot()).LoadSpecData();

    private const string Song = "project \"p\" {\n  tempo 120\n}\n\nmidi-clip lead {\n  notes 1:0:1:45:100\n}\n\ndrums beat {\n  pattern kick:x.......x.......@l-2\n}\n\n"
        + "fade f {\n  start 5\n}\n\nreverb r {\n  mix auto(1:100, 2:0)\n}\n";

    private static string FindRoot()
    {
        string? dir = AppContext.BaseDirectory;
        while (dir is not null && !Directory.Exists(Path.Combine(dir, "spec"))) dir = Path.GetDirectoryName(dir);
        return dir ?? throw new DirectoryNotFoundException("spec");
    }

    private static (int Line, int Col) At(string piece)
    {
        string[] lines = Song.Split('\n');
        for (int i = 0; i < lines.Length; i++)
        {
            int at = lines[i].IndexOf(piece, StringComparison.Ordinal);
            if (at >= 0) return (i + 1, at + 1);
        }

        throw new InvalidOperationException("not found: " + piece);
    }

    [Theory]
    [InlineData("45", "`1:0:1:45:100`: A2 (45) · vel 100 · 1 beat at bar 1, beat 0")]
    [InlineData("kick", "`kick:x.......x.......@l-2`: kick · beats 1, 3 · level -2 dB")]
    [InlineData("5\n", "`5`: 5 bars (bars or s)")]
    [InlineData("1:100", "`1:100`: bar 1 → 100 %")]
    public void The_hover_of_a_value_says_what_it_means(string piece, string expected)
    {
        SongLanguage language = new(Spec, t => Parser.Parse(t, Spec));
        (int line, int col) = At(piece.TrimEnd('\n') == "5" ? "start 5" : piece);
        if (piece == "5\n") col += "start ".Length;
        Assert.Equal(expected, language.HoverMarkdown(Song, line, col));
        Assert.NotNull(language.HoverTip(Song, line, col));
    }
}
