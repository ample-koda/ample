using System.IO;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Threading;
using Ample.Audio.IO;
using Ample.Core.Abstractions;

namespace Ample.Serendipity;

/// <summary>
/// Source control as the window shows it: the Source Control panel, the item of the status bar, the marks in the Project panel, the menu and the quiet hint. They all
/// follow one state (<see cref="StudioSession.SourceControl"/>) and one list of changes, which is read off the UI thread after a save, an act, a change on the disk and when
/// the window comes to the front; the newest read wins.
/// </summary>
public partial class MainWindow
{
    private readonly VersionGate changeReads = new();
    private DispatcherTimer? changesSoon;
    private StudioSession? sourceOf;                       // the project the views below follow
    private Action? sourceMoved;
    private ProjectFilesWatcher? filesWatcher;
    private IReadOnlyList<WorkingChange>? diskChanges;     // null: not read yet
    private string? changesProblem;
    private readonly HashSet<string> justSaved = new(StringComparer.OrdinalIgnoreCase);   // saved after the last read: listed until the next one
    private bool loadingFiles;   // the open texts are being made the files that are there now (a branch, a restore, a merge)
    private SourceControlFacts? sourceFacts;
    private bool readingChanges;
    private bool readChangesAgain;
    private int filesMoved;
    private bool hintForPicture;
    private ChangeView? changeView;
    private ChangeRow? changeShown;

    private SourceControlState? SourceState => session?.SourceControl;

    private bool SourceOn => SourceState is { IsOn: true };

    private void WireSourceControl()
    {
        SourceControlView.Host = new SourceControlHost
        {
            TurnOn = () => RunHistory(TurnOnSourceControlAsync),
            TurnOff = () => RunHistory(TurnOffSourceControlAsync),
            Checkpoint = CheckpointFromPanelAsync,
            Switch = branch => RunHistory(() => HistoryActs.GoToLineAsync(branch)),
            NewBranch = () => NewBranchClick(this, new RoutedEventArgs()),
            Compare = row => RunHistory(() => ShowChangeAsync(row)),
            Open = row => RunHistory(() => OpenChangedAsync(row)),
            Discard = row => RunHistory(() => DiscardChangesAsync(row)),
            DiscardAll = () => RunHistory(DiscardAllChangesAsync),
            UndoDiscardAll = () => RunHistory(UndoDiscardAllAsync),
            CopyPath = row => RunHistory(() =>
            {
                Clipboard.SetText(row.Path);
                return Task.CompletedTask;
            }),
            ShowRevision = id => ShowHistoryGraph(id),
            ShowBranches = () => ShowBranches(),
            ShowCompare = () => ShowCompare(),
            Refresh = () => RunHistory(async () =>
            {
                await RefreshHistoryAsync();
                await RefreshChangesAsync();
            }),
        };
        changesSoon = new DispatcherTimer(DispatcherPriority.Background) { Interval = TimeSpan.FromMilliseconds(300) };
        changesSoon.Tick += (_, _) =>
        {
            changesSoon.Stop();
            RunHistory(RefreshChangesAsync);
        };
        Activated += (_, _) => ReadChangesSoon();
        ApplySourceControl();
    }

    // the views follow the open project (called with the history, see FollowHistory)
    private void FollowSourceControl()
    {
        if (sourceOf is { } old && sourceMoved is not null) old.SourceControlChanged -= sourceMoved;
        sourceOf = session;
        sourceMoved = null;
        if (session is { } current)
        {
            sourceMoved = () => Dispatcher.BeginInvoke(() => { if (ReferenceEquals(session, current)) SourceControlMoved(); });   // it comes on any thread
            current.SourceControlChanged += sourceMoved;
        }

        ForgetChanges();
        ApplySourceControl();
        ReadChangesSoon();
    }

    // it was turned on or off, or its settings changed
    private void SourceControlMoved()
    {
        ForgetChanges();
        if (!SourceOn)
        {
            LeaveLookOnly();
            CloseHistoryTabs();
        }

        ApplySourceControl();
        ReadChangesSoon();
        RunHistory(RefreshHistoryAsync);
    }

