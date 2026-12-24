using Ample.Audio.Engine;
using Ample.Audio.Tracker;
using Ample.Core.Abstractions;
using Ample.Language;
using Ample.Tracker;

namespace Ample.Engine.Tracker;

/// <summary>What a request is about: a tracker file, a module file, or a tracker block of a song. The server, the command line and the assistant all open it here.</summary>
/// <param name="Document">The text or the module.</param>
/// <param name="Block">The block as the build reads it. For a file it is a block that plays the file.</param>
/// <param name="Path">The path of the file that is edited, or of the song.</param>
/// <param name="InSong">Whether the music is the source of a block in a song.</param>
public sealed record TrackerTarget(TrackerDocument Document, BlockNode Block, string Path, bool InSong)
{
    /// <summary>Gets the music.</summary>
    /// <exception cref="AmpleException">AMP5810: it cannot be read.</exception>
    public TrackerLoaded Loaded => Document.Load.Loaded ?? throw new AmpleException(
        AmpleException.RuntimeCodeOr(Document.Load.Code ?? string.Empty, "AMP5810"), Document.Load.Message ?? "The music cannot be read.");

    /// <summary>Gets the module.</summary>
    public TrackerModule Module => Loaded.Module;

    /// <summary>Opens a file.</summary>
    /// <param name="files">The files of the project.</param>
    /// <param name="path">The path in the project.</param>
    /// <param name="text">The text of a tracker file as an editor has it, or null to read the file.</param>
    /// <param name="token">Stops the work.</param>
    /// <returns>The target; its music can still be broken.</returns>
    /// <exception cref="AmpleException">AMP5458: this is no tracker file; or the path is refused.</exception>
    public static TrackerTarget OfPath(BuildFiles files, string path, string? text, CancellationToken token)
    {
        ArgumentNullException.ThrowIfNull(files);
        string safe = TrackerPaths.Beside(string.Empty, path) ?? throw new AmpleException("AMP5201", $"\"{path}\" is not a path inside the project.");
        bool written = safe.EndsWith(".ampletracker", StringComparison.OrdinalIgnoreCase);
        if (!written && !TrackerFormats.Extensions.Any(e => safe.EndsWith(e, StringComparison.OrdinalIgnoreCase)))
        {
            throw new AmpleException("AMP5458", $"{safe} is not a tracker file: it is one of .ampletracker, {string.Join(", ", TrackerFormats.Extensions)}.");
        }

        if (written && text is null)
        {
            text = files.ReadText(safe) ?? throw new AmpleException("AMP5458", $"There is no file {safe}.");
            if (text.Length > TrackerLimits.Default.MaxFileBytes) throw new AmpleException("AMP5814", $"{safe} is too large.");
        }

        TrackerDocument document = written ? TrackerDocument.OfFile(text!, safe, files, token) : TrackerDocument.OfModule(safe, files, token);
        return new TrackerTarget(document, Playing(safe), safe, false);
    }

    /// <summary>Opens a tracker block of a song.</summary>
    /// <param name="files">The files of the project.</param>
    /// <param name="song">The text of the song.</param>
    /// <param name="path">The path of the song.</param>
    /// <param name="block">The name of the block; empty when the song has only one tracker.</param>
    /// <param name="parse">Reads a song.</param>
    /// <param name="token">Stops the work.</param>
    /// <returns>The target. A block that plays a text file gives that file as its document.</returns>
    /// <exception cref="AmpleException">AMP5458: there is no such block.</exception>
    public static TrackerTarget OfSong(BuildFiles files, string song, string path, string? block, Func<string, AmpleDocument> parse, CancellationToken token)
    {
        ArgumentNullException.ThrowIfNull(parse);
        AmpleDocument doc = AmpleVersions.ForBuild(parse(song));
        BlockNode[] all = [.. doc.Blocks.Where(b => b.Type == "tracker")];
        BlockNode node = (string.IsNullOrEmpty(block) ? all.Length == 1 ? all[0] : null : all.FirstOrDefault(b => b.Name == block))
            ?? throw new AmpleException("AMP5458", all.Length == 0 ? "The song has no tracker block."
                : string.IsNullOrEmpty(block) ? "The song has more than one tracker block. Name one: " + string.Join(", ", all.Select(b => b.Name)) + "."
                : $"The song has no tracker block {block}. It has {string.Join(", ", all.Select(b => b.Name))}.");
        if (TrackerDocument.OfBlock(song, node, files, token) is { } inside) return new TrackerTarget(inside, node, path, true);
        string file = Comments.WithoutTrailing(node.Parameters.LastOrDefault(p => p.Name == "file")?.Value ?? string.Empty).Trim().Trim('"');
        if (file.Length == 0) throw new AmpleException("AMP5458", $"{node.Name} has no file and no source.");
        return OfPath(files, file, null, token) with { Block = node };
    }

    // a block of its own for a file, so that everything that plays has a block; at tempo 125 a bar is 84,672 frames
    private static BlockNode Playing(string path)
    {
        BlockNode node = new() { Type = "tracker", Name = TrackerNewFiles.SafeStem(System.IO.Path.GetFileNameWithoutExtension(path)) };
        node.Parameters.Add(new Parameter("file", Edits.Quote(path), 0));
        return node;
    }
}
