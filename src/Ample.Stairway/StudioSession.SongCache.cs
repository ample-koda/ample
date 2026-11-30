using System.IO;
using Ample.Language;
using Ample.Storage.Projects;
using Ample.Storage.Takes;

namespace Ample.Stairway;

/// <summary>Tools > Clear the takes of this song (owner, 2026-11-27): the takebank clean-up of one song, through the one StorageService rule.</summary>
public sealed partial class StudioSession
{
    /// <summary>The names whose takes belong to a song: its blocks as written and as expanded (a component instance and its parts).</summary>
    /// <param name="text">The song text.</param>
    /// <returns>The block names.</returns>
    public IReadOnlySet<string> SongBlockNames(string text)
    {
        HashSet<string> names = new(StringComparer.Ordinal);
        foreach (BlockNode node in Parse(text).Blocks) names.Add(node.Name);
        using Ample.Engine.Modules.ModuleService modules = Modules();
        foreach (BlockNode node in modules.ParseExpanded(text, Spec).Blocks) names.Add(node.Name);
        return names;
    }

    /// <summary>Plans the clean-up of one song's takes (a dry run): what would go and how many bytes it frees.</summary>
    /// <param name="text">The song text.</param>
    /// <param name="cancellationToken">Stops the plan.</param>
    /// <returns>The plan and the block names it was made for.</returns>
    public async Task<(StorageCleanPlan Plan, IReadOnlySet<string> Blocks)> PlanSongClearAsync(string text, CancellationToken cancellationToken)
    {
        IReadOnlySet<string> blocks = await Task.Run(() => SongBlockNames(text), cancellationToken).ConfigureAwait(false);
        using IDisposable slot = await LockProjectAsync(cancellationToken).ConfigureAwait(false);
        using OpenProject open = await ProjectStore.OpenAsync(Fs, Clock, ProjectRoot, readOnly: true, cancellationToken).ConfigureAwait(false);
        StorageService storage = Storage();
        StorageCleanPlan plan = await Task.Run(() => storage.PlanSong(blocks), cancellationToken).ConfigureAwait(false);
        return (plan, blocks);
    }

    /// <summary>Runs a planned clean-up of one song's takes; no build runs meanwhile (the build gate is held).</summary>
    /// <param name="plan">The dry run.</param>
    /// <param name="blocks">The block names of the plan.</param>
    /// <param name="cancellationToken">Stops between items, leaving a consistent store.</param>
    /// <returns>The bytes freed.</returns>
    public async Task<long> ClearSongAsync(StorageCleanPlan plan, IReadOnlySet<string> blocks, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(plan);
        using IDisposable lease = buildLifetime.Acquire();
        IDisposable alone = await buildGate.ExclusiveAsync(cancellationToken).ConfigureAwait(false);   // no build reads or stores a take meanwhile
        try
        {
            using IDisposable slot = await LockProjectAsync(cancellationToken).ConfigureAwait(false);
            using OpenProject open = await ProjectStore.OpenAsync(Fs, Clock, ProjectRoot, readOnly: false, cancellationToken).ConfigureAwait(false);
            StorageService storage = Storage();
            StorageProgress done = await storage.RunSongAsync(plan, blocks, null, cancellationToken).ConfigureAwait(false);
            return done.Bytes;
        }
        finally
        {
            alone.Dispose();
        }
    }

    /// <summary>Reads what the takebank and the working folders of the project use, and what could be given back (M5).</summary>
    /// <param name="cancellationToken">Stops the read.</param>
    /// <returns>The overview and the dry run of a clean-up of the whole project.</returns>
    public async Task<(StorageOverview Overview, StorageCleanPlan Plan)> StorageOverviewAsync(CancellationToken cancellationToken)
    {
        using IDisposable slot = await LockProjectAsync(cancellationToken).ConfigureAwait(false);
        using OpenProject open = await ProjectStore.OpenAsync(Fs, Clock, ProjectRoot, readOnly: true, cancellationToken).ConfigureAwait(false);
        StorageService storage = Storage();
        return await Task.Run(() => (storage.Overview(), storage.Plan()), cancellationToken).ConfigureAwait(false);
    }

    /// <summary>Runs the planned clean-up of the whole project (M5); no build runs meanwhile, and a stop leaves a consistent store.</summary>
    /// <param name="plan">The dry run.</param>
    /// <param name="progress">Gets the progress.</param>
    /// <param name="cancellationToken">Stops between items.</param>
    /// <returns>The bytes freed.</returns>
    public async Task<long> CleanProjectAsync(StorageCleanPlan plan, IProgress<StorageProgress>? progress, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(plan);
        using IDisposable lease = buildLifetime.Acquire();
        IDisposable alone = await buildGate.ExclusiveAsync(cancellationToken).ConfigureAwait(false);   // no build reads or stores a take meanwhile
        try
        {
            using IDisposable slot = await LockProjectAsync(cancellationToken).ConfigureAwait(false);
            using OpenProject open = await ProjectStore.OpenAsync(Fs, Clock, ProjectRoot, readOnly: false, cancellationToken).ConfigureAwait(false);
            StorageProgress done = await Storage().RunAsync(plan, progress, cancellationToken).ConfigureAwait(false);
            return done.Bytes;
        }
        finally
        {
            alone.Dispose();
        }
    }

    private StorageService Storage() =>
        new(Takebank.Open(Fs, Clock, ProjectRoot), ProjectRoot, Path.Combine(ProjectRoot, ".ample", "history.db"), Clock);
}
