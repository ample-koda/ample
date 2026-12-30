using System.IO;
using Ample.Core.Abstractions;
using Ample.Language;
using Ample.Storage.History;

namespace Ample.Serendipity;

/// <summary>What the person chose in the checkpoint dialog.</summary>
/// <param name="Name">The name (may be empty).</param>
/// <param name="SaveAll">True: save all work and checkpoint; false: the saved files only.</param>
/// <param name="KeepDisk">True: also keep the state on the disk first, as a checkpoint of its own.</param>
public sealed record CheckpointChoice(string Name, bool SaveAll, bool KeepDisk);

/// <summary>What happens to work that is not saved before the files are replaced.</summary>
public enum UnsavedAnswer
{
    /// <summary>Nothing happens: the act stops.</summary>
    Cancel,

    /// <summary>It is left behind.</summary>
    Discard,

    /// <summary>It is saved first.</summary>
    Save,
}

/// <summary>What happens to a recovery draft whose file changed after it was made.</summary>
public enum DraftAnswer
{
    /// <summary>Nothing happens: the act stops.</summary>
    Cancel,

    /// <summary>The act stops and the file is opened, to look first.</summary>
    Open,

    /// <summary>The file stays as it is; the draft goes.</summary>
    UseFile,

    /// <summary>The draft is written into the file.</summary>
    UseDraft,
}

/// <summary>
/// What the flows of the history need from the window: the questions, the open files and the status line. Everything runs on the UI thread. The window answers
/// "nothing" (null, Cancel, false) when a question is closed, and that never changes anything.
/// </summary>
public interface IHistoryDesk
{
    /// <summary>Gets whether an older state is shown read-only.</summary>
    bool LookOnly { get; }

    /// <summary>Gets whether this is still the open project (a question can stand open while it is switched).</summary>
    bool Current { get; }

    /// <summary>Goes back from the read-only state to the working files.</summary>
    void LeaveLookOnly();

    /// <summary>Says what happened.</summary>
    /// <param name="text">The sentence.</param>
    /// <param name="problem">Whether it is a problem.</param>
    void Say(string text, bool problem = false);

    /// <summary>Says what was done, with a button that undoes it.</summary>
    /// <param name="text">The text.</param>
    /// <param name="undo">Undoes it.</param>
    void SayWithUndo(string text, Func<Task> undo);

    /// <summary>Lets History show where the project is, once it has moved on from a checkpoint.</summary>
    /// <param name="from">The checkpoint the project was at.</param>
    void ShowWhereItIs(string? from);

    /// <summary>Keeps the window busy until the result is disposed.</summary>
    /// <param name="text">What it is waiting for.</param>
    /// <returns>The scope.</returns>
    IDisposable Busy(string text);

    /// <summary>Lists the work that is not saved.</summary>
    /// <returns>The work.</returns>
    IReadOnlyList<UnsavedItem> Unsaved();

    /// <summary>Saves every open file with changes.</summary>
    /// <returns>True when all of them were written.</returns>
    Task<bool> SaveOpenAsync();

    /// <summary>Puts every open file with changes back to its saved text, as a change that Undo takes back.</summary>
    void RevertOpen();

    /// <summary>Writes a recovery draft into its file and removes the draft.</summary>
    /// <param name="draft">The draft.</param>
    /// <returns>When it is written.</returns>
    Task WriteDraftAsync(RecoveryDraft draft);

    /// <summary>Removes a recovery draft; its text goes to AMPLE Redux first.</summary>
    /// <param name="draft">The draft.</param>
    void DiscardDraft(RecoveryDraft draft);

    /// <summary>Opens a file of the project.</summary>
    /// <param name="path">The project path.</param>
    /// <returns>When it is open.</returns>
    Task OpenAsync(string path);

    /// <summary>Ends the builds that read the files, before they are replaced.</summary>
    void FilesWillChange();

    /// <summary>Shows the files as they are on the disk now in the open tabs.</summary>
    /// <param name="description">What the change is called in Undo and Redux.</param>
    /// <returns>The files whose tab closed because they are not there any more.</returns>
    Task<IReadOnlyList<string>> ReloadAsync(string description);

