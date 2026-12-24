namespace Ample.Setup.Tests;

/// <summary>VLC_PLUGIN_PATH of the user: the repair adds AMPLE's folder at the end and keeps what another program put there.</summary>
public class VlcPathValueTests
{
    private const string Ours = @"C:\Users\name\AppData\Local\Programs\AMPLE\msi\vlc-plugin\plugins";

    [Theory]
    [InlineData(null, Ours)]
    [InlineData("", Ours)]
    [InlineData(@"D:\other", @"D:\other;" + Ours)]
    [InlineData(@"D:\other;", @"D:\other;" + Ours)]
    [InlineData(@"D:\a;" + Ours + @";D:\b", @"D:\a;" + Ours + @";D:\b")]
    [InlineData(@"D:\a;C:\USERS\NAME\APPDATA\LOCAL\PROGRAMS\AMPLE\MSI\VLC-PLUGIN\PLUGINS\", @"D:\a;C:\USERS\NAME\APPDATA\LOCAL\PROGRAMS\AMPLE\MSI\VLC-PLUGIN\PLUGINS\")]
    [InlineData("\"" + Ours + "\"", "\"" + Ours + "\"")]
    public void The_folder_is_added_once_at_the_end_and_other_folders_stay(string? before, string after)
    {
        Assert.Equal(after, VlcPathValue.Added(before!, Ours));
        Assert.True(VlcPathValue.Holds(after, Ours));
    }

    [Theory]
    [InlineData(Ours + "x")]
    [InlineData(@"C:\Users\name\AppData\Local\Programs\AMPLE\msi\vlc-plugin")]
    public void A_folder_that_only_starts_like_ours_does_not_count(string value)
    {
        Assert.False(VlcPathValue.Holds(value, Ours));
    }
}
