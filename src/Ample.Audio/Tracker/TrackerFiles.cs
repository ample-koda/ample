using System.Security.Cryptography;
using System.Text;
using Ample.Audio.Engine;
using Ample.Core.Abstractions;
using Ample.Language;
using Ample.Tracker;

namespace Ample.Audio.Tracker;

/// <summary>
/// The music of a tracker block: which files it reads, and the module they make. The one way to it for Build, the live twins, Pulse, the checks and the editors, so all of them
/// play and show the same module. What was read is kept (<see cref="TrackerModuleCache"/>) and shared.
/// </summary>
public static class TrackerFiles
{
    /// <summary>The files a block reads that are there, as full paths: the music and its samples.</summary>
    /// <param name="projectRoot">The folder of the project.</param>
    /// <param name="ampleRoot">The folder of the shipped files, or null; a tracker reads none of them, the parameter keeps the call that of the other blocks.</param>
    /// <param name="block">The block.</param>
    /// <param name="token">Ends the wait with an <see cref="OperationCanceledException"/>; none for a key or a choice of a render that asks without one.</param>
    /// <returns>The files.</returns>
    public static IReadOnlyList<string> Of(string projectRoot, string? ampleRoot, BlockNode block, CancellationToken token = default)
    {
        ArgumentNullException.ThrowIfNull(block);
        _ = ampleRoot;
        try
        {
            TrackerLoadResult result = TryLoad(BuildFiles.Of(projectRoot, ampleRoot), block, TrackerLimits.Default, token);
            return [.. result.Files.Select(f => f.Full).Concat(States(projectRoot, block)).Distinct(StringComparer.Ordinal)];
        }
        catch (Exception ex) when (ex is AmpleException or IOException or UnauthorizedAccessException)
        {
            return [];   // the renderer says what is wrong
        }
    }

    // the settings that the block keeps for a plugin of the module (state sha256:...): files of the project, named by their hash
    private static IEnumerable<string> States(string projectRoot, BlockNode block) => block.Sections
        .Where(s => s.Kind == "plugin")
        .Select(s => Comments.WithoutTrailing(s.Parameters.LastOrDefault(p => p.Name == "state")?.Value ?? string.Empty).Trim().Trim('"').Trim())
        .Select(id => PluginBlobs.HexOf(id))
        .OfType<string>()
        .Select(hex => EngineFiles.Resolve(projectRoot, AmpleBin.PathOf(hex)))
        .Where(File.Exists);

    /// <summary>Loads the music of a block of a project.</summary>
    /// <param name="projectRoot">The folder of the project.</param>
    /// <param name="ampleRoot">The folder of the shipped files, or null.</param>
    /// <param name="block">The block.</param>
    /// <param name="limits">What it may cost.</param>
    /// <param name="token">Ends the wait; the load goes on for another caller that wants the same music.</param>
    /// <returns>The music.</returns>
    /// <exception cref="AmpleException">AMP5810, or the code of a refused path.</exception>
    public static TrackerLoaded Load(string projectRoot, string? ampleRoot, BlockNode block, TrackerLimits limits, CancellationToken token) =>
        Load(BuildFiles.Of(projectRoot, ampleRoot), block, limits, token);

    /// <summary>Loads the music of a block from the files of a build.</summary>
    /// <param name="files">The files.</param>
    /// <param name="block">The block.</param>
    /// <param name="limits">What it may cost.</param>
    /// <param name="token">Ends the wait.</param>
    /// <returns>The music.</returns>
    /// <exception cref="AmpleException">AMP5810, or the code of a refused path.</exception>
    public static TrackerLoaded Load(BuildFiles files, BlockNode block, TrackerLimits limits, CancellationToken token)
    {
        TrackerLoadResult result = TryLoad(files, block, limits, token);
        return result.Loaded ?? throw new AmpleException(AmpleException.RuntimeCodeOr(result.Code ?? string.Empty, "AMP5810"), result.Message ?? "The tracker music cannot be read.");
    }

