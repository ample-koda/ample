using System.Text.RegularExpressions;
using Ample.Audio.Engine;
using Ample.Audio.IO;
using Ample.Engine.Engine;
using Ample.Language;
using Ample.Speech;
using Ample.Tracker;

namespace Ample.Server.Lite;

/// <summary>A Lite request that is refused, with the status and the code the page shows. The message never holds a path of this machine.</summary>
public sealed class LiteRejectedException(string code, int status, string message) : Exception(message)
{
    /// <summary>Gets the diagnostic code.</summary>
    public string Code { get; } = code;

    /// <summary>Gets the HTTP status.</summary>
    public int Status { get; } = status;

    /// <summary>Gets the seconds after which the same request may work (a limit that was passed), or 0.</summary>
    public int RetryAfterSeconds { get; init; }
}

/// <summary>One file of a Lite project as the page sent it.</summary>
/// <param name="Path">The relative path with <c>/</c>.</param>
/// <param name="Data">The bytes.</param>
public sealed record LiteFile(string Path, byte[] Data);

/// <summary>
/// The capability boundary of Lite (plan/lite/PLAN.md, D8): what a project may contain and what a song may use. The project is untrusted input, also behind the sign-in:
/// paths stay inside the workspace, only known file types, no plugin-backed blocks (AI voices, ACE-Step), no capability beyond the two harmless defaults.
/// </summary>
public static partial class LitePolicy
{
    /// <summary>True for a block type Lite never offers: one that needs a plugin (ACE-Step, voice cloning, timing, any external tool) or is one of the AI blocks of <see cref="ForbiddenBlocks"/>.</summary>
    /// <param name="template">The template.</param>
    /// <returns>True when Lite must not show or run it.</returns>
    public static bool IsForbidden(Ample.Language.TemplateSpec template)
    {
        ArgumentNullException.ThrowIfNull(template);
        return template.Plugin is not null || ForbiddenBlocks.Contains(template.Id);
    }

    /// <summary>The block types that are always forbidden, whatever their template says.</summary>
    public static IReadOnlySet<string> ForbiddenBlocks { get; } = Forbidden();

    private static HashSet<string> Forbidden()
    {
        HashSet<string> set = new(StringComparer.Ordinal) { "ace-music", "ai-voice", "choir", "scorer", "voice-clone", "lyrics", "mood-scene" };
        AddForbidden(set);
        return set;
    }

    // the block types this build adds that Remix must not run (none in a build without them)
    static partial void AddForbidden(HashSet<string> set);

    // refuses the text of a file that uses such a block, also inside a component (nothing in a build without them)
    static partial void RefuseExtended(string path, string text);

    /// <summary>The file types a project may hold: sources, components, WAV and FLAC audio, SoundFonts, MIDI and a few text kinds.</summary>
    public static IReadOnlySet<string> Extensions { get; } = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
    {
        ".amplet", ".amplec", ".ampleseq", ".wav", ".flac", ".sf2", ".sf3", ".sfz", ".mid", ".midi",
        ".sbi", ".s3i", ".scl", ".txt", ".md", ".json"
    }.Union(Parser.TrackerExtensions, StringComparer.OrdinalIgnoreCase).ToHashSet(StringComparer.OrdinalIgnoreCase);

    private static readonly HashSet<string> SoundFonts = new(StringComparer.OrdinalIgnoreCase) { ".sf2", ".sf3", ".sfz" };

    private static readonly HashSet<string> Sources = new(StringComparer.OrdinalIgnoreCase) { ".amplet", ".amplec", ".ampleseq", ".ampletracker", ".txt", ".md", ".json" };

    /// <summary>Whether a file is a text file (a source, a component or a note).</summary>
    /// <param name="path">The path.</param>
    /// <returns>True for text.</returns>
    public static bool IsText(string path) => Sources.Contains(System.IO.Path.GetExtension(path ?? string.Empty));

    [GeneratedRegex(@"^[A-Za-z0-9][A-Za-z0-9._ \-]*$", RegexOptions.None, matchTimeoutMilliseconds: 500)]
    private static partial Regex SegmentName();

    [GeneratedRegex(@"capabilities\.\s*(environment|network|filesystem|external-process|external-plugin)", RegexOptions.IgnoreCase, matchTimeoutMilliseconds: 1000)]
    private static partial Regex CapabilityGrant();

