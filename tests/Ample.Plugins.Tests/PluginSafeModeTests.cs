using Ample.Plugins.Standard;
using Ample.Storage.Projects;

namespace Ample.Plugins.Tests;

/// <summary>
/// Safe mode of live plugins is a project setting (<c>safePluginMode</c>): the adaptive lead is the default, Safe
/// mode keeps the fixed lead. Fails on main: the env variable decided, and adaptive was off.
/// </summary>
[Trait("Category", "Plugins")]
[Collection("Plugin lead environment (process-wide AMPLE_PLUGIN_LEAD)")]
public sealed class PluginSafeModeTests : IDisposable
{
    private readonly string root = Directory.CreateTempSubdirectory("ample-safe-mode-").FullName;

    public void Dispose()
    {
        try
        {
            Directory.Delete(root, true);
        }
        catch (IOException)
        {
            // a locked file on Windows must not fail the run
        }
    }

    private void Write(bool safe)
    {
        ProjectManifest plain = ProjectFile.CreateNew(Guid.NewGuid(), "p", DateTimeOffset.UtcNow, 1);
        Directory.CreateDirectory(Path.Combine(root, ProjectLayout.AmpleFolder));
        File.WriteAllText(Path.Combine(root, ProjectLayout.AmpleFolder, ProjectLayout.ProjectFile), ProjectFile.Serialize(plain with { Settings = plain.Settings with { SafePluginMode = safe } }));
    }

    private static int LeadBlocksOfTwinFor(string project)
    {
        using FakePluginBlocks fake = new(gated: true);
        using PluginLiveInstrument twin = PluginLiveInstrument.Over("fake", _ => fake, [], 1 << 22, PluginLiveInstrument.LeadFramesFor(project));
        return twin.LeadBlocks;
    }

    [Fact]
    public void A_project_without_the_setting_gets_the_adaptive_lead()
    {
        Write(safe: false);
        Assert.Equal(Math.Max(1, PluginLiveInstrument.DeviceBufferFrames), PluginLiveInstrument.LeadFramesFor(root));
        Assert.True(LeadBlocksOfTwinFor(root) > 0, "the twin did not use the adaptive lead");
        Assert.True(LeadBlocksOfTwinFor(string.Empty) > 0, "no project folder: the default holds");   // the folder of a song outside a project
    }

    [Fact]
    public void Safe_mode_gives_the_fixed_lead_of_blocks_of_512_and_8192_frames()
    {
        Write(safe: true);
        Assert.Equal(0, PluginLiveInstrument.LeadFramesFor(root));
        Assert.Equal(0, LeadBlocksOfTwinFor(root));   // LeadBlocks 0 is the fixed path: block 512, 8192 frames ahead
    }

    [Fact]
    public void The_environment_variable_of_the_opt_in_no_longer_decides()
    {
        Write(safe: false);
        string? before = Environment.GetEnvironmentVariable("AMPLE_PLUGIN_LEAD");
        try
        {
            Environment.SetEnvironmentVariable("AMPLE_PLUGIN_LEAD", "fixed");
            Assert.True(PluginLiveInstrument.LeadFramesFor(root) > 0);
        }
        finally
        {
            Environment.SetEnvironmentVariable("AMPLE_PLUGIN_LEAD", before);
        }
    }
}
