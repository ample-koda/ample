namespace Ample.Serendipity;

/// <summary>What the one Play/Pause button of the top bar does now.</summary>
public enum TransportAct
{
    /// <summary>Nothing is loaded: build (or fuse, or pulse) and play.</summary>
    Play,

    /// <summary>A playback runs: pause it.</summary>
    Pause,

    /// <summary>A playback is paused: play on.</summary>
    Resume,
}

/// <summary>The rules of the transport of the top bar (owner, 2026-12-08): one Play/Pause button, and Rec only while Fuse plays.</summary>
public static class TransportRules
{
    /// <summary>What the Play/Pause button does.</summary>
    /// <param name="loaded">Whether a playback exists (song or Fuse), playing or paused.</param>
    /// <param name="paused">Whether that playback is paused.</param>
    /// <returns>The act.</returns>
    public static TransportAct Act(bool loaded, bool paused) => !loaded ? TransportAct.Play : paused ? TransportAct.Resume : TransportAct.Pause;

    /// <summary>What the Play/Pause button does, when the song may have changed since its sound was made.</summary>
    /// <param name="loaded">Whether a playback exists (song or Fuse), playing or paused.</param>
    /// <param name="paused">Whether that playback is paused, or at its end.</param>
    /// <param name="now">Whether its sound is that of the song as it is now.</param>
    /// <returns>The act: a paused sound of another text is made again, never played on.</returns>
    public static TransportAct Act(bool loaded, bool paused, bool now) => Act(loaded, paused) is TransportAct.Resume && !now ? TransportAct.Play : Act(loaded, paused);

    /// <summary>Where a song that is built again starts: at the place it was, or at its start when it had played to its end.</summary>
    /// <param name="at">The place.</param>
    /// <param name="length">The length of the sound before.</param>
    /// <returns>The place.</returns>
    public static TimeSpan From(TimeSpan at, TimeSpan length) => at >= length ? TimeSpan.Zero : at;

    /// <summary>The key of the icon of the button (BarIcons.xaml): Pause while playing, Play otherwise.</summary>
    /// <param name="act">The act.</param>
    /// <returns>The resource key.</returns>
    public static string Icon(TransportAct act) => act == TransportAct.Pause ? "IconPause" : "IconPlay";

    /// <summary>The line of the hint panel at rest while an older state is looked at: nothing builds then.</summary>
    public const string LookRest = "Read-only preview.";

    /// <summary>The state of the transport for the hint panel at rest: Ready, Building, Starting, Playing, Paused.</summary>
    /// <param name="act">The act.</param>
    /// <param name="mode">The play mode.</param>
    /// <param name="starting">Whether a build or a start is under way.</param>
    /// <param name="key">The key that plays (<see cref="KeyMap.PlayKeyOf"/>): asked for, never written in the text.</param>
    /// <returns>One short line.</returns>
    public static string Rest(TransportAct act, PlayMode mode, bool starting, PlayKey key) => act switch
    {
        TransportAct.Pause => "Playing · " + mode,
        TransportAct.Resume => "Paused",
        _ when starting => mode == PlayMode.Build ? "Building" : "Starting · " + mode,
        _ => Ready(key),
    };

    /// <summary>The line of a Studio that waits: Ready, and the key that plays when there is one.</summary>
    /// <param name="key">The key that plays.</param>
    /// <returns>One short line.</returns>
    public static string Ready(PlayKey key) => key.Keys is not { } keys ? "Ready."
        : key.Builds ? $"Ready. {keys} builds and plays the active song." : $"Ready. {keys} plays.";

    /// <summary>The name on the Play/Pause button.</summary>
    /// <param name="act">The act.</param>
    /// <param name="mode">The play mode.</param>
    /// <returns>The name.</returns>
    public static string Label(TransportAct act, PlayMode mode) => act switch
    {
        TransportAct.Pause => "Pause",
        TransportAct.Resume => "Play on",
        _ => mode switch { PlayMode.Pulse => "Pulse and play", PlayMode.Fuse => "Fuse and play", _ => "Build and play" },
    };

    /// <summary>The tooltip of the button.</summary>
    /// <param name="act">The act.</param>
    /// <param name="mode">The play mode.</param>
    /// <param name="key">The key that plays.</param>
    /// <param name="pauseKeys">The keys of Play or pause, or null.</param>
    /// <returns>The tooltip.</returns>
    public static string Tip(TransportAct act, PlayMode mode, PlayKey key, string? pauseKeys) => act switch
    {
        TransportAct.Pause => "Pause" + Behind(pauseKeys),
        TransportAct.Resume => "Play on" + Behind(pauseKeys),
        _ => (mode switch
        {
            PlayMode.Pulse => "Play with Pulse",
            PlayMode.Fuse => "Play with Fuse",
            _ => "Build the song and play it",
        }) + Behind(key.Keys),
    };

    private static string Behind(string? keys) => keys is null ? string.Empty : " (" + keys + ")";

    /// <summary>The tooltip of Rec: what it does, or why it cannot be pressed.</summary>
    /// <param name="ready">Whether Rec is enabled.</param>
    /// <returns>The tooltip.</returns>
    public static string RecordTip(bool ready) => ready
        ? "Record what you play: a take to keep or discard"
        : "An older state is read-only";

    /// <summary>The hint-panel line of Rec: short, also while it is disabled.</summary>
    /// <param name="ready">Whether Rec is enabled.</param>
    /// <returns>The hint.</returns>
    public static string RecordHint(bool ready) => ready ? "Rec: records what you play" : "Rec: off in a read-only state";
}
