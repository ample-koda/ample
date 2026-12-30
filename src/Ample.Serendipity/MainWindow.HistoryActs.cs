using System.Windows;
using Ample.Storage.History;

namespace Ample.Serendipity;

/// <summary>
/// The window's side of the acts of the history (checkpoint, go, fork, tag, promote, drop, bring back, clean up): the questions, the open files and the drafts.
/// What happens in which order is in <see cref="HistoryFlows"/>.
/// </summary>
public partial class MainWindow : IHistoryActions
{
    private HistoryFlows? flows;
    private StudioSession? flowsOf;

    /// <summary>Gets the acts of the history for the views.</summary>
    internal IHistoryActions HistoryActs => this;

    // the flows belong to the project they were made for: a question that stands open while another project opens ends without doing anything
    private HistoryFlows? Flows
    {
        get
        {
            if (session is not { } current)
            {
                Status.Text = "Open a project first.";
                return null;
            }

            if (flows is null || !ReferenceEquals(flowsOf, current)) (flows, flowsOf) = (new HistoryFlows(current, new HistoryDesk(this, current)), current);
            return flows;
        }
    }

    /// <inheritdoc/>
    Task IHistoryActions.CheckpointAsync() => Flows?.CheckpointAsync() ?? Task.CompletedTask;

    /// <inheritdoc/>
    Task<bool> IHistoryActions.CheckpointWithAsync(string message, IReadOnlyList<string>? paths) => Flows?.CheckpointWithAsync(message, paths) ?? Task.FromResult(false);

    /// <inheritdoc/>
    Task IHistoryActions.RestoreRevisionAsync(string nodeId) => Flows?.RestoreRevisionAsync(nodeId) ?? Task.CompletedTask;

    /// <inheritdoc/>
    Task IHistoryActions.RenameLineAsync(string line) => Flows?.RenameLineAsync(line) ?? Task.CompletedTask;

    /// <inheritdoc/>
    Task IHistoryActions.GoToNodeAsync(string nodeId) => Flows?.GoToNodeAsync(nodeId) ?? Task.CompletedTask;

    /// <inheritdoc/>
    Task IHistoryActions.GoToLineAsync(string line) => Flows?.GoToLineAsync(line) ?? Task.CompletedTask;

    /// <inheritdoc/>
    Task<bool> IHistoryActions.ForkFromAsync(string nodeId, bool andGo) => Flows?.ForkFromAsync(nodeId, andGo) ?? Task.FromResult(false);

    /// <inheritdoc/>
    Task<bool> IHistoryActions.ForkHereAsync() => Flows?.ForkHereAsync() ?? Task.FromResult(false);

    /// <inheritdoc/>
    Task IHistoryActions.TagHereAsync() => Flows?.TagHereAsync() ?? Task.CompletedTask;

    /// <inheritdoc/>
    Task IHistoryActions.TagAsync(string nodeId) => Flows?.TagAsync(nodeId) ?? Task.CompletedTask;

    /// <inheritdoc/>
    Task IHistoryActions.MoveTagAsync(string tag) => Flows?.MoveTagAsync(tag) ?? Task.CompletedTask;

    /// <inheritdoc/>
    Task IHistoryActions.RemoveTagAsync(string tag) => Flows?.RemoveTagAsync(tag) ?? Task.CompletedTask;

    /// <inheritdoc/>
    Task IHistoryActions.MergeAsync(string? line) => Flows?.MergeAsync(line) ?? Task.CompletedTask;

    Task IHistoryActions.PromoteAsync(string? line) => Flows?.PromoteAsync(line) ?? Task.CompletedTask;

    /// <inheritdoc/>
    Task IHistoryActions.DropLineAsync(string line) => Flows?.DropLineAsync(line) ?? Task.CompletedTask;

    /// <inheritdoc/>
    Task IHistoryActions.BringBackAsync(string line) => Flows?.BringBackAsync(line) ?? Task.CompletedTask;

