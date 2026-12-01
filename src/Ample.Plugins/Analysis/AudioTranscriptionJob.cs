using System.Text.Json;
using Ample.Audio.Engine;
using Ample.Audio.IO;
using Ample.Audio.Midi;
using Ample.Core.Abstractions;

namespace Ample.Plugins.Analysis;

/// <summary>One artifact of a separation: its path under the job's out folder (forward slashes) and its type.</summary>
/// <param name="Path">The path under <c>out/</c>.</param>
/// <param name="ContentType"><c>audio/wav</c> or <c>audio/midi</c>.</param>
public sealed record StoredAudioTranscriptionFile(string Path, string ContentType);

/// <summary>A finished separation as it is kept in <c>.ample/transcriptions/&lt;id&gt;/result.json</c> (the server's own format, read by the web).</summary>
/// <param name="Id">The job id (32 hexadecimal characters).</param>
/// <param name="ResultJson">What the route said (provider, model, notes).</param>
/// <param name="Files">The artifacts by role (at least <c>vocals</c> and <c>backing</c>).</param>
public sealed record StoredAudioTranscription(string Id, string ResultJson, SortedDictionary<string, StoredAudioTranscriptionFile> Files);

/// <summary>
/// Separate audio and transcribe (R5): the one job that the server route <c>POST /api/audio/transcriptions</c> and the native Studio both run. It makes the job
/// folder under the project's <c>.ample/transcriptions</c> with a lease, lets the caller write the input, checks it as a bounded WAV, runs the route (a local
/// analysis plugin from the installed plugin folders, or the machine's Faer connection), checks every artifact (inside the out folder, an aligned bounded WAV
/// or a valid MIDI, unique paths, vocals and backing present, sizes), and writes <c>result.json</c>. A failure removes the job folder. No program is named by
/// the project: the plugin comes from the installed folders, Faer from the machine's profile.
/// </summary>
public static class AudioTranscriptionJob
{
    /// <summary>The largest input.</summary>
    public const long MaxAudioBytes = 128L * 1024 * 1024;

    /// <summary>The longest input.</summary>
    public const int MaxSeconds = 600;

    private static readonly JsonSerializerOptions Web = new(JsonSerializerDefaults.Web);

