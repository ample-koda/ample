using System.IO;
using System.Text.Json.Nodes;

namespace Ample.Serendipity.Tests;

/// <summary>R1: assistant conversations that survive a restart, attachments, and the song tools (arrangement, analyse, structured edit).</summary>
[Collection("Fake Codex (process-wide environment variables)")]
public sealed class AssistantSessionsTests : IDisposable
{
    private readonly string temp = Path.Combine(Path.GetTempPath(), "ample-sessions-" + Guid.NewGuid().ToString("N")[..8]);
    private readonly string project;
    private readonly string work;
    private readonly string fake;

    public AssistantSessionsTests()
    {
        project = Path.Combine(temp, "project");
        work = Path.Combine(temp, "work");
        Directory.CreateDirectory(project);
        File.WriteAllText(Path.Combine(project, "song.amplet"), "tempo 120\n");
        fake = Path.Combine(temp, "fake-codex.js");
        File.WriteAllText(fake, AssistantTests.FakeCodex);
    }

    public void Dispose()
    {
        try { Directory.Delete(temp, recursive: true); }
        catch (IOException) { /* a process still holds a file */ }
    }

    private static async Task<AssistantTask> WaitAsync(CodexAssistantBackend backend, string id, Func<AssistantTask, bool> done)
    {
        for (int i = 0; i < 300; i++)
        {
            AssistantTask now = await backend.GetAsync(id, 0, CancellationToken.None);
            if (done(now)) return now;
            await Task.Delay(50);
        }

        throw new TimeoutException("The task did not get there.");
    }

    [Fact]
    public async Task A_conversation_that_rests_lets_go_of_its_process_and_the_list_keeps_what_the_person_typed()
    {
        AssistantJournal journal = new(Path.Combine(temp, "journal"), project);
        string id;
        DateTime said;
        await using (CodexAssistantBackend first = new(project, work, fake) { Journal = journal.For(AssistantRecord.FromPanel, "codex") })
        {
            AssistantRequest request = new("Add a comment.\n\n(what the model gets)", string.Empty, Said: new AssistantSaid("Add a comment.", ["bass"]));
            AssistantTask started = await first.StartAsync(request, CancellationToken.None);
            id = (await WaitAsync(first, started.Id, t => !t.Active)).Id;
            for (int i = 0; i < 200 && journal.Find(id)!.State != "ready"; i++) await Task.Delay(25);   // written just after the status changed
            AssistantRecord ready = Assert.Single(journal.Load());
            Assert.Equal((id, "Add a comment.", "ready", 1), (ready.Id, ready.Title, ready.State, ready.Proposed));
            Assert.Equal("Add a comment.", ready.Lines.First(l => l.Kind == "user").Text);
            Assert.Equal(["bass"], ready.Looked);
            said = ready.Updated;

            await first.PauseAsync(id);
            Assert.Equal(new AssistantStanding(id, "interrupted", 1), Assert.Single(first.Standing()));
            Assert.Equal("interrupted", journal.Find(id)!.State);
            AssistantTask back = await first.ResumeAsync(id, CancellationToken.None);   // in the same run of the Studio
            Assert.Equal("ready", back.Status);
            Assert.Single(back.Changes);
        }

        await using CodexAssistantBackend second = new(project, work, fake) { Journal = journal.For(AssistantRecord.FromPanel, "codex") };
        await second.Adopted;
        AssistantRecord kept = Assert.Single(journal.Load());
        Assert.Equal(("interrupted", 1), (kept.State, kept.Proposed));
        Assert.Equal(said, kept.Updated);   // when it was said, not when the Studio closed
        await second.RejectAsync(id, CancellationToken.None);
        Assert.Equal("rejected", journal.Find(id)!.State);
    }

    [Fact]
    public async Task A_conversation_of_before_the_list_comes_into_it()
    {
        await using (CodexAssistantBackend old = new(project, work, fake))
        {
            AssistantTask started = await old.StartAsync(new AssistantRequest("Add a comment.", string.Empty), CancellationToken.None);
            await WaitAsync(old, started.Id, t => !t.Active);
        }

        AssistantJournal journal = new(Path.Combine(temp, "journal"), project);
        await using CodexAssistantBackend now = new(project, work, fake) { Journal = journal.For(AssistantRecord.FromKoda, "codex") };
        await now.Adopted;
        AssistantRecord kept = Assert.Single(journal.Load());
        Assert.Equal((true, "Add a comment.", "interrupted", 1), (kept.Koda, kept.Title, kept.State, kept.Proposed));
    }

