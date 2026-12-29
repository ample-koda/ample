using System.IO;

namespace Ample.Serendipity.Tests;

/// <summary>The assistant (plan/native-studio-gaps.md R1): the temporary copy of a project, and Codex through the app-server protocol (a stand-in Codex written below).</summary>
[Collection("Fake Codex (process-wide environment variables)")]
public sealed class AssistantTests : IDisposable
{
    // A stand-in for the Codex app-server: it answers the calls the Studio makes and "does" one task in project/ of its working folder.
    // Words in the prompt choose what it does: ASK (asks to approve a command first), NEW (adds a file), DELETE (removes old.txt), HANG (never ends).
    internal const string FakeCodex = """
        const fs = require('fs');
        const path = require('path');
        const NL = String.fromCharCode(10);
        let buffer = '';
        const send = (o) => process.stdout.write(JSON.stringify(o) + NL);
        const waiting = {};
        process.stdin.setEncoding('utf8');
        process.stdin.on('data', (chunk) => {
          buffer += chunk;
          let i;
          while ((i = buffer.indexOf(NL)) >= 0) {
            const line = buffer.slice(0, i).trim();
            buffer = buffer.slice(i + 1);
            if (line) handle(JSON.parse(line));
          }
        });
        const signedIn = () => !process.env.FAKE_CODEX_STATE || fs.existsSync(process.env.FAKE_CODEX_STATE);
        const record = (kind, params) => {
          if (process.env.FAKE_CODEX_LOG) fs.appendFileSync(process.env.FAKE_CODEX_LOG, JSON.stringify({ kind, params, home: process.env.CODEX_HOME || null, argv: process.argv.slice(2) }) + NL);
        };
        function handle(m) {
          if (m.method === undefined && m.id !== undefined) { if (waiting[m.id]) { waiting[m.id](m.result); delete waiting[m.id]; } return; }
          if (m.id === undefined) return;
          const reply = (result) => send({ id: m.id, result });
          switch (m.method) {
            case 'initialize': return reply({ userAgent: 'fake' });
            case 'account/read': return reply({ account: signedIn() ? { type: 'chatgpt', email: 'person@example.org' } : null });
            case 'account/login/start':
              reply({ userCode: 'ABCD-1234', verificationUrl: process.env.FAKE_CODEX_URL || 'https://auth.openai.com/codex/device', loginId: 'l1' });
              setTimeout(() => {
                if (process.env.FAKE_CODEX_STATE) fs.writeFileSync(process.env.FAKE_CODEX_STATE, 'x');
                send({ method: 'account/login/completed', params: { success: true } });
              }, 100);
              return undefined;
            case 'model/list': return reply({ data: [{ model: 'fake-1', hidden: false }, { model: 'secret', hidden: true }] });
            case 'thread/start': record('thread', m.params); return reply({ thread: { id: 't1' } });
            case 'thread/resume': record('resume', m.params); return reply({ thread: { id: m.params.threadId } });
            case 'turn/start':
              record('turn', m.params);
              reply({ turn: { id: 'u1', status: 'inProgress' } });
              setTimeout(() => work(String(m.params.input[0].text)), 20);
              return undefined;
            case 'config/read': return reply({ config: {}, origins: {}, layers: [] });
            case 'experimentalFeature/list':
            case 'mcpServerStatus/list': return reply({ data: [], nextCursor: null });
            default: return reply({});
          }
        }
        async function work(prompt) {
          if (prompt.includes('HANG')) return;
          if (prompt.includes('ASK')) {
            const answer = new Promise((resolve) => { waiting[9001] = resolve; });
            send({ id: 9001, method: 'item/commandExecution/requestApproval', params: { command: 'dir', cwd: process.cwd() } });
            const result = await answer;
            if (result.decision === 'decline' || result.decision === 'cancel') {
              send({ method: 'item/completed', params: { item: { type: 'agentMessage', text: 'Denied, so I did nothing.' } } });
              send({ method: 'turn/completed', params: { turn: { id: 'u1', status: 'completed' } } });
              return;
            }
          }
          const song = path.join(process.cwd(), 'project', 'song.amplet');
          fs.writeFileSync(song, fs.readFileSync(song, 'utf8') + '# a comment from the fake Codex' + NL);
          if (prompt.includes('NEW')) fs.writeFileSync(path.join(process.cwd(), 'project', 'new.amplet'), 'tempo 90' + NL);
          if (prompt.includes('DELETE')) fs.unlinkSync(path.join(process.cwd(), 'project', 'old.txt'));
          send({ method: 'item/started', params: { item: { type: 'commandExecution', command: 'edit song.amplet' } } });
          send({ method: 'item/completed', params: { item: { type: 'reasoning', id: 'r1', summary: ['**Reading** the song'] } } });
          send({ method: 'item/started', params: { item: { type: 'mcpToolCall', id: 's1', tool: 'ample_block', arguments: { name: 'lead', thinking: 'x' } } } });
          send({ method: 'item/completed', params: { item: { type: 'mcpToolCall', id: 's1', tool: 'ample_block', status: 'completed', durationMs: 420, arguments: { name: 'lead' },
            result: { content: [{ type: 'text', text: 'synth lead, password=hunter2' }] } } } });
          send({ method: 'item/started', params: { item: { type: 'commandExecution', id: 's2', command: 'dir nowhere' } } });
          send({ method: 'item/completed', params: { item: { type: 'commandExecution', id: 's2', command: 'dir nowhere', status: 'failed', exitCode: 1, aggregatedOutput: 'no such folder' } } });
          send({ method: 'item/completed', params: { item: { type: 'agentMessage', text: 'Added a comment.' } } });
          send({ method: 'turn/completed', params: { turn: { id: 'u1', status: 'completed' } } });
        }
        """;

