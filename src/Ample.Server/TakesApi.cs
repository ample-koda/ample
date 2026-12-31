using System.Text.Json;
using Ample.Audio.IO;
using Ample.Core.Abstractions;
using Ample.Engine.Engine;
using Ample.Storage.BlackBox;
using Ample.Storage.Takes;
using Microsoft.AspNetCore.Http;
using static Ample.Server.Routes;

namespace Ample.Server;

/// <summary>
/// The take routes (#2544, step 17): the list of takes, one take with its plan, verify, the stored blob, download, export, peaks, the curve of a control
/// take and a stored plan. Routes.Declare keeps their registrations (the catalogue and openapi.json are made from those) and calls these handlers.
/// </summary>
internal static class TakesApi
{
    /// <summary>Lists takes, newest first (optionally of one block). (GET /api/takes)</summary>
    /// <param name="s">The project.</param>
    /// <returns>The answer.</returns>
    internal static IResult List(ProjectSession s)
    {
        return Ok(s.Bank.ListTakes().Select(t => new { t.TakeId, t.PlanId, t.Created, t.Tombstoned, t.TombstoneReason, data = t.Data }));
    }

    /// <summary>One take with its plan and any missing data. (GET /api/takes/{id})</summary>
    /// <param name="s">The project.</param>
    /// <param name="id">The id.</param>
    /// <returns>The answer.</returns>
    internal static IResult Get(ProjectSession s, string id)
    {
        TakeRead r = s.Bank.ReadTake(s.Bank.ResolveTakeId(id));
        return Ok(new { r.Take, plan = JsonDocument.Parse(r.Plan.CanonicalJson).RootElement, missing = r.Missing, audioDataId = AudioDataId(s, r.Take) });
    }

    /// <summary>Rehashes the data of a take. (GET /api/takes/{id}/verify)</summary>
    /// <param name="s">The project.</param>
    /// <param name="id">The id.</param>
    /// <param name="c">The request.</param>
    /// <returns>The answer.</returns>
    internal static async Task<IResult> Verify(ProjectSession s, string id, HttpContext c)
    {
        return Ok(await s.Bank.VerifyAsync(s.Bank.ResolveTakeId(id), c.RequestAborted));
    }

    /// <summary>A stored blob (supports range requests for audio). (GET /api/data/{id})</summary>
    /// <param name="s">The project.</param>
    /// <param name="id">The id.</param>
    /// <returns>The answer.</returns>
    internal static IResult Data(ProjectSession s, string id)
    {
        Stream data = s.Bank.OpenData(id);
        byte[] head = new byte[4];
        int got = data.Read(head, 0, 4);
        data.Position = 0;
        return Results.File(data, got == 4 && head[0] == 'R' && head[1] == 'I' && head[2] == 'F' && head[3] == 'F' ? "audio/wav" : "application/octet-stream", enableRangeProcessing: true);
    }

    /// <summary>Downloads a take as its original WAV or as an MP3. (GET /api/takes/{id}/download)</summary>
    /// <param name="s">The project.</param>
    /// <param name="id">The id.</param>
    /// <param name="c">The request.</param>
    /// <returns>The answer.</returns>
    internal static async Task<IResult> Download(ProjectSession s, string id, HttpContext c)
    {
        TakeRead take = s.Bank.ReadTake(s.Bank.ResolveTakeId(id));
        string role = c.Request.Query["role"].ToString();
        string audio = (role.Length > 0
                ? take.Take.Data.FirstOrDefault(d => d.Role == role)?.DataId ?? throw new AmpleException("AMP5243", $"This take has no output named \"{role}\".")
                : AudioDataId(s, take.Take))
            ?? throw new AmpleException("AMP5243", "This take has no audio.");
        string format = c.Request.Query["format"].ToString().ToLowerInvariant();
        if (format == "wav")
        {
            return Results.File(s.Bank.OpenData(audio), "audio/wav", take.Take.TakeId + ".wav", enableRangeProcessing: true);
        }

        if (format == "mp3")
        {
            (byte[] mp3, string encoder) = await EncodeMp3Async(s.Bank.OpenData(audio), c.RequestAborted).ConfigureAwait(false);
            c.Response.Headers["X-Ample-Mp3-Encoder"] = encoder;
            return Results.File(mp3, "audio/mpeg", take.Take.TakeId + ".mp3");
        }

        throw new AmpleException("AMP5285", format.Length == 0
            ? "Say the download format: add ?format=wav or ?format=mp3."
            : $"There is no download format '{format}': use ?format=wav or ?format=mp3.");
    }