    private void ForgetChanges()
    {
        changeReads.Next();   // a read that is still going belongs to what was before
        (diskChanges, changesProblem, sourceFacts) = (null, null, null);
        justSaved.Clear();
        KeepDiscarded([]);
        filesWatcher?.Dispose();
        filesWatcher = null;
        if (SourceOn && session is { } current) filesWatcher = new ProjectFilesWatcher(current.ProjectRoot, FilesMoved);
    }

    // on a thread of the watcher: a thousand files that change at once are one message to the window
    private void FilesMoved()
    {
        if (Interlocked.Exchange(ref filesMoved, 1) != 0) return;
        Dispatcher.BeginInvoke(() =>
        {
            Interlocked.Exchange(ref filesMoved, 0);
            ReadChangesSoon();
        });
    }

    // everything that follows the state itself: the menu, the panel, the outline, the hint
    private void ApplySourceControl()
    {
        SourceControlState? state = SourceState;
        ShowSourceControlMenu();
        if (state is not { IsOn: true })
        {
            SourceControlView.ShowOff(state);
            Explorer.SetMarks([]);
        }

        OutlineView.SourceControlOff = state is { IsOn: false } ? () => RunHistory(TurnOnSourceControlAsync) : null;
        ShowSourceControlHint();
        ShowChanges();
    }

    // the menu offers what the state and the system allow; a group without items has no line around it
    private void ShowSourceControlMenu()
    {
        SourceControlState? state = SourceState;
        foreach (MenuItem item in HistoryMenu.Items.OfType<MenuItem>())
        {
            string? id = item.Tag is string tag && tag.StartsWith("keys:", StringComparison.Ordinal) ? tag[5..] : null;
            bool shown = id is null ? state is { IsOn: false, Reason: not null } : id == SourceControlModel.PanelCommand ? SourceOn : SourceControlModel.Offers(id, state);
            item.Visibility = shown ? Visibility.Visible : Visibility.Collapsed;
        }

        TurnOnItem.IsEnabled = state is { CanTurnOn: true };
        SourceControlWhy.Header = state?.Reason?.Replace("_", "__", StringComparison.Ordinal);
        Separator? open = null;
        bool above = false;
        foreach (FrameworkElement part in HistoryMenu.Items.OfType<FrameworkElement>())
        {
            if (part is Separator line)
            {
                line.Visibility = Visibility.Collapsed;
                if (above) open = line;
            }
            else if (part.Visibility == Visibility.Visible)
            {
                if (open is not null) open.Visibility = Visibility.Visible;
                open = null;
                above = true;
            }
        }
    }

    // true when a command of source control does not run now: it says why, and shows where it is turned on
    private bool RefusedBySourceControl(string id)
    {
        if (SourceControlModel.Offers(id, SourceState)) return false;
        if (session is null) Status.Text = "Open a project first.";
        else if (SourceOn && id == SourceControlModel.OnCommand) Status.Text = "Source control is on already for this project.";
        else if (SourceOn) Status.Text = $"Not done ({KeyMap.Find(id)?.Title ?? id}): the source control of this project does not have it.";
        else
        {
            Status.Text = $"Not done ({KeyMap.Find(id)?.Title ?? id}): {SourceState?.Reason ?? "source control is off for this project."}";
            ShowSourceControlPanel();
        }

        return true;
    }

    /// <summary>Shows the Source Control panel.</summary>
    internal void ShowSourceControlPanel()
    {
        AddLaterPanels();
        ShowPanel("source-control");
        ReadChangesSoon();
        Dispatcher.BeginInvoke(SourceControlView.FocusMessage, DispatcherPriority.Input);
    }

    // a save makes a document clean before the files on the disk are read again: its row stays until then (an undo to the saved text is no save)
    private void KeepJustSaved(IStudioDocument doc)
    {
        if (session is { } current && diskKnown.TryGetValue(doc, out string? before) && before != doc.Text) justSaved.Add(current.RelativePath(doc.Path));
    }

    private void ReadChangesSoon()
    {
        if (!SourceOn || changesSoon is null) return;
        changesSoon.Stop();   // a row of events is one read
        changesSoon.Start();
    }

