using System.IO;
using Ample.Language;
using Ample.Storage.Projects;
using Ample.Storage.Takes;

namespace Ample.Serendipity;

/// <summary>Tools > Clear the takes of this song (owner, 2026-11-27): the takebank clean-up of one song, through the one StorageService rule.</summary>
public sealed partial class StudioSession
{
    /// <summary>The names whose takes belong to a song: its blocks as written and as expanded (a component instance and its parts).</summary>
    /// <param name="text">The song text.</param>
    /// <returns>The block names.</returns>
    public IReadOnlySet<string> SongBlockNames(string text) => SongBlockNames(text, false);

    /// <summary>The names whose takes belong to a song, and with <paramref name="withImported"/> those of every song its import-amplet blocks import.</summary>
    /// <param name="text">The song text.</param>
    /// <param name="withImported">Also the blocks of the imported songs (every level).</param>
    /// <returns>The block names.</returns>
    public IReadOnlySet<string> SongBlockNames(string text, bool withImported)
    {
        HashSet<string> names = new(StringComparer.Ordinal);
        foreach (BlockNode node in Parse(text).Blocks) names.Add(node.Name);
        using Ample.Engine.Modules.ModuleService modules = Modules();
        IReadOnlyList<BlockNode> expanded = modules.ParseExpanded(text, Spec).Blocks;
        foreach (BlockNode node in expanded) names.Add(node.Name);
        if (!withImported) return names;
        foreach ((_, string song) in Ample.Engine.Engine.ImportAmpletRecipes.ImportedSongs(ProjectRoot, Spec, expanded))
        {
            foreach (BlockNode node in Parse(song).Blocks) names.Add(node.Name);   // the imported text is expanded already
        }

        return names;
    }

    /// <summary>The songs the import-amplet blocks of a song import (every level), as project paths.</summary>
    /// <param name="text">The song text.</param>
    /// <returns>The paths, empty when it imports none.</returns>
    public IReadOnlyList<string> ImportedSongPaths(string text)
    {
        using Ample.Engine.Modules.ModuleService modules = Modules();
        return [.. Ample.Engine.Engine.ImportAmpletRecipes.ImportedSongs(ProjectRoot, Spec, modules.ParseExpanded(text, Spec).Blocks).Select(s => s.Path)];
    }

    /// <summary>Plans the clean-up of one song's takes (a dry run): what would go and how many bytes it frees.</summary>
    /// <param name="text">The song text.</param>
    /// <param name="cancellationToken">Stops the plan.</param>
    /// <returns>The plan and the block names it was made for.</returns>
    public Task<(StorageCleanPlan Plan, IReadOnlySet<string> Blocks)> PlanSongClearAsync(string text, CancellationToken cancellationToken) =>
        PlanSongClearAsync(text, false, cancellationToken);

