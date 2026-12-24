using Ample.Language;

namespace Ample.Serendipity;

/// <summary>An editor the Playlist can open for a block: what it is ("notes", "melody", "parameters", "file") and what the menu says.</summary>
/// <param name="Kind">The kind.</param>
/// <param name="Label">The menu text.</param>
public sealed record PlaylistEditor(string Kind, string Label);

/// <summary>
/// The editors a block of the Playlist opens (plan/playlist-view PV11, plan/native-studio-gaps.md L1): the notes of a midi-clip in the piano roll, its melody or chords
/// line in the melody editor, the parameters of any block in a controls window, and the sequence file of a sequencer. The same editors the board opens; nothing new.
/// What a lane row shows on its bar (a drum pattern, a sequence file) comes from here too.
/// </summary>
public static class PlaylistEditors
{
    /// <summary>Gives the editors a block has.</summary>
    /// <param name="doc">The song.</param>
    /// <param name="block">The block.</param>
    /// <returns>The editors, the most specific first.</returns>
    public static IReadOnlyList<PlaylistEditor> For(AmpleDocument doc, string block)
    {
        ArgumentNullException.ThrowIfNull(doc);
        if (ModuleFile(doc, block) is not null) return [new("module", "Open the module")];
        if (doc.Blocks.FirstOrDefault(b => b.Name == block) is not { } node) return [];
        List<PlaylistEditor> list = [];
        if (node.Type is "midi-clip" or "midi" && node.Parameters.Any(p => p.Name is "notes" or "file")) list.Add(new("notes", "Notes in the piano roll"));
        if (node.Type == "midi-clip" && node.Parameters.FirstOrDefault(p => p.Name is "melody" or "chords") is { } line) list.Add(new("melody", $"The {line.Name} editor..."));
        if (node.Type == "sequencer" && FileOf(node) is { Length: > 0 }) list.Add(new("file", "Open the sequence file"));
        if (node.Type == "sequencer" && FileOf(node) is { Length: > 0 }) list.Add(new("embed", "Keep the sequence in the song"));
        if (node.Type == "sequencer" && node.Parameters.Any(p => p.Name == "sequence")) list.Add(new("sequence", "Open the sequencer"));
        if (node.Type == "sequencer" && node.Parameters.Any(p => p.Name == "sequence")) list.Add(new("extract", "Extract the sequence to a file"));
        if (node.Type == "tracker") list.Add(new("tracker", "Open the tracker..."));
        list.Add(new("parameters", "Parameters..."));
        return list;
    }

    /// <summary>Gives the file of the module a block is an instance of (relative to the project, to be resolved before it is opened), or null.</summary>
    /// <param name="doc">The song.</param>
    /// <param name="block">The block.</param>
    /// <returns>The path under the modules folder, or null when the block is no module instance.</returns>
    public static string? ModuleFile(AmpleDocument doc, string block)
    {
        ArgumentNullException.ThrowIfNull(doc);
        return doc.Uses.FirstOrDefault(u => u.Instance == block) is { Module.Length: > 0 } use ? "modules/" + use.Module + ".module" : null;
    }

    /// <summary>Gives the text a row of the block shows on its bar: the pattern of a drums block, the file of a sequencer or a tracker, or null.</summary>
    /// <param name="doc">The song.</param>
    /// <param name="block">The block.</param>
    /// <returns>The text, or null.</returns>
    public static string? BarLabel(AmpleDocument doc, string block)
    {
        ArgumentNullException.ThrowIfNull(doc);
        return doc.Blocks.FirstOrDefault(b => b.Name == block) switch
        {
            { Type: "drums" } d => d.Parameters.FirstOrDefault(p => p.Name == "pattern")?.Value is { Length: > 0 } pattern ? "pattern " + Unquote(pattern) : null,
            { Type: "sequencer" or "tracker" } s => FileOf(s) is { Length: > 0 } file ? file : null,
            _ => null,
        };
    }

    /// <summary>Gives the file a block reads (its <c>file</c> parameter, unquoted), or null.</summary>
    /// <param name="node">The block.</param>
    /// <returns>The path as written in the song (relative to the project), or null.</returns>
    public static string? FileOf(BlockNode node) =>
        node?.Parameters.FirstOrDefault(p => p.Name == "file")?.Value is { Length: > 0 } value ? Unquote(value) : null;

    /// <summary>
    /// Resolves a file a block names inside the project for opening: through <c>ProjectPath.Resolve</c> with the file system
    /// (a path that climbs out, is absolute, or goes through a link out of the project is refused), never the private folder, and only a file that exists.
    /// </summary>
    /// <param name="fs">The file system.</param>
    /// <param name="projectRoot">The folder of the project.</param>
    /// <param name="relative">The path as the song writes it.</param>
    /// <returns>The full path, or why not.</returns>
    public static (string? Full, string? Error) ResolveFile(Ample.Core.Abstractions.IFileSystem fs, string projectRoot, string relative)
    {
        ArgumentNullException.ThrowIfNull(fs);
        string full;
        try
        {
            if (Ample.Audio.IO.ProjectPath.IsPrivate(relative)) return (null, "That is the private folder of the project: it is not opened.");
            full = Ample.Audio.IO.ProjectPath.Resolve(fs, projectRoot, relative);
        }
        catch (Ample.Core.Abstractions.AmpleException ex)
        {
            return (null, "The file cannot be opened: " + ex.Message);
        }

        return fs.FileExists(full) ? (full, null) : (null, $"There is no file \"{relative}\" in the project.");
    }

    private static string Unquote(string value) => value.Length >= 2 && value[0] == '"' && value[^1] == '"' ? value[1..^1] : value;
}
