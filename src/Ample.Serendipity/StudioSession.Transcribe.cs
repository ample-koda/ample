using System.IO;
using Ample.Audio.Engine;
using Ample.Core.Abstractions;
using Ample.Plugins;
using Ample.Plugins.Analysis;
using Ample.Storage.BlackBox;
using Ample.Storage.Projects;

namespace Ample.Serendipity;

/// <summary>Where a separation runs: the machine's Faer connection, or a local analysis plugin from the installed plugin folders.</summary>
/// <param name="Remote">True for Faer (the project setting chose it).</param>
/// <param name="Plugins">The local plugins that offer transcription (empty for Faer).</param>
public sealed record TranscriptionRoutes(bool Remote, IReadOnlyList<DiscoveredPlugin> Plugins);

/// <summary>
/// R5: separate audio and transcribe in the native Studio, with the server's own job (<see cref="AudioTranscriptionJob"/>): the same folder in
/// <c>.ample/transcriptions</c>, the same checks and the same <c>result.json</c>, so the web reads what the Studio made. The route is the project's setting (Faer)
/// or a plugin of the installed folders; nothing a project names is started. The stems can be copied into the project through the journal.
/// </summary>
public sealed partial class StudioSession
{
    /// <summary>The routes this project and machine offer (the project setting decides between Faer and the local plugins, as the server does).</summary>
    /// <param name="cancellationToken">Stops the read.</param>
    /// <returns>The routes.</returns>
    public async Task<TranscriptionRoutes> TranscriptionRoutesAsync(CancellationToken cancellationToken = default)
    {
        ProjectSettings settings = await ReadProjectSettingsAsync(cancellationToken).ConfigureAwait(false);
        bool remote = settings.Faer.Separation == "faer";
        return new TranscriptionRoutes(remote, remote ? [] : AudioTranscriptionJob.LocalPlugins(FindAmpleRoot()));
    }

    /// <summary>Separates a WAV the person chose into vocals and backing (and what the route adds), kept in the project's analysis cache.</summary>
    /// <param name="wav">The full path of the WAV (inside or outside the project: the person chose it; it is copied, never moved).</param>
    /// <param name="pluginId">The local plugin, or null for Faer.</param>
    /// <param name="optionsJson">The options of the plugin (a JSON object, at most 16 KB).</param>
    /// <param name="allowGpu">Whether the person allowed the GPU.</param>
    /// <param name="progress">Gets the progress.</param>
    /// <param name="cancellationToken">Stops the job (its folder is removed).</param>
    /// <returns>What was kept.</returns>
    public async Task<StoredAudioTranscription> TranscribeAsync(
        string wav, string? pluginId, string optionsJson, bool allowGpu, IProgress<ProgressReport>? progress, CancellationToken cancellationToken)
    {
        RefuseRemote();
        FileInfo source = new(wav);
        if (!source.Exists || !string.Equals(source.Extension, ".wav", StringComparison.OrdinalIgnoreCase)) throw new AmpleException("AMP5344", "Choose a WAV audio file to analyse.");
        if ((source.Attributes & FileAttributes.ReparsePoint) != 0) throw new AmpleException("AMP5344", "That WAV is a link: choose the file itself.");
        if (source.Length is < 44 or > AudioTranscriptionJob.MaxAudioBytes) throw new AmpleException("AMP5344", "The audio file is empty or exceeds its size limit.");
        string options = string.IsNullOrWhiteSpace(optionsJson) ? "{}" : optionsJson;
        if (options.Length > 16 * 1024) throw new AmpleException("AMP5344", "The analysis options exceed their size limit.");
        using (System.Text.Json.JsonDocument parsed = System.Text.Json.JsonDocument.Parse(options))
        {
            if (parsed.RootElement.ValueKind != System.Text.Json.JsonValueKind.Object) throw new AmpleException("AMP5344", "The analysis options must be a JSON object.");
            if (pluginId is null && parsed.RootElement.EnumerateObject().Any()) throw new AmpleException("AMP5344", "Faer separation has no plugin options.");
        }

        TranscriptionRoutes routes = await TranscriptionRoutesAsync(cancellationToken).ConfigureAwait(false);
        if (routes.Remote != (pluginId is null)) throw new AmpleException("AMP5344", "Choose the analysis route configured for this project.");
        DiscoveredPlugin? plugin = pluginId is null ? null : routes.Plugins.FirstOrDefault(p => p.Manifest.Id == pluginId)
            ?? throw new AmpleException("AMP5344", "There is no local analysis plugin offering transcription.");
        using PluginHost host = new();
        long length = source.Length;
        return await AudioTranscriptionJob.RunAsync(
            ProjectRoot,
            Guid.NewGuid().ToString("N"),
            async (inputPath, token) =>
            {
                await using FileStream from = new(source.FullName, FileMode.Open, FileAccess.Read, FileShare.Read);
                await using (FileStream to = new(inputPath, FileMode.CreateNew, FileAccess.Write, FileShare.None)) await from.CopyToAsync(to, token).ConfigureAwait(false);
                if (new FileInfo(inputPath).Length != length) throw new AmpleException("AMP5344", "The audio file changed while it was copied.");
            },
            (job, input, info, token) => plugin is null ? FaerSeparation.RunAsync(job, input, info, token) : AudioTranscriptionJob.RunLocalAsync(host, plugin, job, allowGpu, token),
            options,
            report => progress?.Report(report),
            cancellationToken).ConfigureAwait(false);
    }

