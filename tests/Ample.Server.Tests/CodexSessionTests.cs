using System.Text.Json.Nodes;
using Ample.Audio.IO;
using Ample.Core.Abstractions;
using Ample.Storage.Projects;

namespace Ample.Server.Tests;

/// <summary>
/// A conversation keeps one Codex process for many turns (findings 153 and 154): what the policy takes away is gone in the next turn, and in the one that runs; the process
/// belongs to the sign-in it began with; and every turn waits for the account, also one that a message starts. A node script stands in for Codex: it has one tool server of
/// the person ("own") and writes down, for every turn, whether that server was on in its process.
/// </summary>
[Collection("AMPLE_HOME env")]
public sealed class CodexSessionTests : IAsyncLifetime
{
    // it builds, so no turn is spent on a repair
    private const string Song = """
        composition "t" { ample 2  tempo 120  master-seed 1 }
        drums beat at 1 for 1 {
          kit 808
          pattern "kick:x...x..."
        }
        master out {
          from beat.audio -> audio
        }

        """;

    private static readonly string[] Both = ["left", "right"];
    private static readonly TimeSpan Limit = TimeSpan.FromSeconds(30);
    private readonly string temp = Path.Combine(Path.GetTempPath(), "ample-codexsession-" + Guid.NewGuid().ToString("N"));
    private readonly List<AiTask> started = [];
    private string? oldHome;
    private CodexTurnsFake codex = null!;
    private string projectFolder = string.Empty;
    private ProjectSession session = null!;

    private string Home => Path.Combine(temp, "home");

    public async Task InitializeAsync()
    {
        oldHome = Environment.GetEnvironmentVariable("AMPLE_HOME");
        Directory.CreateDirectory(Home);
        Environment.SetEnvironmentVariable("AMPLE_HOME", Home);
        codex = new CodexTurnsFake(Path.Combine(temp, "codex"));
        Policy(("codexPath", codex.Program));
        projectFolder = Path.Combine(temp, "project");
        using (OpenProject project = await ProjectStore.CreateAsync(
            new PhysicalFileSystem(), new SystemClock(), new GuidV7Generator(), projectFolder, "codex-session", null, CancellationToken.None)) { }
        await File.WriteAllTextAsync(Path.Combine(projectFolder, "song.amplet"), Song);
        Identity("codex-server");
        session = await OpenAsync();
    }

    public async Task DisposeAsync()
    {
        codex.LetGo();
        foreach (AiTask task in started) task.Cancel.Cancel();
        await session.DisposeAsync();
        Environment.SetEnvironmentVariable("AMPLE_HOME", oldHome);
        foreach (string path in new[] { temp, temp + "-library" })
        {
            try { if (Directory.Exists(path)) Directory.Delete(path, true); } catch (IOException) { /* a child may still hold a file */ }
        }
    }

    private Task<ProjectSession> OpenAsync() => ProjectSession.OpenAsync(
        new ServerOptions(projectFolder, global::Ample.Testing.RepoRoot.Folder, LibraryHome: temp + "-library"), new EventBus(), CancellationToken.None);

    private static void Policy(params (string Name, JsonNode Value)[] values)
    {
        JsonObject policy = File.Exists(AiPolicy.FilePath) ? JsonNode.Parse(File.ReadAllText(AiPolicy.FilePath))!.AsObject() : [];
        foreach ((string name, JsonNode value) in values) policy[name] = value;
        AtomicFile.ReplaceText(AiPolicy.FilePath, policy.ToJsonString());   // a turn that runs reads it at any moment
    }

    private void Identity(string assistant, string mode = "auto", string? account = null)
    {
        string file = Path.Combine(projectFolder, ProjectLayout.AmpleFolder, ProjectLayout.ProjectFile);
        JsonObject project = JsonNode.Parse(File.ReadAllText(file))!.AsObject();
        JsonObject ai = project["settings"]!["ai"]!.AsObject();
        ai["assistant"] = assistant;
        ai["mode"] = mode;
        ai["linkedAccount"] = account;
        AtomicFile.ReplaceText(file, project.ToJsonString());
        ProjectAccessStore.Update(projectFolder, r => r with { Acknowledged = DateTimeOffset.UtcNow });   // the yes of the person is kept on the computer
    }

