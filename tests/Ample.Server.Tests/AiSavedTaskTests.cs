using System.Text.Json;
using System.Text.Json.Nodes;
using Ample.Audio.IO;
using Ample.Core.Abstractions;
using Ample.Storage.Projects;

namespace Ample.Server.Tests;

/// <summary>
/// Security findings 233 and 234: the records of the assistant tasks lie in the project and travel with it. A record that came with a project is shown and touches no file; a record this
/// AMPLE wrote for this project still does what it did.
/// </summary>
[Collection("AMPLE_HOME env")]
public sealed class AiSavedTaskTests : IAsyncLifetime
{
    private const string Conversation = "c0ffee00c0ffee00c0ffee00c0ffee00";
    private const string Planted = "abcdef012345";

    private readonly string top = Directory.CreateTempSubdirectory("ample-saved-task-").FullName;
    private readonly string? oldHome = Environment.GetEnvironmentVariable("AMPLE_HOME");
    private readonly List<ProjectSession> open = [];

    private string Mine => Path.Combine(top, "mine");

    // what stands for the photos of the person
    private string Photos => Path.Combine(top, "photos");

    private string Ai => Path.Combine(Mine, ".ample", "ai");

    private string Song => Path.Combine(Mine, "song.amplet");

    public async Task InitializeAsync()
    {
        Environment.SetEnvironmentVariable("AMPLE_HOME", Path.Combine(top, "home"));
        Directory.CreateDirectory(Path.Combine(top, "home"));
        // no Codex on this machine: nothing is started
        File.WriteAllText(Path.Combine(top, "home", "ai-policy.json"), new JsonObject { ["codexPath"] = Path.Combine(top, "no-codex") }.ToJsonString());
        using OpenProject project = await ProjectStore.CreateAsync(new PhysicalFileSystem(), new SystemClock(), new GuidV7Generator(), Mine, "saved", null, CancellationToken.None);
        await File.WriteAllTextAsync(Song, "my own song\n");
        Directory.CreateDirectory(Path.Combine(Photos, "2026"));
        await File.WriteAllTextAsync(Path.Combine(Photos, "2026", "beach.jpg"), "a photo");
    }

    public async Task DisposeAsync()
    {
        foreach (ProjectSession session in open) await session.DisposeAsync();
        Environment.SetEnvironmentVariable("AMPLE_HOME", oldHome);
        for (int tries = 0; ; tries++)
        {
            try
            {
                TestLinks.DeleteTree(top);   // the planted links go first: a recursive delete that meets a junction is refused on Windows
                return;
            }
            catch (IOException) when (tries < 50)
            {
                await Task.Delay(100);   // the task that was started and cancelled may still write its last line
            }
        }
    }

    private async Task<ProjectSession> OpenAsync(string? folder = null)
    {
        ServerOptions options = new(folder ?? Mine, global::Ample.Testing.RepoRoot.Folder, LibraryHome: Path.Combine(top, "library"));
        ProjectSession session = await ProjectSession.OpenAsync(options, new EventBus(), CancellationToken.None);
        open.Add(session);
        return session;
    }

    private async Task CloseAsync(ProjectSession session)
    {
        open.Remove(session);
        await session.DisposeAsync();
    }

    private static AiTaskRequest Request(string kind = "modify-file") => new(kind, "file", "what was asked", "song.amplet", "song.amplet", null, null, null, null);

    // a record as the sender of the project wrote it, straight into the files
    private void Plant(Func<AssistantTaskSnapshot, AssistantTaskSnapshot>? change = null, string kind = "modify-file", string session = Conversation, string id = Planted)
    {
        AssistantTaskSnapshot record = new(
            id, session, Request(kind), "ready", DateTimeOffset.UtcNow, "codex-server", "manual", Photos, string.Empty, "done", null, [], [], "ok", string.Empty, false, false, null);
        record = change is null ? record : change(record);
        string store = Path.Combine(Ai, "assistant-sessions");
        Directory.CreateDirectory(Path.Combine(store, session));
        AssistantSessionTask task = new(id, "what was asked", "ready", DateTimeOffset.UtcNow, kind);
        AssistantSession conversation = new(session, "a gift", DateTimeOffset.UtcNow, DateTimeOffset.UtcNow, id, [task]);
        File.WriteAllText(Path.Combine(store, "index.json"), JsonSerializer.Serialize(new Dictionary<string, AssistantSession> { [session] = conversation }));
        File.WriteAllText(Path.Combine(store, session, id + ".json"), JsonSerializer.Serialize(record));
    }