    /// <summary>Asks what happens to unsaved work.</summary>
    /// <param name="items">The work.</param>
    /// <param name="action">What happens to it.</param>
    /// <returns>The answer.</returns>
    UnsavedAnswer AskUnsaved(IReadOnlyList<UnsavedItem> items, string action);

    /// <summary>Asks what happens to a draft whose file changed.</summary>
    /// <param name="draft">The draft.</param>
    /// <returns>The answer.</returns>
    DraftAnswer AskDraft(RecoveryDraft draft);

    /// <summary>The checkpoint dialog.</summary>
    /// <param name="branch">The current branch.</param>
    /// <returns>The choice, or null.</returns>
    CheckpointChoice? AskCheckpoint(string branch);

    /// <summary>Nothing changed: asks whether the typed name goes on the newest revision as a tag.</summary>
    /// <param name="name">The name.</param>
    /// <returns>True for yes.</returns>
    bool AskTagInstead(string name);

    /// <summary>Several branches end at a revision: asks which one.</summary>
    /// <param name="names">The branches.</param>
    /// <returns>The branch, or null.</returns>
    string? AskBranch(IReadOnlyList<string> names);

    /// <summary>Asks which branch is merged.</summary>
    /// <param name="names">The branches.</param>
    /// <param name="into">The open branch.</param>
    /// <returns>The branch, or null.</returns>
    string? AskMergeBranch(IReadOnlyList<string> names, string into);

    /// <summary>Shows a merge, and asks which side is taken where both changed the same.</summary>
    /// <param name="merge">The merge.</param>
    /// <returns>The choices for which the other branch is taken, or null to stop.</returns>
    IReadOnlySet<MergeChoice>? AskMerge(ProjectMerge merge);

    /// <summary>Reads a song of a state of the project, with the settings of the project.</summary>
    /// <param name="text">The song.</param>
    /// <param name="files">The text files of that state.</param>
    /// <returns>The song.</returns>
    AmpleDocument Parse(string text, IReadOnlyDictionary<string, string> files);

    /// <summary>Asks which branch becomes the main branch.</summary>
    /// <param name="names">The branches.</param>
    /// <returns>The branch, or null.</returns>
    string? AskMainBranch(IReadOnlyList<string> names);

    /// <summary>Asks whether all files go back to a checkpoint.</summary>
    /// <param name="checkpoint">The message of the checkpoint.</param>
    /// <param name="branch">The open branch, which gets the new checkpoint.</param>
    /// <returns>True for yes.</returns>
    bool AskRestore(string checkpoint, string branch);

    /// <summary>Asks for another name for a branch.</summary>
    /// <param name="name">Its name now.</param>
    /// <param name="taken">The names that exist.</param>
    /// <returns>The name, or null.</returns>
    string? AskRename(string name, IReadOnlyList<string> taken);

    /// <summary>Asks for the name of a new branch.</summary>
    /// <param name="checkpoint">The message of the checkpoint it starts at.</param>
    /// <param name="taken">The names that exist.</param>
    /// <returns>The name, or null.</returns>
    string? AskFork(string checkpoint, IReadOnlyList<string> taken);

    /// <summary>Asks for the name of a tag and why.</summary>
    /// <param name="checkpoint">The message of the checkpoint.</param>
    /// <param name="taken">The names that exist.</param>
    /// <returns>The name and the reason, or null.</returns>
    (string Name, string Reason)? AskTag(string checkpoint, IReadOnlyList<string> taken);

    /// <summary>Asks where a tag goes.</summary>
    /// <param name="tag">The tag.</param>
    /// <param name="history">The history to choose from.</param>
    /// <returns>A branch, tag or revision, or null.</returns>
    string? AskTagTarget(HistoryTag tag, HistorySnapshot history);

    /// <summary>Shows what a branch would change in studio and asks to go on.</summary>
    /// <param name="preview">The preview.</param>
    /// <returns>True for yes.</returns>
    bool AskPromote(PromotePreview preview);

    /// <summary>Shows a dangerous act, and runs it when the person accepts it.</summary>
    /// <param name="request">The act.</param>
    /// <returns>True when it was done.</returns>
    Task<bool> DangerAsync(DangerRequest request);
}

