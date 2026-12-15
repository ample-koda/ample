using Ample.Storage.Projects;

namespace Ample.Core.Tests;

public sealed class ParameterUiSettingsTests
{
    [Fact]
    public void The_display_lines_of_a_project_are_written_and_read_back_and_nothing_is_written_without_them()
    {
        ProjectManifest manifest = ProjectFile.CreateNew(Guid.NewGuid(), "x", DateTimeOffset.UnixEpoch, null);
        Assert.DoesNotContain("parameterUi", ProjectFile.Serialize(manifest), StringComparison.Ordinal);
        ProjectManifest with = manifest with
        {
            Settings = manifest.Settings with { ParameterUi = new Dictionary<string, string> { ["a.b/decay"] = "fader color \"#ff8800\"" } },
        };
        string json = ProjectFile.Serialize(with);
        Assert.Equal("fader color \"#ff8800\"", ProjectFile.Parse(json).Settings.ParameterUi["a.b/decay"]);
        Assert.Equal(json, ProjectFile.Serialize(ProjectFile.Parse(json)));
    }
}