    private readonly string temp = Path.Combine(Path.GetTempPath(), "ample-assistant-" + Guid.NewGuid().ToString("N")[..8]);
    private readonly string project;
    private readonly string work;
    private readonly string fake;

    public AssistantTests()
    {
        project = Path.Combine(temp, "project");
        work = Path.Combine(temp, "work");
        Directory.CreateDirectory(Path.Combine(project, ".ample"));
        Directory.CreateDirectory(Path.Combine(project, "samples"));
        Directory.CreateDirectory(Path.Combine(project, "bin"));
        File.WriteAllText(Path.Combine(project, "song.amplet"), "tempo 120\n");
        File.WriteAllText(Path.Combine(project, "old.txt"), "old\n");
        File.WriteAllText(Path.Combine(project, ".ample", "private.txt"), "secret\n");
        File.WriteAllText(Path.Combine(project, "bin", "x.txt"), "built\n");
        File.WriteAllBytes(Path.Combine(project, "samples", "kick.wav"), [0x52, 0x49, 0x00, 0x01]);
        File.WriteAllText(Path.Combine(project, "big.txt"), new string('a', AssistantWorkspace.MaxFileBytes + 1));
        fake = Path.Combine(temp, "fake-codex.js");
        File.WriteAllText(fake, FakeCodex);
    }

    public void Dispose()
    {
        try { Directory.Delete(temp, recursive: true); }
        catch (IOException) { /* a process still holds a file: the temp folder is left */ }
    }

    [Fact]
    public void The_copy_has_the_text_files_and_not_the_private_folder_the_build_folders_binaries_or_big_files()
    {
        AssistantWorkspace space = AssistantWorkspace.Create(project, Path.Combine(work, "a"));
        string[] copied =
        [
            .. Directory.EnumerateFiles(space.CopyRoot, "*", SearchOption.AllDirectories)
                .Select(f => Path.GetRelativePath(space.CopyRoot, f).Replace('\\', '/'))
                .Order(StringComparer.Ordinal),
        ];
        Assert.Equal(["old.txt", "song.amplet"], copied);
        Assert.Equal(2, space.Skipped);   // the wav and the big file
        Assert.Empty(space.Changes());
        Assert.Throws<AssistantException>(() => AssistantWorkspace.Create(project, Path.Combine(project, "inside")));   // a work folder inside the project is refused
    }

