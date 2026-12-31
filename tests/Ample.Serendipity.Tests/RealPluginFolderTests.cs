using System.IO;

namespace Ample.Serendipity.Tests;

public sealed class RealPluginFolderTests : IDisposable
{
    private readonly string folder = Path.Combine(Path.GetTempPath(), "ample-real-folder-" + Guid.NewGuid().ToString("N"));

    public RealPluginFolderTests()
    {
        Directory.CreateDirectory(Path.Combine(folder, "Two.vst3", "Contents", "x86_64-win"));
        Directory.CreateDirectory(Path.Combine(folder, "old"));
        foreach (string file in new[] { One, Two, Old, Path.Combine(folder, "old", "helper.dll") }) File.WriteAllText(file, "x");
    }

    private string One => Path.Combine(folder, "One.clap");

    private string Two => Path.Combine(folder, "Two.vst3", "Contents", "x86_64-win", "Two.vst3");

    private string Old => Path.Combine(folder, "old", "Old.dll");

    public void Dispose() => Directory.Delete(folder, true);

    [Fact]
    public void All_loaded_names_none() => Assert.Empty(RealPluginFolder.NotLoaded(folder, ["Old.dll", "Two.vst3"], [One, Two, Old]));

    [Fact]
    public void A_file_that_the_scan_left_out_is_named() => Assert.Equal(["One.clap"], RealPluginFolder.NotLoaded(folder, [], [Two]));

    [Fact]
    public void A_folder_plugin_that_the_scan_left_out_is_named_once() => Assert.Equal(["Two.vst3"], RealPluginFolder.NotLoaded(folder, ["Two.vst3"], [One]));

    [Fact]
    public void A_required_plugin_is_named_when_it_is_not_loaded_or_not_there() =>
        Assert.Equal(["Old.dll", "Gone.clap"], RealPluginFolder.NotLoaded(folder, ["Old.dll", "Gone.clap"], [One, Two]));
}