    /// <summary>Loads the music of a block and gives every issue, also when there is no music.</summary>
    /// <param name="files">The files.</param>
    /// <param name="block">The block.</param>
    /// <param name="limits">What it may cost.</param>
    /// <param name="token">Ends the wait.</param>
    /// <returns>The music or the reason.</returns>
    public static TrackerLoadResult TryLoad(BuildFiles files, BlockNode block, TrackerLimits limits, CancellationToken token)
    {
        ArgumentNullException.ThrowIfNull(files);
        ArgumentNullException.ThrowIfNull(block);
        ArgumentNullException.ThrowIfNull(limits);
        TrackerFileReader reader = TrackerFileReader.Of(files);
        string source = Value(block, "source", raw: true), file = Value(block, "file"), samples = Value(block, "samples");
        try
        {
            if (source.Trim().Length > 0)
            {
                return Text(reader, source, string.Empty, samples.Length > 0 ? samples : TrackerPaths.SamplesOf(block.Name), block.NoteContext, null, limits, token);
            }

            if (file.Length == 0) return Refused("AMP5810", $"\"{block.Name}\" has no music: write file or source.");
            if (TrackerPaths.Beside(string.Empty, file) is not { } path) throw new AmpleException("AMP5201", $"\"{file}\" is not a path inside the project.");
            if (samples.Length == 0) samples = TrackerPaths.SamplesOf(path);
            return Main(reader, path, samples, block.NoteContext, limits, token);
        }
        catch (AmpleException ex)
        {
            return Refused(ex.DiagnosticCode, ex.Message);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return Refused("AMP5810", $"The files of \"{block.Name}\" cannot be read: {ex.Message}");
        }
    }

    /// <summary>Loads a tracker file that no block names (the editors, the commands, an import).</summary>
    /// <param name="files">The files.</param>
    /// <param name="path">The path in the project.</param>
    /// <param name="context">What fill lines are evaluated with, or null for a file on its own.</param>
    /// <param name="limits">What it may cost.</param>
    /// <param name="token">Ends the wait.</param>
    /// <returns>The music or the reason.</returns>
    public static TrackerLoadResult TryLoadFile(BuildFiles files, string path, Func<NotePipeline.Context>? context, TrackerLimits limits, CancellationToken token)
    {
        ArgumentNullException.ThrowIfNull(path);
        ArgumentNullException.ThrowIfNull(limits);
        try
        {
            string safe = TrackerPaths.Beside(string.Empty, path) ?? throw new AmpleException("AMP5201", $"\"{path}\" is not a path inside the project.");
            return Main(TrackerFileReader.Of(files), safe, TrackerPaths.SamplesOf(safe), context, limits, token);
        }
        catch (AmpleException ex)
        {
            return Refused(ex.DiagnosticCode, ex.Message);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return Refused("AMP5810", $"\"{path}\" cannot be read: {ex.Message}");
        }
    }

    /// <summary>Loads a text that is not saved yet (an editor), with the samples of its project.</summary>
    /// <param name="files">The files.</param>
    /// <param name="text">The text.</param>
    /// <param name="textFolder">The folder in the project that sample paths are read from first; empty for a text in a song.</param>
    /// <param name="samplesFolder">The folder of outside samples.</param>
    /// <param name="context">What fill lines are evaluated with, or null.</param>
    /// <param name="limits">What it may cost.</param>
    /// <param name="token">Ends the wait.</param>
    /// <returns>The music or the reason.</returns>
    public static TrackerLoadResult TryLoadText(
        BuildFiles files, string text, string textFolder, string samplesFolder, Func<NotePipeline.Context>? context, TrackerLimits limits, CancellationToken token)
    {
        ArgumentNullException.ThrowIfNull(text);
        ArgumentNullException.ThrowIfNull(limits);
        try
        {
            return Text(TrackerFileReader.Of(files), text, textFolder, samplesFolder, context, null, limits, token);
        }
        catch (AmpleException ex)
        {
            return Refused(ex.DiagnosticCode, ex.Message);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return Refused("AMP5810", $"The samples cannot be read: {ex.Message}");
        }
    }

    /// <summary>What gives the parser and the edits the samples of a text: next to the text first, then from the project. A file that is missing or refused is null.</summary>
    /// <param name="projectRoot">The folder of the project.</param>
    /// <param name="textFolder">The folder of the text in the project; empty for a text in a song.</param>
    /// <returns>The source.</returns>
    public static TrackerSampleSource SampleSource(string projectRoot, string textFolder) => SampleSource(BuildFiles.Of(projectRoot, null), textFolder);

    /// <summary>The same for the files of a build or a proposal.</summary>
    /// <param name="files">The files.</param>
    /// <param name="textFolder">The folder of the text in the project; empty for a text in a song.</param>
    /// <param name="token">Ends a read; none for an editor that keeps the source and asks it later.</param>
    /// <returns>The source.</returns>
    public static TrackerSampleSource SampleSource(BuildFiles files, string textFolder, CancellationToken token = default)
    {
        TrackerFileReader reader = TrackerFileReader.Of(files);
        return path => new Samples(reader, textFolder, TrackerLimits.Default, token).Take(path, silentWhenMissing: false);
    }

