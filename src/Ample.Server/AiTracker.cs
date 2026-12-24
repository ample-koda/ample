using System.Text.Json;
using System.Text.Json.Nodes;
using Ample.Audio.Engine;
using Ample.Audio.IO;
using Ample.Core.Abstractions;
using Ample.Engine.Tracker;
using Ample.Language;

namespace Ample.Server;

/// <summary>
/// Trackers for an assistant task: the logic is <see cref="TrackerAssist"/>, shared with the native Studio; here only the files are named, those of the proposal over those of the project.
/// </summary>
internal sealed partial class AiService
{
    // the files of the proposal follow no link (TaskFiles): the sandbox of the assistant may put one anywhere in the working folder
    private BuildFiles TrackerFilesOf(AiTask task)
    {
        BuildFiles above = ProposalFiles(task), project = BuildFiles.Of(s.Root, null);
        return new BuildFiles(s.Root, null, f => above.ReadText(f) ?? project.ReadText(f), f => above.ReadBytes(f) ?? project.ReadBytes(f))
        {
            Above = task.ProjectDir,
            AboveAt = path => TaskFiles.InProject(task, path),
            AboveOpen = full => TaskFiles.Open(task, full),
        };
    }

    // reads a song of the proposal with its components and the settings of the project
    private Func<string, AmpleDocument> TrackerSongs(AiTask task) => text =>
    {
        using TaskFiles.PrivateFolder copy = TaskFiles.Snapshot(task);
        return s.Modules(copy.Root, behind: s.Root).ParseExpanded(text, s.Spec);
    };

    private static AiTask TaskOf(string token) => ContextTokens.TryGetValue(token, out AiTask? t) ? t : throw new AmpleException("AMP5458", "This task is no longer running.");

    private static string ProposalPath(string path)
    {
        string rel = AiContext.Norm(path);
        return rel.StartsWith("project/", StringComparison.OrdinalIgnoreCase) ? rel[8..] : rel;
    }

    // a number or a yes of the model comes as JSON or as text
    private static string Word(JsonElement body, string name) => !body.TryGetProperty(name, out JsonElement v) || v.ValueKind is JsonValueKind.Null or JsonValueKind.Undefined ? string.Empty
        : v.ValueKind == JsonValueKind.String ? v.GetString() ?? string.Empty : v.GetRawText();

    /// <summary>The tool <c>ample_tracker</c>: a part of a tracker of the proposal or the project.</summary>
    /// <param name="token">The token of the task.</param>
    /// <param name="argument">Gives an argument of the call.</param>
    /// <param name="ct">Stops the work.</param>
    /// <returns>The answer, with the content of the module in a frame.</returns>
    public JsonObject Tracker(string token, Func<string, string> argument, CancellationToken ct)
    {
        AiTask task = TaskOf(token);
        string path = ProposalPath(argument("path"));
        if (path.Length == 0) path = task.Request.Song;
        if (ProjectPath.IsPrivate(path)) throw new AmpleException("AMP5458", "That is the private folder of the project.");
        return TrackerAssist.Read(TrackerFilesOf(task), name => name == "path" ? path : argument(name), TrackerSongs(task), ct);
    }

