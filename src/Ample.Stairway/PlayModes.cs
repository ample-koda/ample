namespace Ample.Stairway;

/// <summary>The three playback modes of the Studio (plan/native-studio-fuse.md 1): what Play does.</summary>
public enum PlayMode
{
    /// <summary>Precision first: the whole song is built, then it plays (exact).</summary>
    Build,

    /// <summary>Accuracy meets interactivity: the song plays from its takes, the changed path runs live while it builds.</summary>
    Fuse,

    /// <summary>Music in the moment: the song plays at once, live where it can, the missing takes come in on a bar line.</summary>
    Pulse,
}

/// <summary>The mode choice of the toolbar: which modes are offered, and the one two toggles mean.</summary>
public static class PlayModes
{
    /// <summary>Gets the modes the Studio offers, in the order of the toolbar (Pulse since it plays at once without a full build).</summary>
    public static IReadOnlyList<PlayMode> Available { get; } = Experimental.Enabled ? [PlayMode.Build, PlayMode.Fuse, PlayMode.Pulse] : [PlayMode.Build, PlayMode.Fuse];

    /// <summary>The mode of the toggles (neither on is Build; Fuse on is Fuse; both on is Pulse, which builds on Fuse).</summary>
    /// <param name="fuse">Whether the Fuse toggle is on.</param>
    /// <param name="pulse">Whether the Pulse toggle is on.</param>
    /// <returns>The mode.</returns>
    public static PlayMode Of(bool fuse, bool pulse) => pulse && Experimental.Enabled ? PlayMode.Pulse : fuse || pulse ? PlayMode.Fuse : PlayMode.Build;

    /// <summary>Whether the Fuse toggle shows as on: in Fuse, and in Pulse (Pulse builds on Fuse).</summary>
    /// <param name="mode">The mode.</param>
    /// <returns>True when Fuse is on.</returns>
    public static bool FuseOn(PlayMode mode) => mode != PlayMode.Build;

    /// <summary>Whether the Pulse toggle shows as on.</summary>
    /// <param name="mode">The mode.</param>
    /// <returns>True in Pulse.</returns>
    public static bool PulseOn(PlayMode mode) => mode == PlayMode.Pulse;

    /// <summary>Whether the Pulse button and the Pulse item of the Play menu can be pressed: only while Fuse is on.</summary>
    /// <param name="mode">The mode.</param>
    /// <returns>True when Fuse is on.</returns>
    public static bool PulseEnabled(PlayMode mode) => Experimental.Enabled && FuseOn(mode);

    /// <summary>The tooltip of the Pulse button.</summary>
    /// <param name="mode">The mode.</param>
    /// <returns>What Pulse does, or why it cannot be pressed.</returns>
    public static string PulseTip(PlayMode mode) => PulseEnabled(mode)
        ? "Pulse: play at once, no full build first; a block that needs its take plays silent (RENDER) until it is built, then comes in on a bar line"
        : "Pulse builds on Fuse: turn Fuse on first";

    /// <summary>The mode after the person presses the Fuse or the Pulse toggle. Fuse off takes Pulse off with it; Pulse cannot be reached from Build; Pulse off leaves Fuse on.</summary>
    /// <param name="now">The mode now.</param>
    /// <param name="pressed">The toggle that was pressed (Fuse or Pulse; Build is not a toggle and changes nothing).</param>
    /// <returns>The new mode.</returns>
    public static PlayMode Toggle(PlayMode now, PlayMode pressed) => pressed switch
    {
        PlayMode.Fuse => now == PlayMode.Build ? PlayMode.Fuse : PlayMode.Build,
        PlayMode.Pulse => now switch { PlayMode.Fuse when Experimental.Enabled => PlayMode.Pulse, PlayMode.Pulse => PlayMode.Fuse, _ => now },
        _ => now,
    };

    /// <summary>The mode after the person chooses a mode in the Play menu: the same rule, so Pulse is not chosen from Build.</summary>
    /// <param name="now">The mode now.</param>
    /// <param name="wanted">The mode that was chosen.</param>
    /// <returns>The new mode.</returns>
    public static PlayMode Choose(PlayMode now, PlayMode wanted) => wanted == PlayMode.Pulse && !PulseEnabled(now) ? now : wanted;

    /// <summary>The next mode of the "Next mode" command: Build, Fuse, Pulse, and back.</summary>
    /// <param name="now">The mode now.</param>
    /// <returns>The next mode.</returns>
    public static PlayMode Next(PlayMode now) => now switch { PlayMode.Build => PlayMode.Fuse, PlayMode.Fuse when Experimental.Enabled => PlayMode.Pulse, _ => PlayMode.Build };
}