/// <summary>
/// The acts of the history step by step, as web/app/history.js does them, without a window: what is asked when, what is saved before the files are replaced, and
/// what is said afterwards. One act runs at a time.
/// </summary>
/// <param name="store">The history.</param>
/// <param name="desk">The window.</param>
public sealed class HistoryFlows(IHistoryStore store, IHistoryDesk desk) : IHistoryActions
{
    private bool running;

    // the unsaved work the person chose to leave behind: the open files go back to their saved text, the drafts go once the files are replaced
    private sealed record LeftBehind(bool Discard, IReadOnlyList<RecoveryDraft> Drafts)
    {
        public static readonly LeftBehind Nothing = new(false, []);
    }

    /// <summary>Whether an exception is one an act of the history can end with (it is told to the person, not thrown on).</summary>
    /// <param name="ex">The exception.</param>
    /// <returns>True when it is.</returns>
    public static bool Expected(Exception ex) => ex is AmpleException or IOException or UnauthorizedAccessException or InvalidOperationException or ArgumentException;

    /// <inheritdoc/>
    public Task CheckpointAsync() => WriteAsync(async () =>
    {
        HistorySnapshot history = await store.ReadHistoryAsync();
        if (desk.AskCheckpoint(history.Current) is not { } choice || !desk.Current) return;
        string typed = choice.Name.Trim();
        string name = typed.Length > 0 ? typed : "checkpoint";
        if (choice.SaveAll)
        {
            // every draft that needs a decision gets it before one file is written: a cancel then changes nothing
            if (await DecideDraftsAsync() is not { } drafts) return;
            if (choice.KeepDisk) await store.CheckpointAsync(name + " (before saving)");
            if (!await SaveEverythingAsync(drafts, "No checkpoint was made.")) return;
        }

        if (await store.CheckpointAsync(name))
        {
            desk.Say(choice.SaveAll ? "Checkpoint taken." : "Checkpoint of the saved files taken. Unsaved changes were not included.");
            return;
        }

        await NameExistingAsync(typed);
    });

    /// <inheritdoc/>
    public async Task<bool> CheckpointWithAsync(string message, IReadOnlyList<string>? paths = null)
    {
        string name = (message ?? string.Empty).Trim();
        if (name.Length == 0) return false;
        bool made = false;
        await WriteAsync(async () =>
        {
            // every draft that needs a decision gets it before one file is written: a cancel then changes nothing
            if (await DecideDraftsAsync() is not { } drafts || !await SaveEverythingAsync(drafts, "No checkpoint was made.")) return;
            made = paths is null ? await store.CheckpointAsync(name) : await store.CheckpointAsync(name, paths);
            desk.Say(made && paths is not null ? $"Checkpoint of {(paths.Count == 1 ? "1 file" : FormattableString.Invariant($"{paths.Count} files"))} taken."
                : made ? "Checkpoint taken." : "Nothing changed since the last checkpoint, so no new one was made.");
        });
        return made;
    }

    /// <inheritdoc/>
    public Task GoToNodeAsync(string nodeId) => RunAsync(async () =>
    {
        HistorySnapshot history = await store.ReadHistoryAsync();
        HistoryGo target = HistoryModel.GoTargets(history.Lines.Select(l => new OutlineLine(l.Name, l.Head, l.Archived)), nodeId, history.Current);
        switch (target.Kind)
        {
            case HistoryGoKind.Current:
                if (desk.LookOnly) desk.LeaveLookOnly();
                desk.Say($"You are on {history.Current} already, at this checkpoint.");
                return;
            case HistoryGoKind.One:
                await GoAsync(target.Names[0]);
                return;
            case HistoryGoKind.Many:
                if (desk.AskBranch(target.Names) is { } picked) await GoAsync(picked);
                return;
            default:
                await ForkAsync(_ => nodeId, true);   // it says where you are
                return;
        }
    });

    /// <inheritdoc/>
    public Task GoToLineAsync(string line) => RunAsync(async () =>
    {
        // going to the branch that is open would write its files again and leave a checkpoint behind for nothing
        if ((await store.ReadHistoryAsync()).Current != line)
        {
            await GoAsync(line);
            return;
        }

        if (desk.LookOnly) desk.LeaveLookOnly();
        desk.Say($"You are on {line} already.");
    });

