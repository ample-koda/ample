namespace Ample.Language.Tests;

/// <summary>The drum line actions (expand, collapse, beat separator) and gutter controls that the language server and the Studio list.</summary>
public sealed class DrumLineActionsTests
{
    private const string Song = "composition \"x\" { ample 2  tempo 120  master-seed 1 }\ndrums d {\n  kit ample-circuit\n"
        + "  pattern kick:x.......x.......@l-2 snare:....x.......x...\n}\n";

    private static string[] Lines(string text) => text.Split('\n');

    [Fact]
    public void A_one_line_pattern_expands_and_the_expanded_pattern_collapses_to_the_same_text()
    {
        LineAction expand = Assert.Single(LineActions.At(Song, 3), a => a.Id == "drums.expand");
        Assert.Equal("Expand pattern", expand.Title);
        string expanded = LineActions.Apply(Song, expand);
        Assert.Contains("  pattern {\n    #      1    2    3    4\n    kick   x... .... x... ....  level -2 dB\n    snare  .... x... .... x...\n  }\n", expanded, StringComparison.Ordinal);
        Assert.Equal(Parser.Parse(Song, Corpus.Spec).Blocks[0].Parameters.Single(p => p.Name == "pattern").Value,
            Parser.Parse(expanded, Corpus.Spec).Blocks[0].Parameters.Single(p => p.Name == "pattern").Value);
        foreach (int line in new[] { 3, 4, 5, 7 })
        {
            LineAction collapse = Assert.Single(LineActions.At(expanded, line), a => a.Id == "drums.collapse");
            Assert.Equal(Song, LineActions.Apply(expanded, collapse));
        }
    }

    [Theory]
    [InlineData("")]
    [InlineData("   # a waltz")]
    [InlineData("   # not meter 4/4")]
    public void A_song_in_3_4_has_twelve_steps_in_a_bar_also_with_a_comment_behind_its_composition_line(string comment)
    {
        string song = "composition \"x\" { ample 2  tempo 120  meter 3/4  master-seed 1 }" + comment + "\ndrums d {\n  kit ample-circuit\n  pattern kick:x...x...x...\n}\n";
        LineAction expand = Assert.Single(LineActions.At(song, 3), x => x.Id == "drums.expand");
        string expanded = LineActions.Apply(song, expand);
        Assert.Matches(@"\n    kick +x\.\.\. x\.\.\. x\.\.\.\n", expanded);
        Assert.Matches(@"\n    # +1 +2 +3\n", expanded);   // no fourth beat
    }

    [Fact]
    public void The_separator_action_switches_between_spaces_and_bars()
    {
        string expanded = LineActions.Apply(Song, LineActions.At(Song, 3).Single(a => a.Id == "drums.expand"));
        LineAction toBars = Assert.Single(LineActions.At(expanded, 5), a => a.Id == "drums.separator");
        Assert.Equal("Beats split by |", toBars.Title);
        string bars = LineActions.Apply(expanded, toBars);
        Assert.Contains("    kick   x...|....|x...|....  level -2 dB\n", bars, StringComparison.Ordinal);
        LineAction toSpaces = Assert.Single(LineActions.At(bars, 5), a => a.Id == "drums.separator");
        Assert.Equal("Beats split by spaces", toSpaces.Title);
        Assert.Equal(expanded, LineActions.Apply(bars, toSpaces));
    }

    [Fact]
    public void The_gutter_has_fold_and_plus_on_a_pattern_line_and_minus_on_the_opener()
    {
        Assert.Equal(["fold", "expand"], LineActions.GutterAt(Song, 3).Select(m => m.Kind));
        string expanded = LineActions.Apply(Song, LineActions.At(Song, 3).Single(a => a.Id == "drums.expand"));
        GutterMark minus = Assert.Single(LineActions.GutterAt(expanded, 3));
        Assert.Equal(("collapse", "-", "drums.collapse"), (minus.Kind, minus.Glyph, minus.ActionId));
        Assert.Empty(LineActions.GutterAt(expanded, 5));
        Assert.Equal("pattern 2 voices · 4 hits · 1 bar", DrumLineActions.FoldText(Lines(Song), 3));
        Assert.Equal([(35, "beats 1, 3 · level -2"), (58, "beats 2, 4")], DrumLineActions.Hints(Lines(Song), 3));
    }

    [Fact]
    public void Nothing_in_ample_1_but_the_fold_and_nothing_outside_a_drums_block_or_on_a_line_of_two_statements()
    {
        string old = Song.Replace("ample 2", "ample 1", StringComparison.Ordinal);
        Assert.DoesNotContain(LineActions.At(old, 3), a => a.Id.StartsWith("drums.", StringComparison.Ordinal));
        Assert.Equal(["fold"], LineActions.GutterAt(old, 3).Select(m => m.Kind));
        string tremolo = "composition \"x\" { ample 2  tempo 120  master-seed 1 }\ntremolo t {\n  pattern kick:x...\n}\n";
        Assert.Empty(LineActions.GutterAt(tremolo, 2));
        string two = Song.Replace("x.......@l-2 snare", "x.......@l-2; swing 10%; snare", StringComparison.Ordinal);
        Assert.DoesNotContain(LineActions.At(two, 3), a => a.Id == "drums.expand");
        Assert.Contains(LineActions.At(two, 3), a => a.Id == "line.split");
        Assert.DoesNotContain(LineActions.GutterAt(Song.Replace("kick:x", "beat-A kick:x", StringComparison.Ordinal), 3), m => m.Kind == "expand");
    }

    [Fact]
    public void A_line_with_two_voices_in_an_expanded_pattern_splits_into_two()
    {
        string text = "composition \"x\" { ample 2  tempo 120  master-seed 1 }\ndrums d {\n  pattern {\n    clap .... x... ; rim ..x. ....  pan 20\n  }\n}\n";
        LineAction split = Assert.Single(LineActions.At(text, 3), a => a.Id == "line.split");
        Assert.Equal(["    clap .... x...", "    rim ..x. ....  pan 20"], split.NewLines);
        Assert.Equal("clap:....x... rim:..x.....@p20", Parser.Parse(LineActions.Apply(text, split), Corpus.Spec).Blocks[0].Parameters.Single(p => p.Name == "pattern").Value);
    }
}
