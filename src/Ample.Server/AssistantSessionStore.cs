using System.Text.Json;
using Ample.Core.Abstractions;
using Ample.Storage.Projects;

namespace Ample.Server;

internal sealed record AssistantSessionTask(string Id, string Prompt, string Status, DateTimeOffset Updated, string Kind = "")
{
    /// <summary>Gets the state of the conversation of this task, worked out when the list is asked: live (Codex is attached), can (it can be resumed, with its thread and working copy) or no (it cannot).</summary>
    public string Resume { get; init; } = string.Empty;

    /// <summary>Gets whether the person archived the conversation (it is under Archived in the list, and can be resumed while its thread and working copy are kept).</summary>
    public bool Archived { get; init; }
}

internal sealed record AssistantSession(string Id, string Title, DateTimeOffset Created, DateTimeOffset Updated, string? ActiveTaskId, IReadOnlyList<AssistantSessionTask> Tasks)
{
    public bool ArchiveConversation { get; init; }
    public DateTimeOffset? ConversationArchiveFrom { get; init; }
}

internal sealed record AssistantTaskSnapshot(
    string Id,
    string SessionId,
    AiTaskRequest Request,
    string Status,
    DateTimeOffset Created,
    string Identity,
    string Mode,
    string Workspace,
    string ThreadId,
    string Summary,
    string? Error,
    Dictionary<string, string?> Baseline,
    AiChange[] Changes,
    string BuildStatus,
    string BuildMessage,
    bool Applied,
    bool Stale,
    string? RebaseMessage)
{
    public string[] AcceptedPaths { get; init; } = [];
    public AiChange[] AcceptedChanges { get; init; } = [];
    public string? OutputSong { get; init; }
    public bool SkipBuildRequested { get; init; }
    public string SkipBuildReason { get; init; } = string.Empty;
    public bool Archived { get; init; }
    public AiClip[] Clips { get; init; } = [];
    public int? ContinuationClipLimit { get; init; }
    public bool BrowserAllowedForTask { get; init; }
    public DateTimeOffset? BrowserAccessUntil { get; init; }
    public Dictionary<string, string?> Undo { get; init; } = new(StringComparer.Ordinal);
    public Dictionary<string, string?> Written { get; init; } = new(StringComparer.Ordinal);
    public string[] IncludedPaths { get; init; } = [];

    /// <summary>What the Accept that was busy wrote or was going to write; empty in a record of an older version.</summary>
    public AcceptWrite[] Writing { get; init; } = [];

    /// <summary>The moves of the proposal, with which of them are approved and made; empty in a record of an older version.</summary>
    public AiMove[] Moves { get; init; } = [];

    /// <summary>The moves that the Accept that was busy made or was going to make; empty in a record of an older version.</summary>
    public AcceptMove[] Moving { get; init; } = [];
    public Dictionary<string, string> Settled { get; init; } = new(StringComparer.Ordinal);

    /// <summary>Set while Accept writes the files: a task that is read back with it set was interrupted half way, and the files are put back (issue 197).</summary>
    public bool Applying { get; init; }
    public string? SongBefore { get; init; }

    /// <summary>Messages that were kept for the next turn and not delivered yet: they survive a restart (issue 224).</summary>
    public string[] QueuedMessages { get; init; } = [];

    /// <summary>Which sign-in the conversation uses (a word, never a path); empty in an older record.</summary>
    public string Lane { get; init; } = string.Empty;
}

/// <summary>Project-local durable records for assistant sessions and the recoverable portion of their Codex tasks.</summary>
internal sealed class AssistantSessionStore
{
    private static readonly JsonSerializerOptions Json = new() { WriteIndented = true };

    private static string[] QueuedOf(AiTask task)
    {
        lock (task.QueuedMessages)
        {
            return [.. task.QueuedMessages];
        }
    }
    private readonly object gate = new();
    private readonly string folder;
    private readonly string indexPath;
    private readonly string projectRoot;
    private readonly Dictionary<string, AssistantSession> sessions;