    /// <inheritdoc/>
    public Task<bool> ForkFromAsync(string nodeId, bool andGo) => ForkAtAsync(_ => nodeId, andGo);

    /// <inheritdoc/>
    public Task<bool> ForkHereAsync() => ForkAtAsync(NewestHere, true);

    // the newest revision of the open branch comes from the history as it is now: what a view shows can be from before the last checkpoint
    private string? NewestHere(HistorySnapshot history)
    {
        string? head = history.Lines.FirstOrDefault(l => l.Name == history.Current)?.Head;
        if (head is null) desk.Say("There is no history yet: make a checkpoint first.");
        return head;
    }

    private async Task<bool> ForkAtAsync(Func<HistorySnapshot, string?> at, bool andGo)
    {
        bool made = false;
        Func<Task> fork = async () =>
        {
            made = await ForkAsync(at, andGo);
            if (made && !andGo) desk.Say("The new branch was made. You are still where you were.");
        };
        await (andGo ? RunAsync(fork) : WriteAsync(fork));
        return made;
    }

    /// <inheritdoc/>
    public Task TagAsync(string nodeId) => TagAtAsync(_ => nodeId);

    /// <inheritdoc/>
    public Task TagHereAsync() => TagAtAsync(NewestHere);

    // a checkpoint is called by its message; the id only when it has none
    private static string Shown(HistorySnapshot history, string nodeId) =>
        history.Nodes.FirstOrDefault(n => n.NodeId == nodeId)?.Message is { Length: > 0 } message ? message : HistoryModel.ShortId(nodeId);

    private Task TagAtAsync(Func<HistorySnapshot, string?> at) => WriteAsync(async () =>
    {
        HistorySnapshot history = await store.ReadHistoryAsync();
        if (at(history) is not { } nodeId) return;
        if (desk.AskTag(Shown(history, nodeId), [.. history.Tags.Select(t => t.Name)]) is not { } tag || !desk.Current) return;
        await store.TagAsync(tag.Name, nodeId, tag.Reason.Trim());
        desk.Say($"Tagged {tag.Name.Trim()}.");
    });

    /// <inheritdoc/>
    public Task MoveTagAsync(string tag) => WriteAsync(async () =>
    {
        HistorySnapshot history = await store.ReadHistoryAsync();
        HistoryTag known = history.Tags.FirstOrDefault(t => t.Name == tag) ?? throw new AmpleException("AMP5243", $"There is no tag '{tag}'.");
        if (desk.AskTagTarget(known, history) is not { } to || !desk.Current) return;
        if (await desk.DangerAsync(DangerRequest.MoveTag(tag, to))) desk.Say($"Moved the tag {tag}.");
    });

    /// <inheritdoc/>
    public Task RemoveTagAsync(string tag) => WriteAsync(async () =>
    {
        if (await desk.DangerAsync(DangerRequest.RemoveTag(tag))) desk.Say($"Removed the tag {tag}. The checkpoint stays.");
    });

    /// <inheritdoc/>
    public Task PromoteAsync(string? line = null) => WriteAsync(async () =>
    {
        if ((line ?? await NextMainAsync()) is not { } branch || !desk.Current) return;
        PromotePreview preview = await store.PreviewPromoteAsync(branch);
        if (preview.Changes.Count == 0)
        {
            desk.Say($"{branch} and studio hold the same files already.");
            return;
        }

        if (!desk.AskPromote(preview with { Unsaved = [.. desk.Unsaved().Select(u => u.Path)] }) || !desk.Current) return;
        // the revision that was shown is the one that is promoted
        if (preview.Current != "studio")
        {
            using (desk.Busy($"Making {branch} the main branch…")) await store.PromoteAsync(branch, preview.Head);
            desk.Say($"studio is now what {branch} was.");
            return;
        }

        // studio is the open branch and its files are replaced: its unsaved work is dealt with first, as before a branch switch
        if (await UnsavedAsync(PromoteLeavesThem(branch)) is not { } left) return;
        string closed = await ReplaceAsync(
            $"Making {branch} the main branch…", left, () => store.PromoteAsync(branch, preview.Head), $"Loaded studio after {branch} became the main branch.");
        desk.Say($"studio is now what {branch} was." + closed + await SamplesAsync("line:studio"));
    });

