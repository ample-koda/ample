using System.Globalization;
using System.IO;
using System.Text;
using System.Text.Json.Nodes;
using Ample.Audio.Engine;
using Ample.Audio.IO;
using Ample.Language;

namespace Ample.Serendipity;

/// <summary>
/// The rest of the web assistant's tools: reading the project, a song, a block and a file; several reads in one call; remarks about AMPLE; what the person attached; taking a
/// presented sound back; what this machine misses; and writing one new text file outside the project (finding 77).
/// </summary>
public sealed partial class AssistantTools
{
    /// <summary>The most characters of a file one call returns.</summary>
    public const int FilePage = 40000;

    private const int MaxBatch = 12;

    private static readonly string[] OutsideExtensions = [".txt", ".md", ".json", ".csv", ".amplet", ".amplec", ".ampleseq", ".ampletracker", ".lyr"];

    /// <summary>The person's settings, read for the permission to write outside (the tests give their own).</summary>
    public Func<AssistantSettings> Permissions { get; set; } = () => StudioSettings.Load(StudioSettings.DefaultPath).Assistant;

    /// <summary>Asks the person about one file outside the project (the tests answer themselves).</summary>
    public Func<string, bool> ConfirmWrite { get; set; } = path => StudioMessage.Confirm(
        null,
        "AMPLE: write outside the project?",
        "The assistant wants to create this file outside your project:\n\n" + path + "\n\nCreate it?",
        defaultIsNo: true, kind: StudioMessageKind.Warning);

    private static IEnumerable<JsonObject> RestTools() =>
    [
        Tool("ample_project", "The files of your copy of the project, and for each song its tempo and number of blocks.", ("text", "string", "Only paths that contain this.", false)),
        Tool("ample_song", "A song: its text, its blocks with their connections, and its problems.", ("path", "string", "The song.", true)),
        Tool("ample_block", "One block of a song: its text, what feeds it and what it feeds.", ("path", "string", "The song.", true), ("name", "string", "The block.", true)),
        Tool("ample_file", "The text of a file of your copy, in pages.", ("path", "string", "The file.", true), ("offset", "string", "Start at this character.", false)),
        Tool("ample_batch", "Several read-only ample tools in one call: calls = [{\"tool\":\"ample_song\",\"arguments\":{...}}, ...].", ("calls", "array", "At most 12.", true)),
        Editing(Tool("ample_findings", "Write your remarks about AMPLE (what is missing, what could be better) to notes/ai-findings/ in your copy.",
            ("text", "string", "The remarks.", true))),
        Tool("ample_offered", "The files the person attached to this task, with what the audio ones sound like."),
        Editing(Tool("ample_obsolete_sample", "Take back a presented sound that no longer represents your work.", ("number", "string", "The sound's number.", true))),
        Tool("ample_project_log", "What this computer misses for the project's tools (audio output, ffmpeg, MP3 engines, Codex) and how to put it right."),
        Editing(Tool("ample_write_outside", "Create one new text file outside the project (a full path). The person's permission or answer decides; nothing is overwritten.",
            ("path", "string", "The full path.", true), ("text", "string", "The content.", true))),
    ];

    private string? CallRestTool(string name, JsonObject arguments)
    {
        string Arg(string key) => arguments[key] is JsonValue value ? value.ToString() : string.Empty;
        return name switch
        {
            "ample_project" => ProjectOverview(Arg("text")),
            "ample_song" => Arrangement(Arg("path")) + "\n" + Check(Arg("path")) + "\n--- text ---\n" + Song(Arg("path")).Text,
            "ample_block" => Block(Arg("path"), Arg("name")),
            "ample_file" => FileText(Arg("path"), int.TryParse(Arg("offset"), NumberStyles.None, CultureInfo.InvariantCulture, out int from) ? from : 0),
            "ample_batch" => Batch(arguments["calls"] as JsonArray),
            "ample_findings" => Findings(Arg("text")),
            "ample_offered" => Offered(),
            "ample_obsolete_sample" => Obsolete(int.TryParse(Arg("number"), NumberStyles.None, CultureInfo.InvariantCulture, out int n) ? n : 0),
            "ample_project_log" => MachineReport(),
            "ample_write_outside" => WriteOutside(Arg("path"), Arg("text")),
            _ => null,
        };
    }

