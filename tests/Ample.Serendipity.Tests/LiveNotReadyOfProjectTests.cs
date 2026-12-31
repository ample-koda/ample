using System.IO;
using Ample.Audio.Streaming;
using Ample.Storage.Projects;

namespace Ample.Serendipity.Tests;

/// <summary>What Live does when a part is not ready in time reaches a live effect as the word of the project of its own chain.</summary>
public sealed class LiveNotReadyOfProjectTests : IDisposable
{
    private readonly string folder = Directory.CreateTempSubdirectory("ample-live-not-ready-").FullName;

    public void Dispose()
    {
        try { Directory.Delete(folder, true); }
        catch (IOException) { /* left in the temp folder */ }
    }

    private string Project(string name, string? choice)
    {
        string root = Path.Combine(folder, name);
        Directory.CreateDirectory(Path.Combine(root, ProjectLayout.AmpleFolder));
        ProjectManifest made = ProjectFile.CreateNew(Guid.NewGuid(), name, DateTimeOffset.UtcNow, 1);
        if (choice is not null) made = made with { Settings = made.Settings with { LiveNotReady = choice } };
        File.WriteAllText(Path.Combine(root, ProjectLayout.AmpleFolder, ProjectLayout.ProjectFile), ProjectFile.Serialize(made));
        return root;
    }

    [Fact]
    public void Two_projects_in_one_process_each_give_their_own_word()
    {
        string waits = Project("waits", ProjectLiveNotReady.Wait), inexact = Project("inexact", ProjectLiveNotReady.Inexact), plain = Project("plain", null);
        Func<string, string> values = name => name == "gain" ? "3 dB" : string.Empty;
        Assert.Equal(LiveNotReady.Wait, LiveNotReady.Of(FuseChainHost.ValuesFor(values, waits)));
        Assert.Equal(LiveNotReady.Inexact, LiveNotReady.Of(FuseChainHost.ValuesFor(values, inexact)));
        Assert.Equal(LiveNotReady.Dry, LiveNotReady.Of(FuseChainHost.ValuesFor(values, plain)));   // a project without the setting
        Assert.Equal(LiveNotReady.Wait, LiveNotReady.Of(FuseChainHost.ValuesFor(values, waits)));   // the other projects did not change it
        Assert.Equal("3 dB", FuseChainHost.ValuesFor(values, inexact)("gain"));
    }

    // a take through a twin, a test: no project folder, so nothing is said and the effect is exact
    [Fact]
    public void Without_a_project_folder_nothing_is_said()
    {
        Func<string, string> values = _ => string.Empty;
        Assert.Same(values, FuseChainHost.ValuesFor(values, null));
        Assert.Equal(LiveNotReady.Wait, LiveNotReady.Of(FuseChainHost.ValuesFor(values, null)));
    }

    // a change through any door (the settings of the Studio, the server, a hand) is in the file: it is read again after at most a second, and not at every effect
    [Fact]
    public void A_change_of_the_file_reaches_the_next_effect_within_the_time_it_is_kept()
    {
        string root = Project("changes", ProjectLiveNotReady.Wait);
        Assert.Equal(ProjectLiveNotReady.Wait, FuseChainHost.NotReadyOf(root));
        string file = Path.Combine(root, ProjectLayout.AmpleFolder, ProjectLayout.ProjectFile);
        ProjectManifest now = ProjectFile.Load(file);
        File.WriteAllText(file, ProjectFile.Serialize(now with { Settings = now.Settings with { LiveNotReady = ProjectLiveNotReady.Inexact } }));
        Assert.Equal(ProjectLiveNotReady.Wait, FuseChainHost.NotReadyOf(root));   // kept: the file is not read at every effect
        Assert.True(SpinWait.SpinUntil(() => FuseChainHost.NotReadyOf(root) == ProjectLiveNotReady.Inexact, FuseChainHost.NotReadyKeptMs + 2000));
    }
}