    public AssistantSessionStore(string projectRoot)
    {
        folder = Path.Combine(projectRoot, ProjectLayout.AmpleFolder, "ai", "assistant-sessions");
        indexPath = Path.Combine(folder, "index.json");
        this.projectRoot = projectRoot;
        sessions = new(StringComparer.Ordinal);
        if (!Reachable(indexPath) || !File.Exists(indexPath)) return;
        foreach ((string id, AssistantSession? session) in JsonSerializer.Deserialize<Dictionary<string, AssistantSession?>>(File.ReadAllText(indexPath)) ?? [])
        {
            // the id becomes the name of a folder, and the index comes from anywhere the project does (finding 233)
            if (session is null || session.Id != id || !OwnTaskStore.IsId(id)) continue;
            sessions[id] = session with { Title = session.Title ?? string.Empty, Tasks = [.. (session.Tasks ?? []).Where(x => x is not null && OwnTaskStore.IsId(x.Id))] };
        }
    }

    // a link on the way to a file of the conversations leads out of the project: nothing is read, written or deleted through it (findings 221 and 233)
    private bool Reachable(string file)
    {
        try
        {
            Ample.Audio.IO.PrivateFile.Refuse(projectRoot, file);
            return true;
        }
        catch (AmpleException)
        {
            return false;
        }
    }

    public bool BrowserAllowedForProject()
    {
        lock (gate) return ProjectAccessStore.Read(projectRoot).Browser;
    }

    public void SetBrowserAllowedForProject(bool allowed)
    {
        lock (gate) ProjectAccessStore.Update(projectRoot, r => r with { Browser = allowed });
    }

    public IReadOnlyList<AssistantSession> List()
    {
        lock (gate) return [.. sessions.Values.OrderByDescending(x => x.Updated)];
    }

    public AssistantSession Create(string title, bool archiveConversation)
    {
        lock (gate)
        {
            DateTimeOffset now = DateTimeOffset.UtcNow;
            AssistantSession session = new(Guid.NewGuid().ToString("N"), CleanTitle(title), now, now, null, []) { ArchiveConversation = archiveConversation, ConversationArchiveFrom = archiveConversation ? now : null };
            sessions.Add(session.Id, session);
            SaveIndex();
            return session;
        }
    }

    public AssistantSession Get(string id)
    {
        lock (gate) return sessions.TryGetValue(id, out AssistantSession? session) ? session : throw new Ample.Core.Abstractions.AmpleException("AMP5458", "There is no assistant session with that id.");
    }

    public AssistantSession Rename(string id, string title)
    {
        lock (gate)
        {
            AssistantSession current = Get(id);
            AssistantSession updated = current with { Title = CleanTitle(title), Updated = DateTimeOffset.UtcNow };
            sessions[id] = updated;
            SaveIndex();
            return updated;
        }
    }

    public AssistantSession SetConversationArchive(string id, bool enabled, bool includeEarlier)
    {
        lock (gate)
        {
            DateTimeOffset now = DateTimeOffset.UtcNow;
            AssistantSession current = Get(id);
            AssistantSession updated = current with { ArchiveConversation = enabled, ConversationArchiveFrom = enabled ? includeEarlier ? null : now : current.ConversationArchiveFrom, Updated = now };
            sessions[id] = updated;
            SaveIndex();
            return updated;
        }
    }

    public void Delete(string id)
    {
        lock (gate)
        {
            if (!sessions.ContainsKey(id)) throw new Ample.Core.Abstractions.AmpleException("AMP5458", "There is no assistant session with that id.");
            string path = TaskPath(id);
            Ample.Audio.IO.PrivateFile.Refuse(projectRoot, path);   // the ids are plain names (see the constructor); a link in the place of a folder is refused here
            sessions.Remove(id);
            if (Directory.Exists(path)) Directory.Delete(path, true);
            OwnTaskStore.Forget(projectRoot, id);
            SaveIndex();
        }
    }

    public AssistantSession LinkTask(string id, string taskId, string prompt, string status)
    {
        lock (gate)
        {
            AssistantSession current = Get(id);
            AssistantSessionTask item = new(taskId, prompt, status, DateTimeOffset.UtcNow);
            AssistantSession updated = current with { Updated = item.Updated, ActiveTaskId = taskId, Tasks = [.. current.Tasks.Where(x => x.Id != taskId), item] };
            sessions[id] = updated;
            SaveIndex();
            return updated;
        }
    }

