using Ample.Language;
using Ample.Language.Highlighting;
using Ample.Testing;
using Ample.Tracker;

namespace Ample.Serendipity.Tests;

/// <summary>The help and the colours of tracker texts in the source editor of the Studio (TEST-MATRIX-product.md H-01, H-03, H-06, H-09, H-11).</summary>
public sealed class TrackerLanguageStudioTests
{
    private static readonly SpecData Spec = Ample.Docs.SpecRoot.At(RepoRoot.Folder).LoadSpecData();

    private static string Inside(string lines = "") => "composition \"t\" { ample 4  tempo 125  master-seed 1 }\ntracker t {\n" + lines + TrackerSongs.Inline("tiny") + "}\n";

    private static SongLanguage Song() => new(Spec, t => Parser.Parse(t, Spec), () => new ParseOptions());

    private static SongLanguage File() => new(Spec, t => Parser.Parse(t, Spec), () => new ParseOptions()) { TrackerFile = "trackers/tiny.ampletracker" };

    private static (int Line, int Col) At(string text, string what, int further = 0)
    {
        int at = text.IndexOf(what, StringComparison.Ordinal) + further;
        return (1 + text.AsSpan(0, at).Count('\n'), at - text.LastIndexOf('\n', at - 1));
    }

    [Fact]
    [Trait("Tracker", "H-03")]
    public void The_lines_of_a_source_have_the_colours_of_the_tracker_and_the_others_have_none_of_it()
    {
        string song = Inside();
        string[] lines = song.Split('\n');
        int first = Array.IndexOf(lines, "    tracker 1"), closing = Array.LastIndexOf(lines, "  }");
        HighlightState state = default;
        List<HighlightPiece> pieces = [];
        bool rowSeen = false;
        for (int line = 0; line < lines.Length; line++)
        {
            state = AmpleHighlighter.TokenizeLine(lines[line], state, pieces);
            Assert.Equal(line >= first - 1 && line < closing, state.Tracker.Source > 0);   // what the next line starts in
            if (rowSeen || !lines[line].Contains("C-5", StringComparison.Ordinal)) continue;
            rowSeen = true;
            string row = lines[line];
            Assert.Contains(pieces, p => row.Substring(p.Start, p.Length) == "C-5" && p.Kind == HighlightKind.Type);
            Assert.Contains(pieces, p => row.Substring(p.Start, p.Length) == "v64" && p.Kind == HighlightKind.Port);
        }

        Assert.True(rowSeen);
    }

    [Fact]
    [Trait("Tracker", "H-06")]
    public void A_tracker_file_is_never_read_as_a_song()
    {
        string text = TrackerSongs.Text("tiny");
        SongLanguage file = File();
        (int line, int col) = At(text, "format it", 7);
        (IReadOnlyList<CodeCompletion> items, int start) = file.Complete(text, line, col);
        Assert.Contains(items, i => i.Label == "xm");
        Assert.Equal(col, start);
        Assert.Contains(("A", "pattern", At(text, "pattern 0").Line), file.Outline(text));
        Assert.Equal(At(text, "pattern 0").Line, file.Definition(text, At(text, "{ 0 }").Line, At(text, "{ 0 }", 2).Col)!.Line);
        Assert.Empty(file.Actions(text, 1, 3));
        Assert.Equal(TrackerText.FormatText(text), file.Format(text));
    }

    [Fact]
    [Trait("Tracker", "H-11")]
    public void Renaming_in_the_song_gives_one_new_text_and_in_a_file_only_that_file()
    {
        string song = Inside("  lanes lane1=\"Lead\" lane2=rest\n");
        (int line, int col) = At(song, "channel 1 \"Lead\"", 12);
        Assert.Equal((song.Replace("\"Lead\"", "\"Top\"", StringComparison.Ordinal), null), Song().Rename(song, line, col, "Top"));
        string text = TrackerSongs.Text("tiny");
        (line, col) = At(text, "channel 1 \"Lead\"", 12);
        Assert.Equal((text.Replace("\"Lead\"", "\"Top\"", StringComparison.Ordinal), null), File().Rename(text, line, col, "Top"));
    }

    [Fact]
    [Trait("Tracker", "H-09")]
    public void Each_quick_fix_of_a_tracker_block_is_one_new_text()
    {
        string song = Inside("  file \"a.it\"\n");
        CodeAction[] fixes = [.. Song().Actions(song, 3, 3).Where(a => a.Title.StartsWith("Remove the ", StringComparison.Ordinal))];
        Assert.Equal(2, fixes.Length);
        foreach (CodeAction fix in fixes) Assert.DoesNotContain(Parser.Parse(fix.NewText, Spec).Diagnostics, d => d.Code == "AMP7101");
    }
}
