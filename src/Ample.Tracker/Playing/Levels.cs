// After OpenMPT soundlib/MixLevels.cpp and Sndmix.cpp (BSD-3-Clause, see LICENSES/OpenMPT.txt).
namespace Ample.Tracker.Playing;

/// <summary>How loud one voice is by the mix law of the module: the gain at full volume on one side, as an exact fraction of full scale. The
/// fixture GAIN-1 measures these numbers once against the reference; they are a change of unit and not a tolerance.</summary>
internal static class Levels
{
    /// <summary>The gain for a profile and a number of channels.</summary>
    internal static double Of(TrackerProfile profile, int channels)
    {
        double sample = profile.Name == "scream-tracker-3-gus" ? profile.SamplePreAmp : Loud(profile, profile.SamplePreAmp);
        return profile.Mix switch
        {
            MixLaw.Rc3 => sample / 64,
            MixLaw.Compatible => sample / 128,
            MixLaw.CompatibleFt2 => sample / 128,
            _ => sample / (2.0 * Tables.PreAmp[Math.Clamp(channels, 1, 31) / 2]),
        };
    }

    // A Scream Tracker song in mono is played softer; the reader calls what OpenMPT saved stereo.
    private static double Loud(TrackerProfile profile, int preAmp) => profile.Format == TrackerFormat.S3m && !profile.Stereo ? Math.Floor((preAmp * 8 + 5) / 11.0) : preAmp;

    /// <summary>The gain of a slot that plays notes, next to its own gain.</summary>
    internal static double OfPlugins(TrackerProfile profile)
    {
        double loud = Loud(profile, profile.SynthPreAmp);
        return profile.Mix switch
        {
            MixLaw.Original => loud / 100,
            MixLaw.Rc1 => loud / 3200,
            MixLaw.Rc2 => loud / 200,
            MixLaw.Rc3 => loud / 128,
            MixLaw.Compatible => loud / 192,
            _ => loud / 144,
        };
    }

    /// <summary>What the slots get of the full scale: the oldest laws hand them a softer sound, and make it as much louder behind them.</summary>
    internal static double InPlugins(TrackerProfile profile) => profile.Mix switch
    {
        MixLaw.Original => 0.5,
        MixLaw.Rc1 => 0.0625,
        _ => 1,
    };

    /// <summary>The gain of the FM chip, which follows the gain of the plugins; 48 is as it is.</summary>
    internal static double OfOpl(TrackerProfile profile) => 6169.0 / 4096 * Loud(profile, profile.SynthPreAmp) / 48;
}
