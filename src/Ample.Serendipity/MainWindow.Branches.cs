using System.IO;
using System.Windows;
using Ample.Core.Abstractions;
using Ample.Storage.History;
using AvalonDock.Layout;

namespace Ample.Serendipity;

/// <summary>
/// The history views of the window: the Branches tab, the History graph and Compare (one tab each), the Outline, and the links to AMPLE Redux. The history is read in
/// one place and given to all of them, so two views never show two histories; a read that a newer one overtook is dropped.
/// </summary>
public partial class MainWindow
{
    private readonly VersionGate historyReads = new();
    private StudioSession? historyOf;                 // the project whose history the views follow
    private Action? historyMoved;                     // our handler on that project
    private HistorySnapshot? historyNow;
    private HistoryModel? historyModel;
    private string? historyWhy = "Open a project to see its history.";
    private HistoryHost? historyHost;
    private BranchesView? branchesView;
    private HistoryGraphView? historyGraph;
    private CompareView? compareView;

    /// <summary>Gives what the history views may start in this window.</summary>
    internal HistoryHost HistoryHostNow() => historyHost ??= new HistoryHost
    {
        Act = act => RunHistory(() => act(HistoryActs)),
        LookOnly = EnterLookOnly,
        Compare = ShowCompare,
        ShowRevision = id => ShowHistoryGraph(id),
        ShowBranch = name => ShowBranches(name),
        ShowFiles = ShowHistoryFiles,
        ShowRedux = sequence =>
        {
            ShowRedux();
            reduxView?.ShowRecord(sequence);
        },
        FilesOf = FilesOfRevisionAsync,
        Features = () => SourceState?.Features ?? SourceControlFeatures.None,
    };

    // an act of a history view that nobody waits for: what goes wrong is said and kept in the log
    private async void RunHistory(Func<Task> act)
    {
        try
        {
            await act();
        }
        catch (OperationCanceledException)
        {
            Status.Text = "Stopped.";
        }
        catch (Exception ex) when (ex is AmpleException or IOException or UnauthorizedAccessException or InvalidOperationException or ArgumentException or InvalidDataException or TimeoutException)
        {
            Say(ex.Message, ToastKind.Error);
            File.AppendAllText(Path.Combine(Path.GetDirectoryName(StudioSettings.DefaultPath)!, "errors.log"), $"{DateTime.Now:s} history: {ex}{Environment.NewLine}");
        }
    }

    // the views follow the open project: called whenever the window shows its active document again, so also after a project opened or closed
    private void FollowHistory()
    {
        if (ReferenceEquals(historyOf, session))
        {
            if (sourceOf is not null) ShowChanges();   // a document closed or another one is shown
            return;
        }

        if (historyOf is { } old && historyMoved is not null) old.HistoryChanged -= historyMoved;
        historyOf = session;
        historyMoved = null;
        (historyNow, historyModel) = (null, null);
        if (session is { } current)
        {
            historyMoved = () => Dispatcher.BeginInvoke(() => { if (ReferenceEquals(session, current)) HistoryMoved(); });   // it comes on any thread
            current.HistoryChanged += historyMoved;
        }

        FollowSourceControl();
        RunHistory(RefreshHistoryAsync);
    }

    private void HistoryMoved()
    {
        RunHistory(RefreshHistoryAsync);
        ReadChangesSoon();
    }

    private async Task RefreshHistoryAsync()
    {
        long mine = historyReads.Next();
        StudioSession? current = session;
        HistorySnapshot? read = null;
        string? why = null;
        if (current is null) why = "Open a project to see its history.";
        else if (!SourceOn) why = SourceState?.Reason ?? "Source control is off for this project.";
        else
        {
            try
            {
                read = await Task.Run(() => current.ReadHistoryAsync());
                if (read.Nodes.Count == 0) why = "There is no history yet: make a checkpoint first.";
            }
            catch (Exception ex) when (ex is AmpleException or IOException or UnauthorizedAccessException or InvalidOperationException or InvalidDataException or TimeoutException)
            {
                why = "The history could not be read: " + ex.Message;
            }
        }

        if (!historyReads.Owns(mine) || !ReferenceEquals(session, current)) return;   // a newer read or another project owns the views
        historyNow = read;
        OutlineHistory? records = read is { Nodes.Count: > 0 } ? HistoryRecordsOf(read) : null;
        if (records is not null && records.SameAs(historyModel?.History)) return;   // nothing moved: a view keeps its place, and Compare does not read again
        historyModel = records is null ? null : new HistoryModel(records);
        historyWhy = why;
        branchesView?.Show(historyModel, historyWhy);
        historyGraph?.Show(historyModel, historyWhy);
        historyGraph?.LookAt(look?.NodeId);
        compareView?.Show(historyModel, historyWhy);
        OutlineView.ShowHistory(historyModel?.History ?? OutlineHistory.Empty);
        ShowChanges();
        reduxView?.RefreshRevision();
    }