    private async Task UntilAsync(Func<bool> done, string what)
    {
        using CancellationTokenSource limit = new(Limit);
        while (!done())
        {
            if (limit.IsCancellationRequested)
            {
                string shown = string.Join('\n', started.SelectMany(Lines));
                Assert.Fail("Did not happen: " + what + "\n" + shown + "\n" + string.Join('\n', codex.Log().Select(l => l.ToJsonString())));
            }

            await Task.Delay(20);
        }
    }

    private static string[] Lines(AiTask task)
    {
        lock (task.Log) return [task.Status, .. task.Log.Select(l => l.Kind + ": " + l.Text)];
    }

    private static bool Told(AiTask task, string text)
    {
        lock (task.Log) return task.Log.Any(l => l.Text.Contains(text, StringComparison.Ordinal));
    }

    private async Task<AiTask> StartAsync(string kind = "modify-file")
    {
        AiTask task = await session.Ai.StartTaskAsync(
            new AiTaskRequest(kind, "file", "first question", "song.amplet", "song.amplet", null, null, null, null),
            "http://127.0.0.1:1", session.Ai.CreateAssistantSession("s", false).Id, CancellationToken.None);
        started.Add(task);
        return task;
    }

    private async Task<AiTask> ReadyAsync(string kind = "modify-file")
    {
        AiTask task = await StartAsync(kind);
        await UntilAsync(() => task.Status is "ready" or "failed", "the first turn");
        Assert.True(task.Status == "ready", task.Error);
        return task;
    }

    private Task ReadyAgainAsync(AiTask task) => UntilAsync(() => task.Status is "ready" or "failed" && task.FollowUp is null, "the conversation is ready again");

    private Task<IDisposable> OtherTaskAsync(AiTask? task = null) => CodexGate.AcquireAsync(Home, task?.Key ?? CodexGate.KeyOf(null), CancellationToken.None);

    // ---- 149: what is taken away is gone ----

    [Fact]
    [Trait("Speed", "Slow")]
    public async Task Own_tools_that_are_taken_away_between_two_turns_are_gone_in_the_next_one_and_the_proposal_stays()
    {
        Policy(("allowOwnTools", true));
        AiTask task = await ReadyAsync();
        Assert.True(CodexTurnsFake.Own(codex.Asked("turn/start")[0]));
        Assert.True(Told(task, "tools of the Codex account itself are on"));

        Policy(("allowOwnTools", false));
        session.Ai.SendMessage(task.Id, "second question");
        await UntilAsync(() => codex.Asked("turn/start").Length == 2, "the second turn");
        await ReadyAgainAsync(task);
        JsonObject second = codex.Asked("turn/start")[1];
        Assert.False(CodexTurnsFake.Own(second));
        Assert.Contains("second question", CodexTurnsFake.Said(second), StringComparison.Ordinal);
        Assert.False(CodexTurnsFake.Own(codex.Asked("thread/resume").Single()));   // the same conversation, in another process
        Assert.True(Told(task, "became stricter"));
        Assert.Equal("turn\nturn\n", Assert.Single(task.Changes, c => c.Path == "notes.txt").After);
    }

    [Fact]
    [Trait("Speed", "Slow")]
    public async Task A_task_that_waited_uses_the_policy_of_the_moment_it_starts()
    {
        Policy(("allowOwnTools", true));
        IDisposable other = await OtherTaskAsync();
        AiTask task = await StartAsync();
        await UntilAsync(() => Told(task, "wait") || task.Status == "queued", "the task waits");
        Policy(("allowOwnTools", false));
        other.Dispose();
        await UntilAsync(() => task.Status is "ready" or "failed", "the turn");
        Assert.False(CodexTurnsFake.Own(codex.Asked("turn/start").Single()));
    }

    [Fact]
    public async Task A_task_that_waited_is_refused_when_codex_was_switched_off_meanwhile()
    {
        IDisposable other = await OtherTaskAsync();
        AiTask task = await StartAsync();
        Policy(("codexEnabled", false));
        other.Dispose();
        await UntilAsync(() => task.Status == "failed", "the refusal");
        Assert.Empty(codex.Asked("thread/start"));
    }

