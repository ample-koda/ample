using System.Text.Json;
using Ample.Audio.IO;
using Ample.Core.Abstractions;
using Ample.Plugins;
using Ample.Plugins.Analysis;
using Ample.Storage.Projects;
using Microsoft.AspNetCore.Http;
using static Ample.Server.Routes;

namespace Ample.Server;

/// <summary>
/// The audio analysis routes (#2544, step 19): the local transcription of a WAV file, its provenance, the waveform summary and the streaming of its
/// artifacts, with the stored-result helpers. Routes.Declare keeps their registrations (the catalogue and openapi.json are made from those) and calls
/// these handlers.
/// </summary>
internal static class AnalysisApi
{
    /// <summary>Runs a local analysis plugin on bounded WAV audio and keeps its aligned stems and transcript. (POST /api/audio/transcriptions)</summary>
    /// <param name="s">The project.</param>
    /// <param name="c">The request.</param>
    /// <returns>The answer.</returns>
    internal static async Task<IResult> Transcribe(ProjectSession s, HttpContext c)
    {
        Microsoft.AspNetCore.Http.Features.IHttpMaxRequestBodySizeFeature? limit = c.Features.Get<Microsoft.AspNetCore.Http.Features.IHttpMaxRequestBodySizeFeature>();
        if (limit is { IsReadOnly: false }) limit.MaxRequestBodySize = MaxTranscriptionAudioBytes + 64 * 1024;
        if (c.Request.ContentLength > MaxTranscriptionAudioBytes + 64 * 1024) throw new AmpleException("AMP5344", "The audio upload exceeds its size limit.");
        IFormCollection form = await c.Request.ReadFormAsync(c.RequestAborted);
        IFormFile audio = form.Files.GetFile("audio") ?? throw new AmpleException("AMP5344", "Choose a WAV audio file to analyse.");
        if (audio.Length is < 44 or > MaxTranscriptionAudioBytes) throw new AmpleException("AMP5344", "The audio file is empty or exceeds its size limit.");
        string pluginId = form["plugin"].ToString();
        if (pluginId.Length is < 1 or > 64 || pluginId.Any(ch => !(char.IsAsciiLetterOrDigit(ch) || ch == '-'))) throw new AmpleException("AMP5344", "The local analysis plugin id is invalid.");
        string options = string.IsNullOrWhiteSpace(form["options"]) ? "{}" : form["options"].ToString();
        if (options.Length > 16 * 1024) throw new AmpleException("AMP5344", "The analysis options exceed their size limit.");
        using (JsonDocument parsedOptions = JsonDocument.Parse(options))
            if (parsedOptions.RootElement.ValueKind != JsonValueKind.Object) throw new AmpleException("AMP5344", "The analysis options must be a JSON object.");
        bool allowGpu = bool.TryParse(form["allowGpu"], out bool gpuConsent) && gpuConsent;
        bool remote = (await ProjectFile.LoadAsync(Path.Combine(s.Root, ProjectLayout.AmpleFolder, ProjectLayout.ProjectFile), c.RequestAborted)).Settings.Faer.Separation == "faer";
        if (remote != (pluginId == "faer")) throw new AmpleException("AMP5344", "Choose the analysis route configured for this project.");
        if (remote)
        {
            using JsonDocument remoteOptions = JsonDocument.Parse(options);
            if (remoteOptions.RootElement.EnumerateObject().Any()) throw new AmpleException("AMP5344", "Faer separation has no plugin options.");
        }
        DiscoveredPlugin? plugin = null;
        if (!remote)
        {
            (IReadOnlyList<DiscoveredPlugin> plugins, _) = PluginHost.Discover(InstalledPluginFolders(s.AmpleRoot));
            plugin = plugins.FirstOrDefault(item => item.Manifest.Id == pluginId && item.Manifest.Kind == "analysis"
                && item.Manifest.Analyses?.Contains("transcription", StringComparer.Ordinal) == true)
                ?? throw new AmpleException("AMP5344", "There is no local analysis plugin offering transcription.");
            if (plugin.Manifest.Needs.Network) throw new AmpleException("AMP5340", "Audio transcription plugins that need network access are not allowed.");
        }

        string requestedId = form["job"].ToString();
        string id = string.IsNullOrEmpty(requestedId) ? Guid.NewGuid().ToString("N") : requestedId;
        // R5: the job is the one the native Studio runs too (Ample.Plugins AudioTranscriptionJob): the same folder, checks and result.json
        StoredAudioTranscription done = await AudioTranscriptionJob.RunAsync(
            s.Root,
            id,
            async (inputPath, token) =>
            {
                await using (FileStream destination = new(inputPath, FileMode.CreateNew, FileAccess.Write, FileShare.None, 81920, FileOptions.Asynchronous | FileOptions.WriteThrough))
                    await audio.CopyToAsync(destination, token);
                if (new FileInfo(inputPath).Length != audio.Length) throw new AmpleException("AMP5344", "The uploaded audio length changed while it was being received.");
            },
            (analysisJob, inputPath, sourceInfo, token) => remote
                ? FaerSeparation.RunAsync(analysisJob, inputPath, sourceInfo, token)
                : s.AnalyzeTranscriptionAsync(plugin!, analysisJob, allowGpu, token),
            options,
            progress => s.Events.Publish("analysis.progress", new { job = id, progress.Fraction, progress.Step, progress.StepFraction }),
            c.RequestAborted);
        SortedDictionary<string, StoredTranscriptionFile> kept = new(StringComparer.Ordinal);
        foreach ((string role, StoredAudioTranscriptionFile file) in done.Files) kept.Add(role, new StoredTranscriptionFile(file.Path, file.ContentType));
        return Ok(TranscriptionView(new StoredTranscription(done.Id, done.ResultJson, kept)));
    }