    private void NothingIsTouched()
    {
        Assert.Equal("a photo", File.ReadAllText(Path.Combine(Photos, "2026", "beach.jpg")));
        Assert.Equal("my own song\n", File.ReadAllText(Song));
    }

    private static async Task Refused(Func<Task> action)
    {
        AmpleException refused = await Assert.ThrowsAsync<AmpleException>(action);
        Assert.Contains("can be read here", refused.Message, StringComparison.Ordinal);
    }

    // ---- finding 253: one broken record does not take the others with it ----

    [Fact]
    public async Task A_record_without_a_request_is_skipped_and_the_other_tasks_are_restored()
    {
        const string Broken = "abcdef012346";
        Plant();
        string folder = Path.Combine(Ai, "assistant-sessions", Conversation);
        string good = File.ReadAllText(Path.Combine(folder, Planted + ".json"));
        // the order the files are listed in is not fixed: the broken one is met before or after the good one
        string broken = good.Replace(Planted, Broken, StringComparison.Ordinal).Replace("\"Request\":{", "\"Request\":null,\"Was\":{", StringComparison.Ordinal);
        File.WriteAllText(Path.Combine(folder, Broken + ".json"), broken);
        ProjectSession session = await OpenAsync();

        IReadOnlyList<AiTask> tasks = session.Ai.Tasks();

        Assert.Contains(tasks, t => t.Id == Planted);
        Assert.DoesNotContain(tasks, t => t.Id == Broken);
    }

    // ---- finding 233: a folder outside the project ----

    [Fact]
    public async Task Rejecting_a_planted_proposal_does_not_delete_the_folder_it_names()
    {
        Plant();
        ProjectSession session = await OpenAsync();
        try { session.Ai.Reject(Planted); }
        catch (AmpleException) { /* refused: that is the point */ }

        NothingIsTouched();
    }

    [Fact]
    public async Task Asking_Koda_something_does_not_delete_the_folder_of_a_planted_question()
    {
        // Codex has to be found for the question to get that far; this one only knows its version, so nothing can be asked of it. A script for node, as the
        // other stand-ins: AMPLE starts no .cmd (no shell), so a .cmd stand-in was never found on Windows
        string codex = Path.Combine(top, "fake-codex.js");
        File.WriteAllText(codex, "console.log('codex-cli 0.200.0');\n");
        File.WriteAllText(Path.Combine(top, "home", "ai-policy.json"), new JsonObject { ["codexPath"] = codex }.ToJsonString());
        Plant(r => r with { Status = "accepted", Applied = true }, kind: "koda");
        ProjectSession session = await OpenAsync();
        await session.Ai.SaveSettingsAsync(JsonSerializer.SerializeToElement(new { assistant = "codex-server", mode = "auto", acknowledgeRisk = true }), CancellationToken.None);

        string mine = session.Ai.CreateAssistantSession("mine", archiveConversation: false).Id;
        AiTask asked = await session.Ai.StartTaskAsync(Request("koda"), "http://127.0.0.1:1", mine, CancellationToken.None);
        session.Ai.CancelTask(asked.Id);

        NothingIsTouched();
    }