    /// <inheritdoc/>
    Task IHistoryActions.CleanupAsync() => Flows?.CleanupAsync() ?? Task.CompletedTask;

    // what is in the file now is what the Studio knows: our own write is never reported as a change by another program
    private void KnowDisk(IStudioDocument doc, string disk)
    {
        diskKnown.AddOrUpdate(doc, disk);
        diskIgnored.Remove(doc);
    }

    /// <summary>The open files, the drafts and the dialogs of one window for one project.</summary>
    /// <param name="window">The window.</param>
    /// <param name="mine">The project the acts are for.</param>
    private sealed class HistoryDesk(MainWindow window, StudioSession mine) : IHistoryDesk
    {
        private readonly OpenProjectFiles files = new(mine)
        {
            Open = window.OpenDocuments,
            Save = window.TrySaveCurrentAsync,
            Close = doc => window.ItemOf(doc) is { } item ? window.CloseDocumentAsync(item) : Task.CompletedTask,
            OpenFile = path => window.OpenFileAsync(path),
            Loaded = window.KnowDisk,
            StillOpen = () => ReferenceEquals(window.session, mine),
        };

        public bool LookOnly => window.LookOnly;

        public bool Current => ReferenceEquals(window.session, mine);

        public void LeaveLookOnly() => window.LeaveLookOnly();

        public void Say(string text, bool problem = false)
        {
            if (Current) window.Say(text, problem ? ToastKind.Error : ToastKind.Info);
        }

        public void SayWithUndo(string text, Func<Task> undo)
        {
            if (!Current) return;
            window.Status.Text = text;
            if (window.DocumentArea() is var (area, parent)) window.HistoryNoticeBox.Margin = ToastLook.WideMargin(area, parent) ?? new Thickness(18);
            window.HistoryNotice.Show(
                Controls.MessageKind.Done, text, "Undo", () => { if (Current) window.RunHistory(undo); }, TimeSpan.FromSeconds(12));
        }

        public void ShowWhereItIs(string? from)
        {
            if (Current) window.historyGraph?.ShowWhereItIs(from);
        }

        public IDisposable Busy(string text) => window.BeginBusy(text);

        public IReadOnlyList<UnsavedItem> Unsaved() => files.Unsaved();

        public Task<bool> SaveOpenAsync() => files.SaveAsync();

        public void RevertOpen() => files.Revert();

        public Task WriteDraftAsync(RecoveryDraft draft) => files.WriteDraftAsync(draft);

        public void DiscardDraft(RecoveryDraft draft) => files.DiscardDraft(draft);

        public Task OpenAsync(string path) => window.OpenFileAsync(ProjectPathRules.Resolve(mine.ProjectRoot, path));

        public void FilesWillChange()
        {
            window.builds.CancelAll();
            files.WillChange();
        }

        public async Task<IReadOnlyList<string>> ReloadAsync(string description)
        {
            IReadOnlyList<string> closed;
            window.loadingFiles = true;   // the files are what the history put there: an open text that follows them is no save
            try { closed = await files.ReloadAsync(description); }
            finally { window.loadingFiles = false; }
            mine.FilesTouched();
            FuseChainHost.Shared?.FilesChanged();   // Pulse keeps a pass and controls per text: files under the same text can be other ones now
            return closed;
        }

        public UnsavedAnswer AskUnsaved(IReadOnlyList<UnsavedItem> items, string action) =>
            FilesDialog.Unsaved(items, action).Ask(window) switch
            {
                0 => UnsavedAnswer.Save,
                1 => UnsavedAnswer.Discard,
                _ => UnsavedAnswer.Cancel,
            };