    [Fact]
    public void Changes_lists_what_was_added_changed_and_deleted_and_the_project_stays_as_it_was()
    {
        AssistantWorkspace space = AssistantWorkspace.Create(project, Path.Combine(work, "b"));
        File.WriteAllText(Path.Combine(space.CopyRoot, "song.amplet"), "tempo 120\nmix 30\n");
        File.WriteAllText(Path.Combine(space.CopyRoot, "new.amplet"), "tempo 90\n");
        File.Delete(Path.Combine(space.CopyRoot, "old.txt"));
        IReadOnlyList<AssistantChange> changes = space.Changes();
        Assert.Equal([("new.amplet", "added", 1, 0), ("old.txt", "deleted", 0, 1), ("song.amplet", "modified", 1, 0)], changes.Select(c => (c.Path, c.Status, c.Added, c.Removed)));
        Assert.Contains("+mix 30", changes[2].Diff);
        Assert.Equal("tempo 120\n", File.ReadAllText(Path.Combine(project, "song.amplet")));
        Assert.True(File.Exists(Path.Combine(project, "old.txt")));
    }

    [Fact]
    public void Apply_takes_the_changes_over_and_refuses_a_file_that_changed_meanwhile_and_every_path_that_is_not_the_projects()
    {
        AssistantWorkspace space = AssistantWorkspace.Create(project, Path.Combine(work, "c"));
        File.WriteAllText(Path.Combine(space.CopyRoot, "song.amplet"), "tempo 120\nmix 30\n");
        File.WriteAllText(Path.Combine(space.CopyRoot, "new.amplet"), "tempo 90\n");
        File.Delete(Path.Combine(space.CopyRoot, "old.txt"));
        File.WriteAllText(Path.Combine(project, "old.txt"), "the person edited this\n");   // changed in the project meanwhile
        IReadOnlyList<AssistantChange> shown = space.Changes();
        Assert.Equal(["new.amplet", "old.txt", "song.amplet"], shown.Select(c => c.Path));
        (IReadOnlyList<string> written, IReadOnlyList<string> skipped) = space.Apply(shown);
        Assert.Equal(["new.amplet", "song.amplet"], written);
        Assert.Contains("old.txt: it changed in the project", Assert.Single(skipped));
        Assert.Equal("tempo 120\nmix 30\n", File.ReadAllText(Path.Combine(project, "song.amplet")));
        Assert.Equal("the person edited this\n", File.ReadAllText(Path.Combine(project, "old.txt")));

        // a path from outside is never text to join: none of these writes anything
        string outside = Path.Combine(temp, "escaped.txt");
        string[] bad = ["../escaped.txt", "..\\escaped.txt", "a/../../escaped.txt", ".ample/x.txt", "./.ample/x.txt", ".AMPLE/x.txt", "bin/x.txt", outside, "C:/escaped.txt", "/escaped.txt", ""];
        foreach (string path in bad)
        {
            (IReadOnlyList<string> none, IReadOnlyList<string> refused) = space.Apply([new AssistantChange(path, "added", 1, 0, string.Empty, string.Empty)]);
            Assert.Empty(none);
            Assert.Single(refused);
        }

        Assert.False(File.Exists(outside));
        Assert.False(File.Exists(Path.Combine(project, ".ample", "x.txt")));
    }