    /// <summary>Returns local transcription provenance and URLs for its artifacts. (GET /api/audio/transcriptions/{id})</summary>
    /// <param name="s">The project.</param>
    /// <param name="id">The id.</param>
    /// <returns>The answer.</returns>
    internal static IResult Get(ProjectSession s, string id)
    {
        return Ok(TranscriptionView(ReadTranscription(s.Root, id)));
    }

    /// <summary>Returns a bounded waveform summary for a 16-bit source or stem WAV. (GET /api/audio/transcriptions/{id}/peaks)</summary>
    /// <param name="s">The project.</param>
    /// <param name="id">The id.</param>
    /// <param name="c">The request.</param>
    /// <returns>The answer.</returns>
    internal static IResult WaveformOf(ProjectSession s, string id, HttpContext c)
    {
        StoredTranscription result = ReadTranscription(s.Root, id);
        string role = string.IsNullOrEmpty(c.Request.Query["role"]) ? "source" : c.Request.Query["role"].ToString();
        string folder = Path.Combine(s.Root, ".ample", "transcriptions", id);
        string path;
        if (role == "source") path = Path.Combine(folder, "in", "audio.wav");
        else if (result.Files.TryGetValue(role, out StoredTranscriptionFile? artifact) && artifact.ContentType == "audio/wav")
        {
            string[] parts = artifact.Path.Split(['/', '\\']);
            if (Path.IsPathRooted(artifact.Path) || parts.Any(part => part is "" or "." or "..")) throw new AmpleException("AMP5344", "The stored transcription path is invalid.");
            // security-ok: parts checked above, IsInside and no link below
            path = Path.GetFullPath(Path.Combine(folder, "out", artifact.Path.Replace('/', Path.DirectorySeparatorChar)));
        }
        else throw new AmpleException("AMP5344", "There is no WAV artifact with that role.");
        string contentRoot = Path.Combine(folder, role == "source" ? "in" : "out");
        if (!ProjectPath.IsInside(contentRoot, path) || !File.Exists(path)) throw new AmpleException("AMP5344", "The transcription audio is missing.");
        RefuseLinks(path, folder);
        int points = int.TryParse(c.Request.Query["points"], System.Globalization.NumberStyles.None, System.Globalization.CultureInfo.InvariantCulture, out int value)
            ? Math.Clamp(value, 16, 4000)
            : 800;
        using FileStream stream = new(path, FileMode.Open, FileAccess.Read, FileShare.Read);
        return Ok(Peaks(stream, points));
    }

