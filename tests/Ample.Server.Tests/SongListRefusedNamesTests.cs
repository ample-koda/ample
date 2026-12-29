namespace Ample.Server.Tests;

/// <summary>A song name with a character the project paths refuse is not listed, so it cannot be the first song the web Studio tries to open (security finding 252).</summary>
public sealed class SongListRefusedNamesTests
{
    [Theory]
    [InlineData("Why?.amplet", false)]
    [InlineData("a<b.amplet", false)]
    [InlineData("sub/pipe|.amplet", false)]
    [InlineData("demo.amplet", true)]
    [InlineData("sub/demo.amplet", true)]
    public void Only_names_the_project_paths_accept_are_listed(string relative, bool listed)
    {
        Assert.Equal(listed, DocumentsApi.IsOpenable(relative));
    }
}