    [Fact]
    [Trait("Speed", "Slow")]
    public async Task More_being_allowed_never_widens_a_conversation_and_a_new_one_gets_it()
    {
        AiTask task = await ReadyAsync();
        Policy(("allowOwnTools", true));
        session.Ai.SendMessage(task.Id, "second question");
        await UntilAsync(() => codex.Asked("turn/start").Length == 2, "the second turn");
        await ReadyAgainAsync(task);
        Assert.All(codex.Asked("turn/start"), t => Assert.False(CodexTurnsFake.Own(t)));
        Assert.Empty(codex.Asked("thread/resume"));

        await ReadyAsync();
        Assert.True(CodexTurnsFake.Own(codex.Asked("turn/start")[2]));
    }

    [Fact]
    [Trait("Speed", "Slow")]
    public async Task A_task_that_waited_does_not_get_what_was_allowed_after_it_was_asked()
    {
        IDisposable other = await OtherTaskAsync();
        AiTask task = await StartAsync();
        Policy(("allowOwnTools", true));
        other.Dispose();
        await UntilAsync(() => task.Status is "ready" or "failed", "the turn");
        Assert.False(CodexTurnsFake.Own(codex.Asked("turn/start").Single()));
    }

    [Fact]
    [Trait("Speed", "Slow")]
    public async Task A_turn_that_runs_is_stopped_when_its_own_tools_are_taken_away_and_the_conversation_goes_on_without_them()
    {
        Policy(("allowOwnTools", true));
        session.Ai.AccessLook = TimeSpan.FromMilliseconds(50);
        codex.Flag("hold", true);
        AiTask task = await StartAsync();
        await UntilAsync(() => task.TurnId.Length > 0, "the turn runs");   // the folder of the copy is known only from here on
        string notes = Path.Combine(task.ProjectDir, "notes.txt");
        await UntilAsync(() => File.Exists(notes) && File.ReadAllText(notes).Length > 0, "the turn works");
        Policy(("allowOwnTools", false));
        await UntilAsync(() => task.Status is "ready" or "failed", "the turn is stopped");
        Assert.Equal("ready", task.Status);
        Assert.True(Told(task, "Codex was stopped"));
        Assert.True(task.Rpc!.Exited);
        Assert.Equal("turn\n", Assert.Single(task.Changes, c => c.Path == "notes.txt").After);
        Assert.Single(codex.Asked("turn/start"));   // no repair turn after it

        codex.Flag("hold", false);
        session.Ai.SendMessage(task.Id, "go on");
        await UntilAsync(() => codex.Asked("turn/start").Length == 2, "the next turn");
        await ReadyAgainAsync(task);
        Assert.False(CodexTurnsFake.Own(codex.Asked("turn/start")[1]));
    }

    [Fact]
    public async Task A_repair_that_the_policy_no_longer_allows_leaves_the_proposal_there()
    {
        codex.Flag("break", true);   // the first turn leaves a song that does not build
        codex.Flag("hold", true);
        AiTask task = await StartAsync();
        await UntilAsync(() => task.TurnId.Length > 0, "the turn runs");
        Policy(("codexEnabled", false));
        await Task.Delay(300);
        Assert.Equal("running", task.Status);   // the turn that runs may end by itself
        codex.Flag("hold", false);
        await UntilAsync(() => task.Status is "ready" or "failed", "the proposal");
        Assert.Equal("ready", task.Status);
        Assert.True(Told(task, "could not be asked to repair"));
        Assert.Single(codex.Asked("turn/start"));
        Assert.Contains(task.Changes, c => c.Path == "song.amplet");
    }

    [Fact]
    [Trait("Speed", "Slow")]
    public async Task A_turn_without_own_tools_goes_on_when_the_policy_changes()
    {
        session.Ai.AccessLook = TimeSpan.FromMilliseconds(20);
        codex.Flag("hold", true);
        AiTask task = await StartAsync();
        await UntilAsync(() => task.TurnId.Length > 0, "the turn runs");
        Policy(("allowOwnTools", false), ("allowInheritance", false));
        await Task.Delay(500);   // many looks
        Assert.Equal("running", task.Status);
        codex.Flag("hold", false);
        await UntilAsync(() => task.Status is "ready" or "failed", "the turn ends by itself");
        Assert.Equal("completed", codex.Log().Single(l => l["ended"] is not null)["status"]!.GetValue<string>());
    }

