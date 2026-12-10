using Ample.Audio.Engine;

namespace Ample.Audio.Voice;

/// <summary>
/// The transfer curve of a limiter with sections for the panels: the same function the engine reduces with, so a panel never draws another curve than the one that is heard.
/// </summary>
public static class LimiterTransfer
{
    /// <summary>The output level in dB of a steady level, after the gain in and the soft knee.</summary>
    /// <param name="inputDb">The input level.</param>
    /// <param name="gainDb">The gain in.</param>
    /// <param name="ceilingDb">The ceiling.</param>
    /// <param name="kneeDb">The width of the knee.</param>
    /// <returns>The output level, never above the ceiling.</returns>
    public static double OutputDb(double inputDb, double gainDb, double ceilingDb, double kneeDb)
    {
        double level = inputDb + gainDb;
        return level - LimiterTwo.Reduction(level - ceilingDb, Math.Max(0, kneeDb));
    }
}
