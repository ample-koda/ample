using Ample.Engine.Modules;
using Ample.Storage.Projects;

namespace Ample.Core.Tests;

/// <summary>
/// The Safe mode of live plugins is kept in .ample/project.json (<c>settings.safePluginMode</c>): written only
/// when on, so an old project loads with the default and is not changed on disk until it is saved.
/// </summary>
public sealed class ProjectSafePluginModeFileTests : IDisposable
{
    private readonly string folder = Directory.CreateTempSubdirectory("ample-project-safe-").FullName;

    public void Dispose()
    {
        try
        {
            Directory.Delete(folder, true);
        }
        catch (IOException)
        {
            // a locked file on Windows must not fail the run
        }
    }

    [Fact]
    public void The_default_is_off_and_nothing_is_written_for_it()
    {
        ProjectManifest plain = ProjectFile.CreateNew(Guid.NewGuid(), "p", DateTimeOffset.UtcNow, 1);
        Assert.False(plain.Settings.SafePluginMode);
        Assert.DoesNotContain("safePluginMode", ProjectFile.Serialize(plain), StringComparison.Ordinal);
    }

    [Fact]
    public void An_old_settings_file_without_the_field_loads_with_the_default_and_writes_back_the_same()
    {
        ProjectManifest plain = ProjectFile.CreateNew(Guid.NewGuid(), "p", DateTimeOffset.UtcNow, 1);
        string old = ProjectFile.Serialize(plain);   // a file as an AMPLE without the field wrote it
        ProjectManifest back = ProjectFile.Parse(old);
        Assert.False(back.Settings.SafePluginMode);
        Assert.Equal(old, ProjectFile.Serialize(back));
    }

    [Fact]
    public void The_setting_round_trips_and_the_engine_reads_it_from_the_folder()
    {
        ProjectManifest plain = ProjectFile.CreateNew(Guid.NewGuid(), "p", DateTimeOffset.UtcNow, 1);
        ProjectManifest safe = plain with { Settings = plain.Settings with { SafePluginMode = true } };
        string json = ProjectFile.Serialize(safe);
        Assert.Contains("safePluginMode", json, StringComparison.Ordinal);
        Assert.True(ProjectFile.Parse(json).Settings.SafePluginMode);
        Assert.Equal(json, ProjectFile.Serialize(ProjectFile.Parse(json)));
        Directory.CreateDirectory(Path.Combine(folder, ProjectLayout.AmpleFolder));
        File.WriteAllText(Path.Combine(folder, ProjectLayout.AmpleFolder, ProjectLayout.ProjectFile), json);
        Assert.True(ModuleService.ProjectSafePluginModeAt(folder));
        Assert.False(ModuleService.ProjectSafePluginModeAt(Path.Combine(folder, "nowhere")));
    }

    [Fact]
    public void A_value_that_is_not_true_reads_as_off()
    {
        ProjectManifest plain = ProjectFile.CreateNew(Guid.NewGuid(), "p", DateTimeOffset.UtcNow, 1);
        ProjectManifest safe = plain with { Settings = plain.Settings with { SafePluginMode = true } };
        string json = ProjectFile.Serialize(safe);
        string text = json.Replace("\"safePluginMode\": true", "\"safePluginMode\": \"yes\"", StringComparison.Ordinal)
            .Replace("\"safePluginMode\":true", "\"safePluginMode\":\"yes\"", StringComparison.Ordinal);
        Assert.NotEqual(json, text);
        Assert.False(ProjectFile.Parse(text).Settings.SafePluginMode);
    }
}