    [Fact]
    public void Apply_refuses_what_is_not_what_was_shown_any_more()
    {
        AssistantWorkspace space = AssistantWorkspace.Create(project, Path.Combine(work, "late"));
        string song = Path.Combine(space.CopyRoot, "song.amplet"), fresh = Path.Combine(space.CopyRoot, "new.amplet"), old = Path.Combine(space.CopyRoot, "old.txt");
        string wav = Path.Combine(space.CopyRoot, "hit.wav");
        byte[] sound = [.. "RIFF"u8, 0, 0, 0, 0, .. "WAVE"u8, 1];
        File.WriteAllText(song, "tempo 120\nmix 30\n");
        File.WriteAllText(fresh, "tempo 90\n");
        File.WriteAllBytes(wav, sound);
        File.Delete(old);
        IReadOnlyList<AssistantChange> shown = space.Changes();
        Assert.Equal(["hit.wav", "new.amplet", "old.txt", "song.amplet"], shown.Select(c => c.Path));

        // a program the assistant left running: other text, a deletion, other bytes in a sound, and a deleted file that is back
        File.WriteAllText(song, "tempo 120\nmix 31\n");
        File.Delete(fresh);
        File.WriteAllBytes(wav, [.. sound, 2]);
        File.WriteAllText(old, "not deleted after all\n");
        (IReadOnlyList<string> written, IReadOnlyList<string> skipped) = space.Apply(shown);
        Assert.Empty(written);
        Assert.Equal(4, skipped.Count);
        Assert.All(skipped, s => Assert.Contains("not what was shown any more", s, StringComparison.Ordinal));
        Assert.Equal("tempo 120\n", File.ReadAllText(Path.Combine(project, "song.amplet")));
        Assert.True(File.Exists(Path.Combine(project, "old.txt")));
        Assert.False(File.Exists(Path.Combine(project, "hit.wav")));

        // shown again, it is taken
        (written, skipped) = space.Apply(space.Changes());
        Assert.Empty(skipped);
        Assert.Equal(["hit.wav", "old.txt", "song.amplet"], written);
        Assert.Equal("tempo 120\nmix 31\n", File.ReadAllText(Path.Combine(project, "song.amplet")));
    }

    [Theory]
    [InlineData(300, 0, 0)]
    [InlineData(1000, 602, 0)]   // two lines name the file, 398 lines of the change
    [InlineData(2501, 2103, 501)]
    public void A_long_change_says_how_many_lines_are_not_shown(int lines, int hiddenInThePanel, int hiddenInTheDiff)
    {
        AssistantWorkspace space = AssistantWorkspace.Create(project, Path.Combine(work, "long"));
        File.WriteAllText(Path.Combine(space.CopyRoot, "new.amplet"), string.Concat(Enumerable.Range(1, lines).Select(i => $"# line {i}\n")));
        AssistantChange change = Assert.Single(space.Changes());
        Assert.Equal(lines, change.Added);
        Assert.Equal(hiddenInThePanel, change.FirstLines(400).Hidden);
        Assert.Equal(Math.Min(lines + 2, 400), change.FirstLines(400).Lines.Count);
        if (hiddenInTheDiff == 0) Assert.DoesNotContain("not shown", change.Diff, StringComparison.Ordinal);
        else Assert.EndsWith($"({hiddenInTheDiff} more changed lines are not shown)", change.Diff.TrimEnd(), StringComparison.Ordinal);
    }

    [Fact]
    public async Task Accept_of_a_proposal_that_changed_after_it_was_shown_takes_nothing_over_and_keeps_it_proposed()
    {
        await using CodexAssistantBackend backend = new(project, work, fake);
        AssistantTask task = await WaitAsync(backend, (await backend.StartAsync(new AssistantRequest("Add a comment.", string.Empty), CancellationToken.None)).Id, t => !t.Active);
        File.AppendAllText(Path.Combine(work, task.Id, AssistantWorkspace.CopyName, "song.amplet"), "# written after the review\n");
        AssistantAccepted done = await backend.AcceptAsync(task.Id, task.Changes, CancellationToken.None);
        Assert.Empty(done.Paths);
        Assert.Contains("not what was shown any more", done.Message, StringComparison.Ordinal);
        Assert.Equal("tempo 120\n", File.ReadAllText(Path.Combine(project, "song.amplet")));
        task = await backend.GetAsync(task.Id, 0, CancellationToken.None);
        Assert.Equal("ready", task.Status);
        Assert.Contains("+# written after the review", Assert.Single(task.Changes).Diff, StringComparison.Ordinal);
    }

