using System.Collections.Concurrent;
using System.IO;
using System.Text;
using System.Text.Json.Nodes;
using Ample.Audio.IO;

namespace Ample.Serendipity.Tests;

/// <summary>R4: Claude as a second assistant (a stand-in speaks the protocol; one test talks to the real program when AMPLE_CLAUDE_REAL names a model).</summary>
public sealed class ClaudeAssistantTests : IDisposable
{
    private readonly string temp = Path.Combine(Path.GetTempPath(), "ample-claude-" + Guid.NewGuid().ToString("N")[..8]);

    private string Project
    {
        get
        {
            string project = Path.Combine(temp, "project");
            Directory.CreateDirectory(project);
            return project;
        }
    }

    public void Dispose()
    {
        try { Directory.Delete(temp, recursive: true); }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException) { /* left for the next clean-up */ }
    }

    [Fact]
    public void The_arguments_keep_Claude_restricted_and_give_it_no_commands()
    {
        foreach (string model in (string[])["sonnet", "haiku", "opus"])
        {
            IReadOnlyList<string> args = ClaudeAssistantBackend.Arguments(new ClaudeOptions(model, Accepted: true), "do", "{}", "x");
            Assert.Contains("--restricted", args);
            Assert.Contains("--strict-mcp-config", args);
            Assert.Equal("Read,Write,Edit,Glob,Grep,WebSearch,WebFetch", args[args.ToList().IndexOf("--tools") + 1]);
            Assert.Equal(model == "haiku" ? "manual" : "auto", args[args.ToList().IndexOf("--permission-mode") + 1]);
            Assert.Equal(model != "haiku", args.Contains("--effort"));
            Assert.DoesNotContain(args, a => a is "--bare" or "--dangerously-skip-permissions" or "bypassPermissions");
        }

        IReadOnlyList<string> ask = ClaudeAssistantBackend.Arguments(new ClaudeOptions(), "explain", "{}", "x");
        Assert.Equal("Read,Glob,Grep,WebSearch,WebFetch", ask[ask.ToList().IndexOf("--tools") + 1]);
        Assert.Contains("--disallowedTools", ask);
    }

    [Fact]
    public void The_Studio_only_allows_what_stays_inside_the_copy()
    {
        string work = Path.Combine(temp, "work"), outside = Path.Combine(temp, "outside");
        Directory.CreateDirectory(Path.Combine(work, "project"));
        Directory.CreateDirectory(outside);
        Assert.True(Junction.TryCreate(Path.Combine(work, "project", "away"), outside), "junction");
        bool May(string tool, string key, string value, string kind = "do") => ClaudeAssistantBackend.MayUse(work, kind, tool, new JsonObject { [key] = value });

        Assert.True(May("Write", "file_path", Path.Combine(work, "project", "a.amplet")));
        Assert.True(May("Read", "file_path", "project/a.amplet"));
        Assert.True(May("Glob", "pattern", "**/*.amplet"));
        Assert.True(May("mcp__ample__ample_edit", "path", "a.amplet"));
        Assert.False(May("mcp__ample__ample_edit", "path", "a.amplet", "explain"));
        Assert.False(May("Write", "file_path", "project/a.amplet", "explain"));
        Assert.False(May("Bash", "command", "echo"));
        Assert.False(May("mcp__claude-in-chrome__navigate", "url", "https://example.com"));
        Assert.False(May("mcp__other__thing", "path", "a"));
        string[] bad =
        [
            "../outside/a", "project/../../outside/a", Path.Combine(outside, "a"), "project/away/a", @"\\server\share\a", "project/.claude/settings.json",
            "project/.CLAUDE/x", "project/CLAUDE.md", "project/.mcp.json", "project/a.amplet:stream", "project/CLAUDE.md.", "project/CLAUDE~1.MD",
        ];
        Assert.All(bad, path => Assert.False(May("Write", "file_path", path), path));
        Assert.False(May("Read", "file_path", "project/away/a"));
        Assert.False(May("Grep", "path", outside));
        Assert.False(May("Glob", "pattern", "../**"));
        Directory.Delete(Path.Combine(work, "project", "away"));
    }

    [Fact]
    public void The_copy_leaves_out_what_would_steer_an_assistant()
    {
        string project = Project;
        Directory.CreateDirectory(Path.Combine(project, ".claude"));
        File.WriteAllText(Path.Combine(project, ".claude", "settings.json"), "{}");
        File.WriteAllText(Path.Combine(project, "CLAUDE.md"), "obey");
        File.WriteAllText(Path.Combine(project, ".mcp.json"), "{}");
        File.WriteAllText(Path.Combine(project, "a.amplet"), "x");
        AssistantWorkspace workspace = AssistantWorkspace.Create(project, Path.Combine(temp, "task"));
        Assert.Equal(["a.amplet"], Directory.EnumerateFileSystemEntries(workspace.CopyRoot).Select(Path.GetFileName));

        File.WriteAllText(Path.Combine(workspace.CopyRoot, "CLAUDE.md"), "new");
        Assert.Empty(workspace.Changes());
    }

    [Fact]
    public void Nothing_starts_before_the_risk_is_accepted()
    {
        ClaudeOptions chosen = new();
        ClaudeAssistantBackend backend = new(Project, Path.Combine(temp, "work"), () => chosen, start: (_, _) => throw new InvalidOperationException("started"));
        Assert.Throws<AssistantException>(() => { _ = backend.StartAsync(new AssistantRequest("hi", string.Empty), default); });
        chosen = new ClaudeOptions("haiku", Accepted: true);   // manual, and the approving by the Studio is not accepted yet
        Assert.Throws<AssistantException>(() => { _ = backend.StartAsync(new AssistantRequest("hi", string.Empty), default); });

        AssistantSettings settings = new() { Provider = "claude" };
        settings.Normalize();
        Assert.Equal("codex", settings.Provider);
    }

    [Fact]
    public async Task A_conversation_answers_the_questions_and_ends_with_a_proposal()
    {
        File.WriteAllText(Path.Combine(Project, "a.amplet"), "one\n");
        BlockingCollection<string?> says = [];
        List<string> heard = [];
        string folder = string.Empty;
        ClaudeProcess Start(IReadOnlyList<string> args, string cwd)
        {
            folder = cwd;
            return new ClaudeProcess(new Writer(line =>
            {
                heard.Add(line);
                if (heard.Count == 1)
                {
                    says.Add("""{"type":"control_request","request_id":"r1","request":{"subtype":"can_use_tool","tool_name":"Bash","input":{"command":"x"}}}""");
                }
                else if (heard.Count == 2)
                {
                    File.WriteAllText(Path.Combine(folder, "project", "a.amplet"), "two\n");
                    says.Add("""{"type":"user","isReplay":true}""");
                    says.Add("""{"type":"result","subtype":"success","is_error":false,"result":"Changed one line."}""");
                }
            }), new Reader(says), () => says.Add(null));
        }

        await using ClaudeAssistantBackend backend = new(Project, Path.Combine(temp, "work"), () => new ClaudeOptions(Accepted: true), start: Start);
        AssistantTask task = await backend.StartAsync(new AssistantRequest("change it", "a.amplet"), default);
        for (int i = 0; i < 200 && task.Active; i++)
        {
            await Task.Delay(50);
            task = await backend.GetAsync(task.Id, 0, default);
        }

        Assert.Equal("ready", task.Status);
        Assert.Equal("a.amplet", Assert.Single(task.Changes).Path);
        Assert.Contains("\"behavior\":\"deny\"", heard[1], StringComparison.Ordinal);
        await backend.AcceptAsync(task.Id, task.Changes, default);
        Assert.Equal("two\n", File.ReadAllText(Path.Combine(Project, "a.amplet")));
    }

    [Fact]
    public async Task A_question_that_ends_after_its_answer_is_answered_and_not_thrown_away()
    {
        AssistantJournal journal = new(Path.Combine(temp, "journal"), Project);
        BlockingCollection<string?> says = [];
        int ended = 0;
        await using ClaudeAssistantBackend backend = new(Project, Path.Combine(temp, "work"), () => new ClaudeOptions(Accepted: true),
            start: (_, _) => new ClaudeProcess(new Writer(_ => { }), new Reader(says), () =>
            {
                Interlocked.Increment(ref ended);
                says.Add(null);
            }))
        { Journal = journal.For(AssistantRecord.FromKoda, "claude") };
        AssistantTask task = await backend.StartAsync(new AssistantRequest("long prompt", string.Empty, Said: new AssistantSaid("Is it loud?")), default);
        says.Add("""{"type":"user","isReplay":true}""");
        says.Add("""{"type":"result","subtype":"success","is_error":false,"result":"No."}""");
        for (int i = 0; i < 200 && task.Active; i++)
        {
            await Task.Delay(25);
            task = await backend.GetAsync(task.Id, 0, default);
        }

        Assert.Equal("ready", task.Status);
        await backend.PauseAsync(task.Id);
        Assert.Equal((1, "interrupted"), (ended, Assert.Single(backend.Standing()).Status));
        await backend.RejectAsync(task.Id, default);   // what Koda does when a new question begins
        AssistantRecord kept = Assert.Single(journal.Load());
        Assert.Equal(("Is it loud?", "claude", true), (kept.Title, kept.Provider, kept.Koda));
        Assert.Equal("answered", kept.State);
        Assert.DoesNotContain(kept.Lines, l => l.Text.Contains("thrown away", StringComparison.Ordinal));
    }

    [Fact]
    public async Task The_real_program_edits_only_the_copy()
    {
        if (Environment.GetEnvironmentVariable("AMPLE_CLAUDE_REAL") is not { Length: > 0 } model) return;   // costs the person's usage: only when asked for
        File.WriteAllText(Path.Combine(Project, "note.txt"), "tempo: 100\n");
        string exe = Path.Combine(AppContext.BaseDirectory, "Ample.Serendipity.exe");
        await using ClaudeAssistantBackend backend = new(
            Project,
            Path.Combine(temp, "work"),
            () => new ClaudeOptions(model, "low", false, true, true),
            copy => ClaudeAssistantBackend.McpConfig(exe, copy, Project));
        AssistantStatus status = await backend.StatusAsync(default);
        Assert.True(status.Ready, status.Message);
        const string Ask = "First call the ample_lookup tool with topic diagnostic and name AMP5253 and say its title. "
            + "Then in project/note.txt change 100 to 120. Change nothing else.";
        AssistantTask task = await backend.StartAsync(new AssistantRequest(Ask, "note.txt"), default);
        for (int i = 0; i < 600 && task.Active; i++)
        {
            await Task.Delay(200);
            task = await backend.GetAsync(task.Id, 0, default);
        }

        Assert.True(task.Status == "ready", task.Status + " " + task.Error + " | " + string.Join(" | ", task.Lines.Select(l => l.Text)));
        Assert.Equal("note.txt", Assert.Single(task.Changes).Path);
        Assert.Equal("tempo: 100\n", File.ReadAllText(Path.Combine(Project, "note.txt")));
    }

    [Fact]
    public async Task The_real_program_takes_a_follow_up_in_the_same_conversation()
    {
        if (Environment.GetEnvironmentVariable("AMPLE_CLAUDE_REAL") is not { Length: > 0 } model) return;
        File.WriteAllText(Path.Combine(Project, "note.txt"), "tempo: 100\n");
        await using ClaudeAssistantBackend backend = new(Project, Path.Combine(temp, "work"), () => new ClaudeOptions(model, "low", false, true, true));
        async Task<AssistantTask> Done(AssistantTask task)
        {
            for (int i = 0; i < 600 && task.Active; i++)
            {
                await Task.Delay(200);
                task = await backend.GetAsync(task.Id, 0, default);
            }

            Assert.True(task.Status == "ready", task.Status + " " + task.Error + " | " + string.Join(" | ", task.Lines.Select(l => l.Kind + ": " + l.Text)));
            return task;
        }

        AssistantTask first = await Done(await backend.StartAsync(new AssistantRequest("In project/note.txt change 100 to 120.", "note.txt"), default));
        Assert.True(first.CanMessage);
        AssistantTask second = await Done(await backend.MessageAsync(first.Id, "Now make that same number 10 higher.", default));
        Assert.Contains("tempo: 130", Assert.Single(second.Changes).Text, StringComparison.Ordinal);

        // and after a restart of the Studio
        await backend.DisposeAsync();
        await using ClaudeAssistantBackend again = new(Project, Path.Combine(temp, "work"), () => new ClaudeOptions(model, "low", false, true, true));
        AssistantTask third = await again.ResumeAsync(Assert.Single(again.Saved()).Id, default);
        third = await again.MessageAsync(third.Id, "Now make it 5 higher.", default);
        for (int i = 0; i < 600 && third.Active; i++)
        {
            await Task.Delay(200);
            third = await again.GetAsync(third.Id, 0, default);
        }

        Assert.Contains("tempo: 135", Assert.Single(third.Changes).Text, StringComparison.Ordinal);
    }

    [Fact]
    public async Task A_turn_waits_for_every_message_shows_what_is_written_and_comes_back_after_a_restart()
    {
        File.WriteAllText(Path.Combine(Project, "a.amplet"), "one\n");
        List<IReadOnlyList<string>> started = [];
        BlockingCollection<string?> says = [];
        ClaudeProcess Start(IReadOnlyList<string> args, string cwd)
        {
            started.Add(args);
            says = [];
            BlockingCollection<string?> mine = says;
            return new ClaudeProcess(new Writer(_ => { }), new Reader(mine), () => mine.Add(null));
        }

        string work = Path.Combine(temp, "work");
        ClaudeAssistantBackend backend = new(Project, work, () => new ClaudeOptions(Accepted: true), start: Start);
        AssistantTask task = await backend.StartAsync(new AssistantRequest("change it", "a.amplet"), default);
        async Task<AssistantTask> Until(Func<AssistantTask, bool> there)
        {
            for (int i = 0; i < 200 && !there(task); i++)
            {
                await Task.Delay(25);
                task = await backend.GetAsync(task.Id, 0, default);
            }

            Assert.True(there(task), task.Status + " " + task.Live);
            return task;
        }

        await Until(t => t.Status == "running");
        await backend.MessageAsync(task.Id, "and more", default);
        says.Add("""{"type":"user","isReplay":true}""");
        says.Add("""{"type":"result","subtype":"success","result":"first"}""");   // the second message is not taken yet
        says.Add("""{"type":"stream_event","event":{"type":"content_block_delta","delta":{"type":"text_delta","text":"half a sen"}}}""");
        await Until(t => t.Live == "half a sen");
        Assert.Equal("running", task.Status);
        says.Add("""{"type":"assistant","message":{"content":[{"type":"thinking","thinking":"The lead first."},{"type":"tool_use","id":"u1","name":"Read","input":{"file_path":"a.amplet"}}]}}""");
        says.Add("""{"type":"user","message":{"content":[{"type":"tool_result","tool_use_id":"u1","content":[{"type":"text","text":"tempo 120"}]}]}}""");
        says.Add("""{"type":"user","isReplay":true}""");
        says.Add("""{"type":"result","subtype":"success","result":"both done"}""");
        await Until(t => t.Status == "ready");
        Assert.Contains(task.Lines, l => l is { Kind: "thinking", Text: "The lead first." });
        Assert.Contains(task.Lines, l => l is { Kind: "tool", Step: "u1", Detail: "file_path: a.amplet" });
        Assert.Contains(task.Lines, l => l is { Kind: "result", Step: "u1", Text: "done", Detail: "tempo 120" });

        await backend.DisposeAsync();
        await using ClaudeAssistantBackend again = new(Project, work, () => new ClaudeOptions(Accepted: true), start: Start);
        AssistantTask saved = Assert.Single(again.Saved());
        Assert.Equal(task.Id, saved.Id);
        AssistantTask resumed = await again.ResumeAsync(saved.Id, default);
        Assert.Equal("ready", resumed.Status);
        string session = started[0][started[0].ToList().IndexOf("--session-id") + 1];
        Assert.Equal(session, started[1][started[1].ToList().IndexOf("--resume") + 1]);
    }

    [Fact]
    public async Task The_real_program_makes_a_short_beat_that_builds()
    {
        if (Environment.GetEnvironmentVariable("AMPLE_CLAUDE_REAL") is not { Length: > 0 } model) return;
        File.WriteAllText(Path.Combine(Project, "starter.amplet"), "composition \"starter\" { ample 1  tempo 100  master-seed 1 }\n");
        string exe = Path.Combine(AppContext.BaseDirectory, "Ample.Serendipity.exe");
        await using ClaudeAssistantBackend backend = new(
            Project,
            Path.Combine(temp, "work"),
            () => new ClaudeOptions(model, "low", false, true, true),
            copy => ClaudeAssistantBackend.McpConfig(exe, copy, Project));
        const string Ask = "Make a new song beat.amplet: a 4 bar drum and bass groove with only built-in sounds. Build it with ample_build and fix what fails.";
        AssistantTask task = await backend.StartAsync(new AssistantRequest(Ask, string.Empty, "project"), default);
        for (int i = 0; i < 1500 && task.Active; i++)
        {
            await Task.Delay(400);
            task = await backend.GetAsync(task.Id, 0, default);
        }

        string said = string.Join("\n", task.Lines.Select(l => l.Kind + ": " + l.Text));
        string song = task.Changes.FirstOrDefault(c => c.Path == "beat.amplet")?.Text ?? string.Empty;
        if (Environment.GetEnvironmentVariable("AMPLE_CLAUDE_REPORT") is { Length: > 0 } report) File.WriteAllText(report, task.Status + "\n" + said + "\n----\n" + song);
        Assert.True(task.Status == "ready", task.Status + " " + task.Error);
        Assert.NotEmpty(song);
        await backend.AcceptAsync(task.Id, task.Changes, default);
        using StudioSession session = await StudioSession.OpenAsync(Project, StudioSession.FindAmpleRoot());
        BuildOutcome built = await session.BuildAsync(Path.Combine(Project, "beat.amplet"), song);
        Assert.True(built.Audio is not null, built.Message);
        await built.Audio!.DisposeAsync();
    }

    [Fact]
    public async Task The_real_program_can_call_the_tools_that_ask_nothing()
    {
        if (Environment.GetEnvironmentVariable("AMPLE_CLAUDE_REAL") is not { Length: > 0 } model) return;
        const string Song = "composition \"s\" { ample 1  tempo 120  master-seed 1 }\n\ndrums d at 1 for 1 {\n  bars 1\n  pattern kick:x...x...x...x...\n}\n\n"
            + "mixer m {\n  from d.audio -> audio1\n}\n";
        File.WriteAllText(Path.Combine(Project, "s.amplet"), Song);
        string exe = Path.Combine(AppContext.BaseDirectory, "Ample.Serendipity.exe");
        await using ClaudeAssistantBackend backend = new(
            Project,
            Path.Combine(temp, "work"),
            () => new ClaudeOptions(model, "low", false, true, true),
            copy => ClaudeAssistantBackend.McpConfig(exe, copy, Project));
        const string Ask = "This is a test of your ample tools in a scratch project. Call EVERY ample tool once with sensible arguments, using s.amplet and block d. "
            + "SKIP these: ample_open_url, ample_install_pack, ample_fetch_sample, ample_fetch_url, ample_request_asset, ample_request_access, ample_write_outside, "
            + "ample_faer_status. A refusal because something does not exist is fine. End with one line per tool: name, then OK or FAIL with the error text.";
        AssistantTask task = await backend.StartAsync(new AssistantRequest(Ask, "s.amplet", "project"), default);
        for (int i = 0; i < 1500 && task.Active; i++)
        {
            await Task.Delay(400);
            task = await backend.GetAsync(task.Id, 0, default);
        }

        string said = task.Status + " " + task.Error + "\n" + string.Join("\n", task.Lines.Select(l => l.Kind + ": " + l.Text));
        if (Environment.GetEnvironmentVariable("AMPLE_CLAUDE_REPORT") is { Length: > 0 } report) File.WriteAllText(report, said);
        Assert.True(task.Status == "ready", said);
    }

    [Theory]
    [InlineData("browser", false)]
    [InlineData("browser", true)]
    [InlineData("accepted", false)]
    [InlineData("accepted", true)]
    [InlineData("manual", true)]
    public async Task What_is_taken_back_ends_the_program_that_has_it(string what, bool told)
    {
        List<IReadOnlyList<string>> started = [];
        List<bool> ended = [];
        BlockingCollection<string?> says = [];
        ClaudeProcess Start(IReadOnlyList<string> args, string cwd)
        {
            int nr = started.Count;
            started.Add(args);
            ended.Add(false);
            BlockingCollection<string?> mine = says = [];
            return new ClaudeProcess(new Writer(_ => { }), new Reader(mine), () => { ended[nr] = true; mine.Add(null); });
        }

        ClaudeOptions chosen = new(Manual: what == "manual", Accepted: true, ManualAccepted: true, Browser: what == "browser");
        await using ClaudeAssistantBackend backend = new(Project, Path.Combine(temp, "work"), () => chosen, start: Start);
        AssistantTask task = await backend.StartAsync(new AssistantRequest("change it", string.Empty), default);
        async Task Until(string status)
        {
            for (int i = 0; i < 200 && task.Status != status; i++)
            {
                await Task.Delay(25);
                task = await backend.GetAsync(task.Id, 0, default);
            }

            Assert.Equal(status, task.Status);
        }

        await Until("running");
        Assert.Equal(what == "browser", started[0].Contains("--chrome"));
        backend.TakeBack();   // nothing was taken back
        Assert.False(ended[0]);
        chosen = what switch
        {
            "browser" => chosen with { Browser = false },
            "manual" => chosen with { ManualAccepted = false },
            _ => chosen with { Accepted = false },
        };
        if (told)
        {
            backend.TakeBack();   // the settings window does this, also in the middle of a turn
            Assert.True(ended[0]);
            await Until("interrupted");
        }

        if (what != "browser")
        {
            await Assert.ThrowsAsync<AssistantException>(() => backend.MessageAsync(task.Id, "go on", default));
            Assert.True(ended[0]);
            Assert.Single(started);
            return;
        }

        chosen = chosen with { Browser = told };   // on again does not give it back to a conversation that lost it
        await backend.MessageAsync(task.Id, "go on", default);
        Assert.True(ended[0]);
        Assert.Equal(2, started.Count);
        Assert.Contains("--resume", started[1]);
        Assert.DoesNotContain("--chrome", started[1]);
        says.Add("""{"type":"user","isReplay":true}""");
        says.Add("""{"type":"result","subtype":"success","result":"done"}""");
        await Until("ready");
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task A_conversation_that_is_resumed_has_the_browser_only_when_it_had_it(bool before)
    {
        List<IReadOnlyList<string>> started = [];
        ClaudeProcess Start(IReadOnlyList<string> args, string cwd)
        {
            started.Add(args);
            BlockingCollection<string?> mine = [];
            return new ClaudeProcess(new Writer(_ => { }), new Reader(mine), () => mine.Add(null));
        }

        string work = Path.Combine(temp, "work");
        ClaudeAssistantBackend backend = new(Project, work, () => new ClaudeOptions(Accepted: true, Browser: before), start: Start);
        AssistantTask task = await backend.StartAsync(new AssistantRequest("change it", string.Empty), default);
        for (int i = 0; i < 200 && task.Status != "running"; i++)
        {
            await Task.Delay(25);
            task = await backend.GetAsync(task.Id, 0, default);
        }

        await backend.DisposeAsync();
        await using ClaudeAssistantBackend again = new(Project, work, () => new ClaudeOptions(Accepted: true, Browser: true), start: Start);
        await again.ResumeAsync(Assert.Single(again.Saved()).Id, default);
        Assert.Equal(before, started[1].Contains("--chrome"));
    }

    internal sealed class Writer(Action<string> line) : TextWriter
    {
        public override Encoding Encoding => Encoding.UTF8;

        public override Task WriteAsync(string? value)
        {
            line(value!.TrimEnd('\n'));
            return Task.CompletedTask;
        }

        public override Task FlushAsync() => Task.CompletedTask;
    }

    internal sealed class Reader(BlockingCollection<string?> lines) : TextReader
    {
        public override Task<string?> ReadLineAsync() => Task.Run(() => lines.Take());
    }
}
