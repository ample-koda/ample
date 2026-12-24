using System.IO;
using Ample.Audio.IO;

namespace Ample.Serendipity.Tests;

/// <summary>The two choices of the person about Codex: their own tools (per project, kept in their settings) and tasks that wait or run at the same time.</summary>
[Collection("Fake Codex (process-wide environment variables)")]
public sealed class CodexChoicesTests : IDisposable
{
    private static readonly TimeSpan Patience = TimeSpan.FromSeconds(30);
    private readonly string temp = Path.Combine(Path.GetTempPath(), "ample-codexchoices-" + Guid.NewGuid().ToString("N")[..8]);
    private readonly string project;
    private readonly string fake;

    public CodexChoicesTests()
    {
        project = Path.Combine(temp, "project");
        Directory.CreateDirectory(project);
        File.WriteAllText(Path.Combine(project, "song.amplet"), "tempo 120\n");
        fake = Path.Combine(temp, "fake-codex.js");
        File.WriteAllText(fake, AssistantTests.FakeCodex);
        Directory.CreateDirectory(Path.Combine(temp, "codex"));
    }

    public void Dispose()
    {
        try { Directory.Delete(temp, recursive: true); }
        catch (IOException) { /* a process still holds a file: the temp folder is left */ }
    }

    [Fact]
    public void A_project_follows_my_default_until_it_has_a_choice_of_its_own()
    {
        string home = Path.Combine(temp, "home");
        string other = Path.Combine(temp, "other");
        Assert.Equal(["My default (off)", "On", "Off"], ProjectDefaults.OwnToolsChoices(home));
        Assert.Equal(0, ProjectDefaults.OwnToolsIndex(home, project));
        ProjectDefaults.KeepOwnTools(home, project, 0);
        Assert.False(File.Exists(AmpleHome.SettingsPath(home)));   // nothing chosen, nothing written
        for (int index = 2; index >= 0; index--)
        {
            ProjectDefaults.KeepOwnTools(home, project, index);
            Assert.Equal(index, ProjectDefaults.OwnToolsIndex(home, project));
            Assert.Equal(0, ProjectDefaults.OwnToolsIndex(home, other));
            Assert.Equal(index == 1, SystemUserSettings.Resolve(home, SystemUserSettings.CodexOwnTools, project).IsOn);
        }

        SystemUserSettings.SetDefault(home, SystemUserSettings.CodexOwnTools, SystemUserSettings.On);
        Assert.Equal("My default (on)", ProjectDefaults.OwnToolsChoices(home)[0]);
        ProjectDefaults.KeepOwnTools(home, project, 2);
        Assert.False(SystemUserSettings.Resolve(home, SystemUserSettings.CodexOwnTools, project).IsOn);   // off for this project wins over my default
        Assert.True(SystemUserSettings.Resolve(home, SystemUserSettings.CodexOwnTools, other).IsOn);
    }

    [Fact]
    public void The_choice_about_more_than_one_task_survives_the_settings_file_and_a_bad_value_is_dropped()
    {
        string file = Path.Combine(temp, "settings.json");
        StudioSettings settings = new();
        settings.Assistant.Sessions = AssistantSettings.SessionsWait;
        Assert.True(settings.Save(file));
        Assert.Equal(AssistantSettings.SessionsWait, StudioSettings.Load(file).Assistant.Sessions);

        AssistantSettings bad = new() { Sessions = "whatever" };
        bad.Normalize();
        Assert.Equal(AssistantSettings.SessionsTogether, bad.Sessions);
    }

    [Theory]
    [InlineData(false, "do", false)]
    [InlineData(true, "do", true)]
    [InlineData(true, "explain", false)]
    [InlineData(true, "koda", false)]
    public void Only_a_request_of_the_assistant_gets_the_own_tools(bool chosen, string kind, bool on)
    {
        CodexAccess access = CodexAssistantBackend.AccessFor(new AssistantOptions(CodexHome: Path.Combine(temp, "codex"), OwnTools: chosen), kind);
        Assert.Equal(on, access.OwnTools);
        Assert.False(access.Inherit);   // the person's AGENTS.md and memories never steer the assistant, whatever was chosen
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task A_task_waits_for_the_account_only_when_the_person_chose_to_wait(bool together)
    {
        string locks = Path.Combine(temp, "ample");
        string home = Path.Combine(temp, "codex");
        IDisposable other = await CodexGate.AcquireAsync(locks, CodexGate.KeyOf(home), CancellationToken.None);   // another task on the same account
        AssistantOptions chosen = new(CodexHome: home, Together: together);
        await using CodexAssistantBackend backend = new(project, Path.Combine(temp, "work"), fake, () => chosen) { LockHome = locks };
        string id = (await backend.StartAsync(new AssistantRequest("Add a comment.", string.Empty), CancellationToken.None)).Id;
        if (!together)
        {
            await UntilAsync(backend, id, t => t.Lines.Any(l => l.Text.Contains("waits until it is done", StringComparison.Ordinal)));
            Assert.True((await backend.GetAsync(id, 0, CancellationToken.None)).Active);
            other.Dispose();
        }

        Assert.Equal("ready", (await UntilAsync(backend, id, t => !t.Active)).Status);
        other.Dispose();
    }

    [Fact]
    public void Two_proposals_accepted_at_the_same_moment_never_write_over_each_other()
    {
        for (int round = 0; round < 20; round++)
        {
            File.WriteAllText(Path.Combine(project, "song.amplet"), "tempo 120\n");
            AssistantWorkspace[] spaces = [.. Enumerable.Range(0, 4).Select(i => AssistantWorkspace.Create(project, Path.Combine(temp, "w" + round + "-" + i)))];
            for (int i = 0; i < spaces.Length; i++) File.WriteAllText(Path.Combine(spaces[i].CopyRoot, "song.amplet"), "tempo 12" + i + "0\n");
            using Barrier together = new(spaces.Length);
            int[] written = new int[spaces.Length];
            Thread[] threads = [.. spaces.Select((space, i) => new Thread(() =>
            {
                together.SignalAndWait();
                written[i] = space.Apply(["song.amplet"]).Written.Count;
            }))];
            foreach (Thread thread in threads) thread.Start();
            foreach (Thread thread in threads) Assert.True(thread.Join(Patience));
            Assert.Equal(1, written.Sum());   // the first one wins, the others are told that the file changed
            Assert.Equal("tempo 12" + Array.IndexOf(written, 1) + "0\n", File.ReadAllText(Path.Combine(project, "song.amplet")));
        }
    }

    private static async Task<AssistantTask> UntilAsync(CodexAssistantBackend backend, string id, Func<AssistantTask, bool> done)
    {
        DateTime end = DateTime.UtcNow + Patience;
        while (DateTime.UtcNow < end)
        {
            AssistantTask task = await backend.GetAsync(id, 0, CancellationToken.None);
            if (done(task)) return task;
            await Task.Delay(50);
        }

        throw new TimeoutException("The task did not reach the state in time.");
    }
}
