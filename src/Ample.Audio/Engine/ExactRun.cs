namespace Ample.Audio.Engine;

/// <summary>
/// Runs that depend only on the number of frames, worked out at once with the same bits as one frame after the other: a sum that grows by the same step, and
/// the xorshift generator of the Airwindows ports. A live twin uses them to be at a place of the song right after a jump (L-15).
/// </summary>
internal static class ExactRun
{
    // the generator is linear over single bits: Jumps[k] holds where each of the 32 bits goes in 2^k steps
    private static readonly uint[][] Jumps = MakeJumps();

    /// <summary>
    /// Adds <paramref name="step"/> to <paramref name="x"/> up to <paramref name="times"/> times, as a loop would, and stops before a sum above
    /// <paramref name="limit"/>. Between two powers of two every sum is rounded by the same amount, so those sums are one multiplication.
    /// </summary>
    /// <param name="x">The start, 0 or more.</param>
    /// <param name="step">The step, 0 or more.</param>
    /// <param name="times">How many times at most.</param>
    /// <param name="limit">The highest sum that is made.</param>
    /// <param name="done">How many times it was added.</param>
    /// <returns>The sum.</returns>
    public static double Add(double x, double step, long times, double limit, out long done)
    {
        done = 0;
        while (done < times)
        {
            // two sums one by one: a step that is halfway between two doubles rounds to the even one, and from an even one on always the same way
            double before = x;
            for (int i = 0; i < 2 && done < times; i++)
            {
                before = x;
                double y = x + step;
                if (y > limit) return x;
                x = y;
                done++;
            }

            long power = BitConverter.DoubleToInt64Bits(x) >> 52;
            if (power != BitConverter.DoubleToInt64Bits(before) >> 52) continue;   // it only just passed a power of two: it may be an odd one
            double next = x + step, top = BitConverter.Int64BitsToDouble((power + 1) << 52);
            if (done == times || next > limit || next >= top) continue;
            double grows = next - x;
            if (grows == 0)
            {
                done = times;
                return x;
            }

            long many = Math.Min(times - done, (long)((Math.Min(top, limit) - x) / grows) - 1);
            if (many <= 0) continue;
            x += many * grows;
            done += many;
        }

        return x;
    }

    /// <summary>The state of <see cref="ToTape9Core.XorShift"/> after a number of steps.</summary>
    /// <param name="state">The state.</param>
    /// <param name="steps">How many steps, 0 or more.</param>
    /// <returns>The state after them.</returns>
    public static uint XorShift(uint state, long steps)
    {
        for (int k = 0; steps != 0; k++, steps >>= 1)
        {
            if ((steps & 1) != 0) state = Apply(Jumps[k], state);
        }

        return state;
    }

    private static uint Apply(uint[] jump, uint v)
    {
        uint sum = 0;
        for (int bit = 0; v != 0; bit++, v >>= 1)
        {
            if ((v & 1) != 0) sum ^= jump[bit];
        }

        return sum;
    }

    private static uint[][] MakeJumps()
    {
        uint[][] jumps = new uint[63][];
        jumps[0] = new uint[32];
        for (int bit = 0; bit < 32; bit++) jumps[0][bit] = ToTape9Core.XorShift(1u << bit);
        for (int k = 1; k < jumps.Length; k++)
        {
            jumps[k] = new uint[32];
            for (int bit = 0; bit < 32; bit++) jumps[k][bit] = Apply(jumps[k - 1], jumps[k - 1][bit]);
        }

        return jumps;
    }
}