    [GeneratedRegex(@"[A-Za-z]:[\\/]|\\\\|file:|https?:|(^|[""'\s])/[A-Za-z]", RegexOptions.None, matchTimeoutMilliseconds: 1000)]
    private static partial Regex OutsideReference();

    /// <summary>Checks the names, types, sizes and counts of the files before anything is written.</summary>
    /// <param name="entry">The song to build.</param>
    /// <param name="files">The files.</param>
    /// <param name="limits">The limits.</param>
    /// <param name="allowance">What the modules may cost together with the tracker texts of <see cref="CheckSong"/>.</param>
    /// <param name="token">Ends the reading of the modules with an <see cref="OperationCanceledException"/>.</param>
    /// <exception cref="LiteRejectedException">The first thing that is wrong.</exception>
    public static void CheckFiles(string entry, IReadOnlyList<LiteFile> files, LiteLimits limits, LiteTrackerAllowance allowance, CancellationToken token)
    {
        ArgumentNullException.ThrowIfNull(files);
        ArgumentNullException.ThrowIfNull(limits);
        ArgumentNullException.ThrowIfNull(allowance);
        if (files.Count == 0) throw new LiteRejectedException("AMPL901", 400, "The project has no files.");
        if (files.Count > limits.FilesAccepted) throw new LiteRejectedException("AMPL902", 413, $"A Remix project has at most {limits.FilesAccepted} files.");
        long total = 0;
        HashSet<string> seen = new(StringComparer.OrdinalIgnoreCase);
        foreach (LiteFile file in files)
        {
            string path = CleanPath(file.Path, limits);
            if (!seen.Add(path)) throw new LiteRejectedException("AMPL903", 400, $"The file \"{path}\" is in the project twice.");
            string ext = System.IO.Path.GetExtension(path);
            if (!Extensions.Contains(ext)) throw new LiteRejectedException("AMPL904", 400, $"\"{path}\": a Remix project can hold {string.Join(", ", Extensions.Order(StringComparer.Ordinal))}.");
            long cap = CapOf(ext, limits);
            if (file.Data.LongLength > cap) throw new LiteRejectedException("AMPL905", 413, $"\"{path}\" is {file.Data.LongLength / 1024} KB; the most for this kind of file is {cap / 1024} KB.");
            total += file.Data.LongLength;
        }

        if (total > limits.BytesAccepted) throw new LiteRejectedException("AMPL906", 413, $"The project is {total / 1024 / 1024} MB; the most is {limits.BytesAccepted / 1024 / 1024} MB.");
        foreach (LiteFile file in files.Where(IsModule)) CheckModule(file, allowance, token);
        string wanted = CleanPath(entry, limits);
        if (!string.Equals(System.IO.Path.GetExtension(wanted), ".amplet", StringComparison.OrdinalIgnoreCase)) throw new LiteRejectedException("AMPL907", 400, "The song to build must be a .amplet file.");
        if (!seen.Contains(wanted)) throw new LiteRejectedException("AMPL908", 400, $"The song \"{wanted}\" is not in the project.");
    }

    private static long CapOf(string ext, LiteLimits limits)
    {
        if (SoundFonts.Contains(ext)) return limits.MaxSoundFontBytes;
        if (Sources.Contains(ext)) return limits.MaxTextBytes;
        return Parser.TrackerExtensions.Contains(ext, StringComparer.OrdinalIgnoreCase) ? limits.MaxModuleBytes : limits.MaxAudioBytes;
    }

