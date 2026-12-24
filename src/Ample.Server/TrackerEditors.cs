using System.Text;
using Ample.Audio.Engine;
using Ample.Audio.Tracker;
using Ample.Core.Abstractions;
using Ample.Engine.Tracker;
using Ample.Language;
using Ample.Lsp;

namespace Ample.Server;

/// <summary>What the language server may ask about the tracker files of a project, for the editors of the server (<c>/lsp</c>) and of <c>ample lsp</c>.</summary>
public static class TrackerEditors
{
    /// <summary>The answers for a project.</summary>
    /// <param name="root">The full path of the project.</param>
    /// <param name="spec">The block types.</param>
    /// <returns>The host.</returns>
    public static TrackerHost For(string root, SpecData spec)
    {
        ArgumentNullException.ThrowIfNull(root);
        ArgumentNullException.ThrowIfNull(spec);
        TrackerMusicMoves Moves() => new(BuildFiles.Of(root, null), text => Parser.Parse(text, spec), spec, wanted => TrackerNewFiles.Free(root, wanted));
        return new TrackerHost(root)
        {
            Music = TrackerEditorMusic.In(root),
            Samples = file => TrackerFiles.SampleSource(root, TrackerPaths.Folder(file)),
            FullPath = file => FullPath(root, file),
            Extract = (song, block) => Move(() => Moves().Extract(song, block)),
            Embed = (song, block) => Move(() => Moves().Embed(song, block, CancellationToken.None)),
        };
    }

    private static string? FullPath(string root, string file)
    {
        try
        {
            return EngineFiles.Resolve(root, file);
        }
        catch (AmpleException)
        {
            return null;    // the path leaves the project: there is nothing to open
        }
    }

    // an editor writes texts only, so a move that makes a sample file is left to the Studio and the command line
    private static TrackerMove? Move(Func<TrackerSongAction> work)
    {
        try
        {
            TrackerSongAction made = work();
            if (made.Song is not { } song || made.Files.Count > 1) return null;
            if (made.Files.Count == 0) return new TrackerMove(song, null, null);
            (string path, byte[] bytes) = made.Files[0];
            return path.EndsWith(TrackerLanguage.Extension, StringComparison.OrdinalIgnoreCase) ? new TrackerMove(song, path, Encoding.UTF8.GetString(bytes)) : null;
        }
        catch (AmpleException)
        {
            return null;
        }
    }
}