    /// <summary>The history as the views and their rules read it.</summary>
    /// <param name="read">The history of a session.</param>
    /// <returns>The records.</returns>
    internal static OutlineHistory HistoryRecordsOf(HistorySnapshot read) => new(
        read.Current,
        [.. read.Lines.Select(l => new OutlineLine(l.Name, l.Head, l.Archived))],
        [.. read.Tags.Select(t => new OutlineTag(t.Name, t.NodeId, t.Reason))],
        [.. read.Nodes.Select(n => new OutlineNode(
            n.NodeId, n.ParentId, n.Message, n.At.ToString("o", System.Globalization.CultureInfo.InvariantCulture), n.Kind, n.Files.Count, n.ReduxSequence, n.Reclaimed))]);

    private Task<IReadOnlyDictionary<string, string>> FilesOfRevisionAsync(string nodeId) =>
        Task.FromResult(historyNow?.Nodes.FirstOrDefault(n => n.NodeId == nodeId)?.Files ?? new Dictionary<string, string>());

    /// <summary>Opens the Branches tab, with a branch chosen when one is given.</summary>
    /// <param name="branch">The branch, or null.</param>
    internal void ShowBranches(string? branch = null)
    {
        if (NoHistoryHere()) return;
        branchesView ??= new BranchesView(HistoryHostNow());
        branchesView.Show(historyModel, historyWhy);
        PlaceHistoryTab(branchesView, "branches", "Branches", "The branches of this project: their revisions, their tags and what each one came from");
        if (branch is not null) branchesView.Choose(branch);
        RunHistory(RefreshHistoryAsync);   // another program (the web Studio, a command) can have changed it
    }

    /// <summary>Opens the History tab, with a revision chosen when one is given.</summary>
    /// <param name="nodeId">The revision, or null.</param>
    internal void ShowHistoryGraph(string? nodeId = null)
    {
        if (NoHistoryHere()) return;
        historyGraph ??= new HistoryGraphView(HistoryHostNow(), settings.HistoryView, () => { if (!PictureRun) _ = settings.Save(StudioSettings.DefaultPath); });
        historyGraph.Show(historyModel, historyWhy);
        historyGraph.LookAt(look?.NodeId);
        PlaceHistoryTab(historyGraph, "history-graph", "History", "Every revision of this project, with its branch, its tags and its files");
        if (nodeId is not null && !historyGraph.Choose(nodeId)) Status.Text = "That revision is not in the history any more.";
        RunHistory(RefreshHistoryAsync);
    }

    /// <summary>Opens Compare, with two states chosen when they are given.</summary>
    /// <param name="from">The state before (a branch, a tag or a revision), or null for the usual one.</param>
    /// <param name="to">The state after, or null for the usual one.</param>
    internal void ShowCompare(string? from = null, string? to = null)
    {
        if (NoHistoryHere()) return;
        compareView ??= new CompareView(ReadComparisonAsync);
        compareView.Show(historyModel, historyWhy);
        PlaceHistoryTab(compareView, "compare", "Compare", "Two states of this project next to each other: the files that differ and their lines");
        if (from is not null || to is not null) compareView.Choose(from, to);
        RunHistory(RefreshHistoryAsync);
    }

    private bool NoHistoryHere()
    {
        if (session is null)
        {
            Status.Text = "Open a project first.";
            return true;
        }

        FollowHistory();
        if (!SourceOn)
        {
            RefusedBySourceControl("branches");
            return true;
        }

        return false;
    }

    private async Task<IReadOnlyList<ComparedFile>> ReadComparisonAsync(string from, string to, CancellationToken cancellationToken)
    {
        StudioSession current = session ?? throw new InvalidOperationException("Open a project first.");
        return await Task.Run(
            async () =>
            {
                IReadOnlyList<FileChange> changes = await current.DiffAsync(from, to, cancellationToken).ConfigureAwait(false);
                IReadOnlyDictionary<string, string> before = await current.PeekAsync(from, cancellationToken).ConfigureAwait(false);
                IReadOnlyDictionary<string, string> after = await current.PeekAsync(to, cancellationToken).ConfigureAwait(false);
                return CompareModel.Files(changes, before, after);
            },
            cancellationToken);
    }