    /// <summary>A relative path in the one form Lite accepts: <c>/</c> as the separator, plain names, no dot folders (that includes <c>.ample</c>), within the depth and name limits.</summary>
    /// <param name="path">The path as sent.</param>
    /// <param name="limits">The limits.</param>
    /// <returns>The path.</returns>
    /// <exception cref="LiteRejectedException">The path is not acceptable.</exception>
    public static string CleanPath(string path, LiteLimits limits)
    {
        ArgumentNullException.ThrowIfNull(limits);
        string shown = Shown(path);
        if (string.IsNullOrWhiteSpace(path)) throw new LiteRejectedException("AMPL909", 400, "A file needs a name.");
        if (path.Contains('\\', StringComparison.Ordinal) || path.StartsWith('/') || path.Contains("//", StringComparison.Ordinal)) throw new LiteRejectedException("AMPL909", 400, $"\"{shown}\" is not a plain relative path (use / between names).");
        string[] segments = path.Split('/');
        if (segments.Length > limits.MaxDepth) throw new LiteRejectedException("AMPL909", 400, $"\"{shown}\" is deeper than {limits.MaxDepth} folders.");
        foreach (string segment in segments)
        {
            if (segment is "." or ".." || segment.Length > limits.MaxNameLength || !SegmentName().IsMatch(segment) || segment.EndsWith('.') || segment.EndsWith(' '))
                throw new LiteRejectedException("AMPL909", 400, $"\"{shown}\": names are letters, digits, space, dot, dash and underscore, start with a letter or digit and are at most {limits.MaxNameLength} characters.");
        }

        try
        {
            // the same rule as every project path of AMPLE (reserved names, bad characters, leaving the folder), checked against a dummy root: nothing touches the disk
            // security-ok: only the name rules against a dummy root that does not exist; nothing is read or written
            _ = ProjectPath.Resolve(System.IO.Path.Combine(System.IO.Path.GetTempPath(), "lite-check"), path);
        }
        catch (Ample.Core.Abstractions.AmpleException ex)
        {
            throw new LiteRejectedException("AMPL909", 400, $"\"{shown}\": {ex.Message.Replace(System.IO.Path.GetTempPath(), string.Empty, StringComparison.OrdinalIgnoreCase)}");
        }

        return path;
    }

    private static void CheckSpeech(IReadOnlyDictionary<string, string> texts, AmpleDocument doc, SpecData spec, LiteLimits limits)
    {
        if (limits.MaxSpeechBlocks <= 0 || limits.MaxSpeechOutputSeconds <= 0 || limits.MaxSpeechOutputSecondsPerBuild <= 0
            || limits.MaxSpeechInputCharacters <= 0 || limits.MaxSpeechInputCharactersPerBuild <= 0 || limits.MaxSpeechPeakBytes <= 0)
            throw new LiteRejectedException("AMPL924", 503, "Remix speech limits are not configured.");
        List<BlockNode> blocks = [.. doc.Blocks.Where(block => block.Type == "speech")];
        if (blocks.Count > limits.MaxSpeechBlocks)
            throw new LiteRejectedException("AMPL924", 413, $"A Remix build allows at most {limits.MaxSpeechBlocks} speech blocks.");
        string? Read(string file)
        {
            string key = file.Replace('\\', '/').TrimStart('.', '/');
            return texts.TryGetValue(key, out string? found) ? found : null;
        }

        // the files that were sent, never a folder of the server
        BuildFiles sent = new(string.Empty, null, Read, file => Read(file) is { } text ? System.Text.Encoding.UTF8.GetBytes(text) : null);
        ProjectInfo? project = doc.Project;
        double tempo = project is { Tempo: > 0 } ? project.Tempo : 120;
        double secondsPerBar = 60.0 / tempo * (project?.MeterNumerator ?? 4) * 4.0 / (project?.MeterDenominator ?? 4);
        double totalSeconds = 0;
        List<(BlockNode Block, double Seconds)> spans = [];
        int totalCharacters = 0;
        foreach (BlockNode block in blocks)
        {
            // the same length the build gives the block (BuildEngine.EffectiveBars): the placement span with its gaps, a bars parameter, the playlist
            // of a sequencer, the length of the block that feeds it, else 8 bars; an unplaced block is not free
            int blockBars = BuildEngine.EffectiveBars(block, doc, sent, spec), at = SongPlaces.Origin(block);
            double seconds = SongPlaces.Changes(project)
                ? SongPlaces.SecondsAt(project, at + (double)blockBars) - SongPlaces.SecondsAt(project, at)
                : blockBars * secondsPerBar;
            if (seconds > limits.MaxSpeechOutputSeconds)
                throw new LiteRejectedException("AMPL924", 413, $"The speech block \"{block.Name}\" is {seconds:0.#} seconds long; Remix allows at most {limits.MaxSpeechOutputSeconds} seconds per speech block.");
            int characters = block.Parameters.Where(parameter => parameter.Name is "text" or "phonemes").Sum(parameter => SpeechCharacters(parameter.Value));
            if (characters > limits.MaxSpeechInputCharacters)
                throw new LiteRejectedException("AMPL924", 413, $"The speech block \"{block.Name}\" has {characters} characters of text; Remix allows at most {limits.MaxSpeechInputCharacters} per speech block.");
            totalSeconds += seconds;
            spans.Add((block, seconds));
            totalCharacters += characters;
        }

        if (totalSeconds > limits.MaxSpeechOutputSecondsPerBuild)
            throw new LiteRejectedException("AMPL924", 413, $"The speech blocks add up to {totalSeconds:0.#} seconds; Remix allows at most {limits.MaxSpeechOutputSecondsPerBuild} seconds of speech per build.");
        if (totalCharacters > limits.MaxSpeechInputCharactersPerBuild)
            throw new LiteRejectedException("AMPL924", 413, $"The speech blocks have {totalCharacters} characters of text in total; Remix allows at most {limits.MaxSpeechInputCharactersPerBuild} per build.");

        // memory last, because it plans the text: the blocks of a build run BlockParallelism at a time, so the largest ones decide what is asked at once
        long peak = spans.Select(span => EstimateSpeechBytes(span.Block, span.Seconds)).OrderByDescending(bytes => bytes).Take(LiteBuilder.BlockParallelism).Sum();
        if (peak > limits.MaxSpeechPeakBytes)
        {
            long needed = peak / (1024 * 1024), allowed = limits.MaxSpeechPeakBytes / (1024 * 1024);
            throw new LiteRejectedException("AMPL924", 413,
                $"The speech blocks that run together need about {needed} MiB of memory; Remix allows at most {allowed} MiB. Make the speech shorter or the placement tighter.");
        }
    }

