using Ample.Storage.History;
using Ample.Storage.Projects;

namespace Ample.Serendipity;

/// <summary>AMPLE's own history: revisions, branches and tags inside the project, the same ones the web Studio shows.</summary>
public sealed class AmpleSourceControl : ISourceControlProvider
{
    /// <summary>The name in the state file of a project.</summary>
    public const string ProviderId = "ample";

    /// <inheritdoc/>
    public string Id => ProviderId;

    /// <inheritdoc/>
    public string Name => "AMPLE history";

    /// <inheritdoc/>
    public string Description =>
        "Keeps checkpoints, branches and tags of your songs inside the project folder. Nothing else has to be installed and nothing leaves this computer. "
        + "You work on the branch garage; studio is the main branch, the version that counts. \"Make a branch the main branch\" brings your work there.";

    /// <inheritdoc/>
    public SourceControlFeatures Features =>
        SourceControlFeatures.Promote | SourceControlFeatures.DropAndBringBack | SourceControlFeatures.CleanUp | SourceControlFeatures.LookOnly
        | SourceControlFeatures.Tags | SourceControlFeatures.MoveTags | SourceControlFeatures.ReduxLinks
        | SourceControlFeatures.PartialCommit | SourceControlFeatures.RestoreRevision | SourceControlFeatures.RenameBranch
        | SourceControlFeatures.Samples | SourceControlFeatures.Merge;

    /// <inheritdoc/>
    public string? Unavailable(SourceControlProject project)
    {
        ArgumentNullException.ThrowIfNull(project);
        return project.OnServer ? SourceControlProviders.OnServerText : null;
    }

    /// <inheritdoc/>
    public async Task<SourceControlPlan> PlanSetupAsync(SourceControlProject project, CancellationToken cancellationToken = default)
    {
        HistorySnapshot? known = await HistoryOf(project).ReadExistingAsync(cancellationToken).ConfigureAwait(false);
        IReadOnlyList<string> files = await Task.Run(() => HistoryService.SourcesOf(project.Fs, project.Root), cancellationToken).ConfigureAwait(false);
        string[] left =
        [
            "Samples and other sound files: a checkpoint keeps text only. A backup keeps them.",
            "Takes and builds: AMPLE makes them again from the song.",
            $"The private folder {ProjectLayout.AmpleFolder}, which holds the history itself.",
        ];
        return known is null
            ? new SourceControlPlan(files, left, "garage", [], 0)
            : new SourceControlPlan(files, left, known.Current, [.. known.Lines.Where(l => !l.Archived).Select(l => l.Name)], known.Nodes.Count);
    }

    /// <inheritdoc/>
    public Task SetUpAsync(SourceControlProject project, string firstCheckpoint, CancellationToken cancellationToken = default) =>
        HistoryOf(project).SetUpAsync(firstCheckpoint, cancellationToken);

    /// <inheritdoc/>
    public ISourceControl Open(SourceControlProject project) => HistoryOf(project);

    private static ProjectHistory HistoryOf(SourceControlProject project)
    {
        ArgumentNullException.ThrowIfNull(project);
        return new ProjectHistory(project.Fs, project.Clock, project.Root, project.LockProject, project.BackupFolder);
    }
}
