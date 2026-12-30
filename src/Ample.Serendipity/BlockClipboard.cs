using System.IO;
using Ample.Audio.Engine;
using Ample.Core.Abstractions;
using Ample.Language;

namespace Ample.Serendipity;

/// <summary>The blocks that were copied in this Studio: the song as it was then stays in memory, so it may be changed or closed before the paste.</summary>
/// <param name="Text">The text that went to the clipboard of the computer.</param>
/// <param name="Source">The song and the chosen blocks.</param>
/// <param name="Song">The full path of the song.</param>
/// <param name="Project">The folder of its project.</param>
public sealed record BlockClip(string Text, BlockPasteSource Source, string Song, string Project);

/// <summary>
/// The clipboard of the board (plan/block-clipboard/PLAN.md, section 4). The clipboard of the computer gets the chosen blocks as text; what they need is read from the song that is kept
/// here, and only while the clipboard still holds exactly that text. Anything else is text from outside: it has no song to take more from.
/// </summary>
public sealed class BlockClipboard
{
    private BlockClip? kept;

    /// <summary>Gets the one of this Studio: a copy in one song is pasted in another.</summary>
    public static BlockClipboard Studio { get; } = new();

    /// <summary>Keeps a copy.</summary>
    /// <param name="clip">The copy.</param>
    public void Keep(BlockClip clip) => kept = clip;

    /// <summary>The copy that a text on the clipboard stands for.</summary>
    /// <param name="text">What the clipboard holds.</param>
    /// <returns>The copy, or null when the text is from outside.</returns>
    public BlockClip? For(string text) => kept is { } clip && SongLineEnds.Plain(text ?? string.Empty) == SongLineEnds.Plain(clip.Text) ? clip : null;

    /// <summary>Makes a copy of blocks of a song.</summary>
    /// <param name="doc">The song.</param>
    /// <param name="blocks">The chosen blocks.</param>
    /// <param name="place">Where a block is on the board, or null.</param>
    /// <param name="song">The full path of the song.</param>
    /// <param name="project">The folder of its project.</param>
    /// <returns>The copy; its text is empty when none of the blocks is there.</returns>
    public static BlockClip Copy(AmpleDocument doc, IReadOnlyList<string> blocks, Func<string, (double X, double Y)?> place, string song, string project)
    {
        ArgumentNullException.ThrowIfNull(doc);
        ArgumentNullException.ThrowIfNull(place);
        Dictionary<string, (double X, double Y)> places = new(StringComparer.Ordinal);
        foreach (BlockNode b in doc.Blocks) if (place(b.Name) is { } at) places[b.Name] = at;

        // claude/tracker-embed-samples: the bytes inside a tracker block go to the clipboard of the computer as a marker (SoundMarks.Hide) here
        return new(BlockCopy.Copy(doc, blocks, place), new(doc, blocks) { Places = places }, song, project);
    }

    /// <summary>Whether a text on the clipboard was copied in another project: its files are read then, which takes time.</summary>
    /// <param name="copied">What the clipboard holds.</param>
    /// <param name="project">The folder of the open project.</param>
    /// <returns>True when it was.</returns>
    public bool IsFromOtherProject(string copied, string project) => For(copied) is { } clip && !SamePath(clip.Project, project);

    /// <summary>Starts a paste of what the clipboard holds.</summary>
    /// <param name="text">The song that gets the blocks.</param>
    /// <param name="context">The language data and the parser of that song.</param>
    /// <param name="copied">What the clipboard holds.</param>
    /// <param name="song">The full path of that song.</param>
    /// <param name="project">The folder of its project.</param>
    /// <param name="ampleRoot">The folder of AMPLE, for its packs.</param>
    /// <param name="token">Cancels the reading of files.</param>
    /// <returns>The paste, or why there is none.</returns>
    public (BlockPasteWork? Work, string? Error) Start(
        string text, SongEditContext context, string copied, string song, string project, string? ampleRoot = null, CancellationToken token = default)
    {
        ArgumentNullException.ThrowIfNull(context);
        if (For(copied) is { } clip) return Start(text, context, clip, song, project, ampleRoot, token);
        (BlockPasteSource? outside, string? error) = BlockPasteOutside.Read(copied ?? string.Empty, context.Spec, context.Parse(text), (path, set) => StateOf(project, path, set));
        return outside is null ? (null, error) : (new(text, context, outside, BlockPasteSort.Outside, null), null);
    }

    /// <summary>Starts a paste of a copy of this Studio: in its own song the copy stays connected, in another song it brings what it needs, and from another project its files.</summary>
    /// <param name="text">The song that gets the blocks.</param>
    /// <param name="context">The language data and the parser of that song.</param>
    /// <param name="clip">The copy.</param>
    /// <param name="song">The full path of that song.</param>
    /// <param name="project">The folder of its project.</param>
    /// <param name="ampleRoot">The folder of AMPLE, for its packs.</param>
    /// <param name="token">Cancels the reading of files.</param>
    /// <returns>The paste, or why there is none.</returns>
    public static (BlockPasteWork? Work, string? Error) Start(
        string text, SongEditContext context, BlockClip clip, string song, string project, string? ampleRoot = null, CancellationToken token = default)
    {
        ArgumentNullException.ThrowIfNull(clip);
        ArgumentNullException.ThrowIfNull(context);
        if (SamePath(clip.Project, project))
        {
            return (new(text, context, clip.Source, SamePath(clip.Song, song) ? BlockPasteSort.SameSong : BlockPasteSort.OtherSong, null), null);
        }

        return BlockPasteWork.FromProject(text, context, clip.Source, clip.Project, project, ampleRoot, token);
    }

    /// <summary>What a project says about a path in a text from outside: <see cref="PastedFiles.StateOf"/>.</summary>
    internal static BlockFileState StateOf(string project, string path, bool set) => PastedFiles.StateOf(project, path, set);

    /// <summary>What a copy says: <see cref="BlockCopy.Copied"/>.</summary>
    /// <param name="doc">The song.</param>
    /// <param name="spec">The language data.</param>
    /// <param name="blocks">The chosen blocks.</param>
    /// <returns>One line.</returns>
    public static string Copied(AmpleDocument doc, SpecData spec, IReadOnlyList<string> blocks) => BlockCopy.Copied(doc, spec, blocks);

    /// <summary>What a paste says: <see cref="BlockCopy.Pasted"/>.</summary>
    /// <param name="verb">What was done.</param>
    /// <param name="plan">The paste.</param>
    /// <returns>One line.</returns>
    public static string Pasted(string verb, BlockPastePlan plan) => BlockCopy.Pasted(verb, plan);

    /// <summary>The name of the change for the history.</summary>
    /// <param name="verb">What was done.</param>
    /// <param name="plan">The paste.</param>
    /// <returns>One line.</returns>
    public static string Done(string verb, BlockPastePlan plan) => BlockCopy.Done(verb, plan);

    private static string Count(IReadOnlyList<string> blocks) => BlockCopy.Count(blocks);

    private static bool SamePath(string one, string other) =>
        string.Equals(Path.TrimEndingDirectorySeparator(Path.GetFullPath(one)), Path.TrimEndingDirectorySeparator(Path.GetFullPath(other)), StringComparison.OrdinalIgnoreCase);
}