    /// <summary>Copies the WAV stems of a finished separation into the project (assets/audio, a free name per stem), through the journal.</summary>
    /// <param name="result">The separation.</param>
    /// <param name="stem">The name the copies start with (made safe: letters, digits, '-' and '_').</param>
    /// <param name="cancellationToken">Cancels the copy.</param>
    /// <returns>The project paths of the copies.</returns>
    public async Task<IReadOnlyList<string>> KeepStemsAsync(StoredAudioTranscription result, string stem, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(result);
        RefuseRemote();
        if (!Guid.TryParseExact(result.Id, "N", out _) || result.Id.Length != 32) throw new AmpleException("AMP5344", "The transcription id is invalid.");
        string outFolder = Path.Combine(ProjectRoot, ".ample", "transcriptions", result.Id, "out");
        string safe = FileKinds.SafeStem(stem);
        List<(string Target, string Source)> copies = [];
        foreach ((string role, StoredAudioTranscriptionFile file) in result.Files.Where(f => f.Value.ContentType == "audio/wav"))
        {
            // the stored path is text from a file: a part that climbs or a rooted path is refused, and the place is checked to stay in the out folder
            string[] parts = file.Path.Split(['/', '\\']);
            if (Path.IsPathRooted(file.Path) || parts.Any(p => p is "" or "." or "..")) throw new AmpleException("AMP5344", "The stored transcription path is invalid.");
            // security-ok: parts checked above, IsInside and no link below
            string from = Path.GetFullPath(Path.Combine(outFolder, file.Path.Replace('/', Path.DirectorySeparatorChar)));
            if (!Ample.Audio.IO.ProjectPath.IsInside(outFolder, from) || !File.Exists(from) || (File.GetAttributes(from) & FileAttributes.ReparsePoint) != 0)
            {
                throw new AmpleException("AMP5344", "The transcription audio is missing.");
            }

            string roleName = FileKinds.SafeStem(role);
            string target = $"{safe}-{roleName}.wav";
            for (int n = 2; File.Exists(ProjectPathRules.Resolve(ProjectRoot, "assets/audio/" + target)); n++) target = $"{safe}-{roleName}-{n}.wav";   // never over a file
            copies.Add(("assets/audio/" + target, from));
        }

        await RunCommandsAsync(
            async bus =>
            {
                if (!Directory.Exists(ProjectPathRules.Resolve(ProjectRoot, "assets/audio")))
                {
                    if (!Directory.Exists(ProjectPathRules.Resolve(ProjectRoot, "assets"))) await bus.ExecuteAsync(new CreateFolderCommand("assets"), cancellationToken).ConfigureAwait(false);
                    await bus.ExecuteAsync(new CreateFolderCommand("assets/audio"), cancellationToken).ConfigureAwait(false);
                }

                foreach ((string target, string from) in copies)
                {
                    await bus.ExecuteAsync(new ImportFileCommand(target, await File.ReadAllBytesAsync(from, cancellationToken).ConfigureAwait(false)), cancellationToken).ConfigureAwait(false);
                }
            },
            cancellationToken).ConfigureAwait(false);
        RecordProject("Kept the stems of a separation: " + string.Join(", ", copies.Select(c => c.Target)));
        return [.. copies.Select(c => c.Target)];
    }
}
