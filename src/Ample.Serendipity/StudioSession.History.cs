using Ample.Storage.History;

namespace Ample.Serendipity;

/// <summary>
/// The history of the open project (branches, revisions, tags) for the views and the acts of the window, as the server's /api/history and /api/acts, in this
/// process. The work is done by the chosen source control system (<see cref="ISourceControl"/>); here come the project slot, the build gate and the refusals
/// (StudioSession.SourceControl.cs).
/// </summary>
public sealed partial class StudioSession : IHistoryStore
{
    private ProjectHistory? history;

    /// <summary>Raised after an act of this session changed the history or the files of the project; on any thread.</summary>
    public event Action? HistoryChanged;

    // the project's own history and journal; only the backups ask for it without the check for a mirror (a mirror can be backed up here)
    private ProjectHistory LocalHistory
    {
        get
        {
            if (history is { } known) return known;
            ProjectHistory made = new(Fs, Clock, ProjectRoot, LockProjectAsync, () => BackupFolder);
            made.Changed += () => HistoryChanged?.Invoke();
            return Interlocked.CompareExchange(ref history, made, null) ?? made;
        }
    }

    /// <summary>Gets whether the history of this project can be read here: source control is on (which it never is for a mirror of a server's project).</summary>
    public bool HasHistory => SourceControl.IsOn;

    /// <summary>Reads the branches, the tags and the revisions.</summary>
    /// <param name="cancellationToken">Stops the read.</param>
    /// <returns>The history at one moment.</returns>
    public Task<HistorySnapshot> ReadHistoryAsync(CancellationToken cancellationToken = default) => Control.ReadHistoryAsync(cancellationToken);

    /// <summary>Reads the files of a branch, a tag or a revision; nothing changes.</summary>
    /// <param name="reference">The branch, tag or revision (<c>line:NAME</c> and <c>tag:NAME</c> say which when a name is both).</param>
    /// <param name="cancellationToken">Stops the read.</param>
    /// <returns>The texts by project path.</returns>
    public Task<IReadOnlyDictionary<string, string>> PeekAsync(string reference, CancellationToken cancellationToken = default) =>
        Control.PeekAsync(reference, cancellationToken);

    /// <summary>Lists the samples of a state that are gone or are another file now; empty when the system of this project does not know them.</summary>
    /// <param name="reference">The branch, tag or revision.</param>
    /// <param name="cancellationToken">Stops the read.</param>
    /// <returns>The samples.</returns>
    public Task<IReadOnlyList<FileChange>> SampleChangesAsync(string reference, CancellationToken cancellationToken = default) =>
        SourceControl.Has(SourceControlFeatures.Samples) && Control is ISourceControlSamples samples
            ? samples.SampleChangesAsync(reference, cancellationToken) : Task.FromResult<IReadOnlyList<FileChange>>([]);

    /// <summary>Lists the files that differ between two states.</summary>
    /// <param name="from">The state before.</param>
    /// <param name="to">The state after.</param>
    /// <param name="cancellationToken">Stops the read.</param>
    /// <returns>The files.</returns>
    public Task<IReadOnlyList<FileChange>> DiffAsync(string from, string to, CancellationToken cancellationToken = default) =>
        Control.DiffAsync(from, to, cancellationToken);

    /// <summary>
    /// Makes a checkpoint of the project's sources in its history (todo N2: Save all), the same <c>history.db</c> and the same <see cref="HistoryService"/> the server
    /// and the web use; nothing happens when nothing changed since the last checkpoint.
    /// </summary>
    /// <param name="message">The name of the checkpoint.</param>
    /// <param name="cancellationToken">Cancels the work.</param>
    /// <returns>True when a checkpoint was made.</returns>
    public Task<bool> CheckpointAsync(string message, CancellationToken cancellationToken = default) =>
        Control.CheckpointAsync(message, cancellationToken);

