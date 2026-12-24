using System.Globalization;
using System.Reflection;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Ample.Core.Abstractions;
using Ample.Storage.Quality;
using Ample.Storage.Takes;

namespace Ample.Plugins.Analysis;

/// <summary>Checks an analysis result against <c>spec/schema/analysis-&lt;kind&gt;.schema.json</c> (the small subset the other schemas use: type, enum, minimum, maximum, required, properties, items).</summary>
public static class AnalysisSchema
{
    /// <summary>Gets the problems of a result (empty when it fits).</summary>
    public static IReadOnlyList<string> Validate(string kind, string resultJson)
    {
        string name = $"analysis-{kind}.schema.json";
        using Stream? stream = Assembly.GetExecutingAssembly().GetManifestResourceStream(name);
        if (stream is null)
        {
            return [$"there is no schema for the analysis '{kind}'"];
        }

        using JsonDocument schema = JsonDocument.Parse(new StreamReader(stream).ReadToEnd());
        using JsonDocument value = JsonDocument.Parse(resultJson);
        List<string> problems = [];
        Check(value.RootElement, schema.RootElement, "result", problems);
        return problems;
    }

    private static void Check(JsonElement value, JsonElement schema, string where, List<string> problems)
    {
        if (schema.TryGetProperty("type", out JsonElement type))
        {
            string[] types = type.ValueKind == JsonValueKind.Array ? [.. type.EnumerateArray().Select(t => t.GetString()!)] : [type.GetString()!];
            if (!types.Any(t => TypeIs(value, t)))
            {
                problems.Add($"{where}: expected {string.Join(" or ", types)}, found {value.ValueKind.ToString().ToLowerInvariant()}");
                return;
            }
        }

        if (schema.TryGetProperty("enum", out JsonElement allowed) && !allowed.EnumerateArray().Any(a => a.GetRawText() == value.GetRawText()))
        {
            problems.Add($"{where}: {value.GetRawText()} is not one of {allowed.GetRawText()}");
        }

        if (value.ValueKind == JsonValueKind.Number)
        {
            double d = value.GetDouble();
            if (schema.TryGetProperty("minimum", out JsonElement min) && d < min.GetDouble())
            {
                problems.Add($"{where}: {d.ToString(CultureInfo.InvariantCulture)} is below {min.GetDouble().ToString(CultureInfo.InvariantCulture)}");
            }

            if (schema.TryGetProperty("maximum", out JsonElement max) && d > max.GetDouble())
            {
                problems.Add($"{where}: {d.ToString(CultureInfo.InvariantCulture)} is above {max.GetDouble().ToString(CultureInfo.InvariantCulture)}");
            }
        }

        if (value.ValueKind == JsonValueKind.Object)
        {
            if (schema.TryGetProperty("required", out JsonElement required))
            {
                problems.AddRange(required.EnumerateArray().Select(r => r.GetString()!).Where(r => !value.TryGetProperty(r, out _)).Select(r => $"{where}: missing \"{r}\""));
            }

            if (schema.TryGetProperty("properties", out JsonElement props))
            {
                foreach (JsonProperty p in value.EnumerateObject().Where(p => props.TryGetProperty(p.Name, out _)))
                {
                    Check(p.Value, props.GetProperty(p.Name), $"{where}.{p.Name}", problems);
                }
            }
        }

        if (value.ValueKind == JsonValueKind.Array && schema.TryGetProperty("items", out JsonElement items))
        {
            int i = 0;
            foreach (JsonElement item in value.EnumerateArray())
            {
                if (problems.Count > 20)
                {
                    break;
                }

                Check(item, items, $"{where}[{i++.ToString(CultureInfo.InvariantCulture)}]", problems);
            }
        }
    }