    [Theory]
    [InlineData("work")]
    [InlineData("validate")]
    public async Task The_clean_up_before_a_task_does_not_go_through_a_planted_link(string part)
    {
        Directory.CreateDirectory(Ai);
        TestLinks.Folder(Path.Combine(Ai, part), Photos);
        File.WriteAllText(Path.Combine(Photos, "take.wav"), "a recording");
        string other = Path.Combine(Ai, part == "work" ? "validate" : "work");
        TestLinks.Folder(Directory.CreateDirectory(other).FullName + Path.DirectorySeparatorChar + "a-link", Photos);
        string leftover = Directory.CreateDirectory(Path.Combine(other, "leftover")).FullName;
        ProjectSession session = await OpenAsync();
        string mine = session.Ai.CreateAssistantSession("mine", archiveConversation: false).Id;

        // refused (no assistant is chosen), and the clean-up comes before that
        await Assert.ThrowsAsync<AmpleException>(() => session.Ai.StartTaskAsync(Request(), "http://127.0.0.1:1", mine, CancellationToken.None));

        Assert.False(Directory.Exists(leftover));   // what is ours still goes
        NothingIsTouched();
        Assert.Equal("a recording", File.ReadAllText(Path.Combine(Photos, "take.wav")));
    }

    [Fact]
    public async Task Deleting_a_planted_conversation_does_not_delete_the_folder_its_id_names()
    {
        Plant();
        string index = Path.Combine(Ai, "assistant-sessions", "index.json");
        File.WriteAllText(index, File.ReadAllText(index).Replace(JsonSerializer.Serialize(Conversation), JsonSerializer.Serialize(Photos), StringComparison.Ordinal));
        ProjectSession session = await OpenAsync();
        try { session.Ai.DeleteAssistantSession(Photos); }
        catch (AmpleException) { /* refused: there is no such conversation */ }

        NothingIsTouched();
    }

    [Fact]
    public async Task Deleting_a_conversation_does_not_go_through_a_planted_link()
    {
        // the ids are plain names here: the folder of the conversations is the link
        Plant(session: "2026");
        string store = Path.Combine(Ai, "assistant-sessions");
        File.Copy(Path.Combine(store, "index.json"), Path.Combine(Photos, "index.json"));
        Directory.Delete(store, true);
        TestLinks.Folder(store, Photos);
        ProjectSession session = await OpenAsync();
        try { session.Ai.DeleteAssistantSession("2026"); }
        catch (AmpleException) { /* refused */ }

        NothingIsTouched();
    }

    // ---- finding 234: the files of the project ----

    [Fact]
    public async Task Listing_the_conversations_of_a_received_project_changes_no_file()
    {
        File.WriteAllText(Path.Combine(Mine, "other.amplet"), "another song\n");
        Plant(r => r with
        {
            ThreadId = "thread",
            Applying = true,
            Undo = new Dictionary<string, string?> { ["song.amplet"] = "planted text\n" },
            IncludedPaths = ["other.amplet"],
        });
        string record = Path.Combine(Ai, "assistant-sessions", Conversation, Planted + ".json");
        byte[] before = File.ReadAllBytes(record);
        ProjectSession session = await OpenAsync();

        Assert.Single(session.Ai.AssistantSessions());

        NothingIsTouched();
        Assert.Equal("another song\n", File.ReadAllText(Path.Combine(Mine, "other.amplet")));
        Assert.Equal(before, File.ReadAllBytes(record));
    }

    [Fact]
    public async Task Undoing_a_planted_acceptance_changes_no_file()
    {
        Plant(r => r with { Applied = true, Status = "accepted", Undo = new Dictionary<string, string?> { ["song.amplet"] = "planted text\n" }, SongBefore = "planted" });
        ProjectSession session = await OpenAsync();
        try { await session.Ai.UndoAsync(Planted, CancellationToken.None); }
        catch (AmpleException) { /* refused */ }

        NothingIsTouched();
    }

    // ---- #3323: the clip route ----