    /// <summary>A sound file of a person as WAV, for a new sample. Anything but a WAV is decoded by the ffmpeg of this machine.</summary>
    /// <param name="full">The full path.</param>
    /// <param name="token">Ends the read and the decoder; none for a person who chose the file and waits for it.</param>
    /// <returns>The WAV.</returns>
    /// <exception cref="AmpleException">AMP5350: it cannot be decoded.</exception>
    public static byte[] SoundOf(string full, CancellationToken token = default) => AudioFile.ReadWavWithin(full, TrackerLimits.Default.MaxFileBytes, token);

    /// <summary>The value of a parameter without its comment and quotes; the text of a body stays as it is.</summary>
    /// <param name="block">The block.</param>
    /// <param name="name">The parameter.</param>
    /// <param name="raw">Whether the value is a body.</param>
    /// <returns>The value, or an empty text.</returns>
    public static string Value(BlockNode block, string name, bool raw = false)
    {
        string value = block.Parameters.LastOrDefault(p => p.Name == name)?.Value ?? string.Empty;
        return raw ? value : Comments.WithoutTrailing(value).Trim().Trim('"').Trim();
    }

    private static TrackerLoadResult Refused(string code, string message, IReadOnlyList<TrackerIssue>? issues = null, TrackerFillResult? fill = null, IReadOnlyList<TrackerFile>? files = null) =>
        new(null, code, message, issues ?? [], fill, files ?? []);

    // the content says what a file is: a module by its first bytes, a text by its first statement
    private static TrackerLoadResult Main(
        TrackerFileReader reader, string path, string samples, Func<NotePipeline.Context>? context, TrackerLimits limits, CancellationToken token)
    {
        if (reader.Hash(path, limits.MaxFileBytes) is not { } known) return Refused("AMP5810", $"\"{path}\" is not in the project.");
        TrackerModuleCache.MainFile main = TrackerModuleCache.MainOf(reader.Scope, path, known, () => ReadMain(reader, path, limits));
        if (main.Text is { } text) return Text(reader, text, TrackerPaths.Folder(path), samples, context, main.File, limits, token);
        // with the path: the result names the file, and another file with the same bytes has another name
        string key = Key(reader, "module", main.File.Sha256 + ":" + path, samples, string.Empty, limits);
        return TrackerModuleCache.Get(key, reader, limits, own => Module(reader, path, main.File, samples, limits, own), token);
    }

    private static TrackerModuleCache.MainFile ReadMain(TrackerFileReader reader, string path, TrackerLimits limits)
    {
        (byte[] bytes, TrackerFile file) = reader.Read(path, limits.MaxFileBytes) ?? throw new AmpleException("AMP5810", $"\"{path}\" is not in the project.");
        if (TrackerFormats.Sniff(bytes) is not null) return new TrackerModuleCache.MainFile(file, null);
        string text = Encoding.UTF8.GetString(bytes);
        if (!TrackerText.LooksLike(text))
        {
            throw new AmpleException("AMP5810", $"\"{path}\" is not a tracker file: AMPLE reads MOD, S3M, XM, IT and MPTM modules, and .ampletracker texts (first line \"tracker 1\").");
        }

        return new TrackerModuleCache.MainFile(file, text);
    }

    private static string Key(TrackerFileReader reader, string kind, string content, string samples, string folder, TrackerLimits limits) => string.Join(
        '\n', kind, reader.Scope, content, samples, folder,
        FormattableString.Invariant($"{limits.MaxFileBytes},{limits.MaxSampleBytes},{limits.MaxCells},{limits.MaxVoices},{limits.MaxTicks},{limits.MaxStateBytes},{limits.MaxIssues}"));

    private static TrackerLoadResult Module(TrackerFileReader reader, string path, TrackerFile main, string samples, TrackerLimits limits, CancellationToken token)
    {
        (byte[] bytes, TrackerFile file) = reader.Read(path, limits.MaxFileBytes) ?? throw new AmpleException("AMP5810", $"\"{path}\" is not in the project.");
        // the file may have changed since its hash was asked: what was read is what counts, and the cache keeps nothing under another key
        if (file.Sha256 != main.Sha256) throw new AmpleException("AMP5810", $"\"{path}\" changed while it was read. Build again when it is saved.");
        TrackerReadResult read = TrackerFormats.Read(bytes, limits, token, TrackerCodecs.Shared);
        if (read.Module is not { } module)
        {
            TrackerIssue? first = read.Issues.FirstOrDefault(i => i.Severity == TrackerSeverity.Error);
            return Refused("AMP5810", $"\"{path}\" cannot be read as a module" + (first is null ? "." : $": {first.Message} ({first.Code})"), read.Issues, files: [file]);
        }

        return Finished(reader, module, TrackerFormats.Sniff(bytes), null, null, null, read.Issues, [file], null, samples, limits, token);
    }