    private static bool TypeIs(JsonElement v, string type) => type switch
    {
        "object" => v.ValueKind == JsonValueKind.Object,
        "array" => v.ValueKind == JsonValueKind.Array,
        "string" => v.ValueKind == JsonValueKind.String,
        "number" => v.ValueKind == JsonValueKind.Number,
        "integer" => v.ValueKind == JsonValueKind.Number && v.TryGetInt64(out _),
        "boolean" => v.ValueKind is JsonValueKind.True or JsonValueKind.False,
        "null" => v.ValueKind == JsonValueKind.Null,
        _ => false,
    };
}

/// <summary>A stored analysis of a take.</summary>
/// <param name="TakeId">The take.</param>
/// <param name="Analyzer">The analyser id.</param>
/// <param name="Version">Its version.</param>
/// <param name="Key">The cache key (audio content, analyser, version, options).</param>
/// <param name="Json">The result.</param>
/// <param name="FromCache">True when it was found, not computed now.</param>
public sealed record AnalysisRecord(string TakeId, string Analyzer, string Version, string Key, string Json, bool FromCache);

/// <summary>How much one analysis may read and how long the audio may be; a server gives them, a command of the person on the own machine need not.</summary>
/// <param name="MaxBytes">The most bytes of WAV.</param>
/// <param name="MaxSeconds">The longest audio.</param>
public sealed record AnalysisLimits(long MaxBytes, int MaxSeconds);

/// <summary>
/// Runs analysers on takes and keeps the results next to the project (<c>.ample/analysis/</c>, one file per result named by its cache key, plus an
/// index that links results to takes). A result is computed once for the same audio, analyser, version and options; it never changes the take.
/// (The results are not stored as take data because the take bank counts data that no take owns as orphans.)
/// What is read back is not trusted (a project can come from somebody else): a name out of the index is only used when it is a cache key, a stored result must
/// be small and fit its schema (else it is worked out again), and a folder or file that is a link out of <c>.ample</c> is not used (security finding 146).
/// </summary>
public sealed class AnalysisService
{
    /// <summary>The largest stored result or index that is read back.</summary>
    public const long MaxResultBytes = 16L * 1024 * 1024;

    private static readonly JsonSerializerOptions Options = new() { WriteIndented = true, PropertyNamingPolicy = JsonNamingPolicy.CamelCase };
    private readonly Takebank bank;
    /// <summary>Gets or sets what runs when a result is checked and about to be kept (a test stops the analysis there).</summary>
    internal Action? BeforeKeep { get; set; }

    private readonly string projectRoot;
    private readonly string ampleFolder;
    private readonly string folder;
    private readonly IReadOnlyList<IAnalyzer> analyzers;

    /// <summary>Creates the service.</summary>
    public AnalysisService(Takebank bank, string projectRoot, IReadOnlyList<IAnalyzer>? analyzers = null)
    {
        this.bank = bank;
        this.projectRoot = projectRoot;
        ampleFolder = Path.Combine(projectRoot, ".ample");
        folder = Path.Combine(ampleFolder, "analysis");
        this.analyzers = analyzers ?? BuiltInAnalyzers.All;
    }

