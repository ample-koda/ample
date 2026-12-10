namespace Ample.Serendipity.Tests;

/// <summary>The simulated sound level of the transport bar mock (B4/F4), one value per frame at 60 frames a second: a kick on each half second, a snare on
/// the second and fourth beat of a two-second bar, eighths, and a little noise.</summary>
internal static class MockLevel
{
    /// <summary>The level at a time, as the mock works it out.</summary>
    /// <param name="ts">The time in seconds.</param>
    /// <param name="noise">A random value from 0 to 1.</param>
    /// <returns>The level, 0 to 1.</returns>
    public static double At(double ts, double noise)
    {
        double pb = ts % 0.5, p8 = ts % 0.25, bar = ts % 2;
        double sn = bar is >= 0.5 and < 1 ? bar - 0.5 : bar >= 1.5 ? bar - 1.5 : 9;
        return Math.Min(1, (0.95 * Math.Exp(-pb * 11)) + (0.55 * Math.Exp(-sn * 16)) + (0.18 * Math.Exp(-p8 * 28)) + (0.06 * noise));
    }

    /// <summary>The levels of the first frames.</summary>
    /// <param name="count">The number of frames.</param>
    /// <param name="seed">The seed of the noise.</param>
    /// <returns>The levels.</returns>
    public static double[] Frames(int count, int seed = 7)
    {
        Random noise = new(seed);
        return [.. Enumerable.Range(0, count).Select(f => At(f / 60.0, noise.NextDouble()))];
    }

    /// <summary>The levels up to the loudest frame after the first two seconds (a full history of 50 frames behind it).</summary>
    /// <returns>The levels; the last is the loudest.</returns>
    public static double[] UpToLoudest()
    {
        double[] all = Frames(240);
        int loudest = 120;
        for (int i = 120; i < all.Length; i++) if (all[i] > all[loudest]) loudest = i;
        return all[..(loudest + 1)];
    }
}
