using System.IO;
using System.Windows;
using System.Windows.Input;
using System.Windows.Media;
using Ample.Audio.IO;
using Ample.Core.Abstractions;
using Ample.Storage.History;

namespace Ample.Serendipity;

/// <summary>Comparing in the window: two states of the project, what one checkpoint changed, a state with now, and putting a file back from it.</summary>
public partial class MainWindow
{
    /// <summary>Opens Compare, with two states chosen when they are given.</summary>
    /// <param name="from">The state before (a branch, a tag, a revision or <see cref="CompareModel.Nothing"/>), or null for the usual one.</param>
    /// <param name="to">The state after (also <see cref="CompareModel.Now"/>), or null for the usual one.</param>
    /// <param name="file">The file to choose, or null for the first one.</param>
    /// <param name="also">Revisions that can be chosen there too, whatever their age.</param>
    internal void ShowCompare(string? from = null, string? to = null, string? file = null, IReadOnlyList<OutlineNode>? also = null)
    {
        if (NoHistoryHere()) return;
        compareView ??= new CompareView(ReadComparisonAsync) { Restore = RestoreHistoryFileAsync };
        compareView.Show(historyModel, historyWhy);
        PlaceHistoryTab(compareView, "compare", "Compare", "Two states of this project next to each other: the files that differ and their lines");
        if (from is not null || to is not null) compareView.Choose(from, to, file, also);
        RunHistory(RefreshHistoryAsync);
    }

    // some revisions, the first one next to the project as it is now
    private void ShowHistoryFiles(IReadOnlyList<OutlineNode> revisions, string? file)
    {
        if (revisions.Count == 0) Status.Text = "This branch has no checkpoints to show.";
        else ShowCompare(revisions[0].NodeId, CompareModel.Now, file, revisions);
    }

    // what one revision changed: the revision before it next to it
    private void ShowChangesOf(OutlineNode node, string? file) =>
        ShowCompare(historyModel?.Node(node.ParentId)?.NodeId ?? CompareModel.Nothing, node.NodeId, file);

    private async Task<IReadOnlyList<ComparedFile>> ReadComparisonAsync(string from, string to, CancellationToken cancellationToken)
    {
        StudioSession current = session ?? throw new InvalidOperationException("Open a project first.");
        Dictionary<string, string> open = new(StringComparer.Ordinal);
        if (from == CompareModel.Now || to == CompareModel.Now)
        {
            foreach (IStudioDocument doc in OpenDocuments())
            {
                if (ProjectPathRules.RelativeOf(current.ProjectRoot, doc.Path) is { } path) open[path] = doc.Text;
            }
        }

        return await Task.Run(
            async () =>
            {
                async Task<IReadOnlyDictionary<string, string>?> StateAsync(string reference)
                {
                    if (reference == CompareModel.Now) return null;
                    if (reference == CompareModel.Nothing) return new Dictionary<string, string>();
                    return await current.PeekAsync(reference, cancellationToken).ConfigureAwait(false);
                }

                IReadOnlyDictionary<string, string>? before = await StateAsync(from).ConfigureAwait(false), after = await StateAsync(to).ConfigureAwait(false);
                if (before is null || after is null)
                {
                    IReadOnlyDictionary<string, string> disk = await FilesOnDiskAsync(current.ProjectRoot, cancellationToken).ConfigureAwait(false);
                    IReadOnlyDictionary<string, string> now = CompareModel.NowOf(disk, open, path => (before ?? after)?.ContainsKey(path) == true);
                    (before, after) = (before ?? now, after ?? now);
                }

                IReadOnlyList<FileChange> changes = CompareModel.IsOwn(from) || CompareModel.IsOwn(to)
                    ? CompareModel.Differences(before, after)
                    : await current.DiffAsync(from, to, cancellationToken).ConfigureAwait(false);
                cancellationToken.ThrowIfCancellationRequested();
                return CompareModel.Files(changes, before, after);
            },
            cancellationToken);
    }