    /// <inheritdoc/>
    public Task MergeAsync(string? line = null) => WriteAsync(async () =>
    {
        if ((line ?? await MergeBranchAsync()) is not { } branch || !desk.Current) return;

        // the files on the disk are the ones that are merged, so the open work is dealt with first
        if (await UnsavedAsync($"The merge of {branch} uses the saved files.") is not { } left) return;
        MergeSides sides = await store.ReadMergeAsync(branch);
        ProjectMerge merge = await Task.Run(() => ProjectMerge.Of(sides, desk.Parse));
        if (merge.ChangesNothing)
        {
            desk.Say($"{sides.To} has everything of {branch} already.");
            return;
        }

        if (!desk.Current || desk.AskMerge(merge) is not { } theirs || !desk.Current) return;
        string closed = await ReplaceAsync($"Merging {branch} into {sides.To}…", left, () => store.MergeAsync(sides, merge.Files(theirs)), $"Merged {branch} into {sides.To}.");
        desk.Say($"{branch} is merged into {sides.To}." + closed + await SamplesAsync("line:" + sides.To));
    });

    private async Task<string?> MergeBranchAsync()
    {
        HistorySnapshot history = await store.ReadHistoryAsync();
        string[] others = [.. history.Lines.Where(l => !l.Archived && l.Name != history.Current).Select(l => l.Name)];
        if (others.Length == 0) desk.Say($"{history.Current} is the only branch.");
        return others.Length == 0 ? null : desk.AskMergeBranch(others, history.Current);
    }

    // saving first does not keep the work in the song, so the question says where it goes
    private static string PromoteLeavesThem(string branch) =>
        $"Making {branch} the main branch takes them out of the song. Save first keeps them in an automatic checkpoint in the history.";

    // the open branch; studio is the main branch already, so there the person says which one follows it up
    private async Task<string?> NextMainAsync()
    {
        HistorySnapshot history = await store.ReadHistoryAsync();
        if (history.Current != "studio") return history.Current;
        string[] others = [.. history.Lines.Where(l => !l.Archived && l.Name != "studio").Select(l => l.Name)];
        if (others.Length == 0) desk.Say("studio is the only branch.");
        return others.Length switch { 0 => null, 1 => others[0], _ => desk.AskMainBranch(others) };
    }

    /// <inheritdoc/>
    public Task RestoreRevisionAsync(string nodeId) => WriteAsync(async () =>
    {
        HistorySnapshot history = await store.ReadHistoryAsync();
        if (history.Nodes.All(n => n.NodeId != nodeId)) throw new AmpleException("AMP5243", "That checkpoint is not in the history any more.");
        string shown = Shown(history, nodeId);
        if (!desk.AskRestore(shown, history.Current) || !desk.Current) return;
        if (await UnsavedAsync("Restoring a checkpoint replaces these files.") is not { } left) return;
        bool made = false;
        string closed = await ReplaceAsync(
            "Restoring the checkpoint…", left, async () => made = await store.RestoreRevisionAsync(nodeId), $"Restored the checkpoint \"{shown}\" (Undo brings the text before it back).",
            "Not in that checkpoint");
        if (made) desk.ShowWhereItIs(history.Lines.FirstOrDefault(l => l.Name == history.Current)?.Head);
        desk.Say((made ? $"Restored \"{shown}\" as a new checkpoint on {history.Current}." : $"The files are as in \"{shown}\" already.") + closed + await SamplesAsync(nodeId));
    });

    /// <inheritdoc/>
    public Task RenameLineAsync(string line) => WriteAsync(async () =>
    {
        HistorySnapshot history = await store.ReadHistoryAsync();
        if (desk.AskRename(line, [.. history.Lines.Select(l => l.Name)]) is not { } name || !desk.Current) return;
        await store.RenameLineAsync(line, name);
        desk.Say($"The branch {line} is called {name} now.");
    });

    /// <inheritdoc/>
    public Task DropLineAsync(string line) => WriteAsync(async () =>
    {
        await store.DropLineAsync(line, "dropped in the Studio");
        desk.SayWithUndo($"The branch {line} was dropped. Its checkpoints stay.", () => BringBackAsync(line));
    });

