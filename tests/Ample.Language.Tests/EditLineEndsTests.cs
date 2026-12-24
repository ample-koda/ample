namespace Ample.Language.Tests;

/// <summary>An edit keeps the line ends of the text (<see cref="Edits.Apply"/>): every line its own, and a new line that of the place it comes in at.</summary>
public sealed class EditLineEndsTests
{
    [Theory]
    [InlineData("a\r\nb\r\nc", 2, 1, 2, 2, "x\ny", "a\r\nx\r\ny\r\nc")]
    [InlineData("a\r\nb\r\nc", 2, 1, 3, 1, "", "a\r\nc")]
    [InlineData("a\r\nb\nc\r\n", 1, 2, 1, 2, "\nx", "a\r\nx\r\nb\nc\r\n")]
    [InlineData("a\r\nb\nc\r\n", 2, 2, 2, 2, "\nx", "a\r\nb\nx\nc\r\n")]
    [InlineData("a\r\nb", 2, 2, 2, 2, "\r\nx", "a\r\nb\r\nx")]
    [InlineData("a\r\nb\r\n", 9, 1, 9, 1, "x\n", "a\r\nb\r\nx\r\n")]
    [InlineData("a\nb\n", 1, 2, 1, 2, "\r\nx", "a\nx\nb\n")]
    [InlineData("a", 1, 2, 1, 2, "\nx", "a\nx")]
    [InlineData("a\r", 1, 1, 1, 2, "x", "x\r")]
    public void A_line_keeps_its_end_and_a_new_line_takes_that_of_its_place(string text, int line, int col, int endLine, int endCol, string added, string expected) =>
        Assert.Equal(expected, Edits.Apply(text, [new TextEdit(line, col, endLine, endCol, added)]));

    [Fact]
    public void Two_edits_of_one_text_land_where_they_are_named()
    {
        Assert.Equal("1\r\nb\r\n3\r\nd", Edits.Apply("a\r\nb\r\nc\r\nd", [new TextEdit(1, 1, 1, 2, "1"), new TextEdit(3, 1, 3, 2, "3")]));
    }
}
