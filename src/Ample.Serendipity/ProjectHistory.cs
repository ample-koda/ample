using Ample.Audio.IO;
using Ample.Core.Abstractions;
using Ample.Storage.Backup;
using Ample.Storage.BlackBox;
using Ample.Storage.History;
using Ample.Storage.Projects;
using Ample.Storage.Takes;

namespace Ample.Serendipity;

/// <summary>The history of a project as it was at one moment: the branches, the tags and every revision.</summary>
/// <param name="Current">The branch the working files belong to.</param>
/// <param name="Dirty">Whether the files on the disk differ from the newest revision of that branch.</param>
/// <param name="Lines">The branches, dropped ones included.</param>
/// <param name="Tags">The tags.</param>
/// <param name="Nodes">Every revision, oldest first.</param>
public sealed record HistorySnapshot(string Current, bool Dirty, IReadOnlyList<LineInfo> Lines, IReadOnlyList<HistoryTag> Tags, IReadOnlyList<NodeInfo> Nodes);

/// <summary>A tag: a locked name on a revision.</summary>
/// <param name="Name">The name.</param>
/// <param name="NodeId">The revision.</param>
/// <param name="Reason">Why it was made.</param>
public sealed record HistoryTag(string Name, string NodeId, string Reason);

/// <summary>What making a branch the main branch would change.</summary>
/// <param name="Branch">The branch.</param>
/// <param name="Head">The revision of the branch that is shown; the promote only runs when the branch is still there.</param>
/// <param name="Current">The branch that is open.</param>
/// <param name="Dirty">Whether the files on the disk differ from the newest revision of the open branch.</param>
/// <param name="Changes">The files that differ, seen from studio.</param>
public sealed record PromotePreview(string Branch, string Head, string Current, bool Dirty, IReadOnlyList<FileChange> Changes)
{
    /// <summary>Gets the names of the checkpoints on studio whose work the branch does not have, newest first: it leaves the song.</summary>
    public IReadOnlyList<string> OnlyOnStudio { get; init; } = [];

    /// <summary>Gets the files with changes that are not saved: those do not go along.</summary>
    public IReadOnlyList<string> Unsaved { get; init; } = [];
}

/// <summary>Which dangerous act of the history is asked for.</summary>
/// <param name="Kind">The act.</param>
/// <param name="Subject">The branch or the tag it is about (empty for a clean-up).</param>
/// <param name="To">Where a tag moves to: a branch, a tag or a revision; null in every other case.</param>
public sealed record DangerRequest(DangerKind Kind, string Subject, string? To = null)
{
    /// <summary>Drops (archives) a branch.</summary>
    /// <param name="line">The branch.</param>
    /// <returns>The request.</returns>
    public static DangerRequest DropLine(string line) => new(DangerKind.DropLine, line);

    /// <summary>Moves a tag.</summary>
    /// <param name="tag">The tag.</param>
    /// <param name="to">Where it goes: a branch, a tag or a revision.</param>
    /// <returns>The request.</returns>
    public static DangerRequest MoveTag(string tag, string to) => new(DangerKind.Retag, tag, to);

    /// <summary>Removes a tag.</summary>
    /// <param name="tag">The tag.</param>
    /// <returns>The request.</returns>
    public static DangerRequest RemoveTag(string tag) => new(DangerKind.Retag, tag);

    /// <summary>Removes the content of the revisions nothing can reach any more.</summary>
    /// <returns>The request.</returns>
    public static DangerRequest Cleanup() => new(DangerKind.Cleanup, string.Empty);
}

/// <summary>The dangerous acts of the history.</summary>
public enum DangerKind
{
    /// <summary>A branch is dropped (archived).</summary>
    DropLine,

    /// <summary>A tag is moved or removed.</summary>
    Retag,

    /// <summary>The content of unreachable revisions is removed.</summary>
    Cleanup,
}

