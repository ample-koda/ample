using Ample.Audio.IO;
using Ample.Core.Abstractions;
using Ample.Engine.Library;
using Ample.Engine.Segments;
using Microsoft.AspNetCore.Http;
using static Ample.Server.Routes;

namespace Ample.Server;

/// <summary>Fetches one pack of the catalog into an AMPLE home: the name, the home, what is told of the progress (percent or -1, and a text), and the cancellation. Null when it is
/// there, else why not.</summary>
/// <param name="pack">The name of the pack.</param>
/// <param name="home">The AMPLE home.</param>
/// <param name="progress">Told what happens.</param>
/// <param name="cancellationToken">Stops it.</param>
/// <returns>The reason it was not installed, or null.</returns>
public delegate Task<string?> PackInstaller(string pack, string home, Action<int, string> progress, CancellationToken cancellationToken);

/// <summary>
/// The sound packs a song needs and this computer does not have, and fetching one. Only a name from AMPLE's own list is taken (the pinned SoundFont and the catalog of this program): the
/// address and the SHA-256 come from the program, never from the song or the request. One download runs at a time.
/// </summary>
internal sealed class PacksApi : IDisposable
{
    private readonly object gate = new();
    private CancellationTokenSource? stop;
    private string pack = string.Empty, state = "idle", step = string.Empty;
    private int percent = -1;

    /// <summary>The packs a song misses. (GET /api/packs/missing)</summary>
    /// <param name="s">The project.</param>
    /// <param name="c">The request.</param>
    /// <returns>The answer.</returns>
    internal static async Task<IResult> Missing(ProjectSession s, HttpContext c)
    {
        DocSession d = await DoctorApi.SongAsync(s, c.Request.Query["path"].ToString(), c.RequestAborted).ConfigureAwait(false);
        string text;
        lock (d) text = d.Text;
        IReadOnlyList<PackNeed> needs = PackNeeds.Missing(s.Modules().ParseExpanded(text, s.Spec), s.Spec, s.AmpleRoot, s.Root);
        return Ok(new { packs = needs.Select(n => new { n.Id, n.Title, n.Bytes, n.Known, n.Blocks, n.License }) });
    }

    /// <summary>The sample files a song names that are not there. (GET /api/samples/missing)</summary>
    /// <param name="s">The project.</param>
    /// <param name="c">The request.</param>
    /// <returns>The answer.</returns>
    internal static async Task<IResult> MissingFiles(ProjectSession s, HttpContext c)
    {
        DocSession d = await DoctorApi.SongAsync(s, c.Request.Query["path"].ToString(), c.RequestAborted).ConfigureAwait(false);
        string text;
        lock (d) text = d.Text;
        IReadOnlyList<(string Block, string File)> files = SampleFileList.Missing(s.Modules().ParseExpanded(text, s.Spec), s.Root, c.RequestAborted);
        return Ok(new { files = files.Select(f => new { block = f.Block, file = f.File }) });
    }

    /// <summary>Builds the song without the blocks whose pack is missing, to hear the rest: a draft, the song is not changed. (POST /api/packs/without)</summary>
    /// <param name="s">The project.</param>
    /// <param name="c">The request.</param>
    /// <returns>The text to build with /api/build/text, and the blocks that are left out.</returns>
    internal static async Task<IResult> Without(ProjectSession s, HttpContext c)
    {
        DocSession d = await DoctorApi.SongAsync(s, Str(await Body(c), "path"), c.RequestAborted).ConfigureAwait(false);
        string text;
        lock (d) text = d.Text;
        string[] blocks = [.. PackNeeds.Missing(s.Modules().ParseExpanded(text, s.Spec), s.Spec, s.AmpleRoot, s.Root).SelectMany(n => n.Blocks).Distinct(StringComparer.Ordinal)];
        return Ok(new { text = PackNeeds.Without(text, s.ParseWritten, blocks), blocks });
    }

    /// <summary>Starts to fetch a pack. (POST /api/packs/install)</summary>
    /// <param name="s">The project.</param>
    /// <param name="c">The request.</param>
    /// <returns>The answer.</returns>
    internal async Task<IResult> Install(ProjectSession s, HttpContext c)
    {
        string wanted = Str(await Body(c), "pack").Trim();
        if (!PackNeeds.Known().Any(k => string.Equals(k.Id, wanted, StringComparison.Ordinal)))
        {
            throw new AmpleException("AMP5285", "AMPLE has no sound pack with that name on its own list, so it is not fetched.");
        }

        if (wanted != PackNeeds.SoundFont && s.PackInstaller is null)
        {
            throw new AmpleException("AMP5285", "This server cannot fetch that pack. Run: ample packs install " + wanted);
        }

        CancellationToken token;
        lock (gate)
        {
            if (state == "running")
            {
                if (pack == wanted) return Now();
                throw new AmpleException("AMP5280", "Another sound pack is being fetched. Wait until it is ready, or cancel it.");
            }

            stop?.Dispose();
            stop = new CancellationTokenSource();
            token = stop.Token;
            (pack, state, step, percent) = (wanted, "running", "Starting", -1);
        }

        // fire-and-forget-ok: RunAsync catches what a download can throw and keeps it as the state the page asks for
        _ = Task.Run(() => RunAsync(s, wanted, token), CancellationToken.None);
        return Now();
    }

    /// <summary>How the download goes. (GET /api/packs/install)</summary>
    /// <returns>The answer.</returns>
    internal IResult Now()
    {
        lock (gate) return Ok(new { pack, state, step, percent = percent < 0 ? (int?)null : percent });
    }

    /// <summary>Stops the download. (POST /api/packs/install/cancel)</summary>
    /// <returns>The answer.</returns>
    internal IResult Cancel()
    {
        lock (gate) if (state == "running") stop?.Cancel();
        return Now();
    }

    /// <inheritdoc />
    public void Dispose()
    {
        lock (gate)
        {
            stop?.Cancel();
            stop?.Dispose();
            stop = null;
        }
    }

    private async Task RunAsync(ProjectSession s, string wanted, CancellationToken token)
    {
        string? problem;
        try
        {
            void Tell(int done, string text)
            {
                lock (gate) (percent, step) = (done, text);
            }

            string home = AmpleHome.DefaultPath();
            if (wanted == PackNeeds.SoundFont)
            {
                using StringWriter log = new(System.Globalization.CultureInfo.InvariantCulture);
                int code = await PackInstall.SoundFontAsync(log, home, null, token, Tell).ConfigureAwait(false);
                // the last line says why; it holds no folder when the download failed, and the folders of this machine are not told
                problem = code == 0 ? null : LastReason(log.ToString());
            }
            else
            {
                problem = await s.PackInstaller!(wanted, home, Tell, token).ConfigureAwait(false);
            }
        }
        catch (OperationCanceledException)
        {
            lock (gate) (state, step, percent) = ("cancelled", "Stopped. Nothing was installed.", -1);
            return;
        }
        catch (Exception ex) when (ex is HttpRequestException)
        {
            problem = "No connection. Try again.";
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or AmpleException or InvalidOperationException)
        {
            problem = "The pack could not be written to the sound pack folder.";
        }

        lock (gate) (state, step, percent) = problem is null ? ("ready", "The sound pack is installed.", 100) : ("failed", problem, -1);
    }

    private static string LastReason(string log)
    {
        string line = log.Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries).LastOrDefault() ?? string.Empty;
        return line.StartsWith("download failed for", StringComparison.Ordinal) ? "No connection. Try again." : line.Length > 0 ? line : "The download failed.";
    }
}