    /// <inheritdoc/>
    public Task BringBackAsync(string line) => WriteAsync(async () =>
    {
        using (desk.Busy($"Bringing {line} back…")) await store.RestoreLineAsync(line, "brought back in the Studio");
        desk.Say($"{line} is back.");
    });

    /// <inheritdoc/>
    public Task CleanupAsync() => WriteAsync(async () =>
    {
        if (await desk.DangerAsync(DangerRequest.Cleanup())) desk.Say("The history was cleaned up.");
    });

    /// <summary>Restores a backup into the project: the unsaved work is dealt with first, and the open files are loaded again afterwards.</summary>
    /// <param name="danger">Shows the act, calls its argument right before it runs, and tells whether it was done.</param>
    /// <returns>When it is over.</returns>
    public Task RestoreBackupAsync(Func<Action, Task<bool>> danger) => WriteAsync(async () =>
    {
        if (await UnsavedAsync("Restoring a backup replaces these files.") is not { } left) return;
        bool started = false, done = false;
        try
        {
            done = await danger(() =>
            {
                started = true;
                Prepare(left);
            });
        }
        finally
        {
            if (started && desk.Current)
            {
                if (done) DropDrafts(left);
                string closed = Closed(await desk.ReloadAsync("Loaded the files of the backup (Undo brings the text before it back)."));
                if (done) desk.Say("The backup was restored into this project." + closed);
            }
        }
    });

    private static string Closed(IReadOnlyList<string> closed, string where = "Not on this branch") =>
        closed.Count == 0 ? string.Empty : $" {where}, so {(closed.Count == 1 ? "its tab was" : "their tabs were")} closed: {string.Join(", ", closed)}.";

    // an act that writes is refused while an older state is shown: it would be about other files than the ones on the screen
    private Task WriteAsync(Func<Task> act)
    {
        if (!desk.LookOnly) return RunAsync(act);
        desk.Say("You are looking at an older checkpoint, read-only. Go back to the working files first.", true);
        return Task.CompletedTask;
    }

    private async Task RunAsync(Func<Task> act)
    {
        if (running)
        {
            desk.Say("Another step in the history is still going on.", true);
            return;
        }

        running = true;
        try
        {
            await act();
        }
        catch (Exception ex) when (Expected(ex))
        {
            desk.Say(ex.Message, true);
        }
        finally
        {
            running = false;
        }
    }

    // to go somewhere leaves the read-only state, as in the web
    private async Task GoAsync(string line)
    {
        if (desk.LookOnly) desk.LeaveLookOnly();
        if (await UnsavedAsync("Going to another branch leaves them behind.") is { } left) await SwitchAsync(line, left);
    }

    private async Task SwitchAsync(string line, LeftBehind left, bool isNew = false)
    {
        bool kept = false;
        string closed = await ReplaceAsync(
            $"Going to {line}…", left, async () => kept = await store.GoAsync(line), $"Loaded the branch {line} (Undo brings the text before it back).");
        string where = isNew ? $"On the new branch {line}." : $"On {line}.";
        desk.Say(where + (kept ? " Saved work without a checkpoint got an automatic one on the branch you left." : string.Empty) + closed + await SamplesAsync("line:" + line));
    }

    // the act is done: samples that cannot be read take nothing away from it
    private async Task<string> SamplesAsync(string reference)
    {
        try
        {
            string said = HistoryModel.SamplesText(await store.SampleChangesAsync(reference));
            return said.Length == 0 ? said : " " + said;
        }
        catch (Exception ex) when (Expected(ex))
        {
            return string.Empty;
        }
    }

    // replaces the working files and shows them; also when the act fails the open files are compared with the disk, so no tab shows a file that is not there
    private async Task<string> ReplaceAsync(string doing, LeftBehind left, Func<Task> act, string description, string where = "Not on this branch")
    {
        using IDisposable busy = desk.Busy(doing);
        Prepare(left);
        try
        {
            await act();
        }
        catch (Exception ex) when (Expected(ex))
        {
            if (desk.Current) await desk.ReloadAsync(description);
            throw;
        }

        if (!desk.Current) return string.Empty;
        DropDrafts(left);
        return Closed(await desk.ReloadAsync(description), where);
    }