    [Fact]
    public async Task A_task_with_codex_makes_a_proposal_and_the_project_changes_only_at_accept()
    {
        await using CodexAssistantBackend backend = new(project, work, fake);
        AssistantTask task = await backend.StartAsync(new AssistantRequest("Add a comment. NEW DELETE", "song.amplet"), CancellationToken.None);
        task = await WaitAsync(backend, task.Id, t => !t.Active);
        Assert.Equal("ready", task.Status);
        Assert.Equal(["new.amplet", "old.txt", "song.amplet"], task.Changes.Select(c => c.Path));
        Assert.Contains(task.Lines, l => l.Kind == "assistant" && l.Text == "Added a comment.");
        Assert.Contains(task.Lines, l => l.Kind == "command" && l.Text.Contains("edit song.amplet", StringComparison.Ordinal));
        Assert.Equal("**Reading** the song", Assert.Single(task.Lines, l => l.Kind == "thinking").Text);
        Assert.Equal("name: lead", Assert.Single(task.Lines, l => l is { Kind: "tool", Step: "s1" }).Detail);
        AssistantLine read = Assert.Single(task.Lines, l => l is { Kind: "result", Step: "s1" });
        Assert.Equal(("done · 420 ms", "synth lead, password=\"[REDACTED]\""), (read.Text, read.Detail));
        AssistantLine wrong = Assert.Single(task.Lines, l => l is { Kind: "result", Step: "s2" });
        Assert.Equal(("failed", "no such folder\nExit code 1"), (wrong.Text, wrong.Detail));
        Assert.Equal("tempo 120\n", File.ReadAllText(Path.Combine(project, "song.amplet")));   // not yet
        Assert.True(File.Exists(Path.Combine(project, "old.txt")));
        AssistantAccepted done = await backend.AcceptAsync(task.Id, task.Changes, CancellationToken.None);
        Assert.Equal(["new.amplet", "old.txt", "song.amplet"], done.Paths);
        Assert.Equal("tempo 120\n# a comment from the fake Codex\n", File.ReadAllText(Path.Combine(project, "song.amplet")).ReplaceLineEndings("\n"));
        Assert.False(File.Exists(Path.Combine(project, "old.txt")));
        Assert.Equal("accepted", (await backend.GetAsync(task.Id, 0, CancellationToken.None)).Status);
    }

    [Fact]
    public async Task Accepting_some_files_takes_only_those_over_and_the_rest_stays_proposed_until_it_is_taken_or_thrown_away()
    {
        await using CodexAssistantBackend backend = new(project, work, fake);
        AssistantTask task = await WaitAsync(backend, (await backend.StartAsync(new AssistantRequest("Add a comment. NEW DELETE", string.Empty), CancellationToken.None)).Id, t => !t.Active);
        Assert.Equal(3, task.Changes.Count);
        await Assert.ThrowsAsync<AssistantException>(() => backend.AcceptAsync(
            task.Id, [task.Changes[0] with { Path = "not-proposed.txt" }], CancellationToken.None));   // nothing of what was chosen is proposed
        AssistantAccepted first = await backend.AcceptAsync(task.Id, [task.Changes.Single(c => c.Path == "song.amplet")], CancellationToken.None);
        Assert.Equal(["song.amplet"], first.Paths);
        Assert.Contains("2 file(s) are still proposed", first.Message, StringComparison.Ordinal);
        Assert.True(File.Exists(Path.Combine(project, "old.txt")));   // the deletion was not chosen
        Assert.False(File.Exists(Path.Combine(project, "new.amplet")));
        task = await backend.GetAsync(task.Id, 0, CancellationToken.None);
        Assert.Equal("ready", task.Status);
        Assert.Equal(["new.amplet", "old.txt"], task.Changes.Select(c => c.Path));
        AssistantAccepted second = await backend.AcceptAsync(task.Id, task.Changes, CancellationToken.None);
        Assert.Equal(["new.amplet", "old.txt"], second.Paths);
        Assert.False(File.Exists(Path.Combine(project, "old.txt")));
        Assert.True(File.Exists(Path.Combine(project, "new.amplet")));
        Assert.Equal("accepted", (await backend.GetAsync(task.Id, 0, CancellationToken.None)).Status);
    }