    private string ProjectOverview(string filter)
    {
        StringBuilder answer = new();
        EnumerationOptions walk = new() { RecurseSubdirectories = true, AttributesToSkip = FileAttributes.ReparsePoint };
        foreach (string file in Directory.EnumerateFiles(root, "*", walk).Order(StringComparer.OrdinalIgnoreCase).Take(MaxStagedFiles))
        {
            string relative = Path.GetRelativePath(root, file).Replace('\\', '/');
            if (ProjectPath.IsPrivate(relative) || !relative.Contains(filter, StringComparison.OrdinalIgnoreCase)) continue;
            answer.Append(relative);
            if (relative.EndsWith(".amplet", StringComparison.OrdinalIgnoreCase) && new FileInfo(file).Length <= MaxSongBytes)
            {
                AmpleDocument doc = Parse(File.ReadAllText(file));
                answer.Append("  (").Append(Timing(doc)).Append(' ').Append(doc.Blocks.Count).Append(" blocks)");
            }

            answer.AppendLine();
            if (answer.Length > MaxAnswer) break;
        }

        return answer.Length == 0 ? "No file matches." : answer.ToString();
    }

    private string Block(string path, string name)
    {
        string text = Song(path).Text;
        BlockNode block = Parse(text).Blocks.FirstOrDefault(b => b.Name == name) ?? throw new ArgumentException($"There is no block '{name}'.");
        string[] lines = text.ReplaceLineEndings("\n").Split('\n');
        StringBuilder own = new();
        int depth = 0;
        bool opened = false;
        for (int i = Math.Max(0, block.Line - 1); i < lines.Length; i++)
        {
            own.AppendLine(lines[i]);
            depth += lines[i].Count(c => c == '{') - lines[i].Count(c => c == '}');
            opened |= lines[i].Contains('{', StringComparison.Ordinal);
            if (opened && depth <= 0) break;
        }

        return own + "\n" + Impact(path, name);
    }

    private string FileText(string path, int offset)
    {
        if (string.IsNullOrWhiteSpace(path) || ProjectPath.IsPrivate(path)) throw new ArgumentException("Give a file of your copy.");
        string full = ProjectPath.Resolve(new PhysicalFileSystem(), root, path);
        if (!File.Exists(full)) throw new ArgumentException($"There is no file '{path}' in your copy.");
        long most = Ample.Engine.Tracker.TrackerAssist.IsText(full) ? AssistantWorkspace.MaxTrackerBytes : MaxSongBytes;
        if (new FileInfo(full).Length > most) throw new ArgumentException($"That file is too big (over {most / 1024 / 1024} MB).");
        string text = File.ReadAllText(full);
        int start = Math.Clamp(offset, 0, text.Length);
        int length = Math.Min(FilePage, text.Length - start);
        return text.Substring(start, length) + (start + length < text.Length ? $"\n… more: call again with offset={start + length}." : string.Empty);
    }

    private string Batch(JsonArray? calls)
    {
        if (calls is null || calls.Count is 0 or > MaxBatch) throw new ArgumentException($"Give 1 to {MaxBatch} calls.");
        HashSet<string> readOnly = [.. ToolList().OfType<JsonObject>().Where(t => t["annotations"]?["readOnlyHint"]?.GetValue<bool>() == true).Select(t => t["name"]!.GetValue<string>())];
        readOnly.Remove("ample_batch");
        StringBuilder answer = new();
        foreach (JsonNode? item in calls)
        {
            string tool = item?["tool"] is JsonValue named ? named.ToString() : string.Empty;
            answer.Append("=== ").AppendLine(tool);
            if (!readOnly.Contains(tool))
            {
                answer.AppendLine("Only read-only ample tools go in a batch.");
                continue;
            }

            JsonObject result = Call(tool, item!["arguments"] as JsonObject ?? []);
            answer.AppendLine(result["content"]![0]!["text"]!.GetValue<string>());
        }

        return answer.ToString();
    }

