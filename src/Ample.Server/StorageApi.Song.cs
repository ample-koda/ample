using System.Text.Json;
using Ample.Core.Abstractions;
using Ample.Engine.Engine;
using Ample.Language;
using Ample.Storage.Takes;

namespace Ample.Server;

/// <summary>
/// Build > Clear the takes of this song: the same dry run and clean routes as the clean-up of the project, with a song instead of reasons. What goes is what
/// <see cref="StorageService.PlanSong"/> says, as on the desktop, and only that method removes it.
/// </summary>
internal static partial class StorageApi
{
    private static readonly TimeSpan BuildWait = TimeSpan.FromSeconds(10);

    internal static bool WithImported(JsonElement body) => body.TryGetProperty("withImported", out JsonElement w) && w.ValueKind == JsonValueKind.True;

    /// <summary>The dry run for one song.</summary>
    public static async Task<object> PlanSongAsync(ProjectSession s, string path, bool withImported, CancellationToken cancellationToken)
    {
        (DocSession doc, IReadOnlySet<string> blocks, string[] imported) = await SongAsync(s, path, withImported, cancellationToken).ConfigureAwait(false);
        StorageCleanPlan plan = await Task.Run(() => Service(s).PlanSong(blocks), cancellationToken).ConfigureAwait(false);
        return new
        {
            plan = new { song = doc.Path, imported, plan.Bytes, plan.ByReason, plan.ByBlock, plan.ProtectedBytes, plan.Fingerprint, takes = plan.TakeIds.Count },
        };
    }

    /// <summary>Removes what the dry run of a song showed, in the background like any clean-up; no build runs meanwhile.</summary>
    public static async Task<object> StartSongAsync(
        ProjectSession s, string path, bool withImported, string fingerprint, Action<string, object> publish, CancellationToken cancellationToken)
    {
        (DocSession doc, IReadOnlySet<string> blocks, _) = await SongAsync(s, path, withImported, cancellationToken).ConfigureAwait(false);
        IDisposable alone = await s.Engine.TryRemoveTakesAsync(BuildWait, cancellationToken).ConfigureAwait(false)
            ?? throw new AmpleException("AMP5602", "A build is running. Stop it or wait until it is done, then clear the takes.");
        Runner runner = Runners.GetOrCreateValue(s);
        try
        {
            lock (runner.Lock)
            {
                if (runner.State == "running") throw new AmpleException("AMP5602", "A clean-up is already running.");
                StorageService service = Service(s);
                StorageCleanPlan plan = service.PlanSong(blocks);
                if (!string.Equals(plan.Fingerprint, fingerprint, StringComparison.Ordinal))
                {
                    throw new AmpleException("AMP5602", "What would be cleared changed since it was shown. Look again, then accept it.");
                }

                runner.Cancel = new CancellationTokenSource();
                runner.State = "running";
                runner.Error = null;
                runner.Fingerprint = fingerprint;
                runner.Progress = new StorageProgress(0, plan.TakeIds.Count + plan.DataIds.Count, 0, plan.Bytes);
                runner.Task = RunSongAsync(s, runner, service, plan, blocks, doc.Path, alone, publish, runner.Cancel.Token);
            }
        }
        catch
        {
            alone.Dispose();
            throw;
        }

        return new { started = true };
    }

    private static Task RunSongAsync(
        ProjectSession s, Runner runner, StorageService service, StorageCleanPlan plan, IReadOnlySet<string> blocks, string song, IDisposable alone,
        Action<string, object> publish, CancellationToken token) => Task.Run(
        async () =>
        {
            try
            {
                Progress<StorageProgress> progress = new(p =>
                {
                    runner.Progress = p;
                    publish("storage.progress", new { p.Done, p.Total, p.Bytes, p.TotalBytes });
                });
                runner.Progress = await service.RunSongAsync(plan, blocks, progress, token).ConfigureAwait(false);
                runner.State = "done";
            }
            catch (OperationCanceledException)
            {
                runner.State = "cancelled";
            }
            catch (Exception ex) when (ex is AmpleException or IOException or UnauthorizedAccessException)
            {
                runner.State = "failed";
                runner.Error = ex.Message;
            }
            finally
            {
                alone.Dispose();
                s.MasterTakes.TryRemove(song, out _);   // it may be one of the takes that went
                ForgetOverview(s);
            }

            publish("storage.done", new { state = runner.State, runner.Progress.Bytes, error = runner.Error });
        },
        CancellationToken.None);

    // the song (checked as the Doctor checks it) and the names whose takes belong to it
    private static async Task<(DocSession Doc, IReadOnlySet<string> Blocks, string[] Imported)> SongAsync(
        ProjectSession s, string path, bool withImported, CancellationToken cancellationToken)
    {
        DocSession doc = await DoctorApi.SongAsync(s, path, cancellationToken).ConfigureAwait(false);
        IReadOnlyList<BlockNode> expanded = s.ParseExpanded(doc, cancellationToken).Blocks;
        IReadOnlyList<(string Path, string Text)> imported = ImportAmpletRecipes.ImportedSongs(s.Root, s.Spec, expanded);
        IReadOnlySet<string> blocks = SongBlockNames.Of(
            s.ParseWritten(doc.Text).Blocks, expanded, withImported ? imported : [], song => s.ParseWritten(song).Blocks);
        return (doc, blocks, [.. imported.Select(i => i.Path)]);
    }
}
