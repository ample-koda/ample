using System.Text.Json;
using System.Text.Json.Nodes;
using Ample.Audio.Engine;
using Ample.Core.Abstractions;
using Ample.Language;

namespace Ample.Server;

/// <summary>The note tools of an assistant task: the logic is <see cref="NoteTools"/>, shared with the native Studio; here only the task's proposal is read.</summary>
internal sealed partial class AiService
{
    private (AmpleDocument Doc, AiTask Task, string Path) ProposalSong(string token, string path)
    {
        AiTask task = ContextTokens.TryGetValue(token, out AiTask? t) ? t : throw new AmpleException("AMP5458", "This task is no longer running.");
        string rel = AiContext.Norm(path ?? string.Empty);
        if (rel.StartsWith("project/", StringComparison.OrdinalIgnoreCase)) rel = rel[8..];
        if (rel.Length == 0) rel = task.Request.Song;
        string file = TaskFiles.InProject(task, rel);
        if (!File.Exists(file)) throw new AmpleException("AMP5458", $"There is no song '{rel}' in the proposal (check the path with ample_project).");
        return (ParseProposal(task, file, rel), task, rel);
    }

    // the files of the proposal, each through the check that refuses a link in the working folder
    private static BuildFiles ProposalFiles(AiTask task) => new(
        task.ProjectDir, null, file => TaskFiles.ReadText(task, TaskFiles.InProject(task, file)), file => ProposalBytes(task, TaskFiles.InProject(task, file)));

    private static byte[]? ProposalBytes(AiTask task, string full)
    {
        return File.Exists(full) ? TaskFiles.ReadBytes(task, full) : null;
    }

    private static string Argument(JsonElement body, string name) => body.TryGetProperty(name, out JsonElement v) && v.ValueKind == JsonValueKind.String ? v.GetString() ?? string.Empty : string.Empty;

    /// <summary>The notes of a clip, a sequencer channel or an expression, and when a second one is given: whether they are the same.</summary>
    public JsonObject ResolveNotes(string token, JsonElement body)
    {
        (AmpleDocument doc, AiTask task, string rel) = ProposalSong(token, Argument(body, "path"));
        return NoteTools.Resolve(doc, rel, ProposalFiles(task), name => Argument(body, name));
    }

    /// <summary>Looks for a shorter way to write the notes of a clip or a sequencer channel.</summary>
    public JsonObject FindPatterns(string token, JsonElement body)
    {
        (AmpleDocument doc, AiTask task, string rel) = ProposalSong(token, Argument(body, "path"));
        return NoteTools.Patterns(doc, rel, ProposalFiles(task), name => Argument(body, name));
    }
}
