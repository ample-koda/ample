namespace Ample.Serendipity;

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

/// <summary>The mode choice of the toolbar (one of Build, Fuse, Pulse): which modes are offered and what a choice gives.</summary>
public static class PlayModes
{
    /// <summary>Gets the modes the Studio offers, in the order of the toolbar (Pulse since it plays at once without a full build).</summary>
    public static IReadOnlyList<PlayMode> Available { get; } = [PlayMode.Build, PlayMode.Fuse, PlayMode.Pulse];

    /// <summary>The mode of the toggles (neither on is Build; Fuse on is Fuse; both on is Pulse, which builds on Fuse).</summary>
    /// <param name="fuse">Whether the Fuse toggle is on.</param>
    /// <param name="pulse">Whether the Pulse toggle is on.</param>
    /// <returns>The mode.</returns>
    public static PlayMode Of(bool fuse, bool pulse) => pulse ? PlayMode.Pulse : fuse ? PlayMode.Fuse : PlayMode.Build;

    /// <summary>Whether the Fuse toggle shows as on: in Fuse, and in Pulse (Pulse builds on Fuse).</summary>
    /// <param name="mode">The mode.</param>
    /// <returns>True when Fuse is on.</returns>
    public static bool FuseOn(PlayMode mode) => mode != PlayMode.Build;

    /// <summary>Whether the Pulse toggle shows as on.</summary>
    /// <param name="mode">The mode.</param>
    /// <returns>True in Pulse.</returns>
    public static bool PulseOn(PlayMode mode) => mode == PlayMode.Pulse;

    /// <summary>Whether the Pulse button and the Pulse item of the Play menu can be pressed: in every mode (choosing it turns Fuse on).</summary>
    /// <param name="mode">The mode.</param>
    /// <returns>Always true.</returns>
    public static bool PulseEnabled(PlayMode mode) => true;

    /// <summary>The tooltip of the Pulse button.</summary>
    /// <param name="mode">The mode.</param>
    /// <returns>What Pulse does, or why it cannot be pressed.</returns>
    public static string PulseTip(PlayMode mode) =>
        "Pulse: play at once, no full build first; a block that needs its take plays silent until it is built, then comes in on a bar line";

    /// <summary>The mode of a segment of the mode switch, by its Tag (build, fuse, pulse); anything else is Build.</summary>
    /// <param name="tag">The Tag.</param>
    /// <returns>The mode.</returns>
    public static PlayMode OfTag(string? tag) => tag switch { "pulse" => PlayMode.Pulse, "fuse" => PlayMode.Fuse, _ => PlayMode.Build };

    /// <summary>The mode after the person chooses a mode on the mode switch or in the Play menu: the one chosen (Pulse turns Fuse on with it).</summary>
    /// <param name="now">The mode now.</param>
    /// <param name="wanted">The mode that was chosen.</param>
    /// <returns>The new mode.</returns>
    public static PlayMode Choose(PlayMode now, PlayMode wanted) => wanted;

    /// <summary>The next mode of the "Next mode" command: Build, Fuse, Pulse, and back.</summary>
    /// <param name="now">The mode now.</param>
    /// <returns>The next mode.</returns>
    public static PlayMode Next(PlayMode now) => now switch { PlayMode.Build => PlayMode.Fuse, PlayMode.Fuse => PlayMode.Pulse, _ => PlayMode.Build };
}

/// <summary>The words the settings keep for a play mode, and which mode the Studio starts in.</summary>
public static class PlayModeChoice
{
    /// <summary>The word for the mode that was used last.</summary>
    public const string Last = "last";

    /// <summary>A word that is known, else empty.</summary>
    /// <param name="word">The word from the settings.</param>
    /// <param name="also">One more word that is known here.</param>
    /// <returns>The word, or empty.</returns>
    public static string Known(string? word, string? also = null) => word is "build" or "fuse" or "pulse" || (word is not null && word == also) ? word : string.Empty;

    /// <summary>The word of a mode.</summary>
    /// <param name="mode">The mode.</param>
    /// <returns>The word.</returns>
    public static string Of(PlayMode mode) => mode switch { PlayMode.Pulse => "pulse", PlayMode.Fuse => "fuse", _ => "build" };

    /// <summary>
    /// The mode at the start: what the person set, else what the workflow says. "The mode I used last" is Build before the first choice. An unknown word is Build.
    /// </summary>
    /// <param name="setting">The person's own setting, or empty.</param>
    /// <param name="last">The mode the person chose last, or empty.</param>
    /// <param name="workflow">The value of <c>transport.start</c> in the workflow.</param>
    /// <returns>The mode.</returns>
    public static PlayMode AtStart(string? setting, string? last, string? workflow)
    {
        string wanted = Known(setting, Last) is { Length: > 0 } own ? own : workflow ?? string.Empty;
        return PlayModes.OfTag(wanted == Last ? last : wanted);
    }
}
