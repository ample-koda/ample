using Ample.Audio.Engine;

namespace Ample.Engine.Segments;

/// <summary>
/// Finds where the master's tail ends in the frames that are made to play, for a song whose sound cannot be worked out ahead (a plugin plays live in it). The rule is Build's
/// (<see cref="MasterTail.EndFloat"/>), over the same frames. Not thread-safe: the thread that makes the frames calls it.
/// </summary>
/// <param name="songEnd">The first frame after the last bar.</param>
/// <param name="length">The length of the master with its tail bars.</param>
/// <param name="rate">The sample rate.</param>
internal sealed class PlayedTail(long songEnd, long length, int rate)
{
    private readonly long cap = Math.Min(length, songEnd + (long)Math.Round(MasterTail.CapSeconds * rate));
    private readonly int window = Math.Max(1, (int)Math.Round(MasterTail.QuietSeconds * rate));
    private float[][] tail = [[], []];
    private bool found;

    /// <summary>Takes in a stretch that was made.</summary>
    /// <param name="from">Its first frame.</param>
    /// <param name="steps">Its 16-bit samples, per channel.</param>
    /// <param name="floats">The same as floats, or null in a 16-bit song.</param>
    /// <returns>Where the tail ends, once, when that is known now; else null.</returns>
    public long? Heard(long from, short[][] steps, float[][]? floats)
    {
        long to = from + steps[0].Length, at = Math.Max(from, songEnd);
        if (found || to <= songEnd) return null;
        // the frames from the last bar on, one after the other; play that begins inside the tail does not tell where it ends
        if (at > songEnd + tail[0].Length) return null;
        int keep = (int)(at - songEnd), skip = (int)(at - from), count = (int)(to - at);
        for (int c = 0; c < 2; c++)
        {
            Array.Resize(ref tail[c], keep + count);
            if (floats is not null) Array.Copy(floats[c], skip, tail[c], keep, count);
            else for (int f = 0; f < count; f++) tail[c][keep + f] = steps[c][skip + f] / 32768f;
        }

        long end = Math.Min(songEnd + MasterTail.EndFloat(tail, 0, rate), cap);
        // the whole quiet window was made, or all there is
        found = end + window <= songEnd + tail[0].Length || songEnd + tail[0].Length >= Math.Min(length, cap + window);
        if (!found) return null;
        tail = [[], []];
        return end;
    }
}
