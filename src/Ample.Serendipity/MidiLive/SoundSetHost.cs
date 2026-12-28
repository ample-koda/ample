using Ample.Language;

namespace Ample.Serendipity.MidiLive;

/// <summary>The song the keys play in, as the sound sets need it.</summary>
/// <param name="Path">The full path of the song, or null.</param>
/// <param name="Block">The block that is chosen in it, or null.</param>
/// <param name="Root">The folder of its project, or an empty text.</param>
/// <param name="Parse">Reads a text the way that song does, or null when no song is open.</param>
public sealed record SetOwn(string? Path, string? Block, string Root, Func<string, AmpleDocument>? Parse);

/// <summary>What the Keyboard panel needs from the Studio for sound sets: the choice, and which songs there are.</summary>
public sealed class SoundSetHost
{
    /// <summary>Gets what the keys play from, and the favourites.</summary>
    public required SoundSetState State { get; init; }

    /// <summary>Gets what gives the song the keys play in. Called on the window's thread.</summary>
    public required Func<SetOwn> Own { get; init; }

    /// <summary>Gets what gives the open songs: the full path and the text as it is now. Called on the window's thread.</summary>
    public required Func<IReadOnlyList<(string Path, string Text)>> OpenSongs { get; init; }

    /// <summary>Gets what says why the keys cannot play a block (<see cref="LiveSounds.WhyNot"/>); asked off the window's thread.</summary>
    public Func<BlockNode, string, string?> WhyNot { get; init; } = LiveSounds.WhyNot;

    /// <summary>Gets what the search knows of the instruments of the songs.</summary>
    public SetIndex Index { get; } = new();
}
