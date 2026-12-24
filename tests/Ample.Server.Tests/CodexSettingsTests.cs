using System.Text.Json;
using System.Text.Json.Nodes;
using Ample.Audio.IO;
using Ample.Core.Abstractions;
using Ample.Storage.Projects;

namespace Ample.Server.Tests;

/// <summary>The two choices of the administrator about Codex: its own tools (off, only the policy file can allow them) and tasks that wait or run at the same time.</summary>
[Collection("AMPLE_HOME env")]
public sealed class CodexSettingsTests : IDisposable
{
    private readonly string home = Path.Combine(Path.GetTempPath(), "ample-codexsettings-" + Guid.NewGuid().ToString("N"));
    private readonly string? oldHome = Environment.GetEnvironmentVariable("AMPLE_HOME");

    public CodexSettingsTests()
    {
        Directory.CreateDirectory(home);
        Environment.SetEnvironmentVariable("AMPLE_HOME", home);
    }

    public void Dispose()
    {
        Environment.SetEnvironmentVariable("AMPLE_HOME", oldHome);
        Directory.Delete(home, recursive: true);
    }

    private static JsonElement Body(string json) => JsonDocument.Parse(json).RootElement.Clone();

    private static AiTask TaskOf(string kind) => new()
    {
        Request = new AiTaskRequest(kind, "file", "p", "song.amplet", "song.amplet", null, null, null, null),
        Identity = "codex-server",
    };

    [Fact]
    public void Without_a_file_or_with_a_broken_one_the_own_tools_are_off_and_tasks_wait()
    {
        Assert.Equal((false, false), (AiPolicy.Read().AllowOwnTools, AiPolicy.Read().SessionsTogether));
        File.WriteAllText(AiPolicy.FilePath, "{\"allowOwnTools\":\"true\",\"sessionsTogether\":1}");
        Assert.Equal((false, false), (AiPolicy.Read().AllowOwnTools, AiPolicy.Read().SessionsTogether));
        File.WriteAllText(AiPolicy.FilePath, "{\"allowOwnTools\":true,");
        Assert.False(AiPolicy.Read().AllowOwnTools);
    }

    [Fact]
    public void The_api_can_switch_the_own_tools_off_and_never_on()
    {
        AmpleException refused = Assert.Throws<AmpleException>(() => AiPolicy.Update(Body("{\"allowOwnTools\":true}")));
        Assert.Equal("AMP5459", refused.DiagnosticCode);
        Assert.Contains("allowOwnTools", refused.Message, StringComparison.Ordinal);
        File.WriteAllText(AiPolicy.FilePath, "{\"allowOwnTools\":true}");
        Assert.True(AiPolicy.Update(Body("{\"allowAuto\":false}")).AllowOwnTools);   // another setting leaves it as it is
        Assert.True(AiPolicy.Read().AllowOwnTools);
        Assert.False(AiPolicy.Update(Body("{\"allowOwnTools\":false}")).AllowOwnTools);
        Assert.False(AiPolicy.Read().AllowOwnTools);
    }

    [Fact]
    public void Waiting_or_at_the_same_time_can_be_chosen_both_ways()
    {
        Assert.True(AiPolicy.Update(Body("{\"sessionsTogether\":true}")).SessionsTogether);
        Assert.True(AiPolicy.Read().SessionsTogether);
        Assert.False(AiPolicy.Update(Body("{\"sessionsTogether\":false}")).SessionsTogether);
        Assert.False(AiPolicy.Read().SessionsTogether);
    }

    [Fact]
    public void A_task_gets_the_own_tools_only_when_the_administrator_allows_them_and_koda_never()
    {
        AiPolicy open = AiPolicy.Default with { AllowOwnTools = true };
        Assert.False(AiService.AccessOf(TaskOf("modify-file"), AiPolicy.Default).OwnTools);
        Assert.True(AiService.AccessOf(TaskOf("modify-file"), open).OwnTools);
        Assert.False(AiService.AccessOf(TaskOf("koda"), open).OwnTools);
        Assert.False(AiService.AccessOf(TaskOf("modify-file"), open with { AllowInheritance = false }).Inherit);
    }

    [Fact]
    [Trait("Speed", "Slow")]
    public async Task Two_proposals_accepted_at_the_same_moment_never_write_over_each_other()
    {
        string folder = Path.Combine(home, "project");
        using (OpenProject project = await ProjectStore.CreateAsync(
            new PhysicalFileSystem(), new SystemClock(), new GuidV7Generator(), folder, "together", null, CancellationToken.None))
        {
            _ = project;
        }

        await File.WriteAllTextAsync(Path.Combine(folder, "song.amplet"), "project together\n");
        await File.WriteAllTextAsync(Path.Combine(folder, "notes.txt"), "old\n");
        await using ProjectSession session = await ProjectSession.OpenAsync(
            new ServerOptions(folder, global::Ample.Testing.RepoRoot.Folder, LibraryHome: home + "/library"), new EventBus(), CancellationToken.None);
        AiTask first = Ready("first\n"), second = Ready("second\n");
        TaskCompletionSource inTheGap = new(TaskCreationOptions.RunContinuationsAsynchronously);
        TaskCompletionSource goOn = new(TaskCreationOptions.RunContinuationsAsynchronously);
        TaskCompletionSource bothChecked = new(TaskCreationOptions.RunContinuationsAsynchronously);
        int passed = 0;
        session.Ai.AcceptChecked = async () =>
        {
            if (Interlocked.Increment(ref passed) == 2) bothChecked.TrySetResult();
            inTheGap.TrySetResult();
            await goOn.Task;
        };

        Task<JsonObject> one = session.Ai.AcceptAsync(first.Id, false, null, CancellationToken.None);
        await inTheGap.Task.WaitAsync(TimeSpan.FromSeconds(60));   // the first has checked the file and has not written yet
        Task<JsonObject> two = session.Ai.AcceptAsync(second.Id, false, null, CancellationToken.None);
        await Task.WhenAny(bothChecked.Task, Task.Delay(1000));   // without the lock the second passes the same check now
        goOn.TrySetResult();
        await one.WaitAsync(TimeSpan.FromSeconds(60));
        AmpleException stale = await Assert.ThrowsAsync<AmpleException>(() => two.WaitAsync(TimeSpan.FromSeconds(60)));
        Assert.Equal("AMP5456", stale.DiagnosticCode);
        Assert.Equal("first\n", await File.ReadAllTextAsync(Path.Combine(folder, "notes.txt")));

        AiTask Ready(string text)
        {
            AiTask task = TaskOf("modify-file");
            task.Status = "ready";
            task.BuildStatus = "ok";
            task.Baseline["notes.txt"] = "old\n";
            task.Changes.Add(new AiChange { Path = "notes.txt", Before = "old\n", After = text });
            session.Ai.Adopt(task);
            return task;
        }
    }
}
