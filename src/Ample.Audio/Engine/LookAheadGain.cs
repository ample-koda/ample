using System.Numerics;

namespace Ample.Audio.Engine;

/// <summary>
/// The gain of a look-ahead limiter, one frame at a time: the minimum of what the last <c>look + 1</c> frames need, then the running mean over <c>look</c> of
/// those minimums. It keeps rings of the look-ahead, not arrays as long as the song (MEM-3): the limiters of a song of ten minutes held 500 to 700 MB in
/// those. The sums are added in the same order as the old whole-song running sums, and the mean is the difference of the same two sums, so a gain is the same
/// number to the last bit, in <see cref="double"/> as in <see cref="long"/> (where the division truncates).
/// </summary>
/// <typeparam name="T">The type of a gain: <see cref="long"/> (Q15, the 16-bit limiter) or <see cref="double"/>.</typeparam>
internal sealed class LookAheadGain<T>
    where T : struct, INumber<T>
{
    private readonly int look;
    private readonly T divisor;
    private readonly int[] frames;    // the frames of the monotonic queue, and what each of them needs
    private readonly T[] needs;
    private readonly T[] sums;        // the running sums of the last look + 1 frames
    private int head, count, frame, sumAt;
    private T sum = T.Zero;

    /// <summary>Initializes a new instance of the <see cref="LookAheadGain{T}"/> class.</summary>
    /// <param name="look">The look-ahead in frames, 1 or more.</param>
    internal LookAheadGain(int look)
    {
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(look);
        this.look = look;
        divisor = T.CreateChecked(look);
        frames = new int[look + 2];
        needs = new T[look + 2];
        sums = new T[look + 1];
    }

    /// <summary>Takes what the next frame needs and gives the gain of the frame <c>look</c> earlier (no gain yet for the first <c>look</c> frames).</summary>
    /// <param name="need">The gain the frame needs, already released.</param>
    /// <returns>The gain of the frame <c>look</c> before this one.</returns>
    internal T Next(T need)
    {
        int size = frames.Length;
        while (count > 0 && needs[Slot(head + count - 1, size)] >= need) count--;
        int at = Slot(head + count, size);
        frames[at] = frame;
        needs[at] = need;
        count++;
        while (frames[head] < frame - look)
        {
            head = Slot(head + 1, size);
            count--;
        }

        sum += needs[head];
        frame++;
        if (++sumAt == sums.Length) sumAt = 0;
        sums[sumAt] = sum;                                     // the sum up to and with this frame
        int oldest = sumAt + 1 == sums.Length ? 0 : sumAt + 1;
        return (sum - sums[oldest]) / divisor;                 // the sum up to and with the frame look earlier
    }

    private static int Slot(int at, int size) => at >= size ? at - size : at;
}
