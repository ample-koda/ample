using System.Text;
using Ample.Audio.Engine;
using Ample.Audio.Tracker;
using Ample.Language;
using Ample.Tracker;

namespace Ample.Engine.Tracker;

/// <summary>Where the music of a tracker block is kept: in the song, in a text file or in the module it came from. Each move is one step of Undo. Nothing here writes: it gives the
/// text of the song and the new files, so the Studio, the server and the command line do the same.</summary>
/// <param name="files">The files of the project.</param>
/// <param name="parse">Reads a song.</param>
/// <param name="spec">The block types.</param>
/// <param name="free">Gives a path that no file has, or null when there are too many.</param>
public sealed class TrackerMusicMoves(BuildFiles files, Func<string, AmpleDocument> parse, SpecData spec, Func<string, string?> free)
{
    private const string TooMany = "There are too many files with this name.";

    /// <summary>Puts the music that a block keeps in the song in a file of its own; the block then plays that file.</summary>
    /// <param name="song">The song.</param>
    /// <param name="block">The block.</param>
    /// <returns>The song and the file.</returns>
    public TrackerSongAction Extract(string song, string block)
    {
        if (Of(song, block) is not { } node) return NoBlock(block);
        if (EmbeddedText.Find(song, node.Line, "source") is not { } part) return Refused($"{block} keeps no music in the song.");
        // the text names its samples from the project; the ones next to the new file are named from there, or the file could only be read as a part of this project
        if (free($"{TrackerImporter.Folder}/{TrackerNewFiles.SafeStem(block)}.ampletracker") is not { } path) return Refused(TooMany);
        return EmbeddedText.Replace(song, node.Line, "source", "file " + TrackerImporter.Written(path)) is { } next
            ? new TrackerSongAction(next, [(path, Encoding.UTF8.GetBytes(TrackerSongPaths.ToFile(part.Text, path)))], [], null, block)
            : Refused($"{block} keeps no music in the song.");
    }

    /// <summary>Takes the music that a block plays from a file into the song. The file stays. A module becomes a text, with its samples as files.</summary>
    /// <param name="song">The song.</param>
    /// <param name="block">The block.</param>
    /// <param name="token">Stops the work.</param>
    /// <returns>The song and the files of the samples.</returns>
    public TrackerSongAction Embed(string song, string block, CancellationToken token)
    {
        if (Of(song, block) is not { } node) return NoBlock(block);
        string file = FileOf(node);
        if (file.Length == 0) return Refused($"{block} plays no file.");
        if (!file.EndsWith(".ampletracker", StringComparison.OrdinalIgnoreCase)) return Editable(song, block, inline: true, token);
        if (files.ReadText(file) is not { } music) return Refused($"{file} cannot be read, so it is not taken into the song.");
        // in the song the samples are named from the project
        string placed = TrackerSongPaths.ToProject(music, file, p => files.ReadBytes(p) is not null);
        return WithSource(song, node, placed) is { } next ? new TrackerSongAction(next, [], [], null, block) : Refused("The block has no room for the music.");
    }

    /// <summary>Makes a text of the module that a block plays. The module file stays as it is.</summary>
    /// <param name="song">The song.</param>
    /// <param name="block">The block.</param>
    /// <param name="inline">Whether the text goes into the song instead of into a file.</param>
    /// <param name="token">Stops the work.</param>
    /// <returns>The song and the files.</returns>
    public TrackerSongAction Editable(string song, string block, bool inline, CancellationToken token)
    {
        if (Of(song, block) is not { } node) return NoBlock(block);
        TrackerLoadResult load = TrackerFiles.TryLoad(files, node, TrackerLimits.Default, token);
        if (load.Loaded is not { } loaded) return Refused(load.Message ?? "The module cannot be read.");
        if (loaded.IsText) return Refused("This is a text already.");
        List<(string Path, byte[] Bytes)> made = [];
        string stem = TrackerNewFiles.SafeStem(Path.GetFileNameWithoutExtension(FileOf(node)));
        if (TrackerImporter.Editable(loaded.Module, stem, inline, free, made, token) is not { } text) return Refused(TooMany);
        if (inline) return WithSource(song, node, text.Text) is { } inside ? new TrackerSongAction(inside, made, [], null, block) : Refused("The block has no room for the music.");
        (string? next, string? error) = Edits.WithParameters(parse(song), song, block, [("file", TrackerImporter.Written(text.Path))], parse, spec);
        return next is null ? Refused(error ?? "The file could not be written in the block.") : new TrackerSongAction(next, made, [], null, block);
    }

    /// <summary>Gives the song the tempo and the meter of the module of a block.</summary>
    /// <param name="song">The song.</param>
    /// <param name="block">The block.</param>
    /// <param name="token">Stops the work.</param>
    /// <returns>The song, and what of the module it cannot say.</returns>
    public TrackerSongAction Tempo(string song, string block, CancellationToken token)
    {
        if (Of(song, block) is not { } node) return NoBlock(block);
        TrackerLoadResult load = TrackerFiles.TryLoad(files, node, TrackerLimits.Default, token);
        if (load.Loaded is not { } loaded) return Refused(load.Message ?? "The module cannot be read.");
        TrackerSettingsResult settings = TrackerSettings.Read(node, loaded, TrackerPreflight.ClockOf(node), 0, TrackerLimits.Default, token);
        List<string> lost = [];
        (string next, string? problem) = new TrackerImporter(parse, spec).WithTempo(song, loaded.Module, settings.Options.Sequence + 1, lost, token);
        if (problem is not null) return Refused(problem);
        return string.Equals(next, song, StringComparison.Ordinal) ? Refused("The song has this tempo already.") : new TrackerSongAction(next, [], lost, null, block);
    }

    // the block as the build reads it
    private BlockNode? Of(string song, string block) => AmpleVersions.ForBuild(parse(song)).Blocks.FirstOrDefault(b => b.Name == block && b.Type == "tracker");

    private static string FileOf(BlockNode node) => Comments.WithoutTrailing(node.Parameters.LastOrDefault(p => p.Name == "file")?.Value ?? string.Empty).Trim().Trim('"');

    private static TrackerSongAction Refused(string problem) => new(null, [], [], problem);

    private static TrackerSongAction NoBlock(string block) => Refused($"The song has no tracker {block}.");

    // the song with the music in the block instead of the file it named
    private string? WithSource(string text, BlockNode node, string music)
    {
        if (node.CloseLine == node.Line)
        {
            // a block on one line: the source needs lines of its own
            return SpreadText.Of(text) is { } spread && Of(spread.Text, node.Name) is { } several && WithSource(spread.Text, several, music) is { } made ? spread.Back(made) : null;
        }

        List<TextEdit> edits = [];
        Parameter? file = node.Parameters.LastOrDefault(p => p.Name == "file");
        string body = TrackerImporter.Source(music).TrimEnd('\n');
        string[] lines = text.Split('\n');
        string newLine = text.Contains("\r\n", StringComparison.Ordinal) ? "\r\n" : "\n";
        body = body.Replace("\n", newLine, StringComparison.Ordinal);
        if (file is not null && file.Line < lines.Length && file.Line != node.Line)
        {
            // the whole line of the file goes; the source takes its place
            edits.Add(new TextEdit(file.Line + 1, 1, file.EndLine + 1, lines[file.EndLine].TrimEnd('\r').Length + 1, body));
        }
        else if (node.CloseLine > node.Line)
        {
            edits.Add(new TextEdit(node.CloseLine + 1, 1, node.CloseLine + 1, 1, body + newLine));
        }

        return edits.Count == 0 ? null : Edits.Apply(text, edits);
    }
}