    /// <summary>Reads what differs from the newest revision and shows it everywhere.</summary>
    /// <returns>When it is shown, or a newer read took over.</returns>
    internal async Task RefreshChangesAsync()
    {
        if (session is not { } current || !SourceOn) return;
        if (readingChanges)
        {
            readChangesAgain = true;   // one read at a time: the one that runs is followed by one more
            return;
        }

        readingChanges = true;
        try
        {
            do
            {
                readChangesAgain = false;
                long mine = changeReads.Next();
                string[] answered = [.. justSaved];   // this read sees them on the disk
                IReadOnlyList<WorkingChange> read = diskChanges ?? [];
                string? problem = null;
                try
                {
                    read = await Task.Run(() => current.WorkingChangesAsync(CancellationToken.None));
                }
                catch (Exception ex) when (ex is AmpleException or IOException or UnauthorizedAccessException or InvalidOperationException or InvalidDataException or TimeoutException)
                {
                    problem = "The changes could not be read: " + ex.Message;
                }

                if (changeReads.Owns(mine) && ReferenceEquals(session, current))
                {
                    (diskChanges, changesProblem) = (read, problem);
                    if (problem is null) justSaved.ExceptWith(answered);
                    ShowChanges();
                    await ShowUndoDiscardAsync();
                    if (changeView is not null && changeShown is { } row && HistoryTab(changeView) is not null) await ReadChangeAsync(row);
                    if (compareView is { ShowsNow: true } compare && HistoryTab(compare) is not null) await compare.RefreshAsync();
                }

                if (session is not { } now || !SourceOn) return;
                current = now;
            }
            while (readChangesAgain);
        }
        finally
        {
            readingChanges = false;
        }
    }

    // the facts from what is known now: the history, the files on the disk and the open documents
    private void ShowChanges()
    {
        SourceControlState? state = SourceState;
        if (state is { IsOn: true } && diskChanges is { } onDisk && session is { } current)
        {
            string branch = historyNow?.Current ?? string.Empty;
            string[] unsaved = [.. OpenDocuments().Where(d => d.Dirty).Select(d => current.RelativePath(d.Path))];
            IReadOnlyList<ChangeRow> rows = SourceControlModel.Rows(onDisk, unsaved, justSaved);
            SourceControlFacts next = new(
                branch,
                SourceControlModel.BranchNames(historyModel, branch),
                rows,
                SourceControlModel.Latest(historyModel, branch),
                state.Features,
                changesProblem);
            if (!next.SameAs(sourceFacts) || SourceControlView.OnStartPage)
            {
                sourceFacts = next;
                Explorer.SetMarks(rows);
            }
        }

        if (state is { IsOn: true }) SourceControlView.ShowOn(sourceFacts, LookOnly);
        ShowSourceControlMark(state?.Provider);
        SourceControlItem? item = SourceControlModel.Item(state, sourceFacts);
        SourceControlStatus.Visibility = item is null ? Visibility.Collapsed : Visibility.Visible;
        if (item is null) return;
        SourceControlStatusText.Text = item.Text;
        SourceControlStatus.ToolTip = item.Tip;
        AutomationProperties.SetName(SourceControlStatus, "Source control: " + item.Tip);
    }

    // The mark of AMPLE Flux stands only where AMPLE Flux itself is on: the menus and the status bar serve every system, and another one is not Flux.
    private void ShowSourceControlMark(ISourceControlProvider? provider)
    {
        bool own = provider?.Id == AmpleSourceControl.ProviderId;
        if (own == (SourceControlFluxMark.Visibility == Visibility.Visible)) return;
        SourceControlFluxMark.Visibility = own ? Visibility.Visible : Visibility.Collapsed;
        SourceControlNeutralMark.Visibility = own ? Visibility.Collapsed : Visibility.Visible;
        HistoryMenu.Icon = own ? FluxMark.SmallColour(15) : null;
        ViewFluxItem.Icon = own ? FluxMark.SmallColour(15) : null;
    }

    // one quiet line under the bar, never a window of its own: at every opening of the project until the person clicks it away, or has turned source control on once
    private void ShowSourceControlHint()
    {
        SourceControlState? state = SourceState;
        if (state is { IsOn: true }) KeepHintAway();   // who turns it off later knows where it is
        bool off = state is { IsOn: false, CanTurnOn: true, Reason: null };
        bool wanted = off && (PictureRun ? hintForPicture : session is { } current && !settings.SourceControlHint.IsAway(current.ProjectRoot));
        SourceControlHint.Visibility = wanted ? Visibility.Visible : Visibility.Collapsed;
    }