    private void ShowHistoryFiles(string title, IReadOnlyList<OutlineNode> revisions, string? file)
    {
        if (session is not { } current) return;
        new HistoryWindow(current.ProjectRoot, title, revisions, file) { Owner = this, Restore = RestoreHistoryFileAsync }.Show();
    }

    // one tab per view: a second request selects it (also after a reset of the window layout, which leaves such tabs out)
    private void PlaceHistoryTab(FrameworkElement view, string id, string title, string tip)
    {
        LayoutDocument? item = HistoryTab(view);
        if (item is null)
        {
            item = new LayoutDocument { Title = title, ToolTip = tip, ContentId = id, Content = view };
            PlaceItem(item);
        }

        item.IsSelected = true;
        item.IsActive = true;
    }

    private LayoutDocument? HistoryTab(object? view) =>
        view is null ? null : Dock.Layout.Descendents().OfType<LayoutDocument>().FirstOrDefault(d => ReferenceEquals(d.Content, view));

    // the tabs belong to the project that closes
    private void CloseHistoryTabs()
    {
        foreach (object? view in new object?[] { branchesView, historyGraph, compareView, changeView }) HistoryTab(view)?.Close();
        (branchesView, historyGraph, compareView, changeView, changeShown) = (null, null, null, null, null);
    }

    // a Redux step and the revision that holds it, both ways (the revision knows the record it was made at)
    private void LinkRedux(ReduxView view)
    {
        view.RevisionOf = sequence => historyModel?.RevisionOf(sequence);
        view.RevisionRequested += id => ShowHistoryGraph(id);
    }

    // a picture of a history view (AMPLE_STUDIO_SHOT_HISTORY=branches, graph, compare, look, source, change or hint, with ":" and a branch, a tag or a revision): the view with its data
    private async Task HistoryForPictureAsync(string what)
    {
        string[] parts = what.Split(':', 2);
        await RefreshHistoryAsync();
        await RefreshChangesAsync();
        string? wanted = parts.Length > 1 ? parts[1] : null;
        string? node = wanted is null ? historyModel?.HereId : historyModel?.HeadOf(wanted) ?? historyModel?.History.Tags.FirstOrDefault(t => t.Name == wanted)?.NodeId ?? wanted;
        switch (parts[0])
        {
            case "branches": ShowBranches(wanted ?? historyModel?.History.Current); break;
            case "graph": ShowHistoryGraph(node); break;
            case "compare": ShowCompare(wanted is null ? null : historyModel?.QualifyRef(wanted), null); break;
            case "source": ShowSourceControlPanel(); break;
            case "change" when wanted is not null: await ShowChangeAsync(new ChangeRow(wanted, WorkingChangeKind.Modified, false)); break;
            case "hint":
                hintForPicture = true;
                ShowSourceControlHint();
                break;
            case "look" when node is not null: await EnterLookOnlyAsync(node); break;
            default: break;
        }

        for (int wait = 0; wait < 100 && ActiveSong is { ViewsAreCurrent: false }; wait++) await Task.Delay(100);
        await Task.Delay(1000);   // the board fits its blocks, and a comparison is read, after their first layout
    }

    private void BranchesClick(object sender, RoutedEventArgs e) => ShowBranches();

    private void HistoryGraphClick(object sender, RoutedEventArgs e) => ShowHistoryGraph();

    private void CompareClick(object sender, RoutedEventArgs e) => ShowCompare();

    private void CheckpointClick(object sender, RoutedEventArgs e) => RunHistory(HistoryActs.CheckpointAsync);

    private void PromoteClick(object sender, RoutedEventArgs e) => RunHistory(HistoryActs.PromoteAsync);

    private void CleanHistoryClick(object sender, RoutedEventArgs e) => RunHistory(HistoryActs.CleanupAsync);

    private void NewBranchClick(object sender, RoutedEventArgs e) => FromHere(id => HistoryActs.ForkFromAsync(id, andGo: true));

    private void TagHereClick(object sender, RoutedEventArgs e) => FromHere(HistoryActs.TagAsync);

    private void LookOnlyClick(object sender, RoutedEventArgs e) => RunHistory(ChooseLookOnlyAsync);

    private void ExitPreviewClick(object sender, RoutedEventArgs e) => LeaveLookOnly();

    // a new branch or a tag from the menu starts at the newest revision of the branch that is open
    private void FromHere(Func<string, Task> act) => RunHistory(async () =>
    {
        if (NoHistoryHere()) return;
        await RefreshHistoryAsync();
        if (historyModel?.HereId is { } here) await act(here);
        else Say(historyWhy ?? "There is no history yet: make a checkpoint first.");
    });
}
