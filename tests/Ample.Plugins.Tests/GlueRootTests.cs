using Ample.Plugins.Standard;

namespace Ample.Plugins.Tests;

/// <summary>Where the Studio looks for the glue programs: the variable, then plugin-glue next to the program (the installed place), then the user's data folder.</summary>
[Collection("ProcessWide")]
public sealed class GlueRootTests : IDisposable
{
    private readonly string folder = Path.Combine(Path.GetTempPath(), "ample-gr-" + Guid.NewGuid().ToString("N"));
    private readonly string? beforeGlue = Environment.GetEnvironmentVariable("AMPLE_PLUGIN_GLUE");
    private readonly string? beforeFolders = Environment.GetEnvironmentVariable("AMPLE_PLUGIN_SCAN_FOLDERS");
    private readonly string nextToProgram = Path.Combine(AppContext.BaseDirectory, "plugin-glue");

    public GlueRootTests()
    {
        Directory.CreateDirectory(folder);
        Environment.SetEnvironmentVariable("AMPLE_PLUGIN_SCAN_FOLDERS", Path.Combine(folder, "folders.json"));
        Environment.SetEnvironmentVariable("AMPLE_PLUGIN_GLUE", null);
    }

    public void Dispose()
    {
        Environment.SetEnvironmentVariable("AMPLE_PLUGIN_GLUE", beforeGlue);
        Environment.SetEnvironmentVariable("AMPLE_PLUGIN_SCAN_FOLDERS", beforeFolders);
        if (Directory.Exists(nextToProgram) && Directory.GetFileSystemEntries(nextToProgram).Length == 0)
        {
            Directory.Delete(nextToProgram);
        }

        Directory.Delete(folder, true);
    }

    [Fact]
    public void The_glue_is_looked_for_next_to_the_program_before_the_data_folder()
    {
        Assert.False(Directory.Exists(nextToProgram), "the test folder must not hold a plugin-glue folder before the test");
        string dataFolder = Path.Combine(folder, "plugin-glue");
        Assert.Equal(dataFolder, ForeignPlugins.GlueRoot);

        Directory.CreateDirectory(Path.Combine(nextToProgram, "x64"));
        Assert.Equal(nextToProgram, ForeignPlugins.GlueRoot);

        string custom = Path.Combine(folder, "custom");
        Environment.SetEnvironmentVariable("AMPLE_PLUGIN_GLUE", custom);
        Assert.Equal(custom, ForeignPlugins.GlueRoot);
        Directory.Delete(nextToProgram, true);
    }
}
