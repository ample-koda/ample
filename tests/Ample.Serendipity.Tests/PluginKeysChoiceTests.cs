using System.IO;
using Ample.Engine.Modules;
using Ample.Serendipity.MidiLive;
using Ample.Storage.Projects;

namespace Ample.Serendipity.Tests;

/// <summary>M25: the choice "Plugins on the keys" of a project. It sits in one collection: the open project is one for the process.</summary>
[Collection("Plugins on the keys (one open project per process)")]
public sealed class PluginKeysChoiceTests : IDisposable
{
    private readonly string folder = Directory.CreateTempSubdirectory("ample-plugin-keys-").FullName;

    public void Dispose()
    {
        PluginKeysChoice.Project = null;
        PluginKeysChoice.Forget(folder);
        Directory.Delete(folder, recursive: true);
    }

    private void Write(string json)
    {
        Directory.CreateDirectory(Path.Combine(folder, ProjectLayout.AmpleFolder));
        File.WriteAllText(Path.Combine(folder, ProjectLayout.AmpleFolder, ProjectLayout.ProjectFile), json);
    }

    [Fact]
    public void An_old_project_shares_and_is_not_changed_and_the_choice_round_trips()
    {
        ProjectManifest plain = ProjectFile.CreateNew(Guid.NewGuid(), "p", DateTimeOffset.UtcNow, 1);
        string old = ProjectFile.Serialize(plain);
        Assert.DoesNotContain("pluginKeys", old, StringComparison.Ordinal);
        Assert.Equal(ProjectPluginKeys.Shared, ProjectFile.Parse(old).Settings.PluginKeys);
        Assert.Equal(old, ProjectFile.Serialize(ProjectFile.Parse(old)));
        string own = ProjectFile.Serialize(plain with { Settings = plain.Settings with { PluginKeys = ProjectPluginKeys.Own } });
        Write(own);
        Assert.Equal(ProjectPluginKeys.Own, ModuleService.ProjectPluginKeysAt(folder));
        string wrong = own.Replace("\"own\"", "\"both\"", StringComparison.Ordinal);
        Assert.NotEqual(own, wrong);
        Assert.Equal(ProjectPluginKeys.Shared, ProjectFile.Parse(wrong).Settings.PluginKeys);
        Assert.Equal(ProjectPluginKeys.Shared, ModuleService.ProjectPluginKeysAt(Path.Combine(folder, "nowhere")));
    }

    [Fact]
    public void The_window_of_the_project_settings_keeps_what_it_does_not_ask()
    {
        ProjectSettings own = ProjectSettings.Default with { PluginKeys = ProjectPluginKeys.Own };
        Assert.Equal(ProjectPluginKeys.Own, ProjectSettingsRules.ToForm(own).PluginKeys);
        Assert.Equal(ProjectPluginKeys.Own, ProjectSettingsRules.Apply(own, ProjectSettingsRules.ToForm(own) with { PluginKeys = null }).Settings!.PluginKeys);
        Assert.Equal(ProjectPluginKeys.Shared, ProjectSettingsRules.Apply(own, ProjectSettingsRules.ToForm(own) with { PluginKeys = "both" }).Settings!.PluginKeys);
    }

    // five quick toggles: own, shared, own, shared, own; the first write is under way, the ones in between are never written
    [Fact]
    public async Task Of_quick_toggles_the_last_one_counts_and_is_written()
    {
        List<string> written = [], told = [];
        TaskCompletionSource go = new(TaskCreationOptions.RunContinuationsAsynchronously);
        PluginKeysChoice.Project = () => (folder, async value =>
        {
            written.Add(value);
            await go.Task;
        }
        );
        void Hear(string root) => told.Add(PluginKeysChoice.Of(root));
        PluginKeysChoice.Changed += Hear;
        try
        {
            for (int i = 0; i < 5; i++) Assert.True(PluginKeysChoice.Toggle());
            Assert.Equal(["own", "shared", "own", "shared", "own"], told);
            go.SetResult();
            await PluginKeysChoice.Saving;
            Assert.Equal(ProjectPluginKeys.Own, written[^1]);
            Assert.DoesNotContain(ProjectPluginKeys.Shared, written);
            Assert.Equal("Plugins on the keys: own copy.", PluginKeysChoice.LineOf(ProjectPluginKeys.Own));
        }
        finally
        {
            PluginKeysChoice.Changed -= Hear;
        }
    }

    [Fact]
    public async Task A_choice_that_cannot_be_written_still_counts_and_says_so()
    {
        List<string> said = [];
        PluginKeysChoice.Project = () => (folder, _ => throw new IOException("the disk is full"));
        void Hear(string line) => said.Add(line);
        PluginKeysChoice.NotSaved += Hear;
        try
        {
            Assert.True(PluginKeysChoice.Set(ProjectPluginKeys.Own));
            await PluginKeysChoice.Saving;
            Assert.Equal(ProjectPluginKeys.Own, PluginKeysChoice.Of(folder));
            Assert.Equal(["Plugins on the keys was not saved in the project: the disk is full"], said);
        }
        finally
        {
            PluginKeysChoice.NotSaved -= Hear;
        }
    }

    // the main window asks at its start, before its project is open: session! there closed the start with an error (2026-12-24)
    [Fact]
    public void The_window_never_takes_the_project_for_granted_in_a_piece_that_is_wired_at_the_start()
    {
        string[] allowed = ["MainWindow.TemplateShots.cs", "MainWindow.xaml.cs"];   // a picture of an open song; the first song of a project that was just opened
        string source = Path.Combine(global::Ample.Testing.RepoRoot.Folder, "src", "Ample.Serendipity");
        IEnumerable<string> found = Directory.EnumerateFiles(source, "MainWindow*.cs")
            .Where(f => File.ReadAllText(f).Contains("session!.", StringComparison.Ordinal)).Select(f => Path.GetFileName(f)!);
        Assert.Empty(found.Except(allowed));
    }

    [Fact]
    public void Without_a_project_there_is_nothing_to_choose()
    {
        PluginKeysChoice.Project = null;
        Assert.False(PluginKeysChoice.Toggle());
        Assert.False(PluginKeysChoice.IsOwn);
        PluginKeysChoice.Project = () => null;   // the window is there and its project is not open yet, or was closed
        Assert.False(PluginKeysChoice.IsOwn);
        Assert.False(PluginKeysChoice.Toggle());
        PluginKeysChoice.Project = () => (folder, _ => Task.CompletedTask);
        Assert.False(PluginKeysChoice.IsOwn);
        Assert.True(PluginKeysChoice.Toggle());
        Assert.True(PluginKeysChoice.IsOwn);
        PlaybackSettings settings = new() { NewProjectPluginKeys = "both" };
        settings.Normalize();
        Assert.Equal(ProjectPluginKeys.Shared, settings.NewProjectPluginKeys);
    }
}
