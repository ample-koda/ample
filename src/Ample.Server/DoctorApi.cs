using Ample.Audio.IO;
using Ample.Core.Abstractions;
using Ample.Engine.Doctor;
using Ample.Language;
using Ample.Storage.Backup;
using Ample.Storage.Projects;
using Microsoft.AspNetCore.Http;
using static Ample.Server.Routes;

namespace Ample.Server;

/// <summary>
/// The Doctor of the web studio: the same rules as the native one (Ample.Engine.Doctor) on the song that is open here. It only reads. No answer holds a folder of
/// this machine, one check runs at a time per project, and it stops after a time limit or when the page goes away.
/// </summary>
internal static class DoctorApi
{
    /// <summary>The largest song that is opened for a check.</summary>
    internal const long MaxSongBytes = 16L * 1024 * 1024;

    /// <summary>How long the checks may take together (the page gives up after 15 s).</summary>
    internal static readonly TimeSpan TimeLimit = TimeSpan.FromSeconds(12);

    /// <summary>The health of a song and its project. (GET /api/doctor/song)</summary>
    /// <param name="s">The project.</param>
    /// <param name="c">The request.</param>
    /// <returns>The answer.</returns>
    internal static async Task<IResult> Song(ProjectSession s, HttpContext c)
    {
        string path = c.Request.Query["path"].ToString();
        using CancellationTokenSource stop = CancellationTokenSource.CreateLinkedTokenSource(c.RequestAborted);
        stop.CancelAfter(s.DoctorLimit);   // from here: opening and parsing a large song count too
        try
        {
            DocSession d = await SongAsync(s, path, stop.Token);
            IReadOnlyList<DoctorCheck> checks = await RunAsync(s, d, stop.Token);
            return Ok(new
            {
                path = d.Path,
                checks = checks.Select(k => new { k.Name, k.State, k.Detail, k.Hint, items = k.Items.Select(i => new { i.Line, i.State, i.Code, i.Text }) }),
            });
        }
        catch (OperationCanceledException) when (!c.RequestAborted.IsCancellationRequested)
        {
            throw new AmpleException("AMP5347", $"The Doctor took longer than {s.DoctorLimit.TotalSeconds:0.#} seconds and was stopped. Try again.");
        }
    }

    /// <summary>Opens a song of the project for a read-only look: a path inside the project, a song file, and not too large to read.</summary>
    /// <param name="s">The project.</param>
    /// <param name="path">The path as the page gives it.</param>
    /// <param name="cancellationToken">Stops the read.</param>
    /// <returns>The song.</returns>
    /// <exception cref="AmpleException">AMP5201, AMP5202 or AMP5203 for a path that leads out or into the private folder, AMP5243 for no such song, AMP5346 for one that is too large.</exception>
    internal static async Task<DocSession> SongAsync(ProjectSession s, string path, CancellationToken cancellationToken)
    {
        if (ProjectPath.IsPrivate(path, anyDepth: true)) throw new AmpleException("AMP5202", "A file in a private folder (.ample) is not a song.");
        string full = ProjectPath.Resolve(s.Fs, s.Root, path);
        FileInfo file = new(full);
        if (!path.EndsWith(".amplet", StringComparison.OrdinalIgnoreCase) || !file.Exists) throw new AmpleException("AMP5243", "There is no song with that name in the project.");
        if (file.Length > MaxSongBytes) throw new AmpleException("AMP5346", $"The song is too large to check here (at most {MaxSongBytes / (1024 * 1024)} MB).");
        return await s.DocAsync(path, cancellationToken).ConfigureAwait(false);
    }

    private static async Task<IReadOnlyList<DoctorCheck>> RunAsync(ProjectSession s, DocSession d, CancellationToken token)
    {
        await s.DoctorGate.WaitAsync(token).ConfigureAwait(false);
        // the gate is given back when the work ends, not when the wait for it does: a check that is stopped halfway is still reading
        Task<IReadOnlyList<DoctorCheck>> work = Task.Run(
            async () =>
            {
                try
                {
                    AmpleDocument parsed = s.DoctorParse(d);   // in the gate: a parse cannot be stopped, so a second try waits for it and never runs beside it
                    token.ThrowIfCancellationRequested();
                    return await ChecksAsync(s, Path.GetFileName(d.Path), parsed, token).ConfigureAwait(false);
                }
                finally
                {
                    s.DoctorGate.Release();
                }
            },
            CancellationToken.None);
        return await work.WaitAsync(token).ConfigureAwait(false);
    }

    private static async Task<IReadOnlyList<DoctorCheck>> ChecksAsync(ProjectSession s, string name, AmpleDocument parsed, CancellationToken token)
    {
        string Shown(string path) => DoctorPaths.Shown(s.Root, path);
        bool Exists(string written)
        {
            token.ThrowIfCancellationRequested();
            return DoctorPaths.Exists(s.Root, written);
        }

        List<DoctorCheck> checks = [];
        async Task Add(string what, Func<Task<IReadOnlyList<DoctorCheck>>> look)
        {
            token.ThrowIfCancellationRequested();
            try
            {
                checks.AddRange(await look().ConfigureAwait(false));
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or AmpleException or Microsoft.Data.Sqlite.SqliteException or System.Text.Json.JsonException)
            {
                // one check that cannot look does not take the others away; the reason of the system holds folders, so only a message of AMPLE's own is told
                string why = ex is AmpleException own ? $"{own.DiagnosticCode}: {own.Message}" : "it could not be read";
                checks.Add(new DoctorCheck(what, DoctorState.Warn, "could not be checked: " + why, string.Empty));
            }
        }

        await Add("Song " + name, () => Task.FromResult(SongHealth.Checks(name, parsed, Exists)));
        await Add("Sound packs", () => Task.FromResult(PackReport.Here(s.Root, deep: true, Shown, DoctorPlaces.Web, token)));
        await Add("Project", async () => DoctorReport.Project(
            [.. (await ProjectDoctor.CheckAsync(s.Fs, s.Clock, s.Root, token).ConfigureAwait(false))
                .Where(f => f.Code != "AMP5214")   // the project is open: here, by this server
                .Select(f => (f.Code, f.Severity, f.Message, f.Repair))]));
        await Add("Storage", () => Task.FromResult<IReadOnlyList<DoctorCheck>>([DoctorPacks.Storage(StorageApi.Service(s).Overview(cancellationToken: token), DoctorPlaces.Web)]));
        await Add("Backup", () => Task.FromResult<IReadOnlyList<DoctorCheck>>([DoctorReport.Backup(BackupPolicy.Read(s.Root, s.Clock), DoctorPlaces.Web, showTarget: false)]));
        return
        [
            .. checks.Select(k => k.Items.Count > 0
                ? k with { Detail = PathText.Named(s, k.Detail), Hint = PathText.Named(s, k.Hint), Items = [.. k.Items.Select(i => i with { Text = PathText.Named(s, i.Text) })] }
                : k with { Detail = PathText.Clean(s, k.Detail), Hint = PathText.Clean(s, k.Hint) }),
        ];
    }
}