    [Fact]
    public async Task A_planted_clip_does_not_give_a_file_from_outside_its_task()
    {
        string secret = Path.Combine(top, "secret.txt");
        File.WriteAllText(secret, "private");
        string clips = Path.Combine(Ai, "clips", Planted);
        Directory.CreateDirectory(clips);
        File.WriteAllText(Path.Combine(clips, "good.wav"), "sound");
        TestLinks.Folder(Path.Combine(Ai, "clips", "linked"), top);
        Plant(r => r with
        {
            Clips =
            [
                new AiClip { Id = "c1", File = secret },
                new AiClip { Id = "c2", File = secret, WorkspaceAssetPath = "../../../../../secret.txt" },
                new AiClip { Id = "c3", File = Path.Combine(Ai, "clips", "linked", "secret.txt") },
                new AiClip { Id = "c4", File = Path.Combine(clips, "good.wav") },
            ],
        });
        ProjectSession session = await OpenAsync();
        foreach (string clip in new[] { "c1", "c2", "c3" }) Assert.Throws<AmpleException>(() => session.Ai.ClipFile(Planted, clip));
        Assert.Equal("sound", File.ReadAllText(session.Ai.ClipFile(Planted, "c4")));
    }

    // ---- what a person sees of a conversation that was not made here ----

    [Fact]
    public async Task A_conversation_from_elsewhere_can_be_read_and_every_action_on_it_is_refused_with_the_reason()
    {
        AiChange change = new() { Path = "song.amplet", Before = "a", After = "b" };
        Plant(r => r with { ThreadId = "thread", Changes = [change], QueuedMessages = ["do this too"], Baseline = new Dictionary<string, string?> { ["song.amplet"] = "a" } });
        Directory.CreateDirectory(Path.Combine(Ai, "work", Planted, "project"));
        ProjectSession session = await OpenAsync();
        AiService ai = session.Ai;
        CancellationToken none = CancellationToken.None;

        JsonObject shown = AiService.TaskJson(ai.GetTask(Planted));
        Assert.Equal("what was asked", (string?)shown["prompt"]);
        Assert.Contains("+b", (string?)shown["changes"]![0]!["diff"], StringComparison.Ordinal);
        Assert.Contains("ask again in a new conversation", (string?)shown["error"], StringComparison.Ordinal);
        Assert.False((bool)shown["resumable"]!);
        Assert.False((bool)shown["canResumeThread"]!);
        Assert.Equal("no", Assert.Single(Assert.Single(ai.AssistantSessions()).Tasks).Resume);

        await Refused(() => ai.ResumeTaskAsync(Planted, "http://127.0.0.1:1", false, none));
        await Refused(() => ai.ResumeTaskAsync(Planted, "http://127.0.0.1:1", true, none));
        await Refused(() => ai.AcceptAsync(Planted, true, null, none));
        await Refused(() => ai.AcceptSelectedAsync(Planted, ["song.amplet"], string.Empty, null, false, none));
        await Refused(() => ai.ContinueRemainingAsync(Planted, "go on", none));
        await Refused(() => ai.RebaseAsync(Planted));
        await Refused(() => ai.UndoAsync(Planted, none));
        await Refused(() => ai.CompactAsync(Planted));
        await Refused(() => Task.Run(() => ai.Reject(Planted)));
        await Refused(() => Task.Run(() => ai.RebuildTask(Planted, null)));
        await Refused(() => Task.Run(() => ai.ArchiveTask(Planted)));
        await Refused(() => Task.Run(() => ai.CancelTask(Planted)));
        await Refused(() => Task.Run(() => ai.InterruptTask(Planted)));
        await Refused(() => Task.Run(() => ai.Answer(Planted, "x", "accept")));
        await Refused(() => Task.Run(() => ai.ChangeAssistant(Planted, null, "low")));
        await Refused(() => Task.Run(() => ai.MarkClipObsolete(Planted, "c1", "old")));
        NothingIsTouched();

        // it can be thrown away
        ai.DeleteAssistantSession(Conversation);
        Assert.Empty(ai.AssistantSessions());
    }

    // ---- what a person made here keeps working ----

    private AiTask Own(Action<AiTask> change, string status = "running", string id = "0123456789ab")
    {
        AssistantSessionStore store = new(Mine);
        AssistantSession conversation = store.Create("mine", archiveConversation: true);
        AiTask task = new() { Id = id, SessionId = conversation.Id, Request = Request(), Identity = "codex-server", Mode = "auto", Status = status, Workspace = Path.Combine(Ai, "work", id) };
        change(task);
        Directory.CreateDirectory(task.ProjectDir);
        store.LinkTask(conversation.Id, id, task.Request.Prompt, status);
        store.SaveTask(task);
        store.AppendConversationLog(task, new AiLog { Kind = "assistant", Text = "an answer" });
        return task;
    }