    /// <summary>The installed plugin folders of this machine (the AMPLE folder and the user's own), never a folder of a project.</summary>
    /// <param name="ampleRoot">The AMPLE folder of this installation.</param>
    /// <returns>The folders.</returns>
    public static string[] InstalledPluginFolders(string ampleRoot) =>
        [Path.Combine(ampleRoot, "plugins"), Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Ample", "plugins")];

    /// <summary>The local analysis plugins that offer transcription and need no network.</summary>
    /// <param name="ampleRoot">The AMPLE folder of this installation.</param>
    /// <returns>The plugins.</returns>
    public static IReadOnlyList<DiscoveredPlugin> LocalPlugins(string ampleRoot)
    {
        (IReadOnlyList<DiscoveredPlugin> plugins, _) = PluginHost.Discover(InstalledPluginFolders(ampleRoot));
        return [.. plugins.Where(p => p.Manifest.Kind == "analysis" && p.Manifest.Analyses?.Contains("transcription", StringComparer.Ordinal) == true && !p.Manifest.Needs.Network)];
    }

    /// <summary>
    /// Runs a local analysis plugin for a job: refused when it needs the network; the GPU is used unless the options say <c>computeDevice: cpu</c>, and only with the
    /// person's consent (<paramref name="allowGpu"/>).
    /// </summary>
    /// <param name="host">The plugin host.</param>
    /// <param name="plugin">The plugin (from <see cref="LocalPlugins"/>).</param>
    /// <param name="job">The job.</param>
    /// <param name="allowGpu">Whether the person allowed the GPU.</param>
    /// <param name="cancellationToken">Stops the plugin.</param>
    /// <returns>The result.</returns>
    public static Task<AnalysisPluginResult> RunLocalAsync(PluginHost host, DiscoveredPlugin plugin, AnalysisJob job, bool allowGpu, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(host);
        ArgumentNullException.ThrowIfNull(plugin);
        ArgumentNullException.ThrowIfNull(job);
        if (plugin.Manifest.Needs.Network) throw new AmpleException("AMP5340", "Audio transcription plugins that need network access are not allowed.");
        using JsonDocument options = JsonDocument.Parse(string.IsNullOrWhiteSpace(job.OptionsJson) ? "{}" : job.OptionsJson);
        bool useGpu = options.RootElement.ValueKind != JsonValueKind.Object || !options.RootElement.TryGetProperty("computeDevice", out JsonElement device)
            || device.ValueKind != JsonValueKind.String || device.GetString() != "cpu";
        DiscoveredPlugin selectedPlugin = plugin with { Manifest = plugin.Manifest with { Needs = plugin.Manifest.Needs with { Gpu = useGpu } } };
        return host.AnalyzeWithOutputsAsync(selectedPlugin, job, question => !useGpu || allowGpu, true, cancellationToken);
    }

    /// <summary>Runs one job.</summary>
    /// <param name="projectRoot">The project.</param>
    /// <param name="id">The job id (32 hexadecimal characters, as <c>Guid.ToString("N")</c>).</param>
    /// <param name="writeInput">Writes the input WAV to the path it is given (the file must not exist yet).</param>
    /// <param name="run">The route: the job, the input path and what it is.</param>
    /// <param name="optionsJson">The options of the route (a JSON object).</param>
    /// <param name="progress">Gets the progress, or null.</param>
    /// <param name="cancellationToken">Stops the job; its folder is removed.</param>
    /// <returns>What was kept.</returns>
    public static async Task<StoredAudioTranscription> RunAsync(
        string projectRoot,
        string id,
        Func<string, CancellationToken, Task> writeInput,
        Func<AnalysisJob, string, AudioInputInfo, CancellationToken, Task<AnalysisPluginResult>> run,
        string optionsJson,
        Action<ProgressReport>? progress,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(writeInput);
        ArgumentNullException.ThrowIfNull(run);
        if (!Guid.TryParseExact(id, "N", out _) || id.Length != 32) throw new AmpleException("AMP5344", "The transcription job id is invalid.");
        string transcriptionRoot = Path.Combine(projectRoot, ".ample", "transcriptions");
        Directory.CreateDirectory(transcriptionRoot);
        string jobFolder = Path.Combine(transcriptionRoot, id);
        string leasePath = Path.Combine(transcriptionRoot, id + ".running");
        string inputFolder = Path.Combine(jobFolder, "in");
        bool ownsJob = false;
        bool ownsLease = false;
        try
        {
            using FileStream lease = new(leasePath, FileMode.CreateNew, FileAccess.Write, FileShare.None);
            ownsLease = true;
            if (Directory.Exists(jobFolder)) throw new AmpleException("AMP5344", "The transcription job id is already in use.");
            Directory.CreateDirectory(jobFolder);
            ownsJob = true;
            Directory.CreateDirectory(inputFolder);
            string inputPath = Path.Combine(inputFolder, "audio.wav");
            await writeInput(inputPath, cancellationToken).ConfigureAwait(false);
            AudioInputInfo sourceInfo;
            try { sourceInfo = AudioInput.ValidateWav(inputPath, MaxAudioBytes, MaxSeconds); }
            catch (InvalidDataException ex) { throw new AmpleException("AMP5344", ex.Message); }
            AnalysisJob analysisJob = new(jobFolder, "transcription", optionsJson, TimeSpan.FromMinutes(30), progress);
            AnalysisPluginResult analysis = await run(analysisJob, inputPath, sourceInfo, cancellationToken).ConfigureAwait(false);
            SortedDictionary<string, StoredAudioTranscriptionFile> files = new(StringComparer.Ordinal);
            string outputFolder = Path.Combine(jobFolder, "out");
            foreach ((string role, string path) in analysis.Outputs)
            {
                // also where it really is: an artifact that is a link out of the folder is refused (ProjectPath.Physical)
                bool inside = ProjectPath.IsInside(outputFolder, path) && ProjectPath.IsPhysicallyInside(outputFolder, path);
                if (!inside) throw new AmpleException("AMP5272", "Transcription artifacts must be written under the job output folder.");
                string extension = Path.GetExtension(path).ToLowerInvariant();
                if (extension == ".wav")
                {
                    AudioInputInfo stem;
                    try { stem = AudioInput.ValidateWav(path, 512L * 1024 * 1024, MaxSeconds); }
                    catch (InvalidDataException ex) { throw new AmpleException("AMP5344", "An analysis stem is not a valid bounded WAV: " + ex.Message); }
                    if (stem.SampleRate != sourceInfo.SampleRate || stem.Frames != sourceInfo.Frames)
                        throw new AmpleException("AMP5344", "An analysis stem is not aligned to the source audio timeline.");
                }
                else if (extension is ".mid" or ".midi")
                {
                    FileInfo midiInfo = new(path);
                    if (midiInfo.Length > SmfLimits.Standard.MaxFileBytes) throw new AmpleException("AMP5344", "A transcription MIDI output exceeds its size limit.");
                    try { _ = SmfReader.Parse(await File.ReadAllBytesAsync(path, cancellationToken).ConfigureAwait(false), SmfLimits.Standard); }
                    catch (SmfFormatException ex) { throw new AmpleException("AMP5344", "A transcription MIDI output is invalid: " + ex.Message); }
                }
                else
                {
                    throw new AmpleException("AMP5344", "Analysis artifacts must be WAV audio or Standard MIDI files.");
                }

                string relative = Path.GetRelativePath(outputFolder, path).Replace('\\', '/');
                if (files.Values.Any(existing => string.Equals(existing.Path, relative, StringComparison.OrdinalIgnoreCase)))
                    throw new AmpleException("AMP5344", "Analysis artifact paths must be unique.");
                files.Add(role, new StoredAudioTranscriptionFile(relative, extension is ".mid" or ".midi" ? "audio/midi" : "audio/wav"));
            }

            if (!files.TryGetValue("vocals", out StoredAudioTranscriptionFile? vocals) || vocals.ContentType != "audio/wav"
                || !files.TryGetValue("backing", out StoredAudioTranscriptionFile? backing) || backing.ContentType != "audio/wav")
            {
                throw new AmpleException("AMP5344", "The analysis route must return aligned vocals and backing WAV stems.");
            }

            if (System.Text.Encoding.UTF8.GetByteCount(analysis.Json) > 8 * 1024 * 1024) throw new AmpleException("AMP5343", "The analysis metadata exceeds its size limit.");
            StoredAudioTranscription stored = new(id, analysis.Json, files);
            string storedJson = JsonSerializer.Serialize(stored, Web);
            if (System.Text.Encoding.UTF8.GetByteCount(storedJson) > 16 * 1024 * 1024) throw new AmpleException("AMP5343", "The completed transcription index exceeds its size limit.");
            await AtomicFile.WriteTextAsync(new PhysicalFileSystem(), Path.Combine(jobFolder, "result.json"), storedJson, cancellationToken).ConfigureAwait(false);
            return stored;
        }
        catch
        {
            if (ownsJob && Directory.Exists(jobFolder)) Directory.Delete(jobFolder, recursive: true);
            throw;
        }
        finally
        {
            if (ownsLease && File.Exists(leasePath)) File.Delete(leasePath);
        }
    }
}
