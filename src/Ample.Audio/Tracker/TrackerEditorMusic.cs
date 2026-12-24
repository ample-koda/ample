using Ample.Audio.Engine;
using Ample.Core.Abstractions;
using Ample.Language;
using Ample.Tracker;

namespace Ample.Audio.Tracker;

/// <summary>
/// Reads the music of a tracker block for the help of an editor (<see cref="ParseOptions.TrackerMusic"/>): the names and places of a text or module file of the project, and how the
/// block plays it. A file that cannot be read gives nothing here: the check of the song says why.
/// </summary>
public static class TrackerEditorMusic
{
    /// <summary>The reader for a project.</summary>
    /// <param name="projectRoot">The folder of the project.</param>
    /// <returns>What gives the music of a block, or null.</returns>
    public static Func<BlockNode, TrackerScore?> In(string projectRoot)
    {
        ArgumentNullException.ThrowIfNull(projectRoot);
        return block => Of(BuildFiles.Of(projectRoot, null), block);
    }

    /// <summary>The music of one block.</summary>
    /// <param name="files">The files of the project.</param>
    /// <param name="block">The block.</param>
    /// <returns>The music, or null.</returns>
    public static TrackerScore? Of(BuildFiles files, BlockNode block)
    {
        ArgumentNullException.ThrowIfNull(files);
        ArgumentNullException.ThrowIfNull(block);
        try
        {
            string path = TrackerFiles.Value(block, "source", raw: true).Trim().Length > 0 ? string.Empty : TrackerFiles.Value(block, "file");
            // no token: a parsed song keeps this function and asks it after the parse (ParseOptions.Cancel ends the parse alone)
            TrackerLoadResult load = TrackerFiles.TryLoad(files, block, TrackerLimits.Default, CancellationToken.None);
            if (load.Loaded is not { } loaded) return path.Length == 0 ? null : Unread(files, path);
            string? file = path.Length == 0 ? null : path;
            TrackerScore music = loaded.Text is { } text ? TrackerScore.OfText(text, file) : new TrackerScore(loaded.Module, null, null, file);
            return music with { Play = () => PlayOf(block, loaded) };
        }
        catch (AmpleException)
        {
            return null;
        }
    }

    // a text with a mistake still has its names
    private static TrackerScore? Unread(BuildFiles files, string path)
    {
        if (TrackerFileReader.Of(files).Read(path, TrackerLimits.Default.MaxFileBytes) is not { } read) return null;
        string text = System.Text.Encoding.UTF8.GetString(read.Bytes);
        return TrackerText.LooksLike(text) ? TrackerScore.OfText(text, path) : null;
    }

    private static TrackerPlay? PlayOf(BlockNode block, TrackerLoaded loaded)
    {
        try
        {
            // no token: asked by an editor for a song that is parsed already, as above
            TrackerSettingsResult settings = TrackerSettings.Read(block, loaded, TrackerPreflight.ClockOf(block), 0, TrackerLimits.Default, CancellationToken.None);
            return settings.Problems.Count > 0 ? null : new TrackerPlay(settings.Options, settings.FirstTempo);
        }
        catch (AmpleException)
        {
            return null;
        }
    }
}
