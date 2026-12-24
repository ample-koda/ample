using System.IO;
using System.Text.Json.Nodes;

namespace Ample.Serendipity.Tests;

/// <summary>
/// Findings 153 and 154 in the Studio: a conversation keeps its Codex and its account for all its turns, loses at once what the person takes away, never gets more, and
/// every turn waits for the account. The rules are those of the shared library; the same cases run for the server in <c>CodexSessionTests</c>.
/// </summary>
[Collection("Fake Codex (process-wide environment variables)")]
public sealed class CodexTurnsTests : IAsyncLifetime
{
    private static readonly TimeSpan Patience = TimeSpan.FromSeconds(30);
    private static readonly string[] Both = ["left", "right"];
    private readonly string temp = Path.Combine(Path.GetTempPath(), "ample-codexturns-" + Guid.NewGuid().ToString("N")[..8]);
    private readonly string project;
    private readonly CodexTurnsFake codex;
    private AssistantOptions chosen;
    private CodexAssistantBackend backend;
    private string id = string.Empty;

    public CodexTurnsTests()
    {
        project = Path.Combine(temp, "project");
        Directory.CreateDirectory(project);
        File.WriteAllText(Path.Combine(project, "song.amplet"), "tempo 120\n");
        codex = new CodexTurnsFake(Path.Combine(temp, "fake"));
        foreach (string home in (string[])["first", "second"]) Directory.CreateDirectory(Path.Combine(temp, home));
        chosen = new AssistantOptions(CodexHome: Path.Combine(temp, "first"), Together: false);
        backend = Make();
    }

    private string Locks => Path.Combine(temp, "ample");

    public Task InitializeAsync() => Task.CompletedTask;

    public async Task DisposeAsync()
    {
        codex.LetGo();
        await backend.DisposeAsync();
        try { Directory.Delete(temp, recursive: true); }
        catch (IOException) { /* a process still holds a file: the temp folder is left */ }
    }

    private CodexAssistantBackend Make() => new(project, Path.Combine(temp, "work"), codex.Program, () => Volatile.Read(ref chosen))
    {
        LockHome = Locks,
        AccessLook = TimeSpan.FromMilliseconds(50),
        LostTurn = TimeSpan.FromMilliseconds(100),
    };

    private void Choose(Func<AssistantOptions, AssistantOptions> change) => Volatile.Write(ref chosen, change(chosen));

    private Task<IDisposable> OtherTaskAsync(string home = "first") => CodexGate.AcquireAsync(Locks, CodexGate.KeyOf(Path.Combine(temp, home)), CancellationToken.None);

    private async Task StartAsync(string kind = "do") =>
        id = (await backend.StartAsync(new AssistantRequest("first question", string.Empty) { Kind = kind }, CancellationToken.None)).Id;

    private Task<AssistantTask> SayAsync(string text) => backend.MessageAsync(id, text, CancellationToken.None);

    private Task<AssistantTask> NowAsync() => backend.GetAsync(id, 0, CancellationToken.None);

    private static bool Told(AssistantTask task, string text) => task.Lines.Any(l => l.Text.Contains(text, StringComparison.Ordinal));

    private async Task<AssistantTask> UntilAsync(Func<AssistantTask, bool> done, string what)
    {
        DateTime end = DateTime.UtcNow + Patience;
        while (true)
        {
            AssistantTask task = await NowAsync();
            if (done(task)) return task;
            if (DateTime.UtcNow > end)
            {
                Assert.Fail("Did not happen: " + what + "\n" + task.Status + "\n" + string.Join('\n', task.Lines.Select(l => l.Kind + ": " + l.Text))
                    + "\n" + string.Join('\n', codex.Log().Select(l => l.ToJsonString())));
            }

            await Task.Delay(20);
        }
    }

    private Task<AssistantTask> ReadyAsync(int turns) => UntilAsync(t => t.Status is "ready" or "failed" && codex.Asked("turn/start").Length == turns, $"ready after {turns} turn(s)");

