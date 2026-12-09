namespace Ample.Audio.Engine;

/// <summary>
/// The transients of a recording, for the slices of a sampler 2.0 (<c>slices { mode transients }</c>). The sound is cut into windows of 5 ms; a window
/// whose energy rises above the four windows before it (20 ms) by a factor set by the sensitivity, and that is no more than 40 dB under the loudest window,
/// starts a part. The strongest rises win when there are more than the parts allow, and two starts are never closer than the gap. Integers only, so
/// the browser twin (<c>web/lib/sample-onsets.mjs</c>) finds the same starts.
/// </summary>
public static class SampleOnsets
{
    // the windows a rise is measured against (20 ms): a low note whose cycle is shorter than that does not look like a hit
    private const int Behind = 4;

    /// <summary>The most parts a recording is cut into.</summary>
    public const int MaxParts = 36;

    /// <summary>The start of every part after the first, in samples, rising.</summary>
    /// <param name="mono">The played part of the recording (both sides mixed).</param>
    /// <param name="rate">Samples per second.</param>
    /// <param name="sensitivity">0 to 100: a higher value also finds smaller rises.</param>
    /// <param name="gap">The shortest distance between two starts, in samples (the first part starts at 0).</param>
    /// <param name="parts">The most parts (2 to 36); the strongest rises are kept.</param>
    /// <returns>The starts.</returns>
    public static int[] Find(short[] mono, int rate, int sensitivity, int gap, int parts)
    {
        ArgumentNullException.ThrowIfNull(mono);
        int hop = Math.Max(1, rate / 200), windows = mono.Length / hop;
        int wanted = Math.Clamp(parts, 1, MaxParts) - 1;
        if (windows < 2 || wanted == 0) return [];
        long[] energy = new long[windows];
        long loudest = 0;
        for (int k = 0; k < windows; k++)
        {
            long sum = 0;
            for (int i = k * hop, end = i + hop; i < end; i++) sum += (long)mono[i] * mono[i];
            energy[k] = sum;
            loudest = Math.Max(loudest, sum);
        }

        // the rise a start needs, in percent of the energy before it: 500 % (7 dB) at sensitivity 0, 312 % at 50, 125 % (1 dB) at 100
        long rise = 125 + (15L * (100 - Math.Clamp(sensitivity, 0, 100)) / 4);
        long quietest = (loudest + 9999) / 10000;   // 40 dB under the loudest window (no product, so the twin stays inside exact doubles)
        List<(int Window, long Energy, long Before)> found = [];
        for (int k = 1; k < windows; k++)
        {
            long before = 0;
            for (int j = Math.Max(0, k - Behind); j < k; j++) before = Math.Max(before, energy[j]);
            if (energy[k] * 100 > before * rise && energy[k] >= quietest) found.Add((k, energy[k], before + 1));
        }

        // the strongest rise first (energy over the energy before it, compared without division), the earlier one on a tie
        found.Sort((a, b) =>
        {
            int byRise = ((Int128)b.Energy * a.Before).CompareTo((Int128)a.Energy * b.Before);
            return byRise != 0 ? byRise : a.Window.CompareTo(b.Window);
        });
        List<int> starts = [];
        foreach ((int window, long _, long _) in found)
        {
            int at = window * hop;
            if (at < gap) continue;
            bool near = false;
            foreach (int s in starts) near |= Math.Abs((long)s - at) < gap;
            if (near) continue;
            starts.Add(at);
            if (starts.Count == wanted) break;
        }

        starts.Sort();
        return [.. starts];
    }
}
