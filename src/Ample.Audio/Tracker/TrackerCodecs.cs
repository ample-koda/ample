using Ample.Audio.IO;
using Ample.Tracker;

namespace Ample.Audio.Tracker;

/// <summary>The decoder that the tracker core asks for: the Ogg Vorbis samples of an XM module.</summary>
public sealed class TrackerCodecs : ITrackerCodecs
{
    /// <summary>The one decoder; it holds nothing.</summary>
    public static TrackerCodecs Shared { get; } = new();

    /// <inheritdoc/>
    public short[]? DecodeVorbis(ReadOnlyMemory<byte> ogg, long maxFrames, out int channels) => OggVorbis.DecodeInterleaved(ogg.ToArray(), maxFrames, out channels);
}
