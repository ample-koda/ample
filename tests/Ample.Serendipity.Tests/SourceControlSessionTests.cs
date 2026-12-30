using System.IO;
using Ample.Core.Abstractions;
using Ample.Core.Tests.Serendipity;

namespace Ample.Serendipity.Tests;

/// <summary>What a session does with source control off, on and off again, on a real project; the choices are in a folder of the test.</summary>
public sealed class SourceControlSessionTests : IDisposable
{
    private readonly string folder = Directory.CreateTempSubdirectory("ample-sc-session-").FullName;

    private string Root => Path.Combine(folder, "project");

    private string HistoryFile => Path.Combine(Root, ".ample", "history.db");

    public void Dispose() => Directory.Delete(folder, true);

    [Fact]
    public async Task While_it_is_off_nothing_reads_or_makes_a_history_and_afterwards_the_history_is_found_again()
    {
        using StudioSession session = await OpenAsync();
        Assert.False(session.SourceControl.IsOn);
        Assert.True(session.SourceControl.CanTurnOn);
        await RefusesAsync(session);
        Assert.False(File.Exists(HistoryFile));

        int told = 0;
        session.SourceControlChanged += () => told++;
        await session.TurnOnSourceControlAsync(new SourceControlSetup(session.SourceControlSystems.All[0], "First", false, null, null));
        Assert.Equal(1, told);
        Assert.True(session.SourceControl.IsOn);
        Assert.False(session.SourceControl.CheckpointOnSaveAll);
        Assert.Equal("First", Assert.Single((await session.ReadHistoryAsync()).Nodes).Message);
        await File.WriteAllTextAsync(Path.Combine(Root, "notes.txt"), "a note");
        Assert.Equal(new WorkingChange("notes.txt", WorkingChangeKind.Added), Assert.Single(await session.WorkingChangesAsync()));
        Assert.True(await session.CheckpointAsync("second"));
        Assert.Equal("a note", await session.SavedTextAsync("notes.txt"));

        session.TurnOffSourceControl();
        Assert.Equal(2, told);
        await RefusesAsync(session);
        await session.TurnOnSourceControlAsync(new SourceControlSetup(session.SourceControlSystems.All[0], "not used", true, null, null));
        Assert.Equal(["First", "second"], (await session.ReadHistoryAsync()).Nodes.Select(n => n.Message));
    }

    [Fact]
    public async Task A_step_that_fails_leaves_it_off()
    {
        using StudioSession session = await OpenAsync();
        ISourceControlProvider ample = session.SourceControlSystems.All[0];
        await Assert.ThrowsAsync<InvalidOperationException>(() =>
            session.TurnOnSourceControlAsync(new SourceControlSetup(ample, "First", true, Path.Combine(Root, "backups"), null)));
        Assert.False(File.Exists(HistoryFile));   // the folder is checked before anything is made
        using CancellationTokenSource stop = new();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() =>
            session.TurnOnSourceControlAsync(new SourceControlSetup(new StoppingSystem(stop), "First", true, null, null), null, stop.Token));
        Assert.False(session.SourceControl.IsOn);