    private static long EstimateSpeechBytes(BlockNode block, double seconds)
    {
        double rate = double.TryParse(WrittenText(block, "rate"), System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out double parsed) ? parsed : 1;
        string engine = WrittenText(block, "engine") is { Length: > 0 } named ? named.ToLowerInvariant() : "humanico";
        bool words = string.Equals(WrittenText(block, "mode"), "words", StringComparison.OrdinalIgnoreCase);
        string voice = WrittenText(block, "voice") is { Length: > 0 } namedVoice ? namedVoice.ToLowerInvariant() : FliteSpeechEngine.VoiceName;
        const int fullRate = 44_100;   // the rate of a build
        long span = (long)Math.Ceiling(seconds * fullRate);
        return SpeechMemory.EstimateBlockBytes(span, WrittenText(block, "text"), WrittenText(block, "phonemes"), rate, engine, words, fullRate, voice);
    }

    private static string? WrittenText(BlockNode block, string name)
    {
        string? value = block.Parameters.FirstOrDefault(parameter => parameter.Name == name)?.Value;
        return value is { Length: >= 2 } && value[0] == '"' && value[^1] == '"' ? value[1..^1] : value;
    }

    private static int SpeechCharacters(string value) => value.Length >= 2 && value[0] == '"' && value[^1] == '"' ? value.Length - 2 : value.Length;

