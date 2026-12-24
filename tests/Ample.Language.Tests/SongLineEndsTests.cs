namespace Ample.Language.Tests;

/// <summary>An edit that works on the lines of a song keeps the line ends of the song (<see cref="SongLineEnds"/>).</summary>
public sealed class SongLineEndsTests
{
    [Theory]
    [InlineData("a\nb\n", "a\nnew\nb\n", "a\nnew\nb\n")]
    [InlineData("a\r\nb\r\n", "a\nnew\nb\n", "a\r\nnew\r\nb\r\n")]
    [InlineData("a\r\nb\nc\r\nd\n", "a\nb\nnew\nc\nd\n", "a\r\nb\nnew\r\nc\r\nd\n")]
    [InlineData("a\nb\r\nc\nd\r\n", "a\nx\nc\ny\nd\n", "a\nx\r\nc\ny\r\nd\r\n")]
    [InlineData("a\nb\r\nc", "a\nb\nc\nnew\n", "a\nb\r\nc\r\nnew\r\n")]
    [InlineData("a\nb\r\nb\nc\r\n", "a\nb\nc\n", "a\nb\r\nc\r\n")]
    [InlineData("a\r\nb\n", "", "")]
    public void A_line_that_stays_keeps_its_end_and_a_new_line_takes_the_end_of_the_song(string old, string next, string expected)
    {
        Assert.Equal(expected, SongLineEnds.Like(old, next));
        Assert.Equal(expected, SongLineEnds.Keep(old, _ => SongEditResult.Of(next)).Text);
        Assert.Equal(SongLineEnds.Plain(next), SongLineEnds.Plain(expected));
    }

    [Fact]
    public void An_edit_that_changes_nothing_gives_the_very_same_text_and_a_refusal_stays_one()
    {
        const string Mixed = "a\r\nb\nc\r\n";
        Assert.Same(Mixed, SongLineEnds.Keep(Mixed, t => SongEditResult.Of(t)).Text);
        Assert.Equal("no", SongLineEnds.Keep(Mixed, _ => SongEditResult.Refuse("no")).Error);
    }
}
