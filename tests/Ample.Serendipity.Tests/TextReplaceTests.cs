namespace Ample.Serendipity.Tests;

/// <summary>Find and replace in a text: next match with wrap-around, the matches, and replace-all.</summary>
public sealed class TextReplaceTests
{
    [Theory]
    [InlineData("a cat and a cat", "cat", 0, false, 2)]
    [InlineData("a cat and a cat", "cat", 3, false, 12)]
    [InlineData("a cat and a cat", "cat", 13, false, 2)]   // nothing after 13: round to the first
    [InlineData("a cat and a cat", "CAT", 0, false, 2)]
    [InlineData("a cat and a cat", "CAT", 0, true, -1)]
    [InlineData("a cat", "dog", 0, false, -1)]
    [InlineData("a cat", "", 0, false, -1)]
    [InlineData("", "cat", 0, false, -1)]
    [InlineData("a cat", "cat", 999, false, 2)]   // a start behind the text is clamped
    [InlineData("a cat", "cat", -5, false, 2)]
    public void The_next_match_wraps_round_to_the_start(string text, string find, int from, bool matchCase, int expected) =>
        Assert.Equal(expected, TextReplace.FindNext(text, find, from, matchCase));

    [Fact]
    public void A_match_that_starts_before_the_position_but_is_cut_by_it_is_found_after_the_wrap()
    {
        Assert.Equal(3, TextReplace.FindNext("abcabc", "abc", 1, false));   // the one at 3 comes first
        Assert.Equal(0, TextReplace.FindNext("abcabc", "abc", 4, false));   // none after 4: the first one
    }

    [Fact]
    public void Matches_do_not_overlap()
    {
        Assert.Equal([0, 2], TextReplace.Matches("aaaa", "aa", true));
        Assert.Equal([0, 3], TextReplace.Matches("abcabc", "abc", true));
        Assert.Empty(TextReplace.Matches("abc", "", true));
    }

    [Theory]
    [InlineData("tempo 100  tempo 100", "100", "120", true, "tempo 120  tempo 120", 2)]
    [InlineData("Lead lead LEAD", "lead", "pad", false, "pad pad pad", 3)]
    [InlineData("Lead lead LEAD", "lead", "pad", true, "Lead pad LEAD", 1)]
    [InlineData("aaaa", "aa", "b", true, "bb", 2)]
    [InlineData("abc", "b", "", true, "ac", 1)]              // a replacement may be empty
    [InlineData("abc", "x", "y", true, "abc", 0)]
    [InlineData("a.b", ".", "$1\\n", true, "a$1\\nb", 1)]     // the replacement is literal: no pattern, no group
    public void Replace_all_changes_every_match_and_takes_the_replacement_literally(string text, string find, string replacement, bool matchCase, string expected, int count)
    {
        (string result, int made) = TextReplace.ReplaceAll(text, find, replacement, matchCase);
        Assert.Equal(expected, result);
        Assert.Equal(count, made);
    }

    [Fact]
    public void A_text_with_very_many_matches_is_bounded_so_the_window_cannot_freeze()
    {
        string text = new('a', TextReplace.MaxMatches + 500);
        Assert.Equal(TextReplace.MaxMatches, TextReplace.Matches(text, "a", true).Count);
        (string result, int made) = TextReplace.ReplaceAll(text, "a", "b", true);
        Assert.Equal(TextReplace.MaxMatches, made);
        Assert.Equal(TextReplace.MaxMatches, result.Count(c => c == 'b'));
    }
}