    private string Findings(string text)
    {
        if (string.IsNullOrWhiteSpace(text) || text.Length > 20000) throw new ArgumentException("Give at most 20000 characters of remarks.");
        string relative = "notes/ai-findings/" + DateTime.Now.ToString("yyyyMMdd-HHmmss", CultureInfo.InvariantCulture) + "-" + Guid.NewGuid().ToString("N")[..4] + ".md";
        string target = InCopy(relative);
        Directory.CreateDirectory(Path.GetDirectoryName(target)!);
        File.WriteAllText(target, text, new UTF8Encoding(false));
        return "Written to " + relative + " in your copy; the person gets it with the proposal.";
    }

    private string Offered()
    {
        string folder = Path.Combine(Path.GetDirectoryName(root)!, "attachments");
        if (!Directory.Exists(folder)) return "The person attached no files.";
        StringBuilder answer = new();
        foreach (FileInfo file in new DirectoryInfo(folder).EnumerateFiles().Where(f => (f.Attributes & FileAttributes.ReparsePoint) == 0).Take(20))
        {
            answer.Append("attachments/").Append(file.Name).Append("  (").Append(file.Length / 1024).AppendLine(" KB)");
            if (file.Extension.ToLowerInvariant() is ".wav" or ".mp3" or ".flac" or ".ogg" or ".aif" or ".aiff" or ".m4a" && file.Length <= MaxAudioBytes)
            {
                answer.AppendLine("  " + AudioAnalyzer.Analyze(SampleSet.ReadWav(SampleSetTools.ReadAsWav(file.FullName), 44100), 44100).ToJsonString());
            }
        }

        return answer.ToString();
    }

    private string Obsolete(int number) => AssistantClips.Retire(Path.GetDirectoryName(root)!, number)
        ? $"Sound {number} is taken back."
        : throw new ArgumentException($"There is no presented sound {number}.");

    private static string MachineReport() => DoctorReport.Text(DoctorChecks.Machine(
        ExportEngines.Here(fresh: true), SongExport.FindFfmpeg(), CodexLocator.Find(null) is not null, [.. AudioDevices.List().Select(d => d.Name)]));

    private string WriteOutside(string path, string text)
    {
        AssistantSettings allowed = Permissions();
        if (allowed.WriteOutside == AssistantSettings.OutsideNever) return "The person's setting says: never write outside the project.";
        if (string.IsNullOrWhiteSpace(path) || !Path.IsPathFullyQualified(path) || Path.GetDirectoryName(path) is not { } folder || !AssistantGrants.MayBeGranted(folder))
        {
            throw new ArgumentException("Give the full path of a file in an ordinary folder (not a drive root, the profile folder, a system, program or settings folder, or a link).");
        }

        string name = Path.GetFileName(path);
        if (!OutsideExtensions.Contains(Path.GetExtension(name), StringComparer.OrdinalIgnoreCase) || name.Contains(':', StringComparison.Ordinal) || AssistantWorkspace.SteersAnAssistant(name))
        {
            throw new ArgumentException("Only a new text file can be made there: " + string.Join(", ", OutsideExtensions) + ".");
        }

        if (text.Length > 2_000_000) throw new ArgumentException("At most 2 million characters.");
        string full = Path.GetFullPath(path);
        if (File.Exists(full) || Directory.Exists(full)) throw new ArgumentException("That file exists already; nothing is overwritten.");
        AssistantGrants grants = new(() => false, () => allowed.Grants, _ => { });
        bool granted = (assetRoot is not null && grants.Allows(assetRoot, folder)) || taskFolders.Any(f => AssistantGrants.IsUnder(f, folder));
        // live and bare metal ask nothing: there only what was allowed before counts
        if (!granted && (allowed.Risk != KodaRisk.Safe || !ConfirmWrite(full))) return "Not allowed: nothing was written.";
        if (!AssistantGrants.MayBeGranted(folder)) throw new ArgumentException("The folder changed; nothing was written.");
        Directory.CreateDirectory(folder);
        using (FileStream file = new(full, FileMode.CreateNew, FileAccess.Write))
        {
            byte[] bytes = new UTF8Encoding(false).GetBytes(text);
            file.Write(bytes);
        }

        return "Created " + full + ".";
    }
}
