using Ample.Audio.Streaming;
using Ample.Language;

namespace Ample.Testing;

/// <summary>Timings of a twin in a test, with the song version and the take format named (StreamTiming has no defaults for them).</summary>
internal static class TwinTimings
{
    /// <summary>A song of the current version that keeps 16-bit takes (<c>takes 16</c>), four beats a bar.</summary>
    /// <param name="firstBar">The first bar of the take.</param>
    /// <param name="samplesPerBar">The samples of one bar at the song's rate.</param>
    /// <param name="songRate">The rate the build renders at.</param>
    /// <param name="deviceRate">The rate the take is played at.</param>
    /// <returns>The timing.</returns>
    internal static StreamTiming Sixteen(int firstBar, int samplesPerBar, int songRate, int deviceRate) =>
        new(firstBar, samplesPerBar, songRate, deviceRate, BeatsPerBar: 4, AmpleVersion: AmpleVersions.Current, FloatTakes: false, FloatAll: false);
}
