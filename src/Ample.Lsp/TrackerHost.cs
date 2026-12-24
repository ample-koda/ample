using Ample.Language;
using Ample.Tracker;

namespace Ample.Lsp;

/// <summary>A move of the music of a tracker block, as an editor carries it out: the whole new text of the song and the text file it needs.</summary>
/// <param name="Song">The song.</param>
/// <param name="File">The new file as a path in the project, or null.</param>
/// <param name="Text">What that file holds, or null.</param>
public sealed record TrackerMove(string Song, string? File, string? Text);

/// <summary>
/// What the language server asks the program around it about tracker files, because it reads no files itself. Every path that comes back lies in the project.
/// </summary>
/// <param name="Root">The folder of the project.</param>
public sealed record TrackerHost(string Root)
{
    /// <summary>Gets what reads the music of a tracker block.</summary>
    public required Func<BlockNode, TrackerScore?> Music { get; init; }

    /// <summary>Gets what gives the samples of a tracker file, by the path of that file in the project.</summary>
    public required Func<string, TrackerSampleSource> Samples { get; init; }

    /// <summary>Gets the full path of a file of the project; null when the path leaves it.</summary>
    public required Func<string, string?> FullPath { get; init; }

    /// <summary>Gets what puts the music of a block (text of the song, name of the block) in a file of its own; null when that cannot be done.</summary>
    public required Func<string, string, TrackerMove?> Extract { get; init; }

    /// <summary>Gets what takes the text file of a block into the song; null when that cannot be done.</summary>
    public required Func<string, string, TrackerMove?> Embed { get; init; }
}