    [Fact]
    public async Task Koda_never_gets_the_own_tools_and_its_first_turn_runs_without_them()
    {
        Policy(("allowOwnTools", true));
        AiTask task = await ReadyAsync("koda");
        Assert.All(codex.Asked("turn/start"), t => Assert.False(CodexTurnsFake.Own(t)));
        Assert.False(task.Access!.OwnTools);
    }

    [Fact]
    public async Task A_conversation_that_the_policy_no_longer_allows_is_refused_with_the_reason_and_kept()
    {
        AiTask task = await ReadyAsync();
        Policy(("codexEnabled", false));
        session.Ai.SendMessage(task.Id, "second question");
        await UntilAsync(() => Told(task, "was not sent"), "the refusal");
        await ReadyAgainAsync(task);
        Assert.Equal("ready", task.Status);
        Assert.Single(codex.Asked("turn/start"));
        Assert.Contains(task.Changes, c => c.Path == "notes.txt");
    }

    // ---- 3: whose process it is ----

    [Fact]
    [Trait("Speed", "Slow")]
    public async Task A_conversation_never_moves_to_another_identity()
    {
        AiTask task = await ReadyAsync();
        Identity("codex-device", account: "someone");
        session.Ai.SendMessage(task.Id, "second question");
        await UntilAsync(() => Told(task, "was not sent"), "the refusal");
        await ReadyAgainAsync(task);
        Assert.Single(codex.Asked("turn/start"));

        Identity("codex-server");
        session.Ai.SendMessage(task.Id, "third question");
        await UntilAsync(() => codex.Asked("turn/start").Length == 2, "the turn with its own identity");
        Assert.All(codex.Log(), l => Assert.Equal("user", l["who"]!.GetValue<string>()));
        await ReadyAgainAsync(task);
    }

    [Fact]
    public async Task An_identity_that_changes_while_the_task_waits_does_not_start_on_the_other_account()
    {
        IDisposable other = await OtherTaskAsync();
        AiTask task = await StartAsync();
        Identity("codex-device", account: "someone");
        other.Dispose();
        await UntilAsync(() => task.Status is "ready" or "failed", "the refusal");
        Assert.Equal("failed", task.Status);
        Assert.Empty(codex.Log());
    }

    [Theory]
    [InlineData("second", "signed in again")]
    [InlineData(null, "no longer linked")]
    public async Task A_project_that_was_linked_again_or_unlinked_does_not_carry_an_old_conversation_on(string? account, string why)
    {
        Identity("codex-device", account: "first");
        AiTask task = await ReadyAsync();
        Assert.NotEqual(CodexGate.KeyOf(null), task.Key);
        Identity("codex-device", account: account);
        session.Ai.SendMessage(task.Id, "second question");
        await UntilAsync(() => Told(task, why), "the refusal");
        Assert.Single(codex.Asked("turn/start"));
    }

    [Theory]
    [InlineData("codex-server")]
    [InlineData("codex-device")]
    public async Task A_conversation_that_is_read_back_after_a_restart_waits_for_the_same_account(string assistant)
    {
        Identity(assistant, account: assistant == "codex-device" ? "first" : null);
        AiTask task = await ReadyAsync();
        string key = task.Key, saved = task.CodexHome ?? string.Empty;
        await session.DisposeAsync();
        session = await OpenAsync();
        AiTask back = session.Ai.GetTask(task.Id);
        Assert.NotSame(task, back);
        Assert.Equal(key, back.Key);
        Assert.Equal(saved, back.CodexHome ?? string.Empty);
        Assert.DoesNotContain(
            Directory.GetFiles(Path.Combine(projectFolder, ".ample"), "*.json", SearchOption.AllDirectories),
            f => File.ReadAllText(f).Contains("codex-homes", StringComparison.Ordinal));   // a project never names a Codex home
    }

    // ---- 150: messages, the wait and the turns ----