        public DraftAnswer AskDraft(RecoveryDraft draft)
        {
            string? disk = files.Read(draft.Path);
            string message = disk is null
                ? $"{draft.Path} has a recovery draft, and the file itself is not there any more. Keep your copy (it is written as the file) or throw the draft away?"
                : $"{draft.Path} has a recovery draft, and the file changed after the draft was made. Which text stays?";
            string[] answers = disk is null
                ? ["Keep my copy", "Throw the draft away", "Cancel"]
                : ["Open the file to look first", "Use the saved file", "Keep my copy", "Cancel"];
            int answer = ChoiceDialog.Ask(window, "Recovery draft", message, answers, ("The file as saved", disk ?? string.Empty), ("The recovery draft", draft.Text));
            return answers[answer] switch
            {
                "Open the file to look first" => DraftAnswer.Open,
                "Use the saved file" or "Throw the draft away" => DraftAnswer.UseFile,
                "Keep my copy" => DraftAnswer.UseDraft,
                _ => DraftAnswer.Cancel,
            };
        }

        public CheckpointChoice? AskCheckpoint(string branch) => CheckpointDialog.Ask(window, branch);

        public bool AskTagInstead(string name) => ChoiceDialog.Ask(
            window,
            "Nothing changed",
            $"Nothing changed since the newest checkpoint.\nPut the name \"{name}\" on it as a tag?",
            ["Tag it", "Cancel"]) == 0;

        public string? AskBranch(IReadOnlyList<string> names) =>
            new HistoryPickDialog("Go to a branch", "Several branches end at this checkpoint.", "Go there", [.. names.Select(n => (n, n))], "Choose the one to work on.").Ask(window);

        public string? AskMainBranch(IReadOnlyList<string> names) =>
            new HistoryPickDialog("Make a branch the main branch", "studio gets the files of the branch you choose.", "Go on", [.. names.Select(n => (n, n))],
                "What studio has now stays in the history.").Ask(window);

        public string? AskMergeBranch(IReadOnlyList<string> names, string into) =>
            new HistoryPickDialog("Merge a branch", $"Its changes come into {into}.", "Go on", [.. names.Select(n => (n, n))]).Ask(window);

        public IReadOnlySet<MergeChoice>? AskMerge(ProjectMerge merge)
        {
            using MergePlayer player = window.PlayerOfMerge(mine);
            return new MergeDialog(merge, player).Ask(window);
        }

        public Ample.Language.AmpleDocument Parse(string text, IReadOnlyDictionary<string, string> files) => mine.Parse(text, files);

        public bool AskRestore(string checkpoint, string branch) => FilesDialog.Restore(checkpoint, branch).Ask(window) == 0;

        public string? AskRename(string name, IReadOnlyList<string> taken) => RenameBranchDialog.Ask(window, name, taken);

        public string? AskFork(string checkpoint, IReadOnlyList<string> taken) => ForkDialog.Ask(window, checkpoint, taken);

        public (string Name, string Reason)? AskTag(string checkpoint, IReadOnlyList<string> taken) => TagDialog.Ask(window, checkpoint, taken);

        public string? AskTagTarget(HistoryTag tag, HistorySnapshot history)
        {
            IReadOnlyList<(string Value, string Text)> rows = HistoryPickDialog.TagTargets(tag, history);
            if (rows.Count > 0) return new HistoryPickDialog("Move a tag", $"Tag: {tag.Name}", "Go on", rows, "Choose the checkpoint it moves to.").Ask(window);
            Say("There is no other checkpoint the tag could go to.");
            return null;
        }

        public bool AskPromote(PromotePreview preview) => new PromoteDialog(preview).Ask(window);

        public Task<bool> DangerAsync(DangerRequest request) => DangerousActWindow.AskAsync(window, new DangerousActModel(
            stop => mine.PlanDangerAsync(request, stop),
            (shown, typed, reason, stop) => mine.RunDangerAsync(request, shown, typed, reason, stop),
            () => mine.AboutBackups(),
            (folder, stop) => mine.CreateBackupAsync(folder, true, stop)));
    }
}
