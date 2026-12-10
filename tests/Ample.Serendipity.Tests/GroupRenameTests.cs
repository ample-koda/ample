namespace Ample.Serendipity.Tests;

/// <summary>B4: renaming a group of the board.</summary>
public sealed class GroupRenameTests
{
    private static readonly IReadOnlyList<BoardGroup> Two = [new("group-1", "Group 1", ["a", "b"]), new("group-2", "Drums", ["c", "d"])];

    [Fact]
    public void A_group_gets_the_trimmed_title_and_its_members_stay()
    {
        (IReadOnlyList<BoardGroup>? next, string? error) = BlockGroups.Rename(Two, "group-1", "  Bass line  ");
        Assert.Null(error);
        Assert.Equal("Bass line", next![0].Title);
        Assert.Equal(["a", "b"], next[0].Members);
        Assert.Equal(Two[1], next[1]);
    }

    [Theory]
    [InlineData("")]
    [InlineData("   ")]
    [InlineData("drums")]
    public void An_empty_title_or_one_that_another_group_has_is_refused(string title) => Assert.Null(BlockGroups.Rename(Two, "group-1", title).Groups);

    [Fact]
    public void A_too_long_title_a_gone_group_and_control_characters_are_handled()
    {
        Assert.Null(BlockGroups.Rename(Two, "group-1", new string('x', BlockGroups.MaxTitle + 1)).Groups);
        Assert.Null(BlockGroups.Rename(Two, "group-9", "ok").Groups);
        Assert.Equal("ab", BlockGroups.Rename(Two, "group-1", "a\r\nb").Groups![0].Title);
        Assert.Equal("Group 1", BlockGroups.Rename(Two, "group-1", "Group 1").Groups![0].Title);   // its own title is fine
    }
}