    [Fact]
    public async Task A_rejected_proposal_leaves_the_project_as_it_was_and_removes_the_copy()
    {
        await using CodexAssistantBackend backend = new(project, work, fake);
        AssistantTask task = await WaitAsync(backend, (await backend.StartAsync(new AssistantRequest("Add a comment.", string.Empty), CancellationToken.None)).Id, t => !t.Active);
        Assert.Single(task.Changes);
        await backend.RejectAsync(task.Id, CancellationToken.None);
        Assert.Equal("tempo 120\n", File.ReadAllText(Path.Combine(project, "song.amplet")));
        Assert.False(Directory.Exists(Path.Combine(work, task.Id)));
        Assert.Equal("rejected", (await backend.GetAsync(task.Id, 0, CancellationToken.None)).Status);
    }

    [Fact]
    public async Task A_question_of_codex_waits_for_the_person_and_a_refusal_goes_on_without_it()
    {
        await using CodexAssistantBackend backend = new(project, work, fake);
        AssistantTask task = await backend.StartAsync(new AssistantRequest("ASK to run a command", string.Empty), CancellationToken.None);
        task = await WaitAsync(backend, task.Id, t => t.Status == "waiting-approval");
        AssistantApproval ask = Assert.Single(task.Approvals);
        Assert.Equal(("command", "dir"), (ask.Kind, ask.Summary));
        await backend.AnswerAsync(task.Id, ask.Id, "decline", CancellationToken.None);
        task = await WaitAsync(backend, task.Id, t => !t.Active);
        Assert.Equal("ready", task.Status);
        Assert.Empty(task.Changes);
        Assert.Equal("Denied, so I did nothing.", task.Answer);   // only an answer, no changes: no accept offered
        Assert.False(task.CanAccept);
    }

    [Fact]
    public async Task Stop_ends_a_task_that_never_finishes_and_changes_nothing()
    {
        await using CodexAssistantBackend backend = new(project, work, fake);
        AssistantTask task = await backend.StartAsync(new AssistantRequest("HANG for ever", string.Empty), CancellationToken.None);
        task = await WaitAsync(backend, task.Id, t => t.Status == "running");
        task = await backend.StopAsync(task.Id, CancellationToken.None);
        Assert.Equal("cancelled", task.Status);
        Assert.Equal("tempo 120\n", File.ReadAllText(Path.Combine(project, "song.amplet")));
        await Assert.ThrowsAsync<AssistantException>(() => backend.AcceptAsync(task.Id, task.Changes, CancellationToken.None));
    }

    [Fact]
    public async Task The_status_names_the_account_and_the_visible_models_and_says_what_is_missing_without_codex()
    {
        await using CodexAssistantBackend backend = new(project, work, fake);
        AssistantStatus status = await backend.StatusAsync(CancellationToken.None);
        Assert.True(status.Ready);
        Assert.Equal("Codex · person@example.org", status.Message);
        Assert.Equal(["fake-1"], status.Models);
        await using CodexAssistantBackend none = new(project, work, Path.Combine(temp, "no-codex-here.js"));
        AssistantStatus missing = await none.StatusAsync(CancellationToken.None);
        Assert.False(missing.Ready);
        Assert.Contains("not installed", missing.Message, StringComparison.Ordinal);
    }

    [Fact]
    public async Task A_second_task_is_refused_while_one_works_and_an_empty_request_is_refused()
    {
        await using CodexAssistantBackend backend = new(project, work, fake);
        await Assert.ThrowsAsync<AssistantException>(() => backend.StartAsync(new AssistantRequest("   ", string.Empty), CancellationToken.None));
        AssistantTask first = await backend.StartAsync(new AssistantRequest("HANG", string.Empty), CancellationToken.None);
        await Assert.ThrowsAsync<AssistantException>(() => backend.StartAsync(new AssistantRequest("another", string.Empty), CancellationToken.None));
        await backend.StopAsync(first.Id, CancellationToken.None);
    }