    private void KeepHintAway()
    {
        if (!PictureRun && session is { } current && settings.SourceControlHint.KeepAway(current.ProjectRoot)) _ = settings.Save(StudioSettings.DefaultPath);
    }

    private void HintCloseClick(object sender, RoutedEventArgs e)
    {
        KeepHintAway();
        ShowSourceControlHint();
    }

    private void TurnOnClick(object sender, RoutedEventArgs e) => RunHistory(TurnOnSourceControlAsync);

    private void TurnOffClick(object sender, RoutedEventArgs e) => RunHistory(TurnOffSourceControlAsync);

    private void SourceControlPanelClick(object sender, RoutedEventArgs e) => ShowSourceControlPanel();

    private void SourceControlStatusClick(object sender, RoutedEventArgs e)
    {
        if (!SourceOn) RunHistory(TurnOnSourceControlAsync);
        else HistoryMenus.Open(SourceControlStatus, SourceControlStatusMenu());
    }

    /// <summary>The menu of the status bar item: the branches, then the panel and the history.</summary>
    /// <returns>The menu.</returns>
    internal ContextMenu SourceControlStatusMenu()
    {
        ContextMenu menu = HistoryMenus.New("Source control");
        foreach (string branch in sourceFacts?.Branches ?? [])
        {
            MenuItem item = HistoryMenus.Add(menu, branch, () => RunHistory(() => HistoryActs.GoToLineAsync(branch)), !LookOnly && branch != sourceFacts?.Branch);
            item.IsChecked = branch == sourceFacts?.Branch;
        }

        menu.Items.Add(new Separator());
        HistoryMenus.Add(menu, "New branch…", () => NewBranchClick(this, new RoutedEventArgs()));
        HistoryMenus.Add(menu, "Source Control panel", ShowSourceControlPanel);
        HistoryMenus.Add(menu, "History", () => ShowHistoryGraph());
        return menu;
    }

    private async Task<bool> CheckpointFromPanelAsync(string message, IReadOnlyList<string>? paths, bool tag)
    {
        try
        {
            if (!await HistoryActs.CheckpointWithAsync(message, paths)) return false;
            if (tag) await HistoryActs.TagHereAsync();
            return true;
        }
        catch (Exception ex) when (ex is AmpleException or IOException or UnauthorizedAccessException or InvalidOperationException or InvalidDataException or TimeoutException)
        {
            Say("No checkpoint was made: " + ex.Message, ToastKind.Error);
            return false;
        }
    }

    private async Task OpenChangedAsync(ChangeRow row)
    {
        if (session is not { } current) return;
        if (row.Kind == WorkingChangeKind.Deleted) Say($"{row.Path} is not on the disk any more. Put the file back first.");
        else await OpenFileAsync(ProjectPathRules.Resolve(current.ProjectRoot, row.Path));
    }

    // a changed file next to the newest revision: one tab, which follows the file while it is open
    private async Task ShowChangeAsync(ChangeRow row)
    {
        if (session is null) return;
        changeView ??= new ChangeView();
        changeShown = row;
        PlaceHistoryTab(changeView, "change", "Changes", "A changed file next to the newest checkpoint");
        await ReadChangeAsync(row);
    }

    private async Task ReadChangeAsync(ChangeRow row)
    {
        if (session is not { } current || changeView is not { } view) return;
        (string? saved, string now) = await ReadBothAsync(current, row.Path);
        if (!ReferenceEquals(session, current) || !ReferenceEquals(changeView, view) || changeShown?.Path != row.Path) return;
        view.Show(row.Path, saved, now);
        if (HistoryTab(view) is { } tab) tab.Title = "Changes: " + row.Path[(row.Path.LastIndexOf('/') + 1)..];
    }

    // the text of the newest revision (null: it has no such file) and the text as it is now, an open document before the file on the disk
    private async Task<(string? Saved, string Now)> ReadBothAsync(StudioSession current, string path)
    {
        string full = ProjectPathRules.Resolve(current.ProjectRoot, path);
        string? open = OpenDocuments().FirstOrDefault(d => string.Equals(d.Path, full, StringComparison.OrdinalIgnoreCase))?.Text;
        return await Task.Run(async () =>
        {
            string? saved = await current.SavedTextAsync(path).ConfigureAwait(false);
            string now = open ?? (File.Exists(full) ? await File.ReadAllTextAsync(full).ConfigureAwait(false) : string.Empty);
            return (saved, now);
        });
    }