    /// <summary>The tool <c>ample_import_tracker</c>: a module of the project becomes a tracker block of a song of the proposal. Nothing of the project changes before Accept.</summary>
    /// <param name="token">The token of the task.</param>
    /// <param name="body">The arguments.</param>
    /// <param name="ct">Stops the work.</param>
    /// <returns>What was made and what was lost.</returns>
    public JsonObject ImportTracker(string token, JsonElement body, CancellationToken ct)
    {
        AiTask task = TaskOf(token);
        string mode = Word(body, "mode");
        if (task.Request.Kind == "explain" && mode != "inspect")
            throw new AmpleException("AMP5458", "This task only asks for an explanation: nothing is imported. mode=inspect tells what a module is.");
        string song = ProposalPath(Word(body, "path"));
        if (song.Length == 0) song = task.Request.Song;
        string source = ProposalPath(Word(body, "source"));
        if (ProjectPath.IsPrivate(song) || ProjectPath.IsPrivate(source)) throw new AmpleException("AMP5458", "That is the private folder of the project.");
        BuildFiles files = TrackerFilesOf(task);
        TrackerImporter importer = new(TrackerSongs(task), s.Spec);
        (string? text, IReadOnlyList<(string Path, byte[] Bytes)> made, JsonObject answer) = TrackerAssist.Import(
            files, name => name switch { "path" => song, "source" => source, _ => Word(body, name) }, importer, wanted => FreeInProposal(task, wanted), ct);
        if (text is null) return answer;
        string file = TaskFiles.InProject(task, song);
        string before = files.ReadText(song) ?? string.Empty;
        if (!File.Exists(file) && File.Exists(ProjectPath.Resolve(s.Fs, s.Root, song))) task.Baseline.TryAdd(song, before);
        StageSounds(task, made);
        TaskFiles.WriteText(task, file, text);
        task.LastActive = DateTimeOffset.UtcNow;
        task.Add("file", $"imported {source} into {song}" + (made.Count > 0 ? $" with {string.Join(", ", made.Select(f => f.Path))}" : string.Empty));
        List<string> fresh = [.. NewProblems(task, song), .. made.Where(f => TrackerAssist.IsText(f.Path)).SelectMany(f => NewProblems(task, f.Path))];
        answer["ok"] = fresh.Count == 0;
        answer["path"] = song;
        answer["newProblems"] = new JsonArray([.. fresh.Take(20).Select(p => (JsonNode)JsonValue.Create(p)!)]);
        answer["diff"] = AiDiff.Unified(before, text, song);
        return answer;
    }

    // a name that neither the project nor the proposal has: the name of one of them is free only when the other says so too
    private string? FreeInProposal(AiTask task, string wanted)
    {
        List<string> taken = [];
        for (int attempt = 0; attempt < 100; attempt++)
        {
            if (TrackerNewFiles.Free(s.Root, wanted, taken) is not { } name) return null;
            if (!File.Exists(TaskFiles.InProject(task, name))) return name;
            taken.Add(name);
        }

        return null;
    }

    private TrackerAssistEdit TrackerEditOf(AiTask task, string path, CancellationToken ct) => new(TrackerFilesOf(task), path, TrackerSongs(task), ct);

    // the samples first, then the other text: the text that the call names is written by the caller, last
    private void StageOfEdit(AiTask task, AiEdit.Result result)
    {
        StageSounds(task, result.Sounds);
        foreach ((string path, string text) in result.Texts)
        {
            if (ProjectPath.IsPrivate(path)) throw new AmpleException("AMP5458", $"{path} is not a file of the proposal that can be edited.");
            string file = TaskFiles.InProject(task, path), live = ProjectPath.Resolve(s.Fs, s.Root, path);
            if (!File.Exists(file) && File.Exists(live)) task.Baseline.TryAdd(path, File.ReadAllText(live));
            TaskFiles.WriteText(task, file, text);
            task.Add("file", $"edited {path}");
        }
    }

    // binary files of a proposal lie in its working copy: Accept and the temporary builds take them from there (StagedBinaries)
    private static void StageSounds(AiTask task, IReadOnlyList<(string Path, byte[] Bytes)> sounds)
    {
        List<string> written = [];
        try
        {
            foreach ((string path, byte[] bytes) in sounds)
            {
                string full = TaskFiles.InProject(task, path);
                TaskFiles.WriteBytes(task, full, bytes, overwrite: false);
                written.Add(full);
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or AmpleException or ArgumentException)
        {
            foreach (string full in written) TaskFiles.TryDelete(task, full);
            throw new AmpleException("AMP5458", "The sample could not be written, so nothing is changed: " + ex.Message);
        }
    }

    // the problems of a tracker text that it did not have when the task began, each with its line
    private IEnumerable<string> TrackerProblems(AiTask task, string path, string text, string? before)
    {
        BuildFiles files = TrackerFilesOf(task);
        IReadOnlyDictionary<string, string> was = before is null ? new Dictionary<string, string>() : TrackerAssist.Problems(files, path, before, CancellationToken.None);
        return TrackerAssist.Problems(files, path, text, CancellationToken.None).Where(p => !was.ContainsKey(p.Key)).Select(p => $"{path}: {p.Value}");
    }
}
