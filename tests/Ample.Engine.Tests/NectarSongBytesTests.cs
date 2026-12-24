using Ample.Engine.Engine;
using Ample.Language;

namespace Ample.Core.Tests;

/// <summary>
/// The song of the "switching back" tests (spec-tests/nectar/switch-song.amplet) builds without a finding, and to the same bytes in two projects that share nothing: so a difference
/// that the web spec or the Studio test finds is one of the Studio, not of the build.
/// </summary>
public sealed class NectarSongBytesTests
{
    [Fact]
    public async Task The_song_made_in_Nectar_is_whole_and_builds_to_the_same_bytes_in_another_project()
    {
        string text = await File.ReadAllTextAsync(Path.Combine(global::Ample.Testing.RepoRoot.Folder, "spec-tests", "nectar", "switch-song.amplet"));
        Assert.DoesNotContain(EngineRig.Parse(text).Diagnostics, d => d.Severity is Severity.Error or Severity.Warning);
        List<string> sounds = [];
        for (int i = 0; i < 2; i++)
        {
            using EngineRig rig = await EngineRig.CreateAsync();
            BuildReport report = await rig.Engine.BuildAsync(EngineRig.Parse(text));
            Assert.All(report.Blocks, b => Assert.Equal("rendered", b.Status));
            sounds.Add(rig.MasterSha(report));
        }

        Assert.Equal(sounds[0], sounds[1]);
    }
}
