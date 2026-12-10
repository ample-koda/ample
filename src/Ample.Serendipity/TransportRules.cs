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

    /// <summary>The key of the icon of the button (BarIcons.xaml): Pause while playing, Play otherwise.</summary>
    /// <param name="act">The act.</param>
    /// <returns>The resource key.</returns>
    public static string Icon(TransportAct act) => act == TransportAct.Pause ? "IconPause" : "IconPlay";

    /// <summary>The state of the transport for the hint panel at rest: Ready, Building, Starting, Playing, Paused.</summary>
    /// <param name="act">The act.</param>
    /// <param name="mode">The play mode.</param>
    /// <param name="starting">Whether a build or a start is under way.</param>
    /// <returns>One short line.</returns>
    public static string Rest(TransportAct act, PlayMode mode, bool starting) => act switch
    {
        TransportAct.Pause => "Playing · " + mode,
        TransportAct.Resume => "Paused",
        _ when starting => mode == PlayMode.Build ? "Building" : "Starting · " + mode,
        _ => "Ready. F5 builds and plays the active song.",
    };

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
    /// <returns>The tooltip.</returns>
    public static string Tip(TransportAct act, PlayMode mode) => act switch
    {
        TransportAct.Pause => "Pause (Space)",
        TransportAct.Resume => "Play on (Space)",
        _ => mode switch
        {
            PlayMode.Pulse => "Play with Pulse (F5)",
            PlayMode.Fuse => "Play with Fuse (F5)",
            _ => "Build the song and play it (F5)",
        },
    };

    /// <summary>Whether Rec can be pressed: while the Fuse playback runs, or to end a recording.</summary>
    /// <param name="fusePlays">Whether the Fuse playback runs (it has a plan).</param>
    /// <param name="recording">Whether a recording runs.</param>
    /// <returns>True when Rec is enabled.</returns>
    public static bool RecordReady(bool fusePlays, bool recording) => fusePlays || recording;

    /// <summary>The tooltip of Rec: what it does, or why it cannot be pressed.</summary>
    /// <param name="ready">Whether Rec is enabled.</param>
    /// <returns>The tooltip.</returns>
    public static string RecordTip(bool ready) => ready
        ? "Record the notes you play live into a new clip"
        : "Rec needs the Fuse playback: choose Fuse, then Play";

    /// <summary>The hint-panel line of Rec: short, also while it is disabled.</summary>
    /// <param name="ready">Whether Rec is enabled.</param>
    /// <returns>The hint.</returns>
    public static string RecordHint(bool ready) => ready ? "Rec: records live notes into a new clip" : "Rec: needs Fuse playback";
}