    public void UpdateTask(AiTask task, bool touch = true)
    {
        if (task.SessionId is null) return;
        lock (gate)
        {
            if (!sessions.TryGetValue(task.SessionId, out AssistantSession? current)) return;
            AssistantSessionTask? before = current.Tasks.FirstOrDefault(x => x.Id == task.Id);
            if (!touch && before is not null)
            {
                // a status that is put right when the server starts must not make the conversation look as if it was just used (and must not change the order of the list)
                AssistantSessionTask kept = new(task.Id, task.Request.Prompt, task.Status, before.Updated, task.Request.Kind);
                sessions[task.SessionId] = current with { Tasks = [.. current.Tasks.Select(x => x.Id == task.Id ? kept : x)] };
                SaveIndex();
                return;
            }

            DateTimeOffset now = DateTimeOffset.UtcNow;
            AssistantSessionTask item = new(task.Id, task.Request.Prompt, task.Status, now, task.Request.Kind);
            AssistantSession updated = current with { Updated = now, ActiveTaskId = task.Id, Tasks = [.. current.Tasks.Where(x => x.Id != task.Id), item] };
            sessions[task.SessionId] = updated;
            SaveIndex();
        }
    }

    public void AppendLog(AiTask task, AiLog entry)
    {
        string? sessionId = task.SessionId;
        if (sessionId is null || IsConversation(entry.Kind)) return;
        AppendLogFile(task, entry, sessionId);
    }

    public void AppendConversationLog(AiTask task, AiLog entry)
    {
        string? sessionId = task.SessionId;
        if (sessionId is null || !IsConversation(entry.Kind)) return;
        AppendLogFile(task, entry, sessionId);
    }

    private void AppendLogFile(AiTask task, AiLog entry, string sessionId)
    {
        lock (gate)
        {
            try
            {
                Ample.Audio.IO.PrivateFile.AppendText(projectRoot, Path.Combine(TaskPath(sessionId), task.Id + ".jsonl"), JsonSerializer.Serialize(entry) + "\n");
            }
            catch (AmpleException)
            {
                // the folder of the conversations is a link to another place (finding 221): the log is not kept there, the task goes on
            }
        }
    }

    public void SaveTask(AiTask task)
    {
        // a task that was not made here is never written: that would make it ours
        if (task.SessionId is null || task.ReadOnly) return;
        AssistantTaskSnapshot snapshot = new(
            task.Id,
            task.SessionId,
            task.Request,
            task.Status,
            task.Created,
            task.Identity,
            task.Mode,
            task.Workspace,
            task.ThreadId,
            task.Summary,
            task.Error,
            new(task.Baseline, StringComparer.Ordinal),
            [.. task.Changes],
            task.BuildStatus,
            task.BuildMessage,
            task.Applied,
            task.Stale,
            task.RebaseMessage)
        {
            AcceptedPaths = [.. task.AcceptedPaths],
            OutputSong = task.OutputSong,
            SkipBuildRequested = task.SkipBuildRequested,
            SkipBuildReason = task.SkipBuildReason,
            Archived = task.Archived,
            Clips = [.. task.ClipsNow()],
            ContinuationClipLimit = task.ContinuationClipLimit,
            BrowserAllowedForTask = task.BrowserAllowedForTask,
            BrowserAccessUntil = task.BrowserAccessUntil,
            Undo = new(task.Undo, StringComparer.Ordinal),
            Written = new(task.Written, StringComparer.Ordinal),
            IncludedPaths = [.. task.IncludedPaths],
            Writing = [.. task.Writing],
            Moves = task.MovesNow(),
            Moving = [.. task.Moving],
            Settled = new(task.Settled, StringComparer.Ordinal),
            Applying = task.Applying,
            AcceptedChanges = [.. task.AcceptedChanges],
            SongBefore = task.SongBefore,
            QueuedMessages = QueuedOf(task),
            Lane = task.Lane,
        };
        lock (gate)
        {
            string text = JsonSerializer.Serialize(snapshot, Json);
            byte[] record = System.Text.Encoding.UTF8.GetBytes(text);
            OwnTaskStore.Expect(projectRoot, task.SessionId, task.Id, record);
            WriteAtomic(Path.Combine(TaskPath(task.SessionId), task.Id + ".json"), text);
            OwnTaskStore.Settle(projectRoot, task.SessionId, task.Id, record);
        }
    }