    // the files a checkpoint would keep, as they are on the disk
    private static async Task<IReadOnlyDictionary<string, string>> FilesOnDiskAsync(string root, CancellationToken cancellationToken)
    {
        Dictionary<string, string> files = new(StringComparer.Ordinal);
        foreach (string path in HistoryService.SourcesOf(new PhysicalFileSystem(), root))
        {
            try
            {
                files[path] = await File.ReadAllTextAsync(ProjectPathRules.Resolve(root, path), cancellationToken).ConfigureAwait(false);
            }
            catch (Exception ex) when (ex is FileNotFoundException or DirectoryNotFoundException)
            {
                // it was removed since the list was made
            }
        }

        return files;
    }

    /// <summary>Puts a file back as it is in an older state, after a question: one change of its document that Undo takes back. A removed file is made again.</summary>
    /// <param name="relative">The project path.</param>
    /// <param name="text">The text of the older state.</param>
    /// <param name="label">What the older state is called.</param>
    /// <returns>When it is done or given up.</returns>
    internal async Task RestoreHistoryFileAsync(string relative, string text, string label)
    {
        if (RefusedInLook("Restore a file") || session is not { } current) return;
        string full;
        try
        {
            if (ProjectPath.IsPrivate(relative)) throw new ArgumentException("it is in the private folder of the project.", nameof(relative));   // a history can come from outside
            full = ProjectPath.Resolve(new PhysicalFileSystem(), current.ProjectRoot, relative);
        }
        catch (Exception ex) when (ex is ArgumentException or UnauthorizedAccessException or IOException or AmpleException)
        {
            Status.Text = "This file cannot be restored: " + ex.Message;
            return;
        }

        IStudioDocument? shown = OpenDocuments().FirstOrDefault(d => string.Equals(d.Path, full, StringComparison.OrdinalIgnoreCase));
        bool removed = shown is null && !File.Exists(full);
        string now = shown?.Text ?? (removed ? string.Empty : await File.ReadAllTextAsync(full));
        string question = removed ? $"Put {relative} back as it is in {label}?" : $"Put {relative} back as it is in {label}?\nUndo in the open file takes it back.";
        int answer = ChoiceDialog.Ask(this, "Restore " + relative, question, ["Restore", "Cancel"], (label, text), ("Now", now));
        if (answer != 0 || !ReferenceEquals(session, current)) return;
        if (removed)
        {
            Directory.CreateDirectory(Path.GetDirectoryName(full)!);
            AtomicFile.WriteNew(full, new System.Text.UTF8Encoding(false).GetBytes(text), overwrite: false);   // a file that came meanwhile is never replaced
            Say($"Put {relative} back as it is in {label}.");
            ReadChangesSoon();
            return;
        }

        if (await OpenFileAsync(full) is not { } doc || !ReferenceEquals(session, current)) return;
        doc.RestoreText(text, "Restored " + label + ".");
        if (doc.Text != text) Say($"{relative} could not be put back.", ToastKind.Error);
        else Say($"Restored {relative} as it is in {label} (Undo takes it back).");
        ReadChangesSoon();
    }

    // F7 and Shift+F7 belong to the comparison that has the focus or is the active tab
    private bool ComparisonKey(Key key)
    {
        if (key != Key.F7) return false;
        for (DependencyObject? at = Keyboard.FocusedElement as DependencyObject; at is not null;)
        {
            if (at is DiffView focused) return focused.TakeKey(key, Keyboard.Modifiers);
            at = at is Visual ? VisualTreeHelper.GetParent(at) : LogicalTreeHelper.GetParent(at);
        }

        DiffView? shown = Dock.Layout.ActiveContent?.Content switch
        {
            ChangeView change => change.Comparison,
            CompareView compare => compare.Comparison,
            _ => null,
        };
        return shown?.TakeKey(key, Keyboard.Modifiers) == true;
    }
}
