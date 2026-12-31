using Ample.Plugins.Standard;

namespace Ample.Plugins.Tests;

/// <summary>The machine switch of plugin support lives in the folders file; on unless the file says off.</summary>
[Collection("ProcessWide")]
public sealed class MachineSwitchTests : IDisposable
{
    private readonly string folder = Path.Combine(Path.GetTempPath(), "ample-ms-" + Guid.NewGuid().ToString("N"));
    private readonly string? before = Environment.GetEnvironmentVariable("AMPLE_PLUGIN_SCAN_FOLDERS");

    public MachineSwitchTests()
    {
        Directory.CreateDirectory(folder);
        Environment.SetEnvironmentVariable("AMPLE_PLUGIN_SCAN_FOLDERS", Path.Combine(folder, "folders.json"));
    }

    public void Dispose()
    {
        Environment.SetEnvironmentVariable("AMPLE_PLUGIN_SCAN_FOLDERS", before);
        Directory.Delete(folder, true);
    }

    [Fact]
    public void Plugin_support_is_on_when_the_file_says_nothing_and_off_when_it_says_so()
    {
        Assert.True(ForeignPlugins.FileEnabled());
        ForeignPlugins.SetMachineEnabled(false);
        Assert.False(ForeignPlugins.FileEnabled());
        ForeignPlugins.SetMachineEnabled(true);
        Assert.True(ForeignPlugins.FileEnabled());
    }

    [Fact]
    public void Writing_the_folders_keeps_the_switch_and_the_switch_keeps_the_folders()
    {
        ForeignPlugins.SetMachineEnabled(false);
        ForeignPlugins.SetFolders([folder]);
        Assert.Throws<ArgumentException>(() => ForeignPlugins.SetFolders([folder, "Home\\Plugins"]));
        Assert.Equal([folder], ForeignPlugins.Folders());   // nothing was saved, so nothing was lost
        Assert.False(ForeignPlugins.FileEnabled());
        ForeignPlugins.SetMachineEnabled(true);
        Assert.Equal([folder], ForeignPlugins.Folders());
    }
}
