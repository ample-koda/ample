namespace Ample.Serendipity;

/// <summary>
/// Whether Perform (decks, pads, stage), the unfinished feature, is in this build. It is built only with <c>-p:Experimental=true</c>; a release leaves it out
/// (plan/native-studio-experimental.md): without it Perform is not compiled at all and its settings are not listed. The Pulse play mode is in every build
/// (owner decision 2026-12-08) and has no gate.
/// </summary>
public static class Experimental
{
    /// <summary>Gets a value indicating whether this build has Perform.</summary>
#if EXPERIMENTAL
    public static bool Perform => true;
#else
    public static bool Perform => false;
#endif

    /// <summary>The titles of the settings of Perform; a build without it does not list them.</summary>
    public static readonly IReadOnlySet<string> PerformSettingTitles = new HashSet<string>(StringComparer.Ordinal)
    {
        "Headphone cue device",
    };
}
