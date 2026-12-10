using System.Security.Cryptography;
using System.Globalization;
using System.IO;
using System.Text;
using System.Text.Json.Nodes;
using Ample.Audio.Engine;
using Ample.Audio.IO;

namespace Ample.Serendipity;

/// <summary>
/// The tools of the web's assistant that are plain code and live in AMPLE's shared libraries (docs/assistant-tools.md), taken over one by one, without the server: the beats
/// catalogue, the pattern generators, mix hints, sample sources, the arrangement lint, the audio files of the project, the analysis of one of them and random seeds. All
/// only read.
/// </summary>
public sealed partial class AssistantTools
{
    /// <summary>The largest audio file that is analysed.</summary>
    public const long MaxAudioBytes = 200L * 1024 * 1024;

    private static IEnumerable<JsonObject> LibraryTools() =>
    [
        Tool("ample_beats", "A catalogue of 160+ original, free-to-use grooves. overview=true for what there is; search with genre, family, mood, form (loop, phrase, arrangement), bpm,"
                + " text; one entry with id (parts=say,drums,tips); similar=<id>.",
            ("overview", "string", "true for counts.", false), ("genre", "string", "For example techno.", false), ("family", "string", "A family.", false),
            ("mood", "string", "A mood.", false), ("form", "string", "loop, phrase or arrangement.", false), ("bpm", "string", "A tempo.", false),
            ("text", "string", "Words that must occur.", false), ("id", "string", "One entry.", false), ("parts", "string", "Parts of that entry.", false),
            ("similar", "string", "Neighbours of an entry.", false), ("limit", "string", "How many.", false), ("offset", "string", "Skip.", false)),
        Tool("ample_generate", "Deterministic generators (the same query and seed give the same answer). kind=euclid, groove, arpeggio, bassline or fill; without kind: what each takes.",
            ("kind", "string", "euclid, groove, arpeggio, bassline or fill.", false), ("seed", "string", "A seed.", false), ("steps", "string", "euclid: steps.", false),
            ("hits", "string", "euclid: hits.", false), ("rotate", "string", "euclid: rotation.", false), ("style", "string", "groove: a style.", false),
            ("chords", "string", "arpeggio, bassline: chords.", false), ("bars", "string", "How many bars.", false)),
        Tool("ample_mix_hints", "Starting volume, pan, filter, EQ, compression and sends per instrument and genre. Without instruments: what is known.",
            ("instruments", "string", "For example kick,bass,pad.", false), ("genre", "string", "A genre.", false)),
        Tool("ample_sample_sources", "Where real, legal samples can be found and the rules for bringing one into a project (CC0 or public domain by default; you do not download).",
            ("text", "string", "What kind of sound.", false)),
        Tool("ample_arrangement_lint", "From the block placements of a song: sections, density per bar, and findings such as silent bars or nothing that builds.",
            ("path", "string", "The song, relative to the project.", true)),
        Tool("ample_assets", "The audio files, SoundFonts and MIDI files of the person's project, with their size. A song names them with these paths.",
            ("text", "string", "Only paths that contain this.", false), ("offset", "string", "Skip.", false)),
        Tool("ample_analyze_audio", "Look at one audio file of the project: length, level, brightness, pitch of a single note, likely key, tempo, whether it loops in whole bars.",
            ("source", "string", "The file, relative to the project.", true)),
        Tool("ample_random_seed", "Random unsigned 64-bit seeds for a project master-seed or a block seed. Do not invent seeds yourself.", ("count", "string", "How many (1 to 16).", false)),
    ];