    [Fact]
    public async Task A_proposal_survives_a_restart_and_the_same_thread_is_resumed()
    {
        string log = Path.Combine(temp, "codex.log");
        Environment.SetEnvironmentVariable("FAKE_CODEX_LOG", log);
        try
        {
            string id;
            await using (CodexAssistantBackend first = new(project, work, fake))
            {
                AssistantTask started = await first.StartAsync(new AssistantRequest("Add a comment.", string.Empty), CancellationToken.None);
                id = (await WaitAsync(first, started.Id, t => !t.Active)).Id;
            }

            Assert.True(Directory.Exists(Path.Combine(work, id, AssistantWorkspace.CopyName)), "the copy is kept for the next start");
            Assert.True(File.Exists(Path.Combine(work, AssistantSessionStore.FileName)));
            await using CodexAssistantBackend second = new(project, work, fake);
            AssistantTask saved = Assert.Single(second.Saved());
            Assert.Equal(("interrupted", "Add a comment."), (saved.Status, saved.Prompt));
            Assert.Single(saved.Changes);
            Assert.Contains(saved.Lines, l => l.Text == "Add a comment.");   // the conversation came back

            AssistantTask resumed = await second.ResumeAsync(id, CancellationToken.None);
            Assert.Equal("ready", resumed.Status);
            JsonNode resume = JsonNode.Parse(File.ReadAllLines(log).Last(c => c.Contains("\"kind\":\"resume\"", StringComparison.Ordinal)))!;
            Assert.Equal("t1", (string?)resume["params"]!["threadId"]);
            Assert.NotNull(resume["params"]!["sandbox"]);   // the sandbox and the policy are given again
            AssistantAccepted accepted = await second.AcceptAsync(id, resumed.Changes, CancellationToken.None);
            Assert.Equal(["song.amplet"], accepted.Paths);
            Assert.Contains("a comment from the fake Codex", File.ReadAllText(Path.Combine(project, "song.amplet")), StringComparison.Ordinal);
        }
        finally
        {
            Environment.SetEnvironmentVariable("FAKE_CODEX_LOG", null);
        }
    }

    [Fact]
    public void A_baseline_that_was_tampered_with_refuses_the_copy()
    {
        AssistantWorkspace space = AssistantWorkspace.Create(project, Path.Combine(work, "abcdefabcdef"));
        string baseline = AssistantWorkspace.BaselineOf(space.Root);
        Assert.False(baseline.StartsWith(space.Root + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase), "the baseline is outside the folder Codex may write");
        Assert.NotNull(AssistantWorkspace.Open(project, space.Root));
        File.WriteAllText(baseline, "{\"../outside.txt\":\"" + new string('A', 64) + "\"}");
        Assert.Throws<AssistantException>(() => AssistantWorkspace.Open(project, space.Root));
        File.WriteAllText(baseline, "{\"song.amplet\":\"not a hash\"}");
        Assert.Throws<AssistantException>(() => AssistantWorkspace.Open(project, space.Root));
        File.WriteAllText(baseline, "not json");
        Assert.Throws<AssistantException>(() => AssistantWorkspace.Open(project, space.Root));
    }

    [Fact]
    public void A_saved_session_with_odd_values_is_left_out()
    {
        Directory.CreateDirectory(Path.Combine(work, "abcdefabcdef", AssistantWorkspace.CopyName));
        File.WriteAllText(Path.Combine(work, AssistantSessionStore.FileName), """
            [{"Id":"abcdefabcdef","Prompt":"ok","ThreadId":"t1","Kind":"do","Summary":"","SavedUtc":"2026-11-27T10:00:00Z","Lines":[]},
             {"Id":"../../evil00","Prompt":"x","ThreadId":"t1","Kind":"do","Summary":"","SavedUtc":"2026-11-27T10:00:00Z","Lines":[]},
             {"Id":"abcdefabcde0","Prompt":"no copy","ThreadId":"t1","Kind":"do","Summary":"","SavedUtc":"2026-11-27T10:00:00Z","Lines":[]},
             {"Id":"abcdefabcde1","Prompt":"x","ThreadId":"t1","Kind":"explain","Summary":"","SavedUtc":"2026-11-27T10:00:00Z","Lines":[]}]
            """);
        Assert.Equal(["abcdefabcdef"], AssistantSessionStore.Load(work).Select(s => s.Id));
        Assert.Empty(AssistantSessionStore.Load(Path.Combine(temp, "nowhere")));
    }

