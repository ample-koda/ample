using System.Numerics;

namespace Ample.Serendipity.Playback;

/// <summary>
/// The inner loops of a live sum with many inputs: several samples at a time, with the same operations per sample as the plain loop, so the sound is the same
/// to the bit (a multiplication and an addition stay two steps, never one with a single rounding).
/// </summary>
internal static class LineSum
{
    /// <summary>Adds samples to a buffer.</summary>
    /// <param name="into">The buffer.</param>
    /// <param name="from">The samples to add, as many as there are.</param>
    public static void Add(Span<float> into, ReadOnlySpan<float> from)
    {
        int i = 0, step = Vector<float>.Count;
        for (; i <= from.Length - step; i += step) (new Vector<float>(into[i..]) + new Vector<float>(from[i..])).CopyTo(into[i..]);
        for (; i < from.Length; i++) into[i] += from[i];
    }

    /// <summary>The highest sample, whatever its sign.</summary>
    /// <param name="samples">The samples.</param>
    /// <returns>The peak; 0 for none.</returns>
    public static float Peak(ReadOnlySpan<float> samples)
    {
        int i = 0, step = Vector<float>.Count;
        Vector<float> most = Vector<float>.Zero;
        for (; i <= samples.Length - step; i += step) most = Vector.Max(most, Vector.Abs(new Vector<float>(samples[i..])));
        float peak = 0;
        for (int k = 0; k < step; k++) peak = Math.Max(peak, most[k]);
        for (; i < samples.Length; i++) peak = Math.Max(peak, Math.Abs(samples[i]));
        return peak;
    }

    /// <summary>The highest sample of 16-bit samples in integers, whatever its sign.</summary>
    /// <param name="samples">The samples.</param>
    /// <returns>The peak, 1 for the highest value of 16 bits.</returns>
    public static float Peak(ReadOnlySpan<int> samples)
    {
        int i = 0, step = Vector<int>.Count;
        Vector<int> high = Vector<int>.Zero, low = Vector<int>.Zero;
        for (; i <= samples.Length - step; i += step)
        {
            Vector<int> now = new(samples[i..]);
            (high, low) = (Vector.Max(high, now), Vector.Min(low, now));
        }

        long peak = 0;
        for (int k = 0; k < step; k++) peak = Math.Max(peak, Math.Max(high[k], -(long)low[k]));
        for (; i < samples.Length; i++) peak = Math.Max(peak, Math.Abs((long)samples[i]));
        return peak / 32768f;
    }

    /// <summary>Adds two channels of float samples to a sum in double, each channel times its factor.</summary>
    /// <param name="sum">The sum, interleaved.</param>
    /// <param name="from">The samples, interleaved, as many as the sum has.</param>
    /// <param name="left">The factor of the left channel.</param>
    /// <param name="right">The factor of the right channel.</param>
    public static void AddStereo(Span<double> sum, ReadOnlySpan<float> from, double left, double right)
    {
        int i = 0, step = Vector<float>.Count, half = Vector<double>.Count;
        if (Vector.IsHardwareAccelerated)
        {
            Span<double> sides = stackalloc double[half];
            for (int k = 0; k < half; k++) sides[k] = k % 2 == 0 ? left : right;
            Vector<double> factor = new(sides);
            for (; i <= from.Length - step; i += step)
            {
                Vector.Widen(new Vector<float>(from[i..]), out Vector<double> low, out Vector<double> high);
                (new Vector<double>(sum[i..]) + (low * factor)).CopyTo(sum[i..]);
                (new Vector<double>(sum[(i + half)..]) + (high * factor)).CopyTo(sum[(i + half)..]);
            }
        }

        for (; i < from.Length; i++) sum[i] += from[i] * (i % 2 == 0 ? left : right);
    }
}
