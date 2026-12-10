using System.IO;
using System.Text.Json.Nodes;
using Ample.Audio.Engine;
using Ample.Audio.IO;

namespace Ample.Serendipity;

/// <summary>The note tools (<see cref="NoteTools"/>, shared with the web): compare notes, and find a shorter way to write them. Read only, songs of the copy.</summary>
public sealed partial class AssistantTools
{
    private static IEnumerable<JsonObject> NoteToolList() =>
    [
        Tool("ample_resolve_notes", "The notes of a midi-clip, a sequencer channel or a note expression in one form; with compare_block or compare_expression: whether they are the same.",
            ("path", "string", "The song.", true), ("block", "string", "A block.", false), ("channel", "string", "A sequencer channel.", false),
            ("expression", "string", "A note expression instead of a block.", false), ("compare_block", "string", "Compare with this block.", false),
            ("compare_channel", "string", "Its channel.", false), ("compare_expression", "string", "Or this expression.", false)),
        Tool("ample_find_patterns", "Find a shorter way to write the notes of a midi-clip or a sequencer channel; every candidate is checked against the original.",
            ("path", "string", "The song.", true), ("block", "string", "The block.", true), ("channel", "string", "A sequencer channel.", false)),
    ];

    private string? CallNoteTool(string name, JsonObject arguments)
    {
        if (name is not ("ample_resolve_notes" or "ample_find_patterns")) return null;
        string Arg(string key) => arguments[key] is JsonValue value ? value.ToString() : string.Empty;
        string path = Arg("path");
        (_, string text) = Song(path);
        string? ReadFile(string file)
        {
            if (ProjectPath.IsPrivate(file)) return null;
            string full = ProjectPath.Resolve(new PhysicalFileSystem(), root, file);
            return File.Exists(full) && new FileInfo(full).Length <= MaxSongBytes ? File.ReadAllText(full) : null;
        }

        JsonObject answer = name == "ample_resolve_notes" ? NoteTools.Resolve(Parse(text), path, ReadFile, Arg) : NoteTools.Patterns(Parse(text), path, ReadFile, Arg);
        return answer.ToJsonString();
    }
}