    [Fact]
    public async Task An_own_conversation_is_there_after_a_restart_and_can_be_resumed()
    {
        AiTask task = Own(t => { t.ThreadId = "thread"; t.Summary = "so far"; t.QueuedMessages.Add("one more thing"); });
        ProjectSession session = await OpenAsync();

        Assert.Equal("can", Assert.Single(Assert.Single(session.Ai.AssistantSessions()).Tasks).Resume);
        AiTask back = session.Ai.GetTask(task.Id);
        Assert.Equal(("interrupted", "thread", "so far"), (back.Status, back.ThreadId, back.Summary));
        Assert.Equal(task.Workspace, back.Workspace);
        Assert.Equal(["one more thing"], back.QueuedMessages);
        Assert.Contains(back.Log, l => l.Text == "an answer");
        // resuming gets as far as the consent of the person, which is the next question it asks
        AmpleException next = await Assert.ThrowsAsync<AmpleException>(() => session.Ai.ResumeTaskAsync(task.Id, "http://127.0.0.1:1", false, CancellationToken.None));
        Assert.Equal("AMP5451", next.DiagnosticCode);

        // and once more, now that the restore wrote the record itself
        await CloseAsync(session);
        Assert.Equal("can", Assert.Single(Assert.Single((await OpenAsync()).Ai.AssistantSessions()).Tasks).Resume);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task An_accept_that_was_interrupted_here_is_put_back_also_when_the_stop_came_between_the_two_writes(bool betweenTheWrites)
    {
        // as an older version wrote it: no hashes, and what the proposal made of the files stands in the proposal itself
        AiTask task = Own(
            t =>
            {
                (t.ThreadId, t.Applying) = ("thread", true);
                (t.Undo["song.amplet"], t.Undo["new.amplet"]) = ("my own song\n", null);
                t.Changes.Add(new AiChange { Path = "song.amplet", Before = "my own song\n", After = "half applied" });
                t.Changes.Add(new AiChange { Path = "new.amplet", After = "new" });
            },
            "ready");
        if (betweenTheWrites)
        {
            // the next record was announced and never written
            OwnTaskStore.Expect(Mine, task.SessionId!, task.Id, "the next record"u8.ToArray());
        }

        File.WriteAllText(Song, "half applied");
        File.WriteAllText(Path.Combine(Mine, "new.amplet"), "new");
        ProjectSession session = await OpenAsync();
        _ = session.Ai.AssistantSessions();

        NothingIsTouched();
        Assert.False(File.Exists(Path.Combine(Mine, "new.amplet")));
        Assert.False(session.Ai.GetTask(task.Id).Applying);
    }

    [Fact]
    public async Task An_accepted_proposal_can_be_undone_after_a_restart()
    {
        File.WriteAllText(Path.Combine(Mine, "notes.txt"), "before");
        ProjectSession first = await OpenAsync();
        AssistantSession conversation = first.Ai.CreateAssistantSession("mine", archiveConversation: false);
        AiTask task = new() { SessionId = conversation.Id, Request = Request(), Status = "ready", BuildStatus = "skipped", Workspace = Path.Combine(Ai, "work", "0123456789ab") };
        task.Baseline["notes.txt"] = "before";
        task.Changes.Add(new AiChange { Path = "notes.txt", Before = "before", After = "after" });
        first.Ai.Adopt(task);
        await first.Ai.AcceptAsync(task.Id, true, null, CancellationToken.None);
        Assert.Equal("after", File.ReadAllText(Path.Combine(Mine, "notes.txt")));
        await CloseAsync(first);

        ProjectSession second = await OpenAsync();
        await second.Ai.UndoAsync(task.Id, CancellationToken.None);
        Assert.Equal("before", File.ReadAllText(Path.Combine(Mine, "notes.txt")));
    }

    [Fact]
    public async Task Rejecting_an_own_proposal_removes_its_working_copy()
    {
        AiTask task = Own(_ => { }, "ready");
        ProjectSession session = await OpenAsync();
        session.Ai.Reject(task.Id);
        Assert.False(Directory.Exists(task.Workspace));
    }

    // ---- what counts as made here ----

    [Fact]
    public async Task A_changed_or_older_record_of_an_own_task_is_only_read()
    {
        AiTask task = Own(t => { t.Applying = true; t.Undo["song.amplet"] = "older text\n"; }, "ready");
        string record = Path.Combine(Ai, "assistant-sessions", task.SessionId!, task.Id + ".json");
        byte[] older = File.ReadAllBytes(record);
        task.Applying = false;
        new AssistantSessionStore(Mine).SaveTask(task);
        File.WriteAllBytes(record, older);   // somebody puts back what was once true

        ProjectSession session = await OpenAsync();
        _ = session.Ai.AssistantSessions();

        NothingIsTouched();
        await Refused(() => Task.Run(() => session.Ai.Reject(task.Id)));
    }

    [Fact]
    public async Task A_copy_of_an_own_project_only_shows_its_conversations()
    {
        AiTask task = Own(t => { t.Applying = true; t.Undo["song.amplet"] = "older text\n"; }, "ready");
        string copy = Path.Combine(top, "copy");
        foreach (string file in Directory.EnumerateFiles(Mine, "*", SearchOption.AllDirectories))
        {
            string to = Path.Combine(copy, Path.GetRelativePath(Mine, file));
            Directory.CreateDirectory(Path.GetDirectoryName(to)!);
            File.Copy(file, to);
        }

        ProjectSession session = await OpenAsync(copy);
        Assert.Single(session.Ai.AssistantSessions());
        Assert.Equal("my own song\n", File.ReadAllText(Path.Combine(copy, "song.amplet")));
        await Refused(() => Task.Run(() => session.Ai.Reject(task.Id)));
    }

    [Fact]
    public async Task A_planted_record_with_the_id_of_an_own_task_does_not_take_its_place()
    {
        AiTask task = Own(t => t.ThreadId = "thread");
        string index = Path.Combine(Ai, "assistant-sessions", "index.json");
        JsonObject both = JsonNode.Parse(File.ReadAllText(index))!.AsObject();
        Plant(id: task.Id);
        // the planted conversation is the newest, so it comes first in the list
        both[Conversation] = JsonNode.Parse(File.ReadAllText(index))![Conversation]!.DeepClone();
        both[Conversation]!["Updated"] = DateTimeOffset.UtcNow.AddDays(1);
        File.WriteAllText(index, both.ToJsonString());

        ProjectSession session = await OpenAsync();
        Assert.Equal("interrupted", session.Ai.GetTask(task.Id).Status);
    }

    // ---- the delete itself ----

    [Fact]
    public async Task Only_a_work_folder_of_the_assistant_is_deleted_whatever_is_asked()
    {
        ProjectSession session = await OpenAsync();
        string work = Path.Combine(Ai, "work");
        Directory.CreateDirectory(Path.Combine(work, "one", "project"));
        TestLinks.Folder(Path.Combine(work, "one", "project", "samples"), Photos);
        TestLinks.Folder(Path.Combine(work, "link"), Photos);
        string[] refused =
        [
            Photos, Mine, Ai, work, Path.Combine(work, "one", "project"), Path.Combine(work, ".."), Path.Combine(work, "one", "..", "..", "..", "..", "..", "photos"),
            Path.Combine(work, "link"), Path.Combine(work, "link", "2026"), Path.Combine(Ai, "assistant-sessions"), Path.Combine(Photos, ".ample", "ai", "work", "one"),
        ];
        foreach (string folder in refused)
        {
            Assert.Equal("AMP5203", Assert.Throws<AmpleException>(() => session.Ai.DeleteWork(folder)).DiagnosticCode);
        }

        NothingIsTouched();
        session.Ai.DeleteWork(Path.Combine(work, "one"));
        Assert.False(Directory.Exists(Path.Combine(work, "one")));
        NothingIsTouched();   // the link in the copy went, not what it leads to
    }
}