    /// <summary>Makes a branch at a revision; the working files stay as they are.</summary>
    /// <param name="name">The name.</param>
    /// <param name="from">Where it starts (a branch, tag or revision), or null for the current branch.</param>
    /// <param name="cancellationToken">Stops it.</param>
    /// <returns>The new branch.</returns>
    public Task<LineInfo> ForkAsync(string name, string? from, CancellationToken cancellationToken = default) => Control.ForkAsync(name, from, cancellationToken);

    /// <summary>Goes to a branch: its files are written over the working files (what was there is checkpointed first).</summary>
    /// <param name="line">The branch.</param>
    /// <param name="cancellationToken">Stops it.</param>
    /// <returns>True when what was there got an automatic checkpoint.</returns>
    public async Task<bool> GoAsync(string line, CancellationToken cancellationToken = default)
    {
        await FlushReduxAsync().ConfigureAwait(false);
        return await Control.GoAsync(line, cancellationToken).ConfigureAwait(false);   // the history records the switch itself
    }

    /// <summary>Puts a locked tag on a revision.</summary>
    /// <param name="name">The name.</param>
    /// <param name="reference">The branch, tag or revision.</param>
    /// <param name="reason">Why (may be empty).</param>
    /// <param name="cancellationToken">Stops it.</param>
    /// <returns>When it is made.</returns>
    public Task TagAsync(string name, string reference, string reason, CancellationToken cancellationToken = default) =>
        Part<ISourceControlTags>(SourceControlFeatures.Tags).TagAsync(name, reference, reason, cancellationToken);

    /// <summary>Shows what making a branch the main branch would change.</summary>
    /// <param name="line">The branch.</param>
    /// <param name="cancellationToken">Stops the read.</param>
    /// <returns>The preview with the revision it is about.</returns>
    public Task<PromotePreview> PreviewPromoteAsync(string line, CancellationToken cancellationToken = default) =>
        Part<ISourceControlPromote>(SourceControlFeatures.Promote).PreviewPromoteAsync(line, cancellationToken);

    /// <summary>Makes a branch the main branch: exactly the revision that was previewed (AMP5244 when the branch has a newer one).</summary>
    /// <param name="line">The branch.</param>
    /// <param name="expectedHead">The revision of the preview.</param>
    /// <param name="cancellationToken">Stops it.</param>
    /// <returns>The new revision of studio.</returns>
    public async Task<NodeInfo> PromoteAsync(string line, string expectedHead, CancellationToken cancellationToken = default)
    {
        await FlushReduxAsync().ConfigureAwait(false);
        return await Part<ISourceControlPromote>(SourceControlFeatures.Promote).PromoteAsync(line, expectedHead, cancellationToken).ConfigureAwait(false);
    }

    /// <inheritdoc/>
    public Task<MergeSides> ReadMergeAsync(string line, CancellationToken cancellationToken = default) =>
        Part<ISourceControlMerge>(SourceControlFeatures.Merge).ReadMergeAsync(line, cancellationToken);

    /// <inheritdoc/>
    public async Task<NodeInfo> MergeAsync(MergeSides sides, IReadOnlyDictionary<string, string> files, CancellationToken cancellationToken = default)
    {
        await FlushReduxAsync().ConfigureAwait(false);
        return await Part<ISourceControlMerge>(SourceControlFeatures.Merge).MergeAsync(sides, files, cancellationToken).ConfigureAwait(false);
    }

    /// <summary>Puts all files back as in a revision, as a new checkpoint of the current branch.</summary>
    /// <param name="reference">The branch, tag or revision.</param>
    /// <param name="cancellationToken">Stops it.</param>
    /// <returns>True when one was made; false when the files are the same already.</returns>
    public async Task<bool> RestoreRevisionAsync(string reference, CancellationToken cancellationToken = default)
    {
        await FlushReduxAsync().ConfigureAwait(false);
        return await Part<ISourceControlRestore>(SourceControlFeatures.RestoreRevision).RestoreRevisionAsync(reference, cancellationToken).ConfigureAwait(false);
    }