    private string? CallLibraryTool(string name, JsonObject arguments)
    {
        string Arg(string key) => arguments[key] is JsonValue value ? value.ToString().Trim() : string.Empty;
        return name switch
        {
            "ample_beats" => BeatsCatalog.Run((JsonObject)arguments.DeepClone()).ToJsonString(),
            "ample_generate" => PatternGenerators.Run((JsonObject)arguments.DeepClone()).ToJsonString(),
            "ample_mix_hints" => MixHints.Run((JsonObject)arguments.DeepClone()).ToJsonString(),
            "ample_sample_sources" => SampleSources.Run(new JsonObject { ["text"] = Arg("text") }).ToJsonString(),
            "ample_arrangement_lint" => ArrangementLint.Lint(Parse(Song(Arg("path")).Text)).ToJsonString(),
            "ample_assets" => Assets(Arg("text"), int.TryParse(Arg("offset"), NumberStyles.None, CultureInfo.InvariantCulture, out int skip) ? skip : 0),
            "ample_analyze_audio" => AnalyzeAudio(Arg("source")),
            "ample_random_seed" => Seeds(int.TryParse(Arg("count"), NumberStyles.None, CultureInfo.InvariantCulture, out int count) ? count : 1),
            _ => null,
        };
    }

    private static string Seeds(int count) => string.Join(
        "\n",
        Enumerable.Range(0, Math.Clamp(count, 1, 16)).Select(_ => BitConverter.ToUInt64(RandomNumberGenerator.GetBytes(8)).ToString(CultureInfo.InvariantCulture)));

    // names and sizes only, of the real project (the copy holds no audio); links and private folders are passed over
    private string Assets(string text, int offset)
    {
        string from = assetRoot ?? root;
        List<string> found = [];
        Stack<string> folders = new([from]);
        int seen = 0;
        while (folders.Count > 0 && seen < MaxStagedFiles * 4)
        {
            foreach (FileSystemInfo entry in new DirectoryInfo(folders.Pop()).EnumerateFileSystemInfos())
            {
                seen++;
                if ((entry.Attributes & FileAttributes.ReparsePoint) != 0) continue;
                string relative = Path.GetRelativePath(from, entry.FullName).Replace('\\', '/');
                if (ProjectPath.IsPrivate(relative) || AssistantWorkspace.SteersAnAssistant(entry.Name) || entry.Name is ".git" or "bin" or "obj" or "node_modules") continue;
                if (entry is DirectoryInfo) folders.Push(entry.FullName);
                else if (entry is FileInfo file && AssetExtensions.Contains(file.Extension) && relative.Contains(text, StringComparison.OrdinalIgnoreCase))
                {
                    found.Add($"{relative}  ({file.Length / 1024} KB)");
                }
            }
        }

        found.Sort(StringComparer.OrdinalIgnoreCase);
        StringBuilder answer = new($"{found.Count} file(s)" + (offset > 0 ? $", from {offset}" : string.Empty) + ".\n");
        foreach (string line in found.Skip(offset).Take(300)) answer.AppendLine(line);
        if (found.Count > offset + 300) answer.AppendLine($"… more: call again with offset={offset + 300}.");
        return answer.ToString();
    }

    private string AnalyzeAudio(string source)
    {
        if (string.IsNullOrWhiteSpace(source) || ProjectPath.IsPrivate(source)) throw new ArgumentException("Give source: an audio file of the project.");
        if (Path.GetExtension(source).ToLowerInvariant() is not (".wav" or ".mp3" or ".flac" or ".ogg" or ".aif" or ".aiff" or ".m4a"))
        {
            throw new ArgumentException("The source must be an audio file (wav, mp3, flac, ogg, aiff or m4a).");
        }

        string full = ProjectPath.Resolve(new PhysicalFileSystem(), assetRoot ?? root, source);
        if (!File.Exists(full)) throw new ArgumentException($"There is no audio file '{source}' (see ample_assets).");
        if (new FileInfo(full).Length > MaxAudioBytes) throw new ArgumentException("That file is larger than 200 MB.");
        return AudioAnalyzer.Analyze(SampleSet.ReadWav(SampleSetTools.ReadAsWav(full), 44100), 44100).ToJsonString();
    }
}