    /// <summary>Writes the audio of a take to a file in the project, or returns it as a download. (POST /api/takes/{id}/export)</summary>
    /// <param name="s">The project.</param>
    /// <param name="id">The id.</param>
    /// <param name="c">The request.</param>
    /// <param name="events">The event bus.</param>
    /// <returns>The answer.</returns>
    internal static async Task<IResult> Export(ProjectSession s, string id, HttpContext c, EventBus events)
    {
        JsonElement b = await Body(c);
        TakeRead take = s.Bank.ReadTake(s.Bank.ResolveTakeId(id));
        string? wanted = Opt(b, "role");
        string audio = (wanted is { Length: > 0 } ? take.Take.Data.FirstOrDefault(d => d.Role == wanted)?.DataId : AudioDataId(s, take.Take))
            ?? throw new AmpleException(
                "AMP5243",
                wanted is { Length: > 0 } ? $"This take has no '{wanted}' audio: name channels in the lanes of the block." : "This take has no audio.");
        string format = (Opt(b, "format") ?? "wav").ToLowerInvariant();
        if (format is not ("wav" or "mp3")) throw new AmpleException("AMP5285", "The format must be wav or mp3.");
        string name = (Opt(b, "name") ?? take.Take.TakeId).Trim();
        // tail on: a take of the song (a mixer, a bus) ends where the build cut the master take (tailOf: that take); a shorter take stays as it is
        (long Frames, int Rate)? tail = TailExport.Cut(s.Bank, Opt(b, "tailOf"));
        async Task<byte[]> WavAsync()
        {
            await using Stream source = s.Bank.OpenData(audio);
            using MemoryStream held = new();
            await source.CopyToAsync(held, c.RequestAborted).ConfigureAwait(false);
            return tail is { } cut ? TailExport.CutTo(held.ToArray(), cut) : held.ToArray();
        }

        if (name.Length is 0 or > 100 || name.Any(ch => !(char.IsAsciiLetterOrDigit(ch) || ch is '_' or '-' or ' ' or '.' or '(' or ')')))
            throw new AmpleException("AMP5285", "A file name is letters, digits, spaces, _, -, . and ( ) only.");
        if (b.TryGetProperty("download", out JsonElement downloadFlag) && downloadFlag.ValueKind == JsonValueKind.True)
        {
            byte[] file;
            if (format == "mp3")
            {
                (file, _) = await EncodeMp3Async(new MemoryStream(await WavAsync().ConfigureAwait(false)), c.RequestAborted).ConfigureAwait(false);
            }
            else
            {
                file = await WavAsync().ConfigureAwait(false);
            }

            return Results.File(file, format == "mp3" ? "audio/mpeg" : "audio/wav", name + "." + format);
        }

        string folder = (Opt(b, "folder") ?? "renders").Replace('\\', '/').Trim('/');
        string relative = (folder.Length == 0 ? name : folder + "/" + name) + "." + format;
        if (relative.Split('/').Any(part => part is "" or "." or "..") || ProjectPath.IsPrivate(relative, anyDepth: true) ||
            HasProjectLink(s.Fs, s.Root, relative))
        {
            throw new AmpleException("AMP5285", "The target must be a normal project folder.");
        }
        string full = ProjectPath.Resolve(s.Fs, s.Root, relative);
        if (s.Fs.FileExists(full) || s.Fs.DirectoryExists(full)) throw new AmpleException("AMP5243", $"There is already a file called {relative}.");
        string built = string.Empty;
        string[] parts = relative.Split('/');
        for (int i = 0; i < parts.Length - 1; i++)
        {
            built = built.Length == 0 ? parts[i] : built + "/" + parts[i];
            if (!s.Fs.DirectoryExists(ProjectPath.Resolve(s.Fs, s.Root, built))) await s.Bus.ExecuteAsync(new CreateFolderCommand(built), c.RequestAborted).ConfigureAwait(false);
        }

        byte[] bytes;
        string encoder = "none";
        if (format == "mp3")
        {
            (bytes, encoder) = await EncodeMp3Async(new MemoryStream(await WavAsync().ConfigureAwait(false)), c.RequestAborted).ConfigureAwait(false);
        }
        else
        {
            bytes = await WavAsync().ConfigureAwait(false);
        }

        await s.Bus.ExecuteAsync(new ImportFileCommand(relative, bytes), c.RequestAborted).ConfigureAwait(false);
        events.Publish("files.changed", new { paths = new[] { relative } });
        return Ok(new { path = relative, format, encoder, sizeBytes = bytes.Length, sha256 = Convert.ToHexStringLower(System.Security.Cryptography.SHA256.HashData(bytes)) });
    }