    /// <summary>Streams one completed transcription source, stem or MIDI artifact with byte ranges. (GET /api/audio/transcriptions/{id}/{role})</summary>
    /// <param name="s">The project.</param>
    /// <param name="id">The id.</param>
    /// <param name="role">The role.</param>
    /// <returns>The answer.</returns>
    internal static IResult Artifact(ProjectSession s, string id, string role)
    {
        StoredTranscription result = ReadTranscription(s.Root, id);
        string folder = Path.Combine(s.Root, ".ample", "transcriptions", id);
        string path, contentType, contentRoot;
        if (role == "source") (path, contentType, contentRoot) = (Path.Combine(folder, "in", "audio.wav"), "audio/wav", Path.Combine(folder, "in"));
        else if (result.Files.TryGetValue(role, out StoredTranscriptionFile? artifact))
        {
            contentRoot = Path.Combine(folder, "out");
            string[] parts = artifact.Path.Split(['/', '\\']);
            if (Path.IsPathRooted(artifact.Path) || parts.Any(part => part is "" or "." or "..")) throw new AmpleException("AMP5344", "The stored transcription path is invalid.");
            // security-ok: parts checked above, IsInside and no link below
            path = Path.GetFullPath(Path.Combine(contentRoot, artifact.Path.Replace('/', Path.DirectorySeparatorChar)));
            contentType = artifact.ContentType;
        }
        else throw new AmpleException("AMP5344", "There is no transcription artifact with that role.");
        if (!ProjectPath.IsInside(contentRoot, path) || !File.Exists(path)) throw new AmpleException("AMP5344", "The stored transcription artifact is missing.");
        RefuseLinks(path, folder);
        return Results.File(new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read), contentType, enableRangeProcessing: true);
    }

    private const long MaxTranscriptionAudioBytes = AudioTranscriptionJob.MaxAudioBytes;   // the length limit is the shared job's (R5)

    private sealed record StoredTranscriptionFile(string Path, string ContentType);

    private sealed record StoredTranscription(string Id, string ResultJson, SortedDictionary<string, StoredTranscriptionFile> Files);

    private static StoredTranscription ReadTranscription(string projectRoot, string id)
    {
        if (!Guid.TryParseExact(id, "N", out _) || id.Length != 32) throw new AmpleException("AMP5344", "The transcription id is invalid.");
        string folder = Path.Combine(projectRoot, ".ample", "transcriptions", id);
        string index = Path.Combine(folder, "result.json");
        if (!File.Exists(index) || new FileInfo(index).Length > 16L * 1024 * 1024) throw new AmpleException("AMP5344", "There is no completed audio transcription with that id.");
        RefuseLinks(index, folder);
        StoredTranscription? result;
        try { result = JsonSerializer.Deserialize<StoredTranscription>(File.ReadAllText(index), Web); }
        catch (JsonException) { throw new AmpleException("AMP5344", "The stored audio transcription is invalid."); }
        if (result?.Files is null || result.Id != id) throw new AmpleException("AMP5344", "The stored audio transcription is invalid.");
        SortedDictionary<string, StoredTranscriptionFile> typed = new(StringComparer.Ordinal);
        foreach ((string role, StoredTranscriptionFile file) in result.Files)
        {
            string path = file?.Path ?? string.Empty;
            string type = TypeOf(path) ?? throw new AmpleException("AMP5344", "The stored audio transcription names a file that is no WAV or MIDI file.");
            typed[role] = new StoredTranscriptionFile(path, type);
        }

        return result with { Files = typed };
    }

    // a project of somebody else can bring a link: the file, the folders above it and the folder of the transcription itself must be real, or files from outside
    // the project are shown. The folders above that one (.ample/transcriptions) are finding 185, which waits for a question to the person.
    private static void RefuseLinks(string path, string folder)
    {
        for (string? current = path; current is not null; current = current == folder ? null : Path.GetDirectoryName(current))
        {
            if ((File.GetAttributes(current) & FileAttributes.ReparsePoint) != 0) throw new AmpleException("AMP5344", "The stored transcription follows a link.");
        }
    }

    // result.json lies in the project, so what it says about a file is a claim: the type comes from the extension, and only audio and MIDI
    // are shown (a type of text/html made the browser run a page of the project as a page of AMPLE)
    private static string? TypeOf(string path) => Path.GetExtension(path).ToLowerInvariant() switch
    {
        ".wav" => "audio/wav",
        ".mid" or ".midi" => "audio/midi",
        _ => null,
    };

    private static object TranscriptionView(StoredTranscription result)
    {
        using JsonDocument source = JsonDocument.Parse(result.ResultJson);
        var sourceStem = new { role = "source", url = $"/api/audio/transcriptions/{result.Id}/source", contentType = "audio/wav" };
        return new
        {
            result.Id,
            result = source.RootElement.Clone(),
            stems = new[] { sourceStem }.Concat(result.Files.Select(item => new { role = item.Key, url = $"/api/audio/transcriptions/{result.Id}/{item.Key}", contentType = item.Value.ContentType })),
        };
    }
}