    /// <summary>Checks the texts and the parsed song: no forbidden block, no capability beyond the defaults, no file parameter that points outside the project.</summary>
    /// <param name="texts">The text files (path, text).</param>
    /// <param name="doc">The parsed song.</param>
    /// <param name="spec">The language data.</param>
    /// <param name="limits">The limits.</param>
    /// <param name="allowance">What the tracker texts may cost together with the modules of <see cref="CheckFiles"/>.</param>
    /// <param name="token">Ends the reading of the tracker texts with an <see cref="OperationCanceledException"/>.</param>
    /// <exception cref="LiteRejectedException">The first thing that is not allowed.</exception>
    public static void CheckSong(
        IReadOnlyDictionary<string, string> texts, AmpleDocument doc, SpecData spec, LiteLimits limits, LiteTrackerAllowance allowance, CancellationToken token)
    {
        ArgumentNullException.ThrowIfNull(allowance);
        ArgumentNullException.ThrowIfNull(texts);
        ArgumentNullException.ThrowIfNull(doc);
        ArgumentNullException.ThrowIfNull(spec);
        ArgumentNullException.ThrowIfNull(limits);
        CheckSpeech(texts, doc, spec, limits);
        foreach ((string path, string text) in texts)
        {
            RefuseExtended(path, text);
            if (CapabilityGrant().IsMatch(text)) throw new LiteRejectedException("AMPL910", 400, $"\"{path}\" asks for a capability that Remix does not give (environment, network, filesystem, external-process, external-plugin).");
            if (path.EndsWith(".ampleseq", StringComparison.OrdinalIgnoreCase)) { CheckSequence(path, text, limits); continue; }
            if (path.EndsWith(".ampletracker", StringComparison.OrdinalIgnoreCase)) { CheckTracker(path, text, limits, allowance, token); continue; }
            if (!path.EndsWith(".amplet", StringComparison.OrdinalIgnoreCase) && !path.EndsWith(".amplec", StringComparison.OrdinalIgnoreCase)) continue;
            foreach (string line in text.Replace("\r\n", "\n", StringComparison.Ordinal).Split('\n'))
            {
                string trimmed = line.TrimStart();
                if (!trimmed.StartsWith("import ", StringComparison.Ordinal) && !trimmed.StartsWith("reexport ", StringComparison.Ordinal)) continue;
                Match quoted = Regex.Match(trimmed, "\"([^\"]*)\"", RegexOptions.None, TimeSpan.FromSeconds(1));
                if (quoted.Success) CheckReference(quoted.Groups[1].Value, path, limits);
            }
        }

        foreach (BlockNode block in doc.Blocks)
        {
            if (ForbiddenBlocks.Contains(block.Type) || (spec.Templates.TryGetValue(block.Type, out TemplateSpec? needing) && needing.Plugin is not null)) throw new LiteRejectedException("AMPL911", 400, $"The block type \"{block.Type}\" needs a plugin or an AI model: Remix does not have those.");
            if (!spec.Templates.TryGetValue(block.Type, out TemplateSpec? template)) continue;
            if (block.Type == "tracker" && block.Parameters.LastOrDefault(p => p.Name == "source") is { } source) CheckTracker(block.Name, source.Value, limits, allowance, token);
            foreach (Parameter parameter in block.Parameters)
            {
                bool pathLike = template.ParameterSpecs.TryGetValue(parameter.Name, out TemplateParameterSpec? declared) && declared.Kind is "file" or "sampleset";
                if (pathLike || parameter.Name is "map" or "fallback") CheckReference(parameter.Value, block.Name, limits, allowEmpty: true);
            }
        }
    }

    /// <summary>The one sound bank outside the project that a sequence may name (it is on the server, MIT licensed).</summary>
    public const string SharedBank = "pack:musescore-general";

    /// <summary>A sequence (.ampleseq) names its sounds on its channel lines (<c>file=</c>, <c>sample=</c>, <c>set=</c>): each one is a file of the project, or the shared bank.</summary>
    private static void CheckSequence(string path, string text, LiteLimits limits)
    {
        foreach (string line in text.Replace("\r\n", "\n", StringComparison.Ordinal).Split('\n'))
        {
            if (!line.StartsWith("channel ", StringComparison.Ordinal)) continue;
            foreach (string token in line.Split(' ', StringSplitOptions.RemoveEmptyEntries))
            {
                int equals = token.IndexOf('=', StringComparison.Ordinal);
                if (equals <= 0 || token[..equals] is not ("file" or "sample" or "set")) continue;
                string value = token[(equals + 1)..];
                if (string.Equals(value, SharedBank, StringComparison.Ordinal)) continue;
                if (value.StartsWith("pack:", StringComparison.OrdinalIgnoreCase)) throw new LiteRejectedException("AMPL912", 400, $"\"{Shown(path)}\" names a sound bank that Remix does not have (\"{Shown(value)}\"): the only one is {SharedBank}.");
                CheckReference(value, path, limits);
            }
        }
    }

    /// <summary>A test: called with the path of a module or the name of a tracker text just before it is read.</summary>
    internal static readonly AsyncLocal<Action<string>?> BeforeTracker = new();

    /// <summary>Whether a file is a module of another tracker by its name: the files that cost work to check.</summary>
    /// <param name="file">The file.</param>
    /// <returns>True for a module.</returns>
    internal static bool IsModule(LiteFile file) => TrackerFormats.Extensions.Contains(System.IO.Path.GetExtension(file.Path), StringComparer.OrdinalIgnoreCase);