    [Fact]
    public async Task The_settings_reach_codex_the_mode_as_its_policy_the_model_the_effort_and_an_own_sign_in_as_its_home()
    {
        string log = Path.Combine(temp, "calls.jsonl");
        string ownHome = Path.Combine(temp, "own-home");
        Environment.SetEnvironmentVariable("FAKE_CODEX_LOG", log);
        try
        {
            AssistantOptions chosen = new("manual", "model-x", "high", ownHome);
            await using CodexAssistantBackend backend = new(project, work, fake, () => chosen);
            AssistantTask task = await WaitAsync(backend, (await backend.StartAsync(new AssistantRequest("Add a comment.", string.Empty), CancellationToken.None)).Id, t => !t.Active);
            Assert.Equal("ready", task.Status);
            string[] calls = File.ReadAllLines(log);
            System.Text.Json.Nodes.JsonNode thread = System.Text.Json.Nodes.JsonNode.Parse(calls.First(c => c.Contains("\"kind\":\"thread\"", StringComparison.Ordinal)))!;
            System.Text.Json.Nodes.JsonNode turn = System.Text.Json.Nodes.JsonNode.Parse(calls.First(c => c.Contains("\"kind\":\"turn\"", StringComparison.Ordinal)))!;
            Assert.Equal(("untrusted", "workspace-write", "model-x"), ((string?)thread["params"]!["approvalPolicy"], (string?)thread["params"]!["sandbox"], (string?)thread["params"]!["model"]));
            Assert.Equal("high", (string?)turn["params"]!["effort"]);
            Assert.Equal(ownHome, (string?)thread["home"]);   // the sign-in of AMPLE's own is another Codex home
            chosen = new AssistantOptions();   // the next request reads the settings again
            File.Delete(log);
            AssistantTask second = await WaitAsync(backend, (await backend.StartAsync(new AssistantRequest("Again.", string.Empty), CancellationToken.None)).Id, t => !t.Active);
            Assert.Equal("ready", second.Status);
            System.Text.Json.Nodes.JsonNode again = System.Text.Json.Nodes.JsonNode.Parse(File.ReadAllLines(log).First(c => c.Contains("\"kind\":\"thread\"", StringComparison.Ordinal)))!;
            Assert.Equal("on-request", (string?)again["params"]!["approvalPolicy"]);
            Assert.Null((string?)again["params"]!["model"]);
            Assert.Null((string?)again["home"]);
        }
        finally
        {
            Environment.SetEnvironmentVariable("FAKE_CODEX_LOG", null);
        }
    }

    [Fact]
    public async Task The_ample_tools_are_offered_to_codex_as_arguments_and_the_instructions_name_them()
    {
        string log = Path.Combine(temp, "tools-calls.jsonl");
        Environment.SetEnvironmentVariable("FAKE_CODEX_LOG", log);
        try
        {
            await using CodexAssistantBackend backend = new(project, work, fake, null, copy => AssistantTools.CodexArguments("C:/Studio/Ample.Serendipity.exe", copy));
            AssistantTask task = await WaitAsync(backend, (await backend.StartAsync(new AssistantRequest("Add a comment.", string.Empty), CancellationToken.None)).Id, t => !t.Active);
            Assert.Equal("ready", task.Status);
            System.Text.Json.Nodes.JsonNode thread = System.Text.Json.Nodes.JsonNode.Parse(File.ReadAllLines(log).First(c => c.Contains("\"kind\":\"thread\"", StringComparison.Ordinal)))!;
            string[] argv = [.. ((System.Text.Json.Nodes.JsonArray)thread["argv"]!).Select(a => (string)a!)];
            Assert.Contains(argv, a => a.StartsWith("mcp_servers.ample.command=", StringComparison.Ordinal));
            Assert.Contains(argv, a => a.StartsWith("mcp_servers.ample.args=[\"--mcp\", ", StringComparison.Ordinal) && a.Contains("project", StringComparison.Ordinal));
            Assert.Contains("ample_check", (string?)thread["params"]!["developerInstructions"], StringComparison.Ordinal);
        }
        finally
        {
            Environment.SetEnvironmentVariable("FAKE_CODEX_LOG", null);
        }
    }