/// <summary>The dry run of a dangerous act, as it is shown before the person accepts it.</summary>
/// <param name="Title">What the act is.</param>
/// <param name="Impact">What it would change, one line each.</param>
/// <param name="BackupSuggestion">The advice about a backup.</param>
/// <param name="Acceptance">The text that accepts exactly this act.</param>
public sealed record DangerPlan(string Title, IReadOnlyList<string> Impact, string BackupSuggestion, string Acceptance)
{
    /// <summary>Refuses an act whose dry run is not the one that was shown any more.</summary>
    /// <param name="now">The dry run of this moment.</param>
    /// <exception cref="AmpleException">AMP5245 when they differ.</exception>
    public void EnsureSame(DangerPlan now)
    {
        ArgumentNullException.ThrowIfNull(now);
        bool same = Title == now.Title && Acceptance == now.Acceptance && BackupSuggestion == now.BackupSuggestion && Impact.SequenceEqual(now.Impact, StringComparer.Ordinal);
        if (!same) throw new AmpleException("AMP5245", "What this would change is different now from what was shown. Nothing was changed: look at it again first.");
    }
}

/// <summary>
/// The history of an open project in this process, without a window: the reads, the acts and the dangerous acts of the web's History and Branches, through the
/// same <see cref="HistoryService"/>, the black box journal and the writer lock of the project. Every call takes the project slot it is given for as long as it
/// needs the project; a mirror of a server's project never gets here (<c>StudioSession</c> refuses it).
/// </summary>
/// <param name="fs">The file system.</param>
/// <param name="clock">The clock.</param>
/// <param name="root">The project folder.</param>
/// <param name="lockProject">Takes the project slot of the session.</param>
/// <param name="backupFolder">Gives the backup folder the person chose for this project, or null.</param>
public sealed class ProjectHistory(IFileSystem fs, IClock clock, string root, Func<CancellationToken, Task<IDisposable>> lockProject, Func<string?> backupFolder)
    : ISourceControl, IHistoryStore
{
    private CommandContext Context => new(fs, root, clock);

    /// <summary>Raised after an act changed the history, on the thread the act ended on.</summary>
    public event Action? Changed;

    /// <summary>Reads the branches, the tags and the revisions at one moment.</summary>
    /// <param name="cancellationToken">Stops the read.</param>
    /// <returns>The history.</returns>
    public Task<HistorySnapshot> ReadHistoryAsync(CancellationToken cancellationToken = default) =>
        ReadWithAsync(history => SnapshotOfAsync(history, cancellationToken), () => NoHistory, cancellationToken);

    // a project whose history is gone (or never came along) while source control is on: the first checkpoint makes one
    private static HistorySnapshot NoHistory => new("garage", true, [], [], []);

    private static async Task<HistorySnapshot> SnapshotOfAsync(HistoryService history, CancellationToken cancellationToken)
    {
        bool dirty = await history.IsDirtyAsync(cancellationToken).ConfigureAwait(false);
        HistoryTag[] tags = [.. history.Tags().Select(t => new HistoryTag(t.Name, t.NodeId, t.Reason))];
        return new HistorySnapshot(history.CurrentLine, dirty, history.Lines(), tags, history.AllNodes());
    }

    /// <summary>Reads the files of a branch, tag or revision; nothing changes.</summary>
    /// <param name="reference">The branch, tag or revision.</param>
    /// <param name="cancellationToken">Stops the read.</param>
    /// <returns>The texts by project path.</returns>
    public Task<IReadOnlyDictionary<string, string>> PeekAsync(string reference, CancellationToken cancellationToken = default) =>
        ReadWithAsync(async history => await history.PeekAsync(reference, cancellationToken).ConfigureAwait(false), null, cancellationToken);

    /// <summary>Reads the history when there is one, and never makes one.</summary>
    /// <param name="cancellationToken">Stops the read.</param>
    /// <returns>The history, or null when the project has none yet.</returns>
    public async Task<HistorySnapshot?> ReadExistingAsync(CancellationToken cancellationToken = default)
    {
        (bool done, HistorySnapshot? found, _) = await TryReadAsync(history => SnapshotOfAsync(history, cancellationToken), cancellationToken).ConfigureAwait(false);
        return done ? found : null;
    }

    /// <summary>Makes the first revision when the project has no history yet; a history that is there stays as it is.</summary>
    /// <param name="firstCheckpoint">The name of the first revision.</param>
    /// <param name="cancellationToken">Stops it.</param>
    /// <returns>When it is there.</returns>
    public async Task SetUpAsync(string firstCheckpoint, CancellationToken cancellationToken = default)
    {
        await WithWriterAsync(
            async (_, journal) => await HistoryService.OpenAsync(
                fs, clock, root, Takebank.Open(fs, clock, root), new CommandBus(journal, Context, "ui"), firstCheckpoint, cancellationToken).ConfigureAwait(false),
            cancellationToken).ConfigureAwait(false);
        Changed?.Invoke();
    }

    /// <summary>Lists the files on the disk that differ from the newest revision of the current branch.</summary>
    /// <param name="cancellationToken">Stops the read.</param>
    /// <returns>The files, in the order of their paths.</returns>
    public Task<IReadOnlyList<WorkingChange>> WorkingChangesAsync(CancellationToken cancellationToken = default) => ReadWithAsync<IReadOnlyList<WorkingChange>>(
        async history => [.. (await history.WorkingChangesAsync(cancellationToken).ConfigureAwait(false)).Select(c => new WorkingChange(c.Path, KindOf(c.Change)))],
        () => [.. HistoryService.SourcesOf(fs, root).Select(path => new WorkingChange(path, WorkingChangeKind.Added))],
        cancellationToken);

    /// <summary>Reads a file as it is in the newest revision of the current branch.</summary>
    /// <param name="path">The project path.</param>
    /// <param name="cancellationToken">Stops the read.</param>
    /// <returns>The text, or null when that revision does not hold the file.</returns>
    public Task<string?> SavedTextAsync(string path, CancellationToken cancellationToken = default) => ReadWithAsync<string?>(
        async history => await history.ReadFileAsync(history.LineOf(history.CurrentLine).Head, path, cancellationToken).ConfigureAwait(false),
        () => null,
        cancellationToken);

    private static WorkingChangeKind KindOf(string change) => change switch
    {
        "added" => WorkingChangeKind.Added,
        "removed" => WorkingChangeKind.Deleted,
        _ => WorkingChangeKind.Modified,
    };

    /// <summary>Lists the files that differ between two states.</summary>
    /// <param name="before">The state before.</param>
    /// <param name="after">The state after.</param>
    /// <param name="cancellationToken">Stops the read.</param>
    /// <returns>The files.</returns>
    public Task<IReadOnlyList<FileChange>> DiffAsync(string before, string after, CancellationToken cancellationToken = default) =>
        ReadWithAsync(history => Task.FromResult(history.Diff(before, after)), null, cancellationToken);

    /// <summary>Lists the samples of a state that are gone or are another file now.</summary>
    /// <param name="reference">The branch, tag or revision.</param>
    /// <param name="cancellationToken">Stops the read.</param>
    /// <returns>The samples; empty when that state does not know them.</returns>
    public Task<IReadOnlyList<FileChange>> SampleChangesAsync(string reference, CancellationToken cancellationToken = default) =>
        ReadWithAsync(history => Task.FromResult(history.SampleChanges(reference, cancellationToken) ?? []), null, cancellationToken);

    /// <summary>Makes a revision of the files on the disk on the current branch.</summary>
    /// <param name="message">Its name.</param>
    /// <param name="cancellationToken">Stops it.</param>
    /// <returns>True when one was made; false when nothing changed since the last one.</returns>
    public async Task<bool> CheckpointAsync(string message, CancellationToken cancellationToken = default)
    {
        bool made = await WithWriterAsync(
            async (_, journal) =>
            {
                bool first = HistoryService.HasNone(fs, root);   // then the first revision is this checkpoint, with its name
                HistoryService history = await HistoryService.OpenAsync(
                    fs, clock, root, Takebank.Open(fs, clock, root), new CommandBus(journal, Context, "ui"), message, cancellationToken).ConfigureAwait(false);
                return first || await history.CheckpointAsync(message, cancellationToken).ConfigureAwait(false) is not null;
            },
            cancellationToken).ConfigureAwait(false);
        Changed?.Invoke();
        return made;
    }

    /// <summary>Makes a branch at a revision; the working files stay as they are.</summary>
    /// <param name="name">The name of the branch.</param>
    /// <param name="from">The branch, tag or revision it starts at, or null for the current branch.</param>
    /// <param name="cancellationToken">Stops it.</param>
    /// <returns>The new branch.</returns>
    public Task<LineInfo> ForkAsync(string name, string? from, CancellationToken cancellationToken = default)
    {
        string wanted = HistoryNames.Need(name, "branch");
        return ActAsync(async history => await history.ForkAsync(wanted, from, cancellationToken).ConfigureAwait(false), cancellationToken);
    }

    /// <summary>Goes to a branch: what is on the disk and not in the history yet is checkpointed first, then the files of the branch are written.</summary>
    /// <param name="line">The branch.</param>
    /// <param name="cancellationToken">Stops it.</param>
    /// <returns>True when what was there got an automatic checkpoint.</returns>
    public Task<bool> GoAsync(string line, CancellationToken cancellationToken = default) =>
        ActAsync(async history => await history.GoAsync(line, cancellationToken).ConfigureAwait(false) is not null, cancellationToken);

    /// <summary>Puts a locked tag on a revision.</summary>
    /// <param name="name">The name of the tag.</param>
    /// <param name="reference">The branch, tag or revision.</param>
    /// <param name="reason">Why (may be empty).</param>
    /// <param name="cancellationToken">Stops it.</param>
    /// <returns>When it is made.</returns>
    public Task TagAsync(string name, string reference, string reason, CancellationToken cancellationToken = default)
    {
        string wanted = HistoryNames.Need(name, "tag");
        return ActAsync(
            async history =>
            {
                await history.TagAsync(wanted, reference, reason ?? string.Empty, cancellationToken).ConfigureAwait(false);
                return true;
            },
            cancellationToken);
    }

    /// <summary>Makes a revision of some of the changed files; the others stay changed.</summary>
    /// <param name="message">Its name.</param>
    /// <param name="paths">The project paths that go into it.</param>
    /// <param name="cancellationToken">Stops it.</param>
    /// <returns>True when one was made; false when none of them changed.</returns>
    public Task<bool> CheckpointAsync(string message, IReadOnlyList<string> paths, CancellationToken cancellationToken = default)
    {
        // opening a project without a history makes a first revision of everything: some files alone cannot be the first one
        if (HistoryService.HasNone(fs, root)) throw new AmpleException("AMP5243", "The first checkpoint of a project holds all files. Choose all of them.");
        return ActAsync(async history => await history.CheckpointAsync(message, paths, cancellationToken).ConfigureAwait(false) is not null, cancellationToken);
    }

    /// <summary>Puts all files back as in a branch, tag or revision, as a new revision of the current branch.</summary>
    /// <param name="reference">The branch, tag or revision.</param>
    /// <param name="cancellationToken">Stops it.</param>
    /// <returns>True when one was made; false when the files are the same already.</returns>
    public Task<bool> RestoreRevisionAsync(string reference, CancellationToken cancellationToken = default) => ActAsync(
        async history => await history.RestoreRevisionAsync(reference, cancellationToken).ConfigureAwait(false) is not null, cancellationToken);

    /// <summary>Gives a branch another name.</summary>
    /// <param name="line">The branch.</param>
    /// <param name="name">The new name.</param>
    /// <param name="cancellationToken">Stops it.</param>
    /// <returns>When it is done.</returns>
    public Task RenameLineAsync(string line, string name, CancellationToken cancellationToken = default)
    {
        string wanted = HistoryNames.Need(name, "branch");
        return ActAsync(async history => await history.RenameLineAsync(line, wanted, cancellationToken).ConfigureAwait(false), cancellationToken);
    }

    /// <summary>Shows what making a branch the main branch would change, and the revision of the branch it is about.</summary>
    /// <param name="line">The branch.</param>
    /// <param name="cancellationToken">Stops the read.</param>
    /// <returns>The preview.</returns>
    public Task<PromotePreview> PreviewPromoteAsync(string line, CancellationToken cancellationToken = default) => ReadWithAsync(
        async history =>
        {
            bool dirty = await history.IsDirtyAsync(cancellationToken).ConfigureAwait(false);
            return new PromotePreview(line, history.LineOf(line).Head, history.CurrentLine, dirty, history.PreviewPromote(line))
            {
                OnlyOnStudio = [.. history.OnlyOnPromoted(line).Select(n => n.Message)],
            };
        },
        null,
        cancellationToken);

    /// <summary>Makes a branch the main branch: the revision that was previewed, or nothing (AMP5244) when the branch has a newer one.</summary>
    /// <param name="line">The branch.</param>
    /// <param name="expectedHead">The revision the preview showed.</param>
    /// <param name="cancellationToken">Stops it.</param>
    /// <returns>The new revision of studio.</returns>
    public Task<NodeInfo> PromoteAsync(string line, string expectedHead, CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrEmpty(expectedHead);   // a promote without the revision that was shown would skip the check
        return ActAsync(async history => await history.PromoteAsync(line, expectedHead: expectedHead, cancellationToken: cancellationToken).ConfigureAwait(false), cancellationToken);
    }

    /// <inheritdoc/>
    public Task<MergeSides> ReadMergeAsync(string line, CancellationToken cancellationToken = default) => ReadWithAsync(
        async history => await history.ReadMergeAsync(line, cancellationToken).ConfigureAwait(false), null, cancellationToken);

    /// <inheritdoc/>
    public Task<NodeInfo> MergeAsync(MergeSides sides, IReadOnlyDictionary<string, string> files, CancellationToken cancellationToken = default) =>
        ActAsync(async history => await history.MergeAsync(sides, files, cancellationToken).ConfigureAwait(false), cancellationToken);

    /// <summary>Puts a branch away; <see cref="RestoreLineAsync"/> undoes it.</summary>
    /// <param name="line">The branch.</param>
    /// <param name="reason">Why.</param>
    /// <param name="cancellationToken">Stops it.</param>
    /// <returns>When it is dropped.</returns>
    public Task DropLineAsync(string line, string reason, CancellationToken cancellationToken = default) => ActAsync(
        async history =>
        {
            await history.DropLineAsync(line, reason, cancellationToken).ConfigureAwait(false);
            return true;
        },
        cancellationToken);

    /// <summary>Brings a dropped branch back, with its content from the history archive when a clean-up moved it there.</summary>
    /// <param name="line">The branch.</param>
    /// <param name="reason">Why.</param>
    /// <param name="cancellationToken">Stops it.</param>
    /// <returns>When it is back.</returns>
    public Task RestoreLineAsync(string line, string reason, CancellationToken cancellationToken = default) => ActAsync(
        async history =>
        {
            await history.RestoreLineAsync(line, reason, cancellationToken).ConfigureAwait(false);
            return true;
        },
        cancellationToken);

    /// <summary>The dry run of a dangerous act: what it would change and the text that accepts it. Nothing is changed.</summary>
    /// <param name="request">The act.</param>
    /// <param name="cancellationToken">Stops the read.</param>
    /// <returns>The plan.</returns>
    public Task<DangerPlan> PlanDangerAsync(DangerRequest request, CancellationToken cancellationToken = default) =>
        ReadWithAsync(history => DryRunAsync(ActOf(request, history), Context, cancellationToken), null, cancellationToken);

    /// <summary>
    /// Runs a dangerous act that was shown: the plan is worked out again first and must be the same (AMP5245), the typed text and the reason must be there
    /// (AMP5232, checked by the act itself), then the automatic backup is made when there is one, and then the act runs through the journal.
    /// </summary>
    /// <param name="request">The act.</param>
    /// <param name="shown">The plan the person saw.</param>
    /// <param name="typed">What the person typed to accept it.</param>
    /// <param name="reason">Why, in the person's words.</param>
    /// <param name="cancellationToken">Stops it.</param>
    /// <returns>When it is done.</returns>
    public async Task RunDangerAsync(DangerRequest request, DangerPlan shown, string typed, string reason, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(shown);
        await WithWriterAsync(
            async (open, journal) =>
            {
                HistoryService history = await OpenAsync(journal, cancellationToken).ConfigureAwait(false);
                await ExecuteAsync(ActOf(request, history), true, open, journal, shown, typed, reason, backupFolder(), cancellationToken).ConfigureAwait(false);
                return true;
            },
            cancellationToken).ConfigureAwait(false);
        Changed?.Invoke();
    }

    /// <summary>Runs a dangerous act of the backups under the same rules as <see cref="RunDangerAsync"/>.</summary>
    /// <param name="act">The act.</param>
    /// <param name="exact">
    /// False for a restore into the project: its counts include the black box, which grows with every step, so there the title and the acceptance (the backup it
    /// is about) must be the same and not the counts.
    /// </param>
    /// <param name="shown">The plan the person saw.</param>
    /// <param name="typed">What the person typed to accept it.</param>
    /// <param name="reason">Why, in the person's words.</param>
    /// <param name="backups">The backup folder the person chose, or null.</param>
    /// <param name="cancellationToken">Stops it.</param>
    /// <returns>When it is done.</returns>
    internal async Task RunActAsync(
        DangerousAct act, bool exact, DangerPlan shown, string typed, string reason, string? backups, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(shown);
        await WithWriterAsync(
            async (open, journal) =>
            {
                await ExecuteAsync(act, exact, open, journal, shown, typed, reason, backups, cancellationToken).ConfigureAwait(false);
                return true;
            },
            cancellationToken).ConfigureAwait(false);
        Changed?.Invoke();
    }

    /// <summary>Works out a dangerous act without doing it.</summary>
    /// <param name="act">The act.</param>
    /// <param name="context">What it works on.</param>
    /// <param name="cancellationToken">Stops the reading.</param>
    /// <returns>The plan.</returns>
    internal static async Task<DangerPlan> DryRunAsync(DangerousAct act, CommandContext context, CancellationToken cancellationToken)
    {
        DryRunResult dry = await act.DryRunAsync(context, cancellationToken).ConfigureAwait(false);
        return new DangerPlan(act.Title, dry.Impact, dry.BackupSuggestion, act.Acceptance);
    }

    // the order matters: a plan that changed or an acceptance that is not right must not even make the automatic backup
    private async Task ExecuteAsync(
        DangerousAct act, bool exact, OpenProject open, Journal journal, DangerPlan shown, string typed, string reason, string? backups, CancellationToken cancellationToken)
    {
        DangerPlan now = await DryRunAsync(act, Context, cancellationToken).ConfigureAwait(false);
        shown.EnsureSame(exact ? now : now with { Impact = shown.Impact });
        if (DangerAnswer.Problem(shown.Acceptance, typed, reason) is { } problem) throw new AmpleException("AMP5232", problem);
        if (BackupRules.AutoTarget(BackupPolicy.Read(root, clock), backups) is { } auto)
        {
            if (BackupRules.TargetError(root, auto) is { } refused) throw new AmpleException("AMP5285", refused);
            ProjectPath.Resolve(fs, root, ".ample/backups/last.json");   // the note is written inside the project: no link may lead it out
            BackupReport made = new BackupStore(auto, clock).Create(root, open.Manifest.Id, open.Manifest.Name, true, cancellationToken);
            BackupPolicy.Remember(root, auto, made.Id, clock.UtcNow);
        }

        await RunActOf(act, journal, typed, reason, cancellationToken).ConfigureAwait(false);
    }

    // the acts keep the reason in their tombstone through their own RunAsync, so that is what runs here (ExecuteAsync alone would leave it out)
    private static DangerousAct ActOf(DangerRequest request, HistoryService history)
    {
        ArgumentNullException.ThrowIfNull(request);
        return request.Kind switch
        {
            DangerKind.DropLine => new DropLineAct(history, request.Subject),
            DangerKind.Retag => new RetagAct(history, request.Subject, request.To),
            DangerKind.Cleanup => new CleanupAct(history),
            _ => throw new ArgumentOutOfRangeException(nameof(request)),
        };
    }

    private ValueTask RunActOf(DangerousAct act, Journal journal, string typed, string reason, CancellationToken cancellationToken) => act switch
    {
        DropLineAct drop => drop.RunAsync(journal, Context, "studio", typed, reason, cancellationToken),
        RetagAct retag => retag.RunAsync(journal, Context, "studio", typed, reason, cancellationToken),
        CleanupAct cleanup => cleanup.RunAsync(journal, Context, "studio", typed, reason, cancellationToken),
        var other => other.ExecuteAsync(journal, Context, "studio", typed, reason, cancellationToken),
    };

    private async Task<T> ActAsync<T>(Func<HistoryService, Task<T>> act, CancellationToken cancellationToken)
    {
        T made = await WithWriterAsync(
            async (_, journal) => await act(await OpenAsync(journal, cancellationToken).ConfigureAwait(false)).ConfigureAwait(false), cancellationToken).ConfigureAwait(false);
        Changed?.Invoke();
        return made;
    }

    // a read needs the project slot (no act of this process is halfway) but not the writer lock: a running `ample serve` of the same project may hold that.
    // a read never writes, also when there is nothing to read: the project can have come from someone else, and opening it must leave it as it is
    private async Task<T> ReadWithAsync<T>(Func<HistoryService, Task<T>> read, Func<T>? without, CancellationToken cancellationToken)
    {
        (bool done, T? found, bool none) = await TryReadAsync(read, cancellationToken).ConfigureAwait(false);
        if (done) return found!;
        if (!none) throw new AmpleException("AMP5243", "This history is from an older AMPLE, or a program stopped while it wrote it. Make a checkpoint: that repairs it.");
        return without is null
            ? throw new AmpleException("AMP5243", "This project has no history yet. Make a checkpoint first.")
            : await Task.Run(without, cancellationToken).ConfigureAwait(false);
    }

    // Done is false when the project has no history that can be read: nothing was made
    private async Task<(bool Done, T? Found, bool None)> TryReadAsync<T>(Func<HistoryService, Task<T>> read, CancellationToken cancellationToken)
    {
        using IDisposable slot = await lockProject(cancellationToken).ConfigureAwait(false);
        return await Task.Run<(bool, T?, bool)>(
            async () => HistoryService.OpenForReading(fs, clock, root) is { } history
                ? (true, await read(history).ConfigureAwait(false), false)
                : (false, default, HistoryService.HasNone(fs, root)),
            cancellationToken).ConfigureAwait(false);
    }

    private async Task<T> WithWriterAsync<T>(Func<OpenProject, Journal, Task<T>> work, CancellationToken cancellationToken)
    {
        using IDisposable slot = await lockProject(cancellationToken).ConfigureAwait(false);
        return await Task.Run(
            async () =>
            {
                using OpenProject open = await ProjectStore.OpenAsync(fs, clock, root, readOnly: false, cancellationToken).ConfigureAwait(false);
                using Journal journal = await Journal.OpenAsync(fs, clock, root, open.Manifest.Id.ToString("D"), cancellationToken: cancellationToken).ConfigureAwait(false);
                return await work(open, journal).ConfigureAwait(false);
            },
            cancellationToken).ConfigureAwait(false);
    }

    private async Task<HistoryService> OpenAsync(Journal journal, CancellationToken cancellationToken) => await HistoryService.OpenAsync(
        fs, clock, root, Takebank.Open(fs, clock, root), new CommandBus(journal, Context, "ui"), cancellationToken).ConfigureAwait(false);
}