    /// <summary>Gives a branch another name.</summary>
    /// <param name="line">The branch.</param>
    /// <param name="name">The new name.</param>
    /// <param name="cancellationToken">Stops it.</param>
    /// <returns>When it is done.</returns>
    public Task RenameLineAsync(string line, string name, CancellationToken cancellationToken = default) =>
        Part<ISourceControlRename>(SourceControlFeatures.RenameBranch).RenameLineAsync(line, name, cancellationToken);

    /// <summary>Lets the window replace files of the project itself, between two records of AMPLE Redux.</summary>
    /// <param name="replace">Replaces them.</param>
    /// <param name="description">What it is called in Redux.</param>
    /// <returns>When it is done.</returns>
    internal async Task ReplaceFilesAsync(Func<Task> replace, string description)
    {
        await FlushReduxAsync();
        try
        {
            await replace();
        }
        finally
        {
            FilesTouched();   // also when it stopped halfway
            RecordProject(description);
        }
    }

    /// <summary>Brings a dropped branch back.</summary>
    /// <param name="line">The branch.</param>
    /// <param name="reason">Why.</param>
    /// <param name="cancellationToken">Stops it.</param>
    /// <returns>When it is back.</returns>
    public Task RestoreLineAsync(string line, string reason, CancellationToken cancellationToken = default) =>
        Part<ISourceControlKeeping>(SourceControlFeatures.DropAndBringBack).RestoreLineAsync(line, reason, cancellationToken);

    /// <summary>Puts a branch away; <see cref="RestoreLineAsync"/> undoes it.</summary>
    /// <param name="line">The branch.</param>
    /// <param name="reason">Why.</param>
    /// <param name="cancellationToken">Stops it.</param>
    /// <returns>When it is dropped.</returns>
    public Task DropLineAsync(string line, string reason, CancellationToken cancellationToken = default) =>
        Part<ISourceControlKeeping>(SourceControlFeatures.DropAndBringBack).DropLineAsync(line, reason, cancellationToken);

    /// <summary>The dry run of dropping a branch, moving or removing a tag, or cleaning up. Nothing is changed.</summary>
    /// <param name="request">The act.</param>
    /// <param name="cancellationToken">Stops the read.</param>
    /// <returns>The plan to show.</returns>
    public Task<DangerPlan> PlanDangerAsync(DangerRequest request, CancellationToken cancellationToken = default) =>
        KeepingFor(request).PlanDangerAsync(request, cancellationToken);

    /// <summary>Runs the dangerous act that was shown; a plan that changed since is refused (AMP5245).</summary>
    /// <param name="request">The act.</param>
    /// <param name="shown">The plan the person saw.</param>
    /// <param name="typed">What the person typed to accept it.</param>
    /// <param name="reason">Why, in the person's words.</param>
    /// <param name="cancellationToken">Stops it.</param>
    /// <returns>When it is done.</returns>
    public async Task RunDangerAsync(DangerRequest request, DangerPlan shown, string typed, string reason, CancellationToken cancellationToken = default)
    {
        ISourceControlKeeping mine = KeepingFor(request);
        if (request.Kind != DangerKind.Cleanup)
        {
            await mine.RunDangerAsync(request, shown, typed, reason, cancellationToken).ConfigureAwait(false);
            return;
        }

        // the clean-up deletes from the takebank: no build reads or stores data there meanwhile (the build gate, StudioSession.Gates.cs)
        using IDisposable alone = await buildGate.ExclusiveAsync(cancellationToken).ConfigureAwait(false);
        await mine.RunDangerAsync(request, shown, typed, reason, cancellationToken).ConfigureAwait(false);
    }

    private ISourceControlKeeping KeepingFor(DangerRequest request)
    {
        ArgumentNullException.ThrowIfNull(request);
        return Part<ISourceControlKeeping>(request.Kind switch
        {
            DangerKind.DropLine => SourceControlFeatures.DropAndBringBack,
            DangerKind.Retag => SourceControlFeatures.MoveTags,
            _ => SourceControlFeatures.CleanUp,
        });
    }

    // what was typed is in the journal before the files are replaced
    private Task FlushReduxAsync() => Redux.FlushAsync(TimeSpan.FromSeconds(3));
}
