using Ample.Audio.IO;
using Ample.Core.Abstractions;
using Ample.Storage.Takes;

namespace Ample.Playback.Host;

/// <summary>
/// The takes the host keeps between opens, in the folder <c>takes</c> of its cache: a block that plays from its take in exact (a Plaits or STK voice, an audio file)
/// is built at every open in the temporary stage, about 5 s of Transcendence (2026-12-21). After the first sound the takes of the stage are copied here, and a later
/// build finds them by their plan (a take id is the hash of its plan and its data). The folder cleans itself: past its cap the oldest takes go, with no one asked.
/// </summary>
public static class HostTakes
{
    /// <summary>The share of the cache the takes may fill; the checkpoints keep the rest.</summary>
    public const int ShareOfCache = 4;

    /// <summary>Gets the folder of the kept takes inside the cache folder.</summary>
    /// <param name="cacheFolder">The host's cache folder.</param>
    /// <returns>The folder.</returns>
    public static string Folder(string cacheFolder) => Path.Combine(cacheFolder, "takes");

    /// <summary>Opens the kept takes, or null (no cache, or the folder cannot be opened: the song then plays as without it).</summary>
    /// <param name="cacheFolder">The host's cache folder, or null.</param>
    /// <param name="log">Told why there are none.</param>
    /// <returns>The takebank, or null.</returns>
    public static Takebank? Open(string? cacheFolder, Action<string>? log)
    {
        if (cacheFolder is not { Length: > 0 }) return null;
        try
        {
            return Takebank.Open(new PhysicalFileSystem(), new SystemClock(), Folder(cacheFolder));
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or AmpleException or Microsoft.Data.Sqlite.SqliteException)
        {
            log?.Invoke("the kept takes are not used: " + e.Message);
            return null;
        }
    }

    /// <summary>
    /// Copies every take of <paramref name="stage"/> that <paramref name="kept"/> does not have yet, then drops the oldest takes of <paramref name="kept"/> until it
    /// fits in <paramref name="capBytes"/>. The take of a plugin block whose sound came with a package is not kept: its plan says which plugin made it, which is only the word of
    /// that package, and another song with the same block would play it.
    /// </summary>
    /// <param name="stage">The takebank of the open song.</param>
    /// <param name="kept">The kept takes.</param>
    /// <param name="capBytes">The most bytes the kept takes may hold.</param>
    /// <param name="carried">Whether sounds of plugins came with the song.</param>
    /// <param name="token">Stops the copy (the song is closed).</param>
    /// <returns>How many takes were copied and how many dropped.</returns>
    public static async Task<(int Copied, int Dropped)> KeepAsync(Takebank stage, Takebank kept, long capBytes, bool carried, CancellationToken token)
    {
        ArgumentNullException.ThrowIfNull(stage);
        ArgumentNullException.ThrowIfNull(kept);
        int copied = 0;
        foreach (TakeRecord take in stage.ListTakes().Where(t => !t.Tombstoned))
        {
            token.ThrowIfCancellationRequested();
            if (kept.FindTakeForPlan(take.PlanId) is not null) continue;
            PlanRecord plan = stage.GetPlan(take.PlanId).Plan;
            if (carried && plan.PluginId.StartsWith("plugin.", StringComparison.Ordinal)) continue;
            if (plan.ParentPlanId is not null) continue;   // a take made from another plan (a proposal): never one a player builds
            TakeTicket ticket = await kept.BeginAsync(plan, token).ConfigureAwait(false);
            List<(string Role, Stream Data)> data = [];
            try
            {
                foreach (TakeDataRef item in take.Data) data.Add((item.Role, stage.OpenData(item.DataId)));
                TakeRecord made = await ticket.CommitAsync(data, take.MetaJson, token).ConfigureAwait(false);
                if (kept.GetTake(made.TakeId).Tombstoned) kept.Revive(made.TakeId);   // dropped earlier by the cap: the same id, so it is taken back
                copied++;
            }
            finally
            {
                foreach ((_, Stream stream) in data) await stream.DisposeAsync().ConfigureAwait(false);
            }
        }

        return (copied, Trim(kept, capBytes));
    }

    /// <summary>Drops the oldest takes until the rest fits in <paramref name="capBytes"/>, and removes the files no kept take names.</summary>
    /// <param name="kept">The kept takes.</param>
    /// <param name="capBytes">The most bytes.</param>
    /// <returns>How many takes were dropped.</returns>
    public static int Trim(Takebank kept, long capBytes)
    {
        ArgumentNullException.ThrowIfNull(kept);
        List<TakeRecord> live = [.. kept.ListTakes().Where(t => !t.Tombstoned).OrderByDescending(t => t.Created).ThenBy(t => t.TakeId, StringComparer.Ordinal)];
        long total = 0;
        List<TakeRecord> stay = [], drop = [];
        foreach (TakeRecord take in live)
        {
            long size = take.Data.Select(d => d.DataId).Distinct(StringComparer.Ordinal).Sum(kept.SizeOfData);
            if (total + size <= capBytes)
            {
                total += size;
                stay.Add(take);
            }
            else
            {
                drop.Add(take);
            }
        }

        if (drop.Count == 0) return 0;
        kept.TombstoneMany([.. drop.Select(t => t.TakeId)], "the host's cache is full");
        HashSet<string> named = new(stay.SelectMany(t => t.Data).Select(d => d.DataId), StringComparer.Ordinal);
        string[] files = [.. drop.SelectMany(t => t.Data).Select(d => d.DataId).Distinct(StringComparer.Ordinal).Where(id => !named.Contains(id) && kept.DataExists(id))];
        kept.RemoveDataOfDroppedTakesMany(files, null, new List<string>());
        return drop.Count;
    }
}
