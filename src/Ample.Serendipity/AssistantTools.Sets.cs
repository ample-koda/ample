using System.IO;
using System.Text.Json;
using System.Text.Json.Nodes;
using Ample.Audio.Engine;
using Ample.Audio.IO;
using Ample.Storage.Projects;

namespace Ample.Serendipity;

/// <summary>
/// The web's sample-set, move and history tools. <c>ample_sample_set_add</c> adds one recording to a sample set in the copy; <c>ample_move</c> moves a text file of the copy and
/// changes the lines that name it; <c>ample_history</c> lists the person's kept conversations of this project.
/// </summary>
public sealed partial class AssistantTools
{
    private static IEnumerable<JsonObject> SetTools() =>
    [
        Editing(Tool("ample_sample_set_add", "Add one recording to a sample set (a folder under samples/, files named by note such as c3.wav) in your copy.",
            ("source", "string", "An audio file of the project, or assets/web/<name> you fetched.", true),
            ("destination", "string", "samples/<set>/<note>.wav", true), ("loop", "string", "true to find loop points.", false))),
        Editing(Tool("ample_move", "Move or rename a song, module or other text file in your copy; every line that points at it follows.",
            ("source", "string", "From.", true), ("destination", "string", "To.", true))),
        Tool("ample_history", "What the person asked before in this project (kept conversations): the request and the summary."),
    ];

    private string? CallSetTool(string name, JsonObject arguments)
    {
        string Arg(string key) => arguments[key] is JsonValue value ? value.ToString() : string.Empty;
        return name switch
        {
            "ample_sample_set_add" => AddToSet(Arg("source"), Arg("destination").Replace('\\', '/'), Arg("loop") is "true" or "True"),
            "ample_move" => MoveWithLines(Arg("source").Replace('\\', '/'), Arg("destination").Replace('\\', '/')),
            "ample_history" => History(),
            _ => null,
        };
    }

    private string AddToSet(string source, string destination, bool loop)
    {
        if (string.IsNullOrWhiteSpace(source) || ProjectPath.IsPrivate(source)) throw new ArgumentException("Give source: an audio file.");
        if (!destination.StartsWith("samples/", StringComparison.Ordinal) || destination.Split('/').Length < 3 || !destination.EndsWith(".wav", StringComparison.OrdinalIgnoreCase))
        {
            throw new ArgumentException("The destination is samples/<set>/<note>.wav.");
        }

        PhysicalFileSystem fs = new();
        string from = ProjectPath.Resolve(fs, root, source);
        if (!File.Exists(from)) from = ProjectPath.Resolve(fs, assetRoot ?? root, source);
        if (!File.Exists(from)) throw new ArgumentException($"There is no audio file '{source}'.");
        if (new FileInfo(from).Length > MaxAudioBytes) throw new ArgumentException("That file is too big.");
        string to = InCopy(destination);
        if (File.Exists(to) || (assetRoot is not null && File.Exists(ProjectPath.Resolve(fs, assetRoot, destination)))) throw new ArgumentException($"'{destination}' exists already.");
        byte[] wav = SampleSetTools.ReadAsWav(from);
        if (wav.Length > AssistantWorkspace.MaxFetchedBytes) throw new ArgumentException("That recording is larger than 25 MB; cut it first.");
        Directory.CreateDirectory(Path.GetDirectoryName(to)!);
        File.WriteAllBytes(to, wav);
        if (!loop) return "Added " + destination + ".";

        string folder = destination[..destination.LastIndexOf('/')];
        string settings = InCopy(folder + "/" + SampleSet.SettingsFile);
        string existing = File.Exists(settings) ? File.ReadAllText(settings) : string.Empty;
        LoopPoints? points = SampleSetTools.FindLoop(wav);
        string name = SampleName.Parse(Path.GetFileNameWithoutExtension(destination).ToLowerInvariant()).Base;
        Ample.Audio.IO.ProjectText.Write(settings, SampleSetTools.MergeSettings(existing, name, points, (JsonElement?)null));
        return "Added " + destination + (points is null ? "; no loop was found, so it plays once." : "; loop points are written.");
    }

    private string MoveWithLines(string source, string destination)
    {
        string from = InCopy(source), to = InCopy(destination);
        if (!File.Exists(from)) throw new ArgumentException($"There is no file '{source}' in the copy (audio files cannot be moved from here).");
        if (File.Exists(to) || Directory.Exists(to)) throw new ArgumentException($"'{destination}' exists already.");
        List<(string Path, string Text)> texts = [];
        foreach (string file in Directory.EnumerateFiles(root, "*", new EnumerationOptions { RecurseSubdirectories = true, AttributesToSkip = FileAttributes.ReparsePoint }))
        {
            string relative = Path.GetRelativePath(root, file).Replace('\\', '/');
            if (AssistantWorkspace.IsAllowedPath(relative) && Path.GetExtension(file).ToLowerInvariant() is ".amplet" or ".amplec" or ".ampleseq" or ".ampletracker"
                && new FileInfo(file).Length <= MaxSongBytes)
            {
                texts.Add((relative, File.ReadAllText(file)));
            }
        }

        RefactorPlan plan = ProjectRefactor.Plan(texts, source, destination, false);
        foreach ((string path, string text) in plan.Texts) Ample.Audio.IO.ProjectText.Write(InCopy(path), text);
        Directory.CreateDirectory(Path.GetDirectoryName(to)!);
        File.Move(from, to);
        return $"Moved {source} to {destination}; {plan.Edits.Count} line(s) changed.";
    }

    // the kept conversations lie next to the task's own folder
    private string History()
    {
        string? mine = Path.GetDirectoryName(Path.GetDirectoryName(root));
        if (mine is null || assetRoot is null) return "There is no history here.";
        IReadOnlyList<SavedAssistantSession> sessions = AssistantSessionStore.Load(mine, assetRoot);
        return sessions.Count == 0
            ? "No earlier conversations are kept."
            : string.Join("\n", sessions.Take(20).Select(s => $"{s.SavedUtc:yyyy-MM-dd HH:mm}  {s.Prompt}\n    {s.Summary}"));
    }
}
