using Ample.Tracker.Foundations;
using Ample.Tracker.Playing;

namespace Ample.Tracker;

/// <summary>How loud the kinds of sound of a module are against each other.</summary>
public static class TrackerBalance
{
    /// <summary>The gain of the FM chip against that of a sample at full volume, by the mix law and the gains of the module.</summary>
    /// <param name="module">The module.</param>
    /// <returns>A factor; 1 when the module plays its samples at no level at all.</returns>
    public static double ChipAgainstSamples(TrackerModule module)
    {
        ArgumentNullException.ThrowIfNull(module);
        double samples = Levels.Of(module.Profile, module.Channels.Length), chip = Levels.OfOpl(module.Profile);
        return samples > 0 && chip > 0 ? chip / samples : 1;
    }

    /// <summary>An FM sound with a volume of the module in it. The chip counts a volume in dB in its operators, so half the volume is about 23 dB softer and not 6: a gain cannot say it.</summary>
    /// <param name="patch">The sound.</param>
    /// <param name="level">The volume, 0 to 1.</param>
    /// <returns>The sound with softer operators.</returns>
    public static OplPatch ChipAtLevel(OplPatch patch, double level)
    {
        ArgumentNullException.ThrowIfNull(patch);
        return OplVoice.AtVolume(patch, (int)Math.Round(Math.Clamp(level, 0, 1) * 63, MidpointRounding.AwayFromZero));
    }
}
