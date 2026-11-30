namespace Ample.Stairway;

/// <summary>
/// Whether the unfinished features are in this build: Perform (decks, pads, stage) and the Pulse play mode. They are built only with <c>-p:Experimental=true</c>;
/// the first public release leaves them out (plan/native-studio-experimental.md). In a build without them Perform is not compiled at all, and Pulse is compiled but
/// cannot be reached: no button, no menu item, no setting, and every way to choose it (the toggles, the Play menu, the Next mode command) keeps Fuse.
/// </summary>
public static class Experimental
{
    /// <summary>Gets a value indicating whether this build has Perform and Pulse.</summary>
#if EXPERIMENTAL
    public const bool Enabled = true;
#else
    public const bool Enabled = false;
#endif

    /// <summary>The titles of the settings that belong to an unfinished feature; a build without it does not list them.</summary>
    public static readonly IReadOnlySet<string> SettingTitles = new HashSet<string>(StringComparer.Ordinal)
    {
        "Headphone cue device",
        "Background build threads",
    };
}