    /// <summary>A tracker module must be one, and small enough for a server: it is read once with what the project has left before anything of the build runs.</summary>
    private static void CheckModule(LiteFile file, LiteTrackerAllowance allowance, CancellationToken token)
    {
        token.ThrowIfCancellationRequested();
        if (TrackerFormats.Sniff(file.Data) is null)
            throw new LiteRejectedException("AMPL904", 400, $"\"{Shown(file.Path)}\" is not a tracker module: AMPLE reads MOD, S3M, XM, IT and MPTM.");
        BeforeTracker.Value?.Invoke(file.Path);
        TrackerLimits left = allowance.Left;
        TrackerReadResult read = TrackerFormats.Read(file.Data, left, token);
        allowance.Spend(Shown(file.Path), file.Data.LongLength, left, read.Module, read.Issues);
        if (read.Module is null)
        {
            string why = read.Issues.FirstOrDefault(i => i.Severity == TrackerSeverity.Error)?.Message ?? "it is damaged.";
            throw new LiteRejectedException("AMPL904", 400, $"\"{Shown(file.Path)}\" cannot be read: {why}");
        }
    }

    [GeneratedRegex(@"^[ \t]*plugin[ \t]", RegexOptions.Multiline, matchTimeoutMilliseconds: 1000)]
    private static partial Regex TrackerPluginLine();

    private static readonly TrackerSampleBytes NoSound = new(default, string.Empty);

    /// <summary>A tracker text: no plugins, and every sample file inside the project.</summary>
    /// <param name="where">The file or the block, for the message.</param>
    /// <param name="text">The text.</param>
    /// <param name="limits">The limits of Remix.</param>
    /// <param name="allowance">What the tracker files of the project may cost together.</param>
    /// <param name="token">Ends the reading.</param>
    internal static void CheckTracker(string where, string text, LiteLimits limits, LiteTrackerAllowance allowance, CancellationToken token)
    {
        token.ThrowIfCancellationRequested();
        BeforeTracker.Value?.Invoke(where);
        TrackerLimits left = allowance.Left;
        HashSet<string> named = new(StringComparer.Ordinal);
        TrackerParse parsed = TrackerText.Parse(text, path =>
        {
            named.Add(path);
            return NoSound;   // only the names are wanted here; the build reads the sound. Null would refuse the text, and then its cells are not known
        }, left, token);
        allowance.Spend(Shown(where), text.Length, left, parsed.Module, parsed.Issues);
        if (TrackerPluginLine().IsMatch(text) || parsed.Module?.Plugins.Length > 0)
            throw new LiteRejectedException("AMPL911", 400, $"\"{Shown(where)}\" has a plugin section, and Remix runs no plugins. Take the section away, or build the song with AMPLE itself.");

        // the reader of the text drops a path with a drive, a scheme or .. in it (AMP7020) and never asks for its file; Remix says so before a build starts
        if (parsed.Issues.FirstOrDefault(i => i.Code == "AMP7020") is { } outside)
            throw new LiteRejectedException("AMPL912", 400, $"\"{Shown(where)}\" names a file that is not in the project: {Shown(outside.Message)} Remix only reads the files of the project.");
        foreach (string path in named) CheckReference(path, where, limits);
    }

    /// <summary>A path or reference in a song must stay inside the project.</summary>
    private static void CheckReference(string value, string where, LiteLimits limits, bool allowEmpty = false)
    {
        string text = value.Trim().Trim('"');
        if (text.Length == 0) { if (allowEmpty) return; throw new LiteRejectedException("AMPL912", 400, $"\"{where}\" has an empty file name."); }
        if (OutsideReference().IsMatch(text) || text.Contains("..", StringComparison.Ordinal)) throw new LiteRejectedException("AMPL912", 400, $"\"{Shown(where)}\" points outside the project (\"{Shown(text)}\"): Remix only reads the files of the project.");
        // map entries read voice:folder/sample;voice:folder/sample, others are one path: look at every piece
        foreach (string piece in text.Split(';', StringSplitOptions.RemoveEmptyEntries))
        {
            string path = piece.Contains(':', StringComparison.Ordinal) && !piece.StartsWith('/') ? piece[(piece.IndexOf(':', StringComparison.Ordinal) + 1)..] : piece;
            if (path.Length == 0) continue;
            try
            {
                // security-ok: only the name rules against a dummy root that does not exist; nothing is read or written
                _ = ProjectPath.Resolve(System.IO.Path.Combine(System.IO.Path.GetTempPath(), "lite-check"), path.Trim());
            }
            catch (Ample.Core.Abstractions.AmpleException)
            {
                throw new LiteRejectedException("AMPL912", 400, $"\"{Shown(where)}\" points outside the project (\"{Shown(piece)}\"): Remix only reads the files of the project.");
            }
        }
    }

    private static string Shown(string text) => text.Length > 80 ? text[..80] + "..." : text;
}
