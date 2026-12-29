using Ample.Audio.IO;
using Ample.Core.Abstractions;

namespace Ample.Server;

/// <summary>What is taken from the record of a saved task. The records lie in the project and travel with it, so they can come from anybody (findings 233 and 234).</summary>
internal sealed partial class AiService
{
    /// <summary>Said where a conversation is only shown.</summary>
    internal const string ReadOnlyNote =
        "This conversation can be read here, but not resumed, accepted, rejected or undone: this AMPLE did not make it for the project in this folder, or made it with an older version "
        + "that did not write down which conversations are its own. Nothing in the project was changed. To go on, ask again in a new conversation.";

    private const string UnfinishedAcceptNote =
        " Its proposal was being applied when it was saved, and nothing was put back. When you did that here, the history of the project has a checkpoint from just before it.";

    /// <summary>
    /// The task of a record that AMPLE did not write here. It is shown and nothing more: it has no thread, no undo data and no messages that wait, every action on it is refused
    /// (<see cref="OwnTask"/>), and it is not written back.
    /// </summary>
    private AiTask ReadOnlyTask(AssistantSession session, AssistantTaskSnapshot saved)
    {
        AiTaskRequest? asked = saved.Request;
        string note = ReadOnlyNote + (saved.Applying ? UnfinishedAcceptNote : string.Empty);
        AiTask task = new()
        {
            Id = saved.Id,
            ReadOnly = true,
            ProjectId = s.Manifest.Id,
            SessionId = session.Id,
            Request = new AiTaskRequest(
                asked?.Kind ?? "custom", asked?.Scope ?? "file", asked?.Prompt ?? string.Empty, asked?.Path ?? string.Empty, asked?.Song ?? string.Empty,
                asked?.FromLine, asked?.ToLine, asked?.Block, asked?.Model),
            Status = "cancelled",
            Created = saved.Created,
            Identity = saved.Identity ?? string.Empty,
            Mode = "manual",
            Workspace = Path.Combine(Work, "work", saved.Id),
            Summary = saved.Summary ?? string.Empty,
            Error = note,
            Archived = saved.Archived,
        };
        task.Changes.AddRange((saved.Changes ?? []).Where(c => c is { Path: not null }));
        task.Clips.AddRange(OwnClips(task, saved.Clips ?? []));
        foreach (AiLog line in sessionStore.SavedLog(session.Id, saved.Id)) task.AddRestored(line);
        task.Add("warn", note);
        return task;
    }

    /// <summary>
    /// The working copy of a saved task: always a folder in <c>.ample/ai/work</c> of this project. Only the name is taken from the record, because a question to Koda that goes on
    /// works in the copy of the one before it.
    /// </summary>
    private string WorkFolderOf(AssistantTaskSnapshot saved)
    {
        string name = Path.GetFileName(Path.TrimEndingDirectorySeparator(saved.Workspace ?? string.Empty));
        return Path.Combine(Work, "work", OwnTaskStore.IsId(name) ? name : saved.Id);
    }

    /// <summary>
    /// The clips of a saved task whose sound is where AMPLE puts it: a render in the clip folder of the task, a fetched sample in its working copy. The path in the record is not used,
    /// so the clip route cannot be led to another file of the computer.
    /// </summary>
    private IEnumerable<AiClip> OwnClips(AiTask task, IEnumerable<AiClip?> saved)
    {
        foreach (AiClip? clip in saved)
        {
            if (clip is not { Id: not null, Settings: not null, Trial: not null, AudioHash: not null, File: not null }) continue;
            clip.File = ClipPlace(task, clip) ?? string.Empty;
            if (IsClipOf(task, clip.File)) yield return clip;
        }
    }

    private string ClipFolder(AiTask task) => Path.Combine(Work, "clips", task.Id);

    private string? ClipPlace(AiTask task, AiClip clip)
    {
        if (string.IsNullOrEmpty(clip.WorkspaceAssetPath)) return Path.Combine(ClipFolder(task), Path.GetFileName(clip.File.Replace('\\', '/')));
        try { return TaskFiles.InWork(task, clip.WorkspaceAssetPath); }
        catch (AmpleException) { return null; }
    }

    // HasLink also says yes to a place outside the private folder
    private bool IsClipOf(AiTask task, string file) => File.Exists(file) && !HasLink(PrivateFolder, file)
        && (ProjectPath.IsInside(ClipFolder(task), file) || ProjectPath.IsInside(Path.GetFullPath(task.Workspace), file));

    private AiClip? ClipOf(AiTask task, string clipId) => task.ClipsNow().FirstOrDefault(c => c.Id == clipId) is { } clip && IsClipOf(task, clip.File) ? clip : null;
}