    [Fact]
    [Trait("Speed", "Slow")]
    public async Task A_message_waits_for_the_account_as_queued_and_more_messages_go_along_in_one_turn()
    {
        AiTask task = await ReadyAsync();
        IDisposable other = await OtherTaskAsync(task);
        session.Ai.SendMessage(task.Id, "second question");
        await UntilAsync(() => Told(task, "waits until it is done"), "the wait");
        Assert.Equal("queued", task.Status);
        session.Ai.SendMessage(task.Id, "third question");
        // test-pattern-ok: nothing may happen in this time; a busy machine cannot make it fail
        await Task.Delay(700);   // two rounds of the wait
        Assert.Equal("queued", task.Status);
        Assert.Single(codex.Asked("turn/start"));
        Assert.Empty(codex.Asked("turn/steer"));
        Assert.True(AiService.TaskJson(task, false)["canMessage"]!.GetValue<bool>());

        other.Dispose();
        await UntilAsync(() => codex.Asked("turn/start").Length == 2, "the turn");
        await ReadyAgainAsync(task);
        string said = CodexTurnsFake.Said(codex.Asked("turn/start")[1]);
        Assert.Contains("second question", said, StringComparison.Ordinal);
        Assert.Contains("third question", said, StringComparison.Ordinal);
        Assert.Equal(2, codex.Asked("turn/start").Length);
    }

    [Fact]
    [Trait("Speed", "Slow")]
    public async Task Stop_while_a_message_waits_takes_only_the_message_back()
    {
        AiTask task = await ReadyAsync();
        using (await OtherTaskAsync(task))
        {
            session.Ai.SendMessage(task.Id, "second question");
            await UntilAsync(() => Told(task, "waits until it is done"), "the wait");
            session.Ai.InterruptTask(task.Id);
            await ReadyAgainAsync(task);
        }

        Assert.Equal("ready", task.Status);
        Assert.True(Told(task, "was not sent"));
        Assert.Contains(task.Changes, c => c.Path == "notes.txt");
        Assert.False(task.Cancel.IsCancellationRequested);
        session.Ai.SendMessage(task.Id, "third question");
        await UntilAsync(() => codex.Asked("turn/start").Length == 2, "the turn after it");
        await ReadyAgainAsync(task);
        Assert.DoesNotContain("second question", CodexTurnsFake.Said(codex.Asked("turn/start")[1]), StringComparison.Ordinal);
    }

    [Fact]
    [Trait("Speed", "Slow")]
    public async Task Reject_while_a_message_waits_starts_no_turn()
    {
        AiTask task = await ReadyAsync();
        using (await OtherTaskAsync(task))
        {
            session.Ai.SendMessage(task.Id, "second question");
            await UntilAsync(() => Told(task, "waits until it is done"), "the wait");
            session.Ai.Reject(task.Id);
        }

        await UntilAsync(() => task.FollowUp is null, "the wait ends");
        Assert.Equal("rejected", task.Status);
        Assert.Single(codex.Asked("turn/start"));
    }

    [Fact]
    [Trait("Speed", "Slow")]
    public async Task Two_messages_at_the_same_moment_start_one_turn_and_both_arrive()
    {
        AiTask task = await ReadyAsync();
        codex.Flag("hold", true);
        using Barrier together = new(2);
        await Task.WhenAll(Both.Select(text => Task.Factory.StartNew(
            () =>
            {
                together.SignalAndWait();
                session.Ai.SendMessage(task.Id, text);
            },
            CancellationToken.None, TaskCreationOptions.LongRunning, TaskScheduler.Default)));
        await UntilAsync(
            () =>
            {
                string all = string.Concat(codex.Log().Where(l => l["text"] is not null).Skip(1).Select(CodexTurnsFake.Said));
                return all.Contains("left", StringComparison.Ordinal) && all.Contains("right", StringComparison.Ordinal);
            },
            "both messages arrive");
        codex.Flag("hold", false);
        await ReadyAgainAsync(task);
        Assert.DoesNotContain(codex.Log(), l => l["twoTurns"] is not null);
        Assert.Equal(2, codex.Asked("turn/start").Length);
    }

