using System.IO;
using System.Text;
using System.Text.Json.Nodes;
using Ample.Audio.IO;
using Ample.Audio.Midi;
using Ample.Storage.Projects;

namespace Ample.Serendipity;

/// <summary>
/// The web assistant's memory, score import and file tools in the Studio's server. The notes live in the real project's <c>.ample/ai/memory</c>, the same files the web
/// writes; the other three work in the copy only, so they reach the project through the proposal.
/// </summary>
public sealed partial class AssistantTools
{
    /// <summary>The largest score that is imported.</summary>
    public const long MaxScoreBytes = 4L * 1024 * 1024;

    private static IEnumerable<JsonObject> FileTools() =>
    [
        Tool("ample_memory_read", "Read the notes kept for later tasks: scope=project (taste, agreements, decisions) or scope=song (give the song's path).",
            ("scope", "string", "project or song.", true), ("song", "string", "The song, for scope=song.", false)),
        Editing(Tool("ample_memory_write", "Keep a short durable note for later tasks. mode=append (default) or replace.",
            ("scope", "string", "project or song.", true), ("text", "string", "The note.", true), ("song", "string", "The song, for scope=song.", false),
            ("mode", "string", "append or replace.", false))),
        Editing(Tool("ample_import_score", "Turn a MIDI (.mid) or MusicXML (.musicxml, .xml) file of the project into sequence text in your copy.",
            ("source", "string", "The score file, relative to the project.", true), ("destination", "string", "A new file in the copy, for example song.sequence.txt.", true))),
        Editing(Tool("ample_copy_file", "Copy a text file in your copy to a new path, without overwriting.", ("source", "string", "From.", true), ("destination", "string", "To.", true))),
        Editing(Tool("ample_move_file", "Move a text file in your copy to a new path, without overwriting.", ("source", "string", "From.", true), ("destination", "string", "To.", true))),
    ];

    private string? CallFileTool(string name, JsonObject arguments)
    {
        string Arg(string key) => arguments[key] is JsonValue value ? value.ToString() : string.Empty;
        return name switch
        {
            "ample_memory_read" => AiMemory.Read(MemoryRoot(Arg("scope"), Arg("song")), Arg("scope"), Arg("song")).ToJsonString(),
            "ample_memory_write" => AiMemory.Write(MemoryRoot(Arg("scope"), Arg("song")), Arg("scope"), Arg("song"), Arg("text"), Arg("mode"), DateTimeOffset.Now).ToJsonString(),
            "ample_import_score" => ImportScore(Arg("source"), Arg("destination")),
            "ample_copy_file" => Place(Arg("source"), Arg("destination"), move: false),
            "ample_move_file" => Place(Arg("source"), Arg("destination"), move: true),
            _ => null,
        };
    }

    // the project the notes belong to, after a check that no part of the way to the file is a link that leads out of it
    private string MemoryRoot(string scope, string song)
    {
        string project = assetRoot ?? root;
        string file = AiMemory.FileOf(project, scope, song);
        for (string? at = file; at is not null && at.Length > project.Length; at = Path.GetDirectoryName(at))
        {
            if ((File.Exists(at) || Directory.Exists(at)) && (File.GetAttributes(at) & FileAttributes.ReparsePoint) != 0) throw new ArgumentException("The notes folder has a link in it.");
        }

        return project;
    }

    // a file of the copy that the assistant may change
    private string InCopy(string relative)
    {
        if (!AssistantWorkspace.IsAllowedPath(relative.Replace('\\', '/'))) throw new ArgumentException($"'{relative}' is not a file the assistant may change.");
        return ProjectPath.Resolve(new PhysicalFileSystem(), root, relative);
    }

    private string Place(string source, string destination, bool move)
    {
        string from = InCopy(source), to = InCopy(destination);
        if (!File.Exists(from)) throw new ArgumentException($"There is no file '{source}' in the copy.");
        if (File.Exists(to) || Directory.Exists(to)) throw new ArgumentException($"'{destination}' exists already.");
        Directory.CreateDirectory(Path.GetDirectoryName(to)!);
        if (move) File.Move(from, to);
        else File.Copy(from, to);
        return (move ? "Moved " : "Copied ") + source + " to " + destination + ".";
    }

    private string ImportScore(string source, string destination)
    {
        if (string.IsNullOrWhiteSpace(source) || ProjectPath.IsPrivate(source)) throw new ArgumentException("Give source: a score file of the project.");
        string from = ProjectPath.Resolve(new PhysicalFileSystem(), assetRoot ?? root, source);
        if (!File.Exists(from)) throw new ArgumentException($"There is no file '{source}'.");
        if (new FileInfo(from).Length > MaxScoreBytes) throw new ArgumentException("That score is too big (over 4 MB).");
        string to = InCopy(destination);
        if (File.Exists(to)) throw new ArgumentException($"'{destination}' exists already.");
        string title = Path.GetFileNameWithoutExtension(from);
        ScoreImportResult result = Path.GetExtension(from).ToLowerInvariant() switch
        {
            ".mid" or ".midi" => ScoreImport.FromMidi(File.ReadAllBytes(from), title, 4),
            ".musicxml" or ".xml" => ScoreImport.FromMusicXml(File.ReadAllText(from), title, 4),
            _ => throw new ArgumentException("Only .mid, .midi, .musicxml and .xml can be imported here."),
        };
        Directory.CreateDirectory(Path.GetDirectoryName(to)!);
        File.WriteAllText(to, result.SequenceText, new UTF8Encoding(false));
        return $"Wrote {destination}: {result.Parts} part(s), {result.Notes} notes, {result.Bars} bars at {result.Tempo:0.##} BPM."
            + (result.Warnings.Count > 0 ? " Warnings: " + string.Join("; ", result.Warnings.Take(10)) : string.Empty);
    }
}