    private static TrackerLoadResult Text(
        TrackerFileReader reader, string text, string folder, string samples, Func<NotePipeline.Context>? context, TrackerFile? file, TrackerLimits limits, CancellationToken token)
    {
        // the fill lines are worked out before the cache is asked: the same text gives other notes with other helpers, another tempo or another seed
        TrackerFillResult? fill = TrackerFill.Has(text) ? TrackerFill.Expand(text, context) : null;
        string played = fill?.Text ?? text;
        string content = Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(text + "\0" + played)));
        string key = Key(reader, "text", content + (file is null ? string.Empty : ":" + file.Path), samples, folder, limits);
        return TrackerModuleCache.Get(key, reader, limits, own => Parsed(reader, text, played, folder, samples, fill, file, limits, own), token);
    }

    private static TrackerLoadResult Parsed(
        TrackerFileReader reader, string text, string played, string folder, string samples, TrackerFillResult? fill, TrackerFile? file, TrackerLimits limits, CancellationToken token)
    {
        Samples source = new(reader, folder, limits, token);
        TrackerParse parse = TrackerText.Parse(played, path => source.Take(path, silentWhenMissing: true), limits, token);
        List<TrackerFile> files = file is null ? [.. source.Files] : [file, .. source.Files];
        string name = file is null ? "The source" : $"\"{file.Path}\"";
        if (fill?.Issues.FirstOrDefault(i => i.Severity == Severity.Error) is { } bad)
        {
            return Refused("AMP5810", $"{name} has a fill line that cannot be worked out, line {bad.Line + 1}: {bad.Message} ({bad.Code})", parse.Issues, fill, files);
        }

        TrackerIssue? error = parse.Issues.FirstOrDefault(i => i.Severity == TrackerSeverity.Error);
        if (parse.Module is not { } module || error is not null)
        {
            string where = error is { Place.Line: > 0 } ? $", line {error.Place.Line}" : string.Empty;
            return Refused("AMP5810", $"{name} cannot be read{where}: {error?.Message ?? "it has no music"}" + (error is null ? string.Empty : $" ({error.Code})"), parse.Issues, fill, files);
        }

        return Finished(reader, module, null, text, parse, fill, parse.Issues, files, source, samples, limits, token);
    }

    // the samples a module names outside itself, taken from the folder a person chose by their safe file name and never by the path in the module
    private static TrackerLoadResult Finished(
        TrackerFileReader reader, TrackerModule module, TrackerSniff? sniff, string? text, TrackerParse? parse, TrackerFillResult? fill,
        IReadOnlyList<TrackerIssue> issues, List<TrackerFile> files, Samples? named, string samples, TrackerLimits limits, CancellationToken token)
    {
        List<TrackerMissingSample> missing = named?.Missing ?? [];
        Samples outside = new(reader, samples, limits, token);
        // a file that many samples name is read and decoded once, and all samples together stay under the limit of the module
        Dictionary<string, TrackerSampleBytes?> read = [];
        TrackerOutsideSamples sounds = new(module, limits);
        List<string> identity = [module.ContentHash];
        foreach (TrackerExternalSample sample in TrackerDependencies.Samples(module))
        {
            token.ThrowIfCancellationRequested();
            if (!read.TryGetValue(sample.SafeName, out TrackerSampleBytes? known)) read[sample.SafeName] = known = outside.In(samples, sample.SafeName);
            if (known is { } bytes)
            {
                try
                {
                    read[sample.SafeName] = bytes with { Wav = default };   // the sound is known from here on
                    sounds.Put(sample.Sample, sample.SafeName, bytes);
                    identity.Add(FormattableString.Invariant($"{sample.Sample}={bytes.Sha256}"));
                    continue;
                }
                catch (ArgumentException ex)
                {
                    outside.Missing.Add(new TrackerMissingSample(sample.Sample, sample.SafeName, samples, ex.Message));
                }
            }

            int last = outside.Missing.FindLastIndex(m => m.Name == sample.SafeName);
            TrackerMissingSample said = last < 0 ? new TrackerMissingSample(0, sample.SafeName, samples) : outside.Missing[last];
            missing.Add(said with { Sample = sample.Sample });
            identity.Add(FormattableString.Invariant($"{sample.Sample}=-"));
        }

        module = sounds.Module;
        foreach (TrackerMissingSample gone in missing.Where(m => m.Sample == 0)) identity.Add("-" + gone.Name);
        // a text names its samples by their path: the number of the sample is what an editor needs to put a file in its place
        for (int i = 0; i < missing.Count; i++)
        {
            if (missing[i].Sample > 0) continue;
            string path = missing[i].Name;
            missing[i] = missing[i] with { Sample = module.Samples.ToList().FindIndex(s => s?.TextPath == path) + 1 };
        }

        files.AddRange(outside.Files);
        TrackerLoaded loaded = new(
            module, sniff, text, parse, fill, issues, [.. files.DistinctBy(f => f.Path)], identity.Count == 1 ? identity[0] : string.Join('+', identity), missing)
        {
            Sent = reader.Scope.Length == 0,
            Passed = [.. (named?.Passed ?? []).Union(outside.Passed)],
        };
        return new TrackerLoadResult(loaded, null, null, issues, fill, loaded.Files);
    }

    /// <summary>The sample files of one load: where they are, their bytes as the core wants them, and what is missing.</summary>
    private sealed class Samples(TrackerFileReader reader, string folder, TrackerLimits limits, CancellationToken token)
    {
        private const long MostKept = 64L << 20;
        private readonly Dictionary<string, TrackerSampleBytes> kept = [];
        private long keptBytes;

        public List<TrackerFile> Files { get; } = [];

        public List<TrackerMissingSample> Missing { get; } = [];

        /// <summary>The places that were looked at where nothing could be read.</summary>
        public HashSet<string> Passed { get; } = new(StringComparer.Ordinal);

        /// <summary>A sample by the path a text writes.</summary>
        public TrackerSampleBytes? Take(string path, bool silentWhenMissing)
        {
            foreach (string at in new[] { TrackerPaths.Beside(folder, path), TrackerPaths.Beside(string.Empty, path) }.OfType<string>().Distinct(StringComparer.Ordinal))
            {
                if (Bytes(at, path) is not { } bytes) continue;
                Missing.RemoveAll(m => m.Name == path);
                return bytes;
            }

            if (!silentWhenMissing) return null;
            if (!Missing.Any(m => m.Name == path)) Missing.Add(new TrackerMissingSample(0, path, folder));
            return new TrackerSampleBytes(default, string.Empty);   // no bytes: the core reads the text with a silent sample in its place
        }

        /// <summary>A sample by its file name in a folder.</summary>
        public TrackerSampleBytes? In(string place, string name) => TrackerPaths.Beside(place, name) is { } at ? Bytes(at, name) : null;

        // a text can name one file thousands of times: the last files are kept, up to a size
        private TrackerSampleBytes? Bytes(string at, string name)
        {
            if (kept.TryGetValue(at, out TrackerSampleBytes? known)) return known;
            TrackerSampleBytes? found = Read(at, name);
            long size = found?.Wav.Length ?? 0;
            if (found is null || size > MostKept) return found;
            if (keptBytes + size > MostKept)
            {
                kept.Clear();
                keptBytes = 0;
            }

            kept[at] = found;
            keptBytes += size;
            return found;
        }

        private TrackerSampleBytes? Read(string at, string name)
        {
            (byte[] Bytes, TrackerFile File)? read;
            token.ThrowIfCancellationRequested();
            try
            {
                read = reader.Read(at, limits.MaxFileBytes);
            }
            catch (AmpleException ex)
            {
                Passed.Add(at);
                Missing.Add(new TrackerMissingSample(0, name, folder, ex.Message));   // a path that is refused, or a file over the limit
                return null;
            }

            if (read is not { } found)
            {
                Passed.Add(at);
                return null;
            }

            if (!Files.Any(f => f.Path == found.File.Path)) Files.Add(found.File);
            if (AudioFile.IsWav(found.Bytes) || !IsFlac(found.Bytes)) return new TrackerSampleBytes(found.Bytes, found.File.Sha256);
            try
            {
                if (reader.Decode(found.Bytes, name, limits.MaxSampleBytes, token) is { } wav) return new TrackerSampleBytes(wav, Convert.ToHexStringLower(SHA256.HashData(wav)));
                Missing.Add(new TrackerMissingSample(0, name, folder, "a FLAC file cannot be decoded here; use a WAV file", "AMP5816"));
            }
            catch (AmpleException ex)
            {
                Missing.Add(new TrackerMissingSample(0, name, folder, ex.Message, "AMP5816"));
            }

            return null;
        }

        private static bool IsFlac(byte[] bytes) => bytes.Length > 4 && bytes[0] == 'f' && bytes[1] == 'L' && bytes[2] == 'a' && bytes[3] == 'C';
    }
}