    private void Prepare(LeftBehind left)
    {
        desk.FilesWillChange();
        if (left.Discard) desk.RevertOpen();
    }

    // only once the files are really replaced: a step that failed leaves every draft where it was
    private void DropDrafts(LeftBehind left)
    {
        foreach (RecoveryDraft draft in left.Drafts) desk.DiscardDraft(draft);
    }

    private async Task<bool> ForkAsync(Func<HistorySnapshot, string?> at, bool andGo)
    {
        HistorySnapshot history = await store.ReadHistoryAsync();
        if (at(history) is not { } nodeId) return false;
        string? name = desk.AskFork(Shown(history, nodeId), [.. history.Lines.Select(l => l.Name)]);
        if (name is null || !desk.Current) return false;
        // a plain fork leaves the open work alone; going to the new branch deals with it, before the branch is made (a cancel then leaves nothing behind)
        if (!andGo)
        {
            await store.ForkAsync(name, nodeId);
            return true;
        }

        if (desk.LookOnly) desk.LeaveLookOnly();
        if (await UnsavedAsync("Going to another branch leaves them behind.") is not { } left) return false;
        LineInfo made = await store.ForkAsync(name, nodeId);
        await SwitchAsync(made.Name, left, isNew: true);
        return true;
    }

    // the files match the newest revision, so no new one is made; a name that was typed can still be kept, as a tag on that revision (issue 142)
    private async Task NameExistingAsync(string typed)
    {
        if (typed.Length == 0)
        {
            desk.Say("Nothing changed since the last checkpoint: it already holds these files.");
            return;
        }

        if (!desk.AskTagInstead(typed) || !desk.Current) return;
        HistorySnapshot history = await store.ReadHistoryAsync();
        string head = history.Lines.First(l => l.Name == history.Current).Head;
        await store.TagAsync(typed, head, "named checkpoint");
        desk.Say($"Tagged the newest checkpoint as {typed}.");
    }

    // null: stop, nothing was replaced
    private async Task<LeftBehind?> UnsavedAsync(string action)
    {
        IReadOnlyList<UnsavedItem> items = desk.Unsaved();
        if (items.Count == 0) return LeftBehind.Nothing;
        switch (desk.AskUnsaved(items, action))
        {
            case UnsavedAnswer.Save:
                return await DecideDraftsAsync() is { } drafts && await SaveEverythingAsync(drafts, "Nothing was switched.") && desk.Current ? LeftBehind.Nothing : null;
            case UnsavedAnswer.Discard:
                return desk.Current ? new LeftBehind(true, [.. items.Select(i => i.Draft).OfType<RecoveryDraft>()]) : null;
            default:
                return null;
        }
    }

    // the drafts to write and the ones to drop; null when the person stopped
    private async Task<IReadOnlyList<(RecoveryDraft Draft, bool Write)>?> DecideDraftsAsync()
    {
        List<(RecoveryDraft Draft, bool Write)> decided = [];
        foreach (UnsavedItem item in desk.Unsaved())
        {
            if (item.Draft is not { } draft) continue;
            DraftAnswer answer = item.Conflict ? desk.AskDraft(draft) : DraftAnswer.UseDraft;
            if (answer == DraftAnswer.Open) await desk.OpenAsync(draft.Path);
            if (answer is DraftAnswer.Cancel or DraftAnswer.Open) return null;
            decided.Add((draft, answer == DraftAnswer.UseDraft));
        }

        return decided;
    }

    // true only when nothing is left unsaved; otherwise it says what is, and the act must not go on
    private async Task<bool> SaveEverythingAsync(IReadOnlyList<(RecoveryDraft Draft, bool Write)> drafts, string otherwise)
    {
        foreach ((RecoveryDraft draft, bool write) in drafts)
        {
            if (write) await desk.WriteDraftAsync(draft);
            else desk.DiscardDraft(draft);
        }

        bool saved = await desk.SaveOpenAsync();
        IReadOnlyList<UnsavedItem> left = desk.Unsaved();
        if (saved && left.Count == 0) return true;
        desk.Say(left.Count > 0 ? UnsavedWork.Message(left, otherwise) : "A file could not be saved. " + otherwise, true);
        return false;
    }
}
