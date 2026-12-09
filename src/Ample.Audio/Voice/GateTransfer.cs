using Ample.Audio.Engine;

namespace Ample.Audio.Voice;

/// <summary>
/// The transfer curve of a gate with sections for the panels: the same function the engine reduces with (a closed gate: ratio, knee, range), so a panel never draws another
/// curve than the one that is heard.
/// </summary>
public static class GateTransfer
{
    /// <summary>The output level in dB of a steady level when the gate is closed.</summary>
    /// <param name="inputDb">The input level.</param>
    /// <param name="thresholdDb">The threshold.</param>
    /// <param name="patch">The sections, or null for the defaults (ratio 20, no knee, range 80 dB).</param>
    /// <returns>The output level.</returns>
    public static double OutputDb(double inputDb, double thresholdDb, GatePatch? patch)
    {
        GatePatch p = patch ?? new GatePatch();
        return inputDb - GateTwo.Reduction(inputDb, thresholdDb, p.Ratio, p.KneeDb, p.RangeDb);
    }
}