    public IReadOnlyList<AssistantTaskSnapshot> SavedTasks(string sessionId) => [.. SavedTasksWithOrigin(sessionId).Select(x => x.Saved)];

    /// <summary>The saved tasks of a conversation, each with whether this AMPLE wrote the record exactly as it is now (<see cref="OwnTaskStore"/>).</summary>
    /// <param name="sessionId">The conversation.</param>
    /// <returns>The tasks; a file that is no record of this conversation is left out.</returns>
    public IReadOnlyList<(AssistantTaskSnapshot Saved, bool Own)> SavedTasksWithOrigin(string sessionId)
    {
        lock (gate)
        {
            AssistantSession session = Get(sessionId);
            string path = TaskPath(session.Id);
            if (!Reachable(path) || !Directory.Exists(path)) return [];
            List<(AssistantTaskSnapshot, bool)> found = [];
            foreach (string file in Directory.EnumerateFiles(path, "*.json").Where(Reachable))
            {
                byte[] record = File.ReadAllBytes(file);
                AssistantTaskSnapshot? saved;
                try { saved = JsonSerializer.Deserialize<AssistantTaskSnapshot>(record); }
                catch (JsonException) { continue; }   // a damaged file must not keep the other conversations away

                // the id becomes part of a path (the working copy, the log, the clips): it is the name of the file, which is a plain one
                // a file with "Request": null is damaged too: the restore of the other tasks went on its null (security finding 253)
                if (saved is null || saved.Request is null || saved.SessionId != sessionId || saved.Id != Path.GetFileNameWithoutExtension(file) || !OwnTaskStore.IsId(saved.Id)) continue;
                found.Add((saved, OwnTaskStore.IsOwn(projectRoot, sessionId, saved.Id, record)));
            }

            return found;
        }
    }

    public IReadOnlyList<AiLog> SavedLog(string sessionId, string taskId)
    {
        lock (gate)
        {
            string path = Path.Combine(TaskPath(Get(sessionId).Id), taskId + ".jsonl");
            if (!Reachable(path) || !File.Exists(path)) return [];
            bool archiveConversation = Get(sessionId).ArchiveConversation;
            DateTimeOffset? from = Get(sessionId).ConversationArchiveFrom;
            return [.. File.ReadLines(path).Select(line => JsonSerializer.Deserialize<AiLog>(line)).Where(x => x is not null).Select(x => x!).Where(x => !IsConversation(x.Kind) || archiveConversation && (from is null || x.At >= from)).TakeLast(400)];
        }
    }

    public IReadOnlyList<AiLog> SavedConversation(string sessionId, string taskId)
    {
        lock (gate)
        {
            string path = Path.Combine(TaskPath(Get(sessionId).Id), taskId + ".jsonl");
            if (!Reachable(path) || !File.Exists(path)) return [];
            DateTimeOffset? from = Get(sessionId).ConversationArchiveFrom;
            return [.. File.ReadLines(path).Select(line => JsonSerializer.Deserialize<AiLog>(line)).Where(x => x is not null).Select(x => x!).Where(x => IsConversation(x.Kind) && (from is null || x.At < from)).TakeLast(400)];
        }
    }

    private static bool IsConversation(string kind) => kind is "user" or "assistant" or "thought" or "tool" or "approval";

    private string TaskPath(string sessionId) => Path.Combine(folder, sessionId);

    private void SaveIndex() => WriteAtomic(indexPath, JsonSerializer.Serialize(sessions, Json));

    private static string CleanTitle(string title)
    {
        string clean = string.Join(' ', title.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries)).Trim();
        if (clean.Length == 0) throw new Ample.Core.Abstractions.AmpleException("AMP5285", "Give the assistant session a name.");
        return clean.Length > 100 ? clean[..100] : clean;
    }

    private void WriteAtomic(string path, string text) => Ample.Audio.IO.PrivateFile.ReplaceText(projectRoot, path, text);
}