    /// <summary>Puts a file back as it is in the newest revision, after a question: one change of its document that Undo takes back.</summary>
    /// <param name="row">The file.</param>
    /// <returns>When it is done or given up.</returns>
    internal async Task DiscardChangesAsync(ChangeRow row)
    {
        if (RefusedInLook("Discard changes") || session is not { } current) return;
        string name = row.Path;
        if (!row.HasOlder)
        {
            Say($"{name} is new, so there is no older version to go back to. It stays as it is; delete it in the Project panel if you do not want it.");
            return;
        }

        (string? saved, string now) = await ReadBothAsync(current, name);
        if (!ReferenceEquals(session, current)) return;
        if (saved is null)
        {
            Say($"{name} is not in the newest checkpoint, so there is nothing to go back to.");
            return;
        }

        if (saved.Contains('\0', StringComparison.Ordinal) || saved.Contains('\uFFFD', StringComparison.Ordinal))
        {
            Say($"{name} is not a text, so it cannot be put back from here.");
            return;
        }

        bool removed = row.Kind == WorkingChangeKind.Deleted;
        string message = removed
            ? $"Put {name} back as it is in the newest checkpoint?"
            : $"Put {name} back as it is in the newest checkpoint?\nUndo in the open file brings your changes back.";
        int answer = ChoiceDialog.Ask(
            this, "Discard changes", message, [removed ? "Put it back" : "Discard the changes", "Cancel"], ("The newest checkpoint", saved), ("Now", removed ? string.Empty : now));
        if (answer != 0 || !ReferenceEquals(session, current)) return;
        string full = ProjectPathRules.Resolve(current.ProjectRoot, name);
        if (removed && !File.Exists(full))
        {
            Directory.CreateDirectory(Path.GetDirectoryName(full)!);
            AtomicFile.WriteNew(full, new System.Text.UTF8Encoding(false).GetBytes(saved), overwrite: false);   // a file that came meanwhile is never replaced
            Say($"Put {name} back.");
            ReadChangesSoon();
            return;
        }

        if (await OpenFileAsync(full) is not { } doc || !ReferenceEquals(session, current)) return;
        doc.RestoreText(saved, "Discarded the changes since the newest checkpoint.");
        if (doc.Text != saved)
        {
            Say($"{name} could not be put back.", ToastKind.Error);
            return;
        }

        if (await TrySaveCurrentAsync(doc)) Say($"{name} is as it was in the newest checkpoint again (Undo brings your changes back).");
        ReadChangesSoon();
    }
}

/// <summary>Tells when a file of the project changed on the disk, in the parts that are not private; on any thread.</summary>
internal sealed class ProjectFilesWatcher : IDisposable
{
    private readonly FileSystemWatcher? watcher;

    /// <summary>Initializes a new instance of the <see cref="ProjectFilesWatcher"/> class.</summary>
    /// <param name="root">The project folder.</param>
    /// <param name="changed">What follows a change.</param>
    public ProjectFilesWatcher(string root, Action changed)
    {
        void Seen(string path)
        {
            if (!SolutionExplorerPanel.IsHiddenPart(path, root)) changed();
        }

        try
        {
            watcher = new FileSystemWatcher(root)
            {
                IncludeSubdirectories = true,
                NotifyFilter = NotifyFilters.FileName | NotifyFilters.DirectoryName | NotifyFilters.LastWrite,
                InternalBufferSize = 64 * 1024,
            };
            watcher.Created += (_, e) => Seen(e.FullPath);
            watcher.Changed += (_, e) => Seen(e.FullPath);
            watcher.Deleted += (_, e) => Seen(e.FullPath);
            watcher.Renamed += (_, e) => changed();
            watcher.Error += (_, _) => changed();
            watcher.EnableRaisingEvents = true;
        }
        catch (Exception ex) when (ex is ArgumentException or IOException or UnauthorizedAccessException or PlatformNotSupportedException)
        {
            watcher?.Dispose();   // a drive that cannot be watched: a save, an act and the window coming to the front still read the changes
            watcher = null;
        }
    }

    /// <inheritdoc/>
    public void Dispose() => watcher?.Dispose();
}
