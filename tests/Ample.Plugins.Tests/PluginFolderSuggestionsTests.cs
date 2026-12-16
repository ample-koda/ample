using Ample.Plugins.Standard;

namespace Ample.Plugins.Tests;

/// <summary>The plugin folders this computer offers as choices.</summary>
public sealed class PluginFolderSuggestionsTests
{
    [Fact]
    public void The_plugin_paths_of_a_reaper_ini_are_read_and_nothing_else()
    {
        const string Ini = "[REAPER]\r\nvstpath64=C:\\Plugins\\One;D:\\Two\r\nvst3path=\"E:\\Three\"\r\nprojecttemplate=C:\\Secret\r\nclap_path=F:\\Four\r\n";
        Assert.Equal([@"C:\Plugins\One", @"D:\Two", @"E:\Three", @"F:\Four"], PluginFolderSuggestions.ReaperPaths(Ini));
    }

    [Fact]
    public void Only_existing_absolute_folders_are_kept_once()
    {
        string folder = Path.Combine(Path.GetTempPath(), "ample-fs-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(folder);
        try
        {
            IReadOnlyList<PluginFolderSuggestions.Suggestion> kept = PluginFolderSuggestions.Filter(
            [
                new(folder, "first"), new(folder.ToUpperInvariant(), "again"), new(Path.Combine(folder, "missing"), "gone"), new("relative", "relative"), new(string.Empty, "empty"),
            ]);
            Assert.Equal(["first"], kept.Select(k => k.Source));
        }
        finally
        {
            Directory.Delete(folder, true);
        }
    }
}