        Directory.CreateDirectory(Path.Combine(folder, "home"));
        await File.WriteAllTextAsync(Path.Combine(folder, "home", "settings.json"), "{ broken");
        await Assert.ThrowsAsync<IOException>(() => session.TurnOnSourceControlAsync(new SourceControlSetup(ample, "First", true, null, null)));
        session.RefreshSourceControl();
        Assert.False(session.SourceControl.IsOn);
        Assert.True(session.SourceControl.CanTurnOn);
    }

    [Fact]
    public async Task A_project_that_was_copied_is_on_here_too_and_opening_and_looking_writes_nothing()
    {
        using (StudioSession session = await OpenAsync())
        {
            await session.TurnOnSourceControlAsync(new SourceControlSetup(session.SourceControlSystems.All[0], "First", false, null, null));
            await File.WriteAllTextAsync(Path.Combine(Root, "notes.txt"), "not in the history yet");
        }

        string copy = Path.Combine(folder, "copy"), other = Path.Combine(folder, "home-of-another-computer");
        foreach (string file in Files(Root))
        {
            string to = Path.Combine(copy, file);
            Directory.CreateDirectory(Path.GetDirectoryName(to)!);
            File.Copy(Path.Combine(Root, file), to);
        }

        string[] before = Contents(copy);
        using (StudioSession session = await StudioSession.OpenAsync(copy, global::Ample.Testing.RepoRoot.Folder))
        {
            session.SourceControlChoices = new SourceControlChoices(other);
            Assert.True(session.SourceControl.IsOn);
            Assert.True(session.SourceControl.CheckpointOnSaveAll);   // the preference of the first computer did not come along
            Assert.Equal("First", Assert.Single((await session.ReadHistoryAsync()).Nodes).Message);
            Assert.Equal("notes.txt", Assert.Single(await session.WorkingChangesAsync()).Path);
            Assert.Equal(before, Contents(copy));
            Assert.False(Directory.Exists(other));
            Assert.True(await session.CheckpointAsync("now the person acts"));
        }

        Assert.NotEqual(before, Contents(copy));
    }

    [Fact]
    public async Task A_broken_state_is_off_with_the_reason_and_turning_it_on_repairs_it_but_a_newer_one_stays()
    {
        string state = Path.Combine(Root, ".ample", "source-control.json");
        using StudioSession session = await OpenAsync();
        SourceControlSetup setup = new(session.SourceControlSystems.All[0], "First", true, null, null);
        await File.WriteAllTextAsync(state, "{ \"format\": 9, \"provider\": \"ample\" }");
        session.RefreshSourceControl();
        Assert.False(session.SourceControl.CanTurnOn);
        await Assert.ThrowsAsync<AmpleException>(() => session.TurnOnSourceControlAsync(setup));
        Assert.False(File.Exists(HistoryFile));   // refused before anything is made
        await File.WriteAllTextAsync(state, "not what AMPLE writes");
        session.RefreshSourceControl();
        Assert.Contains("cannot be used", session.SourceControl.Reason);
        Assert.Contains("cannot be used", (await Assert.ThrowsAsync<AmpleException>(() => session.CheckpointAsync("x"))).Message);
        await session.TurnOnSourceControlAsync(setup);
        Assert.True(session.SourceControl.IsOn);
    }

    // not the lock of the open project, nor the two files SQLite keeps next to a database while it is read
    private static IEnumerable<string> Files(string root) => Directory.EnumerateFiles(root, "*", SearchOption.AllDirectories).Select(f => Path.GetRelativePath(root, f).Replace('\\', '/'))
        .Where(f => !f.StartsWith(".ample/locks/", StringComparison.Ordinal) && !f.EndsWith("-shm", StringComparison.Ordinal) && !f.EndsWith("-wal", StringComparison.Ordinal))
        .Order(StringComparer.Ordinal);

    private static string[] Contents(string root) =>
        [.. Files(root).Select(f => f + " " + Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(File.ReadAllBytes(Path.Combine(root, f)))))];

    [Fact]
    public async Task Another_system_does_what_it_can_and_the_rest_is_refused()
    {
        using StudioSession session = await OpenAsync();
        FakeSourceControl fake = new();
        session.SourceControlSystems = new SourceControlProviders([new AmpleSourceControl(), fake]);
        await session.TurnOnSourceControlAsync(new SourceControlSetup(fake, "First", true, null, null));
        int changed = 0;
        session.HistoryChanged += () => changed++;
        Assert.True(await session.CheckpointAsync("some", ["song.amplet"]));
        Assert.Equal(["setup First", "checkpoint some: song.amplet"], fake.Calls);
        Assert.Equal(1, changed);
        Assert.Contains("Fake system cannot do this", (await Assert.ThrowsAsync<AmpleException>(() => session.PreviewPromoteAsync("garage"))).Message);
        await Assert.ThrowsAsync<AmpleException>(() => session.TagAsync("t", "main", string.Empty));
        await Assert.ThrowsAsync<AmpleException>(() => session.PlanDangerAsync(DangerRequest.DropLine("main")));
        await Assert.ThrowsAsync<AmpleException>(() => session.RestoreLineAsync("main", "x"));
        Assert.False(File.Exists(HistoryFile));   // AMPLE's own history is not touched

        session.TurnOffSourceControl();
        await session.TurnOnSourceControlAsync(new SourceControlSetup(session.SourceControlSystems.All[0], "First", true, null, null));
        Assert.Equal("garage", (await session.ReadHistoryAsync()).Current);   // the history of the system that is chosen now
        Assert.False(await session.CheckpointAsync("some", ["song.amplet"]));   // it can do it, and the file did not change
    }

    [Fact]
    public async Task A_feature_a_system_does_not_name_is_refused_also_when_its_code_is_there()
    {
        using StudioSession session = await OpenAsync();
        FakeSourceControl fake = new() { Features = SourceControlFeatures.None };
        session.SourceControlSystems = new SourceControlProviders([fake]);
        await session.TurnOnSourceControlAsync(new SourceControlSetup(fake, "First", true, null, null));
        Assert.Contains("Fake system cannot do this", (await Assert.ThrowsAsync<AmpleException>(() => session.CheckpointAsync("some", ["song.amplet"]))).Message);
        Assert.Equal(["setup First"], fake.Calls);
    }

    [Fact]
    public async Task A_project_that_becomes_a_copy_of_a_server_while_it_is_open_has_its_history_there()
    {
        using StudioSession session = await OpenAsync();
        await session.TurnOnSourceControlAsync(new SourceControlSetup(session.SourceControlSystems.All[0], "First", true, null, null));
        Assert.True(session.SourceControl.IsOn);
        session.Upstream = (_, _, _) => Task.CompletedTask;
        Assert.False(session.SourceControl.IsOn);
        Assert.False(session.SourceControl.CanTurnOn);
        Assert.Contains("on a server", (await Assert.ThrowsAsync<AmpleException>(() => session.CheckpointAsync("x"))).Message);
    }

    [Fact]
    public async Task Only_a_project_that_is_made_now_follows_the_choice_for_new_projects()
    {
        using (StudioSession first = await OpenAsync())
        {
            Assert.False(await first.StartNewProjectAsync());   // nobody chose it
            await first.TurnOnSourceControlAsync(new SourceControlSetup(first.SourceControlSystems.All[0], "First", true, null, true));
            first.TurnOffSourceControl();
        }

        using (StudioSession again = await OpenAsync())
        {
            Assert.False(await again.StartNewProjectAsync());
            Assert.False(again.SourceControl.IsOn);
        }

        using StudioSession other = await OpenAsync("other");
        Assert.False(other.SourceControl.IsOn);
        Assert.True(await other.StartNewProjectAsync());
        Assert.True(other.SourceControl.IsOn);
    }

    [Fact]
    public async Task The_preferences_can_be_changed_afterwards()
    {
        using StudioSession session = await OpenAsync();
        SourceControlPreferences wanted = new(false, null, true);
        Assert.Throws<AmpleException>(() => session.ChangeSourceControlPreferences(wanted));
        await session.TurnOnSourceControlAsync(new SourceControlSetup(session.SourceControlSystems.All[0], "First", true, null, null));
        session.ChangeSourceControlPreferences(wanted);
        Assert.False(session.SourceControl.CheckpointOnSaveAll);
        Assert.True(session.ReadSourceControlPreferences().NewProjects);
        Assert.True(session.SourceControl.IsOn);
    }

    private static async Task RefusesAsync(StudioSession session)
    {
        Func<Task>[] all =
        [
            () => session.ReadHistoryAsync(), () => session.PeekAsync("studio"), () => session.DiffAsync("studio", "garage"), () => session.CheckpointAsync("x"),
            () => session.ForkAsync("x", null), () => session.GoAsync("studio"), () => session.TagAsync("x", "studio", string.Empty), () => session.PreviewPromoteAsync("garage"),
            () => session.PromoteAsync("garage", "x"), () => session.RestoreLineAsync("x", "y"), () => session.PlanDangerAsync(DangerRequest.Cleanup()),
            () => session.RunDangerAsync(DangerRequest.Cleanup(), new DangerPlan("a", [], "b", "c"), "c", "d"), () => session.WorkingChangesAsync(),
            () => session.SavedTextAsync("song.amplet"), () => session.CheckpointAsync("x", ["song.amplet"]),
            () => session.RestoreRevisionAsync("studio"), () => session.RenameLineAsync("a", "b"),
            () => session.ReadMergeAsync("a"),
        ];
        foreach (Func<Task> act in all) Assert.Contains("Source control is off", (await Assert.ThrowsAsync<AmpleException>(act)).Message);
    }

    private async Task<StudioSession> OpenAsync(string name = "project")
    {
        StudioSession session = await StudioSession.OpenAsync(Path.Combine(folder, name), global::Ample.Testing.RepoRoot.Folder);
        session.SourceControlChoices = new SourceControlChoices(Path.Combine(folder, "home"));
        return session;
    }

    // the person cancels while the system makes itself ready
    private sealed class StoppingSystem(CancellationTokenSource stop) : ISourceControlProvider
    {
        private readonly AmpleSourceControl ample = new();

        public string Id => ample.Id;

        public string Name => ample.Name;

        public string Description => ample.Description;

        public SourceControlFeatures Features => ample.Features;

        public string? Unavailable(SourceControlProject project) => null;

        public Task<SourceControlPlan> PlanSetupAsync(SourceControlProject project, CancellationToken cancellationToken = default) => ample.PlanSetupAsync(project, cancellationToken);

        public Task SetUpAsync(SourceControlProject project, string firstCheckpoint, CancellationToken cancellationToken = default) => stop.CancelAsync();

        public ISourceControl Open(SourceControlProject project) => ample.Open(project);
    }
}