    [Fact]
    public async Task Signing_in_gives_a_code_and_a_page_and_the_status_turns_ready_when_the_person_has_signed_in()
    {
        Environment.SetEnvironmentVariable("FAKE_CODEX_STATE", Path.Combine(temp, "signed-in.flag"));
        try
        {
            await using CodexAssistantBackend backend = new(project, work, fake);
            AssistantStatus before = await backend.StatusAsync(CancellationToken.None);
            Assert.True(before.Reachable);
            Assert.False(before.Ready);
            Assert.Contains("not signed in", before.Message, StringComparison.Ordinal);
            AssistantSignIn signIn = await ((IAssistantSignIn)backend).StartSignInAsync(CancellationToken.None);
            Assert.Equal(("ABCD-1234", "https://auth.openai.com/codex/device"), (signIn.Code, signIn.Url));
            Assert.True(await signIn.Completed.WaitAsync(TimeSpan.FromSeconds(20)));
            Assert.True((await backend.StatusAsync(CancellationToken.None)).Ready);
        }
        finally
        {
            Environment.SetEnvironmentVariable("FAKE_CODEX_STATE", null);
        }
    }

    [Fact]
    public async Task A_sign_in_page_that_is_not_an_https_page_of_openai_is_refused()
    {
        Environment.SetEnvironmentVariable("FAKE_CODEX_URL", "https://openai.com.evil.example/codex/device");
        try
        {
            await using CodexAssistantBackend backend = new(project, work, fake);
            await Assert.ThrowsAsync<AssistantException>(() => ((IAssistantSignIn)backend).StartSignInAsync(CancellationToken.None));
        }
        finally
        {
            Environment.SetEnvironmentVariable("FAKE_CODEX_URL", null);
        }
    }

    [Fact]
    public void The_assistant_settings_are_held_to_known_values_and_are_in_the_settings_window()
    {
        string[] many = [.. Enumerable.Range(0, 100).Select(i => "m" + i)];
        AssistantSettings bad = new() { Mode = "unsafe", Effort = "ultra", Identity = "root", Model = "model; rm -rf /", KnownModels = ["ok-1", "bad name", "ok-1", "", .. many] };
        bad.Normalize();
        Assert.Equal(("auto", string.Empty, "user", string.Empty), (bad.Mode, bad.Effort, bad.Identity, bad.Model));
        Assert.Equal(AssistantSettings.MaxKnownModels, bad.KnownModels.Count);
        Assert.Equal("ok-1", bad.KnownModels[0]);
        Assert.DoesNotContain("bad name", bad.KnownModels);
        AssistantSettings good = new() { Mode = "manual", Effort = "low", Identity = "own", Model = "gpt-5.1-codex" };
        good.Normalize();
        Assert.Equal(("manual", "low", "own", "gpt-5.1-codex"), (good.Mode, good.Effort, good.Identity, good.Model));
        Assert.Contains(SettingsCatalog.Assistant, SettingsCatalog.Categories);
        Assert.Equal(15, SettingsCatalog.Items.Count(i => i.Category == SettingsCatalog.Assistant));   // with the own tools of Codex
        Assert.Contains(SettingsCatalog.Items, i => i.Category == SettingsCatalog.Assistant && i.Title == "More than one Codex task");
        Assert.False(new AssistantSettings().KodaOn);   // Koda is off until the person turns it on
        string file = Path.Combine(temp, "settings.json");
        File.WriteAllText(file, "{\"assistant\":{\"mode\":\"x\",\"effort\":\"ultra\"}}");
        StudioSettings loaded = StudioSettings.Load(file);
        Assert.Equal(("auto", string.Empty), (loaded.Assistant.Mode, loaded.Assistant.Effort));
    }

    private static async Task<AssistantTask> WaitAsync(CodexAssistantBackend backend, string id, Func<AssistantTask, bool> done)
    {
        DateTime end = DateTime.UtcNow.AddSeconds(30);
        while (DateTime.UtcNow < end)
        {
            AssistantTask task = await backend.GetAsync(id, 0, CancellationToken.None);
            if (done(task)) return task;
            await Task.Delay(50);
        }

        throw new TimeoutException("The task did not reach the state in 30 seconds.");
    }
}