    /// <summary>Min and max pairs of the audio of a take. (GET /api/takes/{id}/peaks)</summary>
    /// <param name="s">The project.</param>
    /// <param name="id">The id.</param>
    /// <param name="c">The request.</param>
    /// <returns>The answer.</returns>
    internal static IResult Peaks(ProjectSession s, string id, HttpContext c)
    {
        TakeRead r = s.Bank.ReadTake(s.Bank.ResolveTakeId(id));
        string role = c.Request.Query["role"].ToString();
        string audio = (role.Length > 0
                ? r.Take.Data.FirstOrDefault(d => d.Role == role)?.DataId ?? throw new AmpleException("AMP5243", $"This take has no output named \"{role}\".")
                : AudioDataId(s, r.Take))
            ?? throw new AmpleException("AMP5243", "This take has no audio.");
        int points = int.TryParse(c.Request.Query["points"], System.Globalization.NumberStyles.None, System.Globalization.CultureInfo.InvariantCulture, out int p) ? Math.Clamp(p, 16, 4000) : 800;
        object peaks = CachedPeaks($"{audio}:{points}", _ => PeaksFromDiskOrCompute(s, audio, points));
        return Ok(new { take = r.Take.TakeId, dataId = audio, peaks });
    }

    /// <summary>The curve of a control take, cut down to a number of values. (GET /api/takes/{id}/control)</summary>
    /// <param name="s">The project.</param>
    /// <param name="id">The id.</param>
    /// <param name="c">The request.</param>
    /// <returns>The answer.</returns>
    internal static IResult Control(ProjectSession s, string id, HttpContext c)
    {
        TakeRead r = s.Bank.ReadTake(s.Bank.ResolveTakeId(id));
        string role = c.Request.Query["role"].ToString();
        TakeDataRef data = (role.Length > 0 ? r.Take.Data.FirstOrDefault(d => d.Role == role) : r.Take.Data.FirstOrDefault(d => d.Role == "level"))
            ?? throw new AmpleException("AMP5243", "This take has no control output.");
        using Stream stream = s.Bank.OpenData(data.DataId);
        using MemoryStream bytes = new();
        stream.CopyTo(bytes);
        if (!Ample.Audio.Engine.ControlCurve.IsControl(bytes.ToArray())) throw new AmpleException("AMP5243", "This take is not a control.");
        Ample.Audio.Engine.ControlCurve curve = Ample.Audio.Engine.ControlCurve.Decode(bytes.ToArray());
        int points = int.TryParse(c.Request.Query["points"], System.Globalization.NumberStyles.None, System.Globalization.CultureInfo.InvariantCulture, out int p) ? Math.Clamp(p, 16, 4000) : 600;
        int step = Math.Max(1, (int)Math.Ceiling(curve.Values.Length / (double)points));
        int[] values = [.. Enumerable.Range(0, (curve.Values.Length + step - 1) / step).Select(i => curve.Values[Math.Min(curve.Values.Length - 1, i * step)])];
        return Ok(new { take = r.Take.TakeId, firstBar = curve.FirstBar, unit = curve.Unit, rate = Ample.Audio.Engine.ControlCurve.Rate / step, count = curve.Values.Length, values });
    }

    /// <summary>A stored plan (the complete recipe). (GET /api/plans/{id})</summary>
    /// <param name="s">The project.</param>
    /// <param name="id">The id.</param>
    /// <returns>The answer.</returns>
    internal static IResult Plan(ProjectSession s, string id)
    {
        return Ok(JsonDocument.Parse(s.Bank.GetPlan(id).CanonicalJson).RootElement);
    }
}