    /// <summary>Analyses a take (or returns the stored result).</summary>
    /// <param name="takeId">The take id, or the start of one.</param>
    /// <param name="analyzerId">The analyser.</param>
    /// <param name="optionsJson">Its options (a JSON object).</param>
    /// <param name="limits">The size and length limits, or null for none.</param>
    /// <param name="progress">Hears how far it is (0 to 1), or null.</param>
    /// <param name="cancellationToken">Stops the analysis; nothing is kept then.</param>
    /// <returns>The result.</returns>
    /// <exception cref="AmpleException">AMP5341 for an unknown analyser, AMP5342 for a take without readable audio,
    /// AMP5343 for a result that does not fit its schema, AMP5346 for audio over the limits.</exception>
    public AnalysisRecord Analyze(
        string takeId,
        string analyzerId,
        string optionsJson = "{}",
        AnalysisLimits? limits = null,
        Action<double>? progress = null,
        CancellationToken cancellationToken = default)
    {
        IAnalyzer analyzer = analyzers.FirstOrDefault(a => string.Equals(a.Id, analyzerId, StringComparison.OrdinalIgnoreCase))
            ?? throw new AmpleException("AMP5341", $"There is no analyser '{analyzerId}'. Known: {string.Join(", ", analyzers.Select(a => a.Id))}.");
        (string take, string dataId) = AudioOf(takeId);
        // before the kept result: audio over the limits is refused whether or not somebody (the CLI has no limits) analysed it before
        byte[]? audio = limits is null ? null : ReadAudio(dataId, limits, cancellationToken);
        string key = Key(dataId, analyzer.Id, analyzer.Version, optionsJson);
        if (Stored(key, analyzer.Id) is { } stored)
        {
            cancellationToken.ThrowIfCancellationRequested();
            Link(take, analyzer.Id, analyzer.Version, key);
            return new AnalysisRecord(take, analyzer.Id, analyzer.Version, key, stored, true);
        }

        float[][] channels;
        int rate;
        try
        {
            (channels, rate) = AudioAnalysis.ReadChannels(audio ?? ReadAudio(dataId, null, cancellationToken));
        }
        catch (InvalidDataException ex)
        {
            throw new AmpleException("AMP5342", "The audio of this take cannot be analysed: " + ex.Message);
        }

        cancellationToken.ThrowIfCancellationRequested();
        AnalysisInput input = new(AudioAnalysis.Mix(channels), rate, optionsJson) { Channels = channels, Cancel = cancellationToken, Progress = progress };
        string json = analyzer.Analyze(input);
        IReadOnlyList<string> problems = AnalysisSchema.Validate(analyzer.Id, json);
        if (problems.Count > 0)
        {
            throw new AmpleException("AMP5343", $"The analyser '{analyzer.Id}' gave a result that does not fit its schema: {problems[0]}");
        }

        KeepUnlessStopped(take, analyzer.Id, analyzer.Version, key, json, cancellationToken);
        return new AnalysisRecord(take, analyzer.Id, analyzer.Version, key, json, false);
    }

    /// <summary>
    /// Analyses a take with an installed analysis plugin that the person approved for this project (<see cref="AnalysisPlugins"/>); nothing is started otherwise.
    /// The plugin gets a copy of the audio in a job folder of its own, which is removed afterwards.
    /// </summary>
    /// <param name="host">The plugin host.</param>
    /// <param name="plugin">The plugin, from <see cref="AnalysisPlugins.Installed"/>.</param>
    /// <param name="takeId">The take id, or the start of one.</param>
    /// <param name="kind">The analysis, one of <see cref="AnalysisPlugins.Kinds"/>.</param>
    /// <param name="optionsJson">Its options (a JSON object).</param>
    /// <param name="limits">The size and length limits.</param>
    /// <param name="timeout">How long the plugin may take.</param>
    /// <param name="progress">Hears how far it is (0 to 1), or null.</param>
    /// <param name="cancellationToken">Stops the plugin process.</param>
    /// <param name="approvals">The file of the approvals, or null for the one of this machine.</param>
    /// <returns>The result.</returns>
    /// <exception cref="AmpleException">AMP5340 when it needs the network, AMP5348 when nobody approved it for this project, and the codes of <see cref="Analyze"/>.</exception>
    public async Task<AnalysisRecord> AnalyzeWithPluginAsync(
        PluginHost host,
        DiscoveredPlugin plugin,
        string takeId,
        string kind,
        string optionsJson,
        AnalysisLimits limits,
        TimeSpan timeout,
        Action<double>? progress,
        CancellationToken cancellationToken,
        string? approvals = null)
    {
        ArgumentNullException.ThrowIfNull(host);
        ArgumentNullException.ThrowIfNull(plugin);
        ArgumentNullException.ThrowIfNull(limits);
        string id = plugin.Manifest.Id;
        if (!AnalysisPlugins.Offers(plugin.Manifest, kind)) throw new AmpleException("AMP5344", $"The plugin '{id}' does not offer the analysis '{kind}'.");
        MachineRequest request = AnalysisPlugins.RequireApproved(projectRoot, plugin, approvals);
        (string take, string dataId) = AudioOf(takeId);
        byte[] audio = ReadAudio(dataId, limits, cancellationToken);   // before the kept result, as in Analyze
        string name = "plugin:" + id;
        string key = Key(dataId, name + ":" + kind, request.Hash, optionsJson);
        if (Stored(key, kind) is { } stored) return new AnalysisRecord(take, name, plugin.Manifest.Version, key, stored, true);
        cancellationToken.ThrowIfCancellationRequested();
        string job = Inside(Path.Combine(ampleFolder, "tmp", "analysis-" + Guid.NewGuid().ToString("N")));
        Directory.CreateDirectory(Path.Combine(job, "in"));
        try
        {
            await File.WriteAllBytesAsync(Path.Combine(job, "in", "audio.wav"), audio, cancellationToken).ConfigureAwait(false);
            audio = [];   // the plugin reads its copy
            // the approval names the GPU, so the host's question is answered by it; the network was refused above
            AnalysisJob work = new(job, kind, optionsJson, timeout, p => progress?.Invoke(Math.Clamp(p.Fraction ?? 0, 0, 1)));
            // the host refuses an answer that does not fit the schema of the analysis (AMP5343), so what comes back here may be kept
            string json = await host.AnalyzeAsync(plugin, work, _ => true, cancellationToken).ConfigureAwait(false);
            if (Encoding.UTF8.GetByteCount(json) > MaxResultBytes) throw new AmpleException("AMP5343", $"The result of the plugin '{id}' exceeds its size limit.");
            KeepUnlessStopped(take, name, plugin.Manifest.Version, key, json, cancellationToken);
            return new AnalysisRecord(take, name, plugin.Manifest.Version, key, json, false);
        }
        finally
        {
            try
            {
                Directory.Delete(job, recursive: true);
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                // a file the stopped plugin still holds: .ample/tmp is cleaned up with the storage
            }
        }
    }

