using Ample.Audio.Live;

namespace Ample.Serendipity.MidiLive;

/// <summary>What is said about the keys of a drum block. Pure.</summary>
internal static class DrumWords
{
    /// <summary>The voices that no key plays.</summary>
    /// <param name="keys">The keys of the block, or null.</param>
    /// <returns>A line, or an empty text when every voice has a key.</returns>
    public static string NoKey(DrumKeys? keys) =>
        keys is { Unreached.Count: > 0 } ? $"No key: {string.Join(", ", keys.Unreached)}. A map line in the block gives a voice a key." : string.Empty;
}