    [Fact]
    [Trait("Speed", "Slow")]
    public async Task A_message_while_codex_is_started_again_goes_along_in_the_turn_that_is_prepared()
    {
        Policy(("allowOwnTools", true), ("sessionsTogether", true));   // no wait for the account, that would hide a second turn
        AiTask task = await ReadyAsync();
        Policy(("allowOwnTools", false));
        codex.Flag("slow-resume", true);
        session.Ai.SendMessage(task.Id, "second question");
        await UntilAsync(() => codex.Asked("thread/resume").Length == 1, "Codex is started again");
        Assert.Equal("preparing", task.Status);
        session.Ai.SendMessage(task.Id, "third question");
        codex.Flag("slow-resume", false);
        await UntilAsync(() => codex.Asked("turn/start").Length == 2, "the turn");
        await ReadyAgainAsync(task);
        string said = CodexTurnsFake.Said(codex.Asked("turn/start")[1]);
        Assert.Contains("second question", said, StringComparison.Ordinal);
        Assert.Contains("third question", said, StringComparison.Ordinal);
        Assert.Single(codex.Asked("thread/resume"));
        Assert.Equal(2, codex.Asked("turn/start").Length);
    }

    [Fact]
    public async Task A_message_before_codex_named_its_turn_is_kept_and_steers_that_turn()
    {
        codex.Flag("slow-start", true);
        codex.Flag("hold", true);
        AiTask task = await StartAsync();
        await UntilAsync(() => codex.Asked("turn/start").Length == 1, "the turn begins");
        session.Ai.SendMessage(task.Id, "one more thing");
        Assert.Empty(codex.Asked("turn/steer"));
        codex.Flag("slow-start", false);
        await UntilAsync(() => codex.Asked("turn/steer").Length == 1, "the message arrives");
        Assert.Contains("one more thing", CodexTurnsFake.Said(codex.Asked("turn/steer")[0]), StringComparison.Ordinal);
        codex.Flag("hold", false);
        await ReadyAgainAsync(task);
        Assert.Single(codex.Asked("turn/start"));
    }

    [Fact]
    public async Task Stop_before_codex_named_its_turn_stops_it_as_soon_as_it_has_a_name()
    {
        codex.Flag("slow-start", true);
        codex.Flag("hold", true);
        AiTask task = await StartAsync();
        await UntilAsync(() => codex.Asked("turn/start").Length == 1, "the turn begins");
        session.Ai.InterruptTask(task.Id);
        codex.Flag("slow-start", false);
        await UntilAsync(() => codex.Asked("turn/interrupt").Length == 1, "the turn is stopped");
        await ReadyAgainAsync(task);
        Assert.Equal("ready", task.Status);
    }

    [Fact]
    [Trait("Speed", "Slow")]
    public async Task A_message_to_a_turn_that_codex_no_longer_knows_waits_for_the_account_like_every_other()
    {
        session.Ai.LostTurn = TimeSpan.FromMilliseconds(100);
        codex.Flag("hold", true);
        codex.Flag("no-turn", true);
        AiTask task = await StartAsync();
        await UntilAsync(() => task.TurnId.Length > 0, "the turn runs");
        lock (task.PendingImages) task.PendingImages.Add("picture.png");
        session.Ai.SendMessage(task.Id, "are you there");
        await UntilAsync(() => codex.Asked("turn/start").Length == 2, "a new turn");
        codex.Flag("hold", false);
        await ReadyAgainAsync(task);
        Assert.Contains("are you there", CodexTurnsFake.Said(codex.Asked("turn/start")[1]), StringComparison.Ordinal);
        Assert.Equal("picture.png", Assert.Single(codex.Asked("turn/start")[1]["pictures"]!.AsArray())!.GetValue<string>());
        Assert.True(Told(task, "between two turns"));
    }

    [Fact]
    [Trait("Speed", "Slow")]
    public async Task Compacting_waits_for_the_account_and_looks_at_the_policy_too()
    {
        Policy(("allowOwnTools", true));
        AiTask task = await ReadyAsync();
        using (await OtherTaskAsync(task))
        {
            AmpleException busy = await Assert.ThrowsAsync<AmpleException>(() => session.Ai.CompactAsync(task.Id));
            Assert.Equal("AMP5458", busy.DiagnosticCode);
            Assert.Empty(codex.Asked("thread/compact/start"));
        }

        Policy(("allowOwnTools", false));
        await session.Ai.CompactAsync(task.Id);
        Assert.False(CodexTurnsFake.Own(Assert.Single(codex.Asked("thread/compact/start"))));
    }
}