    /// <summary>Plans the clean-up of one song's takes (a dry run), with or without the takes of the songs it imports.</summary>
    /// <param name="text">The song text.</param>
    /// <param name="withImported">Also the takes of the blocks of the imported songs.</param>
    /// <param name="cancellationToken">Stops the plan.</param>
    /// <returns>The plan and the block names it was made for.</returns>
    public async Task<(StorageCleanPlan Plan, IReadOnlySet<string> Blocks)> PlanSongClearAsync(string text, bool withImported, CancellationToken cancellationToken)
    {
        IReadOnlySet<string> blocks = await Task.Run(() => SongBlockNames(text, withImported), cancellationToken).ConfigureAwait(false);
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
    public Task<long> ClearSongAsync(StorageCleanPlan plan, IReadOnlySet<string> blocks, CancellationToken cancellationToken) =>
        ClearSongAsync(plan, blocks, null, cancellationToken);

    /// <summary>
    /// Runs a planned clean-up of one song's takes; no build runs meanwhile (the build gate is held). The waveforms, controls and measures kept in memory
    /// go too, so nothing of a removed take is shown from memory.
    /// </summary>
    /// <param name="plan">The dry run.</param>
    /// <param name="blocks">The block names of the plan.</param>
    /// <param name="progress">Gets the progress.</param>
    /// <param name="cancellationToken">Stops between items, leaving a consistent store.</param>
    /// <returns>The bytes freed.</returns>
    public async Task<long> ClearSongAsync(StorageCleanPlan plan, IReadOnlySet<string> blocks, IProgress<StorageProgress>? progress, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(plan);
        using IDisposable lease = buildLifetime.Acquire();
        IDisposable alone = await buildGate.ExclusiveAsync(cancellationToken).ConfigureAwait(false);   // no build reads or stores a take meanwhile
        try
        {
            using IDisposable slot = await LockProjectAsync(cancellationToken).ConfigureAwait(false);
            using OpenProject open = await ProjectStore.OpenAsync(Fs, Clock, ProjectRoot, readOnly: false, cancellationToken).ConfigureAwait(false);
            StorageService storage = Storage();
            try
            {
                StorageProgress done = await storage.RunSongAsync(plan, blocks, progress, cancellationToken).ConfigureAwait(false);
                return done.Bytes;
            }
            finally
            {
                ForgetTakesInMemory();   // also after a stop halfway: some takes are gone then
            }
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

    private int keepingUnder;   // one automatic clean-up at a time
    private readonly HashSet<string> toPack = new(StringComparer.Ordinal);   // takes a build wrote plain, not packed yet (the lock: this set)

    /// <summary>
    /// After a build: when the project keeps its takebank under the soft limit (<see cref="StorageSettings.AutoClean"/>) and it is over, removes the oldest takes
    /// a clean-up may remove until it is under again; no build runs meanwhile. Protected takes are never removed.
    /// </summary>
    /// <param name="cancellationToken">Stops between items, leaving a consistent store.</param>
    /// <returns>What went, for the status line; null when nothing had to go.</returns>
    public async Task<string?> KeepUnderLimitAsync(CancellationToken cancellationToken)
    {
        StorageSettings settings = StorageSettings.Load(ProjectRoot);
        if (Interlocked.Exchange(ref keepingUnder, 1) == 1)
        {
            return null;
        }

        try
        {
            await PackPlainTakesAsync(cancellationToken).ConfigureAwait(false);
            if (!settings.AutoClean || settings.SoftLimitGb <= 0 || StorageFolders.HasPending(ProjectRoot))
            {
                return null;
            }

            long budget = (long)(settings.SoftLimitGb * 1024 * 1024 * 1024);
            StorageCleanPlan plan;
            using (IDisposable slot = await LockProjectAsync(cancellationToken).ConfigureAwait(false))
            using (OpenProject open = await ProjectStore.OpenAsync(Fs, Clock, ProjectRoot, readOnly: true, cancellationToken).ConfigureAwait(false))
            {
                StorageService storage = Storage();
                plan = await Task.Run(() => storage.PlanUnder(budget), cancellationToken).ConfigureAwait(false);
            }

            if (plan.TakeIds.Count == 0 && plan.DataIds.Count == 0)
            {
                return null;
            }

            long freed = await CleanProjectAsync(plan, null, cancellationToken).ConfigureAwait(false);
            string limit = settings.SoftLimitGb.ToString("0.#", System.Globalization.CultureInfo.InvariantCulture);
            return $"Takes over {limit} GB: {plan.TakeIds.Count} old take(s) removed, {ReduxCleanup.Size(freed)} freed.";
        }
        finally
        {
            Interlocked.Exchange(ref keepingUnder, 0);
        }
    }

    /// <summary>
    /// Packs the takes the builds wrote plain (<see cref="TakeStore.PlainForNow"/>) while no clean-up runs (the shared build gate). A take that is open for
    /// playback stays plain and is tried again after the next build.
    /// </summary>
    private async Task PackPlainTakesAsync(CancellationToken cancellationToken)
    {
        string[] takes;
        lock (toPack)
        {
            takes = [.. toPack];
            toPack.Clear();
        }

        if (takes.Length == 0)
        {
            return;
        }

        IReadOnlyList<string> inUse;
        using (IDisposable share = await buildGate.SharedAsync(cancellationToken).ConfigureAwait(false))
        {
            Takebank bank = Takebank.Open(Fs, Clock, ProjectRoot);
            inUse = (await Task.Run(() => bank.CompressTakes(takes, cancellationToken), cancellationToken).ConfigureAwait(false)).InUse;
            if (inUse.Count > 0)
            {
                HashSet<string> busy = new(inUse, StringComparer.Ordinal);
                string[] again = [.. takes.Where(t => bank.GetTake(t).Data.Any(d => busy.Contains(d.DataId)))];
                lock (toPack)
                {
                    toPack.UnionWith(again);
                }
            }
        }
    }

    private StorageService Storage() =>
        new(Takebank.Open(Fs, Clock, ProjectRoot), ProjectRoot, Path.Combine(ProjectRoot, ".ample", "history.db"), Clock);

    /// <summary>
    /// The rest of the storage window (M5), read off the window's thread: the takes per block, the dry run of a compression (plain WAV takes and their size) and
    /// where the take data lives now. Nothing is changed.
    /// </summary>
    /// <param name="cancellationToken">Stops the read.</param>
    /// <returns>The details.</returns>
    public async Task<StorageDetails> StorageDetailsAsync(CancellationToken cancellationToken)
    {
        using IDisposable slot = await LockProjectAsync(cancellationToken).ConfigureAwait(false);
        using OpenProject open = await ProjectStore.OpenAsync(Fs, Clock, ProjectRoot, readOnly: true, cancellationToken).ConfigureAwait(false);
        StorageService storage = Storage();
        return await Task.Run(
            () =>
            {
                IReadOnlyList<(string DataId, long Bytes)> plain = storage.PlainBlobs();
                long plainBytes = 0;
                foreach ((_, long bytes) in plain) plainBytes += bytes;
                string where = storage.Settings.DataPath is { Length: > 0 } custom ? custom : Path.Combine(ProjectRoot, ".ample", "data");
                return new StorageDetails(StorageReport.ByBlock(storage.Classify()), plain.Count, plainBytes, where);
            },
            cancellationToken).ConfigureAwait(false);
    }

    /// <summary>Compresses the plain WAV takes losslessly in place (M5); no build runs meanwhile, the take ids do not change.</summary>
    /// <param name="progress">Gets the progress.</param>
    /// <param name="cancellationToken">Stops between takes; what was done stays done.</param>
    /// <returns>The progress at the end.</returns>
    public Task<StorageProgress> CompressTakesAsync(IProgress<StorageProgress>? progress, CancellationToken cancellationToken) =>
        AloneAsync(storage => storage.CompressAsync(progress, cancellationToken), cancellationToken);

    /// <summary>Moves the take data to another folder, or back into the project with an empty target (M5); no build runs meanwhile.</summary>
    /// <param name="target">The folder the person chose (a whole path), or null for the project's own folder.</param>
    /// <param name="progress">Gets the progress.</param>
    /// <param name="cancellationToken">Stops between files; a stopped move continues when it is run again.</param>
    /// <returns>The progress at the end.</returns>
    public Task<StorageProgress> MoveTakeDataAsync(string? target, IProgress<StorageProgress>? progress, CancellationToken cancellationToken)
    {
        if (StorageReport.MoveTargetError(ProjectRoot, target) is { } error) throw new InvalidOperationException(error);
        return AloneAsync(storage => storage.MoveAsync(target, progress, cancellationToken), cancellationToken);
    }

    // a change of the take store: no build reads or stores a take meanwhile, and the work runs off the caller's thread
    private async Task<StorageProgress> AloneAsync(Func<StorageService, Task<StorageProgress>> work, CancellationToken cancellationToken)
    {
        using IDisposable lease = buildLifetime.Acquire();
        IDisposable alone = await buildGate.ExclusiveAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            using IDisposable slot = await LockProjectAsync(cancellationToken).ConfigureAwait(false);
            using OpenProject open = await ProjectStore.OpenAsync(Fs, Clock, ProjectRoot, readOnly: false, cancellationToken).ConfigureAwait(false);
            StorageService storage = Storage();
            return await Task.Run(() => work(storage), cancellationToken).ConfigureAwait(false);
        }
        finally
        {
            alone.Dispose();
        }
    }
}

/// <summary>The storage of a project beyond the overview (M5).</summary>
/// <param name="Blocks">The takes per block, the biggest first.</param>
/// <param name="PlainTakes">How many takes are still plain WAV and could be compressed.</param>
/// <param name="PlainBytes">Their size.</param>
/// <param name="DataFolder">Where the take data lives now.</param>
public sealed record StorageDetails(IReadOnlyList<StorageBlockRow> Blocks, int PlainTakes, long PlainBytes, string DataFolder);

/// <summary>One row of the table per block.</summary>
/// <param name="Block">The block.</param>
/// <param name="Takes">Its takes.</param>
/// <param name="Bytes">Their size.</param>
/// <param name="ProtectedBytes">The part a clean-up never touches.</param>
/// <param name="Reclaimable">The part a clean-up could give back.</param>
public sealed record StorageBlockRow(string Block, int Takes, long Bytes, long ProtectedBytes, long Reclaimable);