    /// <summary>The analyses linked to a take whose stored result is still there and whole.</summary>
    public IReadOnlyList<AnalysisRecord> ForTake(string takeId)
    {
        string resolved = bank.ResolveTakeId(takeId);
        List<AnalysisRecord> found = [];
        foreach (IndexEntry e in ReadIndex().Where(e => e.TakeId == resolved))
        {
            if (BuiltInAnalyzers.Find(e.Analyzer) is null && !analyzers.Any(a => a.Id == e.Analyzer)) continue;   // a result of a plugin has no kind in the index
            if (Stored(e.Key, e.Analyzer) is { } json) found.Add(new AnalysisRecord(e.TakeId, e.Analyzer, e.Version, e.Key, json, true));
        }

        return found;
    }

    /// <summary>Whether a text is a cache key: 32 lower-case hex digits and nothing else, so it can be a file name.</summary>
    internal static bool IsKey(string? key) => key is { Length: 32 } && key.All(char.IsAsciiHexDigitLower);

    private static string Key(string dataId, string analyzer, string version, string optionsJson)
    {
        using JsonDocument options = JsonDocument.Parse(string.IsNullOrWhiteSpace(optionsJson) ? "{}" : optionsJson);
        string canonical = JsonSerializer.Serialize(
            options.RootElement.EnumerateObject().OrderBy(p => p.Name, StringComparer.Ordinal).ToDictionary(p => p.Name, p => p.Value.GetRawText()));
        return Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes($"{dataId}|{analyzer}|{version}|{canonical}")))[..32];
    }

    private (string TakeId, string DataId) AudioOf(string takeId)
    {
        TakeRecord take = bank.GetTake(bank.ResolveTakeId(takeId));
        return (take.TakeId, QualityService.AudioDataId(take) ?? throw new AmpleException("AMP5342", "This take has no audio to analyse."));
    }

    // the bytes are counted while they are read: a take on disk can be compressed, so its size there says nothing
    private byte[] ReadAudio(string dataId, AnalysisLimits? limits, CancellationToken cancellationToken)
    {
        using Stream data = bank.OpenData(dataId);
        using MemoryStream all = new();
        byte[] buffer = new byte[1024 * 1024];
        int read;
        while ((read = data.Read(buffer)) > 0)
        {
            cancellationToken.ThrowIfCancellationRequested();
            if (limits is not null && all.Length + read > limits.MaxBytes) throw TooLarge(limits);
            all.Write(buffer, 0, read);
        }

        if (limits is not null)
        {
            try
            {
                AudioInputInfo info = AudioInput.ValidateWav(all, limits.MaxBytes, int.MaxValue);
                if (info.Frames > (long)info.SampleRate * limits.MaxSeconds) throw TooLarge(limits);
            }
            catch (InvalidDataException ex)
            {
                throw new AmpleException("AMP5342", "The audio of this take cannot be analysed: " + ex.Message);
            }
        }

        return all.ToArray();
    }

    private static AmpleException TooLarge(AnalysisLimits limits) => new(
        "AMP5346",
        $"This take is too long to analyse here: at most {limits.MaxSeconds / 60} minutes and {limits.MaxBytes / (1024 * 1024)} MB of audio.");

    private string Inside(string path)
    {
        if (!Ample.Audio.IO.ProjectPath.IsPhysicallyInside(ampleFolder, path))
        {
            throw new AmpleException("AMP5203", $"{Path.GetRelativePath(projectRoot, path).Replace('\\', '/')} is a link that leads out of the private folder of the project.");
        }

        return path;
    }

    private string? ReadBounded(string file)
    {
        try
        {
            return File.Exists(Inside(file)) ? Ample.Audio.IO.ProjectPath.ReadImportText(file, MaxResultBytes) : null;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return null;
        }
    }

    // a stored result that is damaged, too large or changed by hand is not an answer: it is worked out again
    private string? Stored(string key, string kind)
    {
        if (!IsKey(key) || ReadBounded(Path.Combine(folder, key + ".json")) is not { Length: > 0 } json) return null;
        try
        {
            return AnalysisSchema.Validate(kind, json).Count == 0 ? json : null;
        }
        catch (JsonException)
        {
            return null;
        }
    }

    // the last look at the stop: a result is kept whole (its file and its link) or not at all
    private void KeepUnlessStopped(string takeId, string analyzer, string version, string key, string json, CancellationToken cancellationToken)
    {
        BeforeKeep?.Invoke();
        cancellationToken.ThrowIfCancellationRequested();
        Keep(takeId, analyzer, version, key, json);
    }

    private void Keep(string takeId, string analyzer, string version, string key, string json)
    {
        string file = Inside(Path.Combine(folder, key + ".json"));
        Directory.CreateDirectory(folder);
        Ample.Audio.IO.AtomicFile.ReplaceText(file, json);
        Link(takeId, analyzer, version, key);
    }

    private List<IndexEntry> ReadIndex()
    {
        if (ReadBounded(Path.Combine(folder, "index.json")) is not { Length: > 0 } text) return [];
        try
        {
            return [.. (JsonSerializer.Deserialize<List<IndexEntry?>>(text, Options) ?? []).OfType<IndexEntry>().Where(e => IsKey(e.Key))];
        }
        catch (JsonException)
        {
            return [];   // a damaged index only loses the links; the results are found by their key
        }
    }

    private void Link(string takeId, string analyzer, string version, string key)
    {
        List<IndexEntry> entries = ReadIndex();
        if (entries.Any(e => e.TakeId == takeId && e.Key == key))
        {
            return;
        }

        entries.Add(new IndexEntry(takeId, analyzer, version, key));
        string index = Inside(Path.Combine(folder, "index.json"));
        Directory.CreateDirectory(folder);
        Ample.Audio.IO.AtomicFile.ReplaceText(index, JsonSerializer.Serialize(entries, Options) + "\n");
    }

    private sealed record IndexEntry(string TakeId, string Analyzer, string Version, string Key);
}