    private Task<AssistantTask> TurnRunsAsync() => UntilAsync(_ => File.Exists(Path.Combine(temp, "work", id, "project", "notes.txt")), "the turn works");

    private string Notes() => File.ReadAllText(Path.Combine(temp, "work", id, "project", "notes.txt"));

    // ---- 149 ----

    [Fact]
    public async Task Own_tools_that_are_taken_away_between_two_turns_are_gone_in_the_next_one_and_the_proposal_stays()
    {
        Choose(c => c with { OwnTools = true });
        await StartAsync();
        await ReadyAsync(1);
        Assert.True(CodexTurnsFake.Own(codex.Asked("turn/start")[0]));

        Choose(c => c with { OwnTools = false });
        await SayAsync("second question");
        AssistantTask task = await ReadyAsync(2);
        Assert.Equal("ready", task.Status);
        Assert.False(CodexTurnsFake.Own(codex.Asked("turn/start")[1]));
        Assert.False(CodexTurnsFake.Own(codex.Asked("thread/resume").Single()));
        Assert.True(Told(task, "became stricter"));
        Assert.Equal("turn\nturn\n", Notes());
        Assert.Contains(task.Changes, c => c.Path == "notes.txt");
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task A_task_that_waited_starts_with_what_was_allowed_both_then_and_now(bool first)
    {
        Choose(c => c with { OwnTools = first });
        using (await OtherTaskAsync())
        {
            await StartAsync();
            await UntilAsync(t => Told(t, "waits until it is done"), "the wait");
            Choose(c => c with { OwnTools = !first });
        }

        await ReadyAsync(1);
        Assert.False(CodexTurnsFake.Own(codex.Asked("turn/start").Single()));
    }

    [Fact]
    public async Task More_being_allowed_never_widens_a_conversation()
    {
        Choose(c => c with { Mode = AssistantSettings.ModeManual });
        await StartAsync();
        await ReadyAsync(1);
        Choose(c => c with { OwnTools = true, Mode = "auto", Risk = KodaRisk.Bare });
        await SayAsync("second question");
        await ReadyAsync(2);
        Assert.All(codex.Asked("turn/start"), t => Assert.False(CodexTurnsFake.Own(t)));
        Assert.Empty(codex.Asked("thread/resume"));
        Assert.Equal("untrusted", codex.Asked("thread/start").Single()["approval"]!.GetValue<string>());
        Assert.DoesNotContain(KodaRisk.BareText.Trim(), CodexTurnsFake.Said(codex.Asked("turn/start")[1]), StringComparison.Ordinal);
    }

    [Fact]
    public async Task Live_mode_that_is_switched_off_asks_again_from_the_next_turn_on()
    {
        Choose(c => c with { Risk = KodaRisk.Unsafe });
        await StartAsync();
        await ReadyAsync(1);
        Choose(c => c with { Risk = KodaRisk.Safe });
        await SayAsync("second question");
        await ReadyAsync(2);
        Assert.Equal("never", codex.Asked("thread/start").Single()["approval"]!.GetValue<string>());
        Assert.Equal("on-request", codex.Asked("thread/resume").Single()["approval"]!.GetValue<string>());
    }

    [Fact]
    public async Task A_turn_that_runs_is_stopped_when_its_own_tools_are_taken_away_and_the_conversation_goes_on_without_them()
    {
        Choose(c => c with { OwnTools = true });
        codex.Flag("hold", true);
        await StartAsync();
        await TurnRunsAsync();
        Choose(c => c with { OwnTools = false });
        AssistantTask task = await ReadyAsync(1);
        Assert.Equal("ready", task.Status);
        Assert.True(Told(task, "Codex was stopped"));
        Assert.Contains(task.Changes, c => c.Path == "notes.txt");

        codex.Flag("hold", false);
        await SayAsync("go on");
        await ReadyAsync(2);
        Assert.False(CodexTurnsFake.Own(codex.Asked("turn/start")[1]));
    }

    [Theory]
    [InlineData("koda")]
    [InlineData("explain")]
    public async Task Koda_never_gets_the_own_tools(string kind)
    {
        Choose(c => c with { OwnTools = true });
        await StartAsync(kind);
        await ReadyAsync(1);
        await SayAsync("and this?");
        await ReadyAsync(2);
        Assert.All(codex.Log().Where(l => l["method"] is not null), l => Assert.False(CodexTurnsFake.Own(l)));
    }

    // ---- 3: whose Codex it is ----

    [Fact]
    public async Task A_conversation_stays_with_its_account_when_another_one_is_chosen_between_two_turns()
    {
        await StartAsync();
        await ReadyAsync(1);
        Choose(c => c with { CodexHome = Path.Combine(temp, "second") });
        using (await OtherTaskAsync("first"))   // the lock of the account it really uses holds it back, the one of the new choice does not
        {
            await SayAsync("second question");
            await UntilAsync(t => Told(t, "waits until it is done"), "the wait");
            Assert.Single(codex.Asked("turn/start"));
        }

        AssistantTask task = await ReadyAsync(2);
        Assert.True(Told(task, "stays with the account it began with"));
        Assert.All(codex.Log(), l => Assert.Equal("first", l["who"]!.GetValue<string>()));
    }

    [Fact]
    public async Task An_account_that_changes_while_a_task_waits_does_not_change_whose_codex_it_uses()
    {
        using (await OtherTaskAsync("first"))
        {
            await StartAsync();
            await UntilAsync(t => Told(t, "waits until it is done"), "the wait");
            Choose(c => c with { CodexHome = Path.Combine(temp, "second") });
        }

        await ReadyAsync(1);
        Assert.All(codex.Log(), l => Assert.Equal("first", l["who"]!.GetValue<string>()));
    }

    [Fact]
    public async Task A_conversation_that_is_resumed_after_a_restart_uses_the_account_it_began_with_and_what_is_allowed_now()
    {
        Choose(c => c with { OwnTools = true });
        await StartAsync();
        await ReadyAsync(1);
        await backend.DisposeAsync();
        Choose(c => c with { CodexHome = Path.Combine(temp, "second"), OwnTools = false });
        backend = Make();
        Assert.Equal("ready", (await backend.ResumeAsync(id, CancellationToken.None)).Status);
        await SayAsync("second question");
        await ReadyAsync(2);
        JsonObject second = codex.Asked("turn/start")[1];
        Assert.Equal("first", second["who"]!.GetValue<string>());
        Assert.False(CodexTurnsFake.Own(second));
    }

    // ---- 150 ----

    [Fact]
    public async Task A_message_waits_for_the_account_as_queued_and_more_messages_go_along_in_one_turn()
    {
        await StartAsync();
        await ReadyAsync(1);
        using (await OtherTaskAsync())
        {
            await SayAsync("second question");
            AssistantTask waits = await UntilAsync(t => Told(t, "waits until it is done"), "the wait");
            Assert.Equal("queued", waits.Status);
            Assert.True(waits.CanMessage);
            await SayAsync("third question");
            // test-pattern-ok: nothing may happen in this time; a busy machine cannot make it fail
            await Task.Delay(700);   // two rounds of the wait
            Assert.Single(codex.Asked("turn/start"));
            Assert.Empty(codex.Asked("turn/steer"));
        }

        await ReadyAsync(2);
        string said = CodexTurnsFake.Said(codex.Asked("turn/start")[1]);
        Assert.Contains("second question", said, StringComparison.Ordinal);
        Assert.Contains("third question", said, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Stop_while_a_message_waits_takes_only_the_message_back()
    {
        await StartAsync();
        await ReadyAsync(1);
        using (await OtherTaskAsync())
        {
            await SayAsync("second question");
            await UntilAsync(t => Told(t, "waits until it is done"), "the wait");
            await backend.StopAsync(id, CancellationToken.None);
            AssistantTask back = await UntilAsync(t => t.Status == "ready", "the message is taken back");
            Assert.True(Told(back, "was not sent"));
            Assert.Contains(back.Changes, c => c.Path == "notes.txt");
        }

        await SayAsync("third question");
        await ReadyAsync(2);
        Assert.DoesNotContain("second question", CodexTurnsFake.Said(codex.Asked("turn/start")[1]), StringComparison.Ordinal);
    }

    [Fact]
    public async Task Reject_while_a_message_waits_starts_no_turn()
    {
        await StartAsync();
        await ReadyAsync(1);
        using (await OtherTaskAsync())
        {
            await SayAsync("second question");
            await UntilAsync(t => Told(t, "waits until it is done"), "the wait");
            await backend.RejectAsync(id, CancellationToken.None);
        }

        await Task.Delay(700);   // the wait would have ended by now
        Assert.Equal("rejected", (await NowAsync()).Status);
        Assert.Single(codex.Asked("turn/start"));
    }

    [Fact]
    public async Task Two_messages_at_the_same_moment_start_one_turn_and_both_arrive()
    {
        await StartAsync();
        await ReadyAsync(1);
        codex.Flag("hold", true);
        using Barrier together = new(2);
        await Task.WhenAll(Both.Select(text => Task.Factory.StartNew(
            () =>
            {
                together.SignalAndWait();
                return SayAsync(text);
            },
            CancellationToken.None, TaskCreationOptions.LongRunning, TaskScheduler.Default).Unwrap()));
        await UntilAsync(
            _ => string.Concat(codex.Log().Where(l => l["text"] is not null).Select(CodexTurnsFake.Said)) is { } all
                && all.Contains("left", StringComparison.Ordinal) && all.Contains("right", StringComparison.Ordinal),
            "both messages arrive");
        codex.Flag("hold", false);
        await ReadyAsync(2);
        Assert.DoesNotContain(codex.Log(), l => l["twoTurns"] is not null);
    }

    [Fact]
    public async Task A_message_while_codex_is_started_again_goes_along_in_the_turn_that_is_prepared()
    {
        Choose(c => c with { OwnTools = true, Together = true });   // no wait for the account, that would hide a second turn
        await StartAsync();
        await ReadyAsync(1);
        Choose(c => c with { OwnTools = false });
        codex.Flag("slow-resume", true);
        await SayAsync("second question");
        AssistantTask prepared = await UntilAsync(_ => codex.Asked("thread/resume").Length == 1, "Codex is started again");
        Assert.Equal("preparing", prepared.Status);
        await SayAsync("third question");
        codex.Flag("slow-resume", false);
        await ReadyAsync(2);
        string said = CodexTurnsFake.Said(codex.Asked("turn/start")[1]);
        Assert.Contains("second question", said, StringComparison.Ordinal);
        Assert.Contains("third question", said, StringComparison.Ordinal);
        Assert.Single(codex.Asked("thread/resume"));
    }

    [Fact]
    public async Task A_message_before_codex_named_its_turn_is_kept_and_steers_that_turn()
    {
        codex.Flag("slow-start", true);
        codex.Flag("hold", true);
        await StartAsync();
        await UntilAsync(_ => codex.Asked("turn/start").Length == 1, "the turn begins");
        await SayAsync("one more thing");
        Assert.Empty(codex.Asked("turn/steer"));
        codex.Flag("slow-start", false);
        await UntilAsync(_ => codex.Asked("turn/steer").Length == 1, "the message arrives");
        Assert.Contains("one more thing", CodexTurnsFake.Said(codex.Asked("turn/steer")[0]), StringComparison.Ordinal);
        codex.Flag("hold", false);
        await ReadyAsync(1);
    }

    [Fact]
    public async Task A_message_to_a_turn_that_codex_no_longer_knows_is_kept_and_starts_the_next_turn()
    {
        codex.Flag("hold", true);
        codex.Flag("no-turn", true);
        await StartAsync();
        await TurnRunsAsync();
        await SayAsync("are you there");
        await UntilAsync(_ => codex.Asked("turn/start").Length == 2, "a new turn");
        codex.Flag("hold", false);
        AssistantTask task = await ReadyAsync(2);
        Assert.Contains("are you there", CodexTurnsFake.Said(codex.Asked("turn/start")[1]), StringComparison.Ordinal);
        Assert.True(Told(task, "between two turns"));
    }
}