    [Fact]
    public async Task A_conversation_of_one_project_is_never_offered_in_another()
    {
        // finding 68: the work folder of the assistant was one folder for every project; a saved proposal of A must not reach B, also when they share a folder
        string other = Path.Combine(temp, "other");
        Directory.CreateDirectory(other);
        File.WriteAllText(Path.Combine(other, "song.amplet"), "tempo 90\n");
        foreach (bool shared in new[] { false, true })
        {
            string workA = shared ? work : AssistantSessionStore.ProjectFolder(work, project);
            string workB = shared ? work : AssistantSessionStore.ProjectFolder(work, other);
            Assert.True(shared || !string.Equals(workA, workB, StringComparison.OrdinalIgnoreCase), "each project has its own work folder");
            await using (CodexAssistantBackend a = new(project, workA, fake))
            {
                AssistantTask started = await a.StartAsync(new AssistantRequest("Add a comment.", string.Empty), CancellationToken.None);
                await WaitAsync(a, started.Id, t => !t.Active);
            }

            await using CodexAssistantBackend b = new(other, workB, fake);
            Assert.Empty(b.Saved());
            await using CodexAssistantBackend again = new(project, workA, fake);
            Assert.NotEmpty(again.Saved());
        }
    }

    [Fact]
    public void Projects_never_share_a_work_folder()
    {
        string a = AssistantSessionStore.ProjectFolder(work, Path.Combine(temp, "a"));
        Assert.Equal(a, AssistantSessionStore.ProjectFolder(work, Path.Combine(temp, "A") + Path.DirectorySeparatorChar));
        Assert.NotEqual(a, AssistantSessionStore.ProjectFolder(work, Path.Combine(temp, "b")));
        Assert.StartsWith(Path.GetFullPath(work), a, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public async Task Attachments_are_copied_under_safe_names_and_a_picture_is_shown_to_the_model()
    {
        string log = Path.Combine(temp, "codex.log");
        Environment.SetEnvironmentVariable("FAKE_CODEX_LOG", log);
        string outside = Path.Combine(temp, "outside");
        Directory.CreateDirectory(outside);
        string picture = Path.Combine(outside, "my score (1).png");
        string notes = Path.Combine(outside, "..notes.txt");
        File.WriteAllBytes(picture, [0x89, 0x50, 0x4E, 0x47]);
        File.WriteAllText(notes, "play it slow");
        try
        {
            await using CodexAssistantBackend backend = new(project, work, fake);
            AssistantTask started = await backend.StartAsync(new AssistantRequest("Read this.", string.Empty, Attachments: [picture, notes]), CancellationToken.None);
            await WaitAsync(backend, started.Id, t => !t.Active);
            string[] names = [.. Directory.EnumerateFiles(Path.Combine(work, started.Id, "attachments")).Select(f => Path.GetFileName(f)).Order(StringComparer.Ordinal)];
            Assert.Equal(["my-score--1.png", "notes.txt"], names);
            Assert.False(Directory.Exists(Path.Combine(project, "attachments")), "nothing goes into the project");
            JsonNode turn = JsonNode.Parse(File.ReadAllLines(log).First(c => c.Contains("\"kind\":\"turn\"", StringComparison.Ordinal)))!;
            JsonArray input = turn["params"]!["input"]!.AsArray();
            Assert.Contains("./attachments/notes.txt", (string?)input[0]!["text"], StringComparison.Ordinal);
            Assert.Contains(input, i => (string?)i!["type"] == "localImage" && ((string?)i["path"])!.EndsWith("my-score--1.png", StringComparison.Ordinal));
        }
        finally
        {
            Environment.SetEnvironmentVariable("FAKE_CODEX_LOG", null);
        }
    }

    [Fact]
    public void Too_many_or_too_big_attachments_are_refused_before_anything_is_copied()
    {
        string[] many = [.. Enumerable.Range(0, AssistantAttachments.MaxFiles + 1).Select(i => Path.Combine(temp, $"f{i}.txt"))];
        foreach (string f in many) File.WriteAllText(f, "x");
        Assert.NotNull(AssistantAttachments.Problem(many));
        Assert.NotNull(AssistantAttachments.Problem([Path.Combine(temp, "missing.txt")]));
        Assert.Null(AssistantAttachments.Problem([many[0]]));
    }

    private static string Call(AssistantTools tools, string name, JsonObject arguments)
    {
        JsonObject request = new() { ["jsonrpc"] = "2.0", ["id"] = 1, ["method"] = "tools/call", ["params"] = new JsonObject { ["name"] = name, ["arguments"] = arguments } };
        JsonNode answer = JsonNode.Parse(tools.HandleLine(request.ToJsonString())!)!;
        return (string)answer["result"]!["content"]![0]!["text"]!;
    }

    private static string RepoRoot()
    {
        return global::Ample.Testing.RepoRoot.Folder;
    }

    [Fact]
    public void The_song_tools_show_the_arrangement_and_edit_all_or_nothing()
    {
        File.WriteAllText(Path.Combine(project, "song.amplet"), """
            composition "t" { ample 1  tempo 120  master-seed 1 }

            synth lead at 1 for 4 {
              notes 1:0:1:60:96
            }

            master main {
              from lead.audio -> audio
            }

            """);
        AssistantTools tools = new(project, RepoRoot());
        string arrangement = Call(tools, "ample_arrangement", new JsonObject { ["path"] = "song.amplet" });
        Assert.Contains("lead (synth): bar 1 for 4", arrangement, StringComparison.Ordinal);
        Assert.Contains("Length: 4 bars", Call(tools, "ample_analyse", new JsonObject { ["path"] = "song.amplet" }), StringComparison.Ordinal);

        string before = File.ReadAllText(Path.Combine(project, "song.amplet"));
        JsonArray bad = [new JsonObject { ["op"] = "set_parts", ["block"] = "lead", ["parts"] = new JsonArray(new JsonObject { ["at"] = 5, ["length"] = 2 }) },
            new JsonObject { ["op"] = "remove_block", ["block"] = "nothing-here" }];
        Assert.Contains("Nothing was changed", Call(tools, "ample_edit", new JsonObject { ["path"] = "song.amplet", ["ops"] = bad }), StringComparison.Ordinal);
        Assert.Equal(before, File.ReadAllText(Path.Combine(project, "song.amplet")));   // all or nothing

        JsonArray good = [new JsonObject { ["op"] = "set_parts", ["block"] = "lead", ["parts"] = new JsonArray(new JsonObject { ["at"] = 5, ["length"] = 2 }) }];
        Assert.Contains("Applied 1 operation", Call(tools, "ample_edit", new JsonObject { ["path"] = "song.amplet", ["ops"] = good }), StringComparison.Ordinal);
        Assert.Contains("synth lead at 5 for 2", File.ReadAllText(Path.Combine(project, "song.amplet")), StringComparison.Ordinal);

        JsonArray time = [new JsonObject { ["op"] = "set_tempo", ["tempo"] = 96.5 }, new JsonObject { ["op"] = "set_meter", ["top"] = 3, ["bottom"] = 4 }];
        string timed = Call(tools, "ample_edit", new JsonObject { ["path"] = "song.amplet", ["ops"] = time });
        Assert.Contains("Applied 2 operation", timed, StringComparison.Ordinal);
        Assert.Contains("Tempo 96.5 BPM, meter 3/4", Call(tools, "ample_arrangement", new JsonObject { ["path"] = "song.amplet" }), StringComparison.Ordinal);
        foreach (JsonObject wrong in new JsonObject[]
        {
            new() { ["op"] = "set_tempo", ["tempo"] = 0 },
            new() { ["op"] = "set_tempo", ["tempo"] = "fast" },
            new() { ["op"] = "set_tempo", ["tempo"] = 120, ["at"] = 0 },
            new() { ["op"] = "set_meter", ["top"] = 3.5, ["bottom"] = 4 },
        })
        {
            string kept = File.ReadAllText(Path.Combine(project, "song.amplet"));
            Assert.DoesNotContain("Applied", Call(tools, "ample_edit", new JsonObject { ["path"] = "song.amplet", ["ops"] = new JsonArray(wrong) }), StringComparison.Ordinal);
            Assert.Equal(kept, File.ReadAllText(Path.Combine(project, "song.amplet")));
        }

        foreach (string path in new[] { "../song.amplet", ".ample/x.amplet", "C:/Windows/win.ini", "song.txt" })
        {
            Assert.DoesNotContain("Applied", Call(tools, "ample_edit", new JsonObject { ["path"] = path, ["ops"] = good.DeepClone() }), StringComparison.Ordinal);
        }
    }
}
