namespace Ample.Serendipity;

/// <summary>When a drag on the position line or the LCD moves the sound (owner, 2026-12-08).</summary>
public static class SeekPolicy
{
    /// <summary>Pixels of horizontal drag on the LCD before a press is a seek and not a click.</summary>
    public const double DragStartPx = 4;

    /// <summary>
    /// Gets whether the sound follows the drag while it goes: only in Build when every block is built. In every other case nothing plays from
    /// the new place until the release, and then it jumps.
    /// </summary>
    /// <param name="mode">The play mode.</param>
    /// <param name="allBuilt">Whether the song is built whole (nothing still builds).</param>
    /// <returns>True when the sound follows the drag.</returns>
    public static bool ScrubsLive(PlayMode mode, bool allBuilt) => mode == PlayMode.Build && allBuilt;

    /// <summary>Gets where a key on the position slider jumps to: arrows 5 s, PageUp/PageDown 15 s, Home and End the ends.</summary>
    /// <param name="key">The key.</param>
    /// <param name="value">The position in seconds.</param>
    /// <param name="maximum">The length in seconds.</param>
    /// <returns>The new position, or null when the key is not for the slider.</returns>
    public static double? KeyTarget(System.Windows.Input.Key key, double value, double maximum) => key switch
    {
        System.Windows.Input.Key.Left or System.Windows.Input.Key.Down => Math.Clamp(value - 5, 0, maximum),
        System.Windows.Input.Key.Right or System.Windows.Input.Key.Up => Math.Clamp(value + 5, 0, maximum),
        System.Windows.Input.Key.PageDown => Math.Clamp(value - 15, 0, maximum),
        System.Windows.Input.Key.PageUp => Math.Clamp(value + 15, 0, maximum),
        System.Windows.Input.Key.Home => 0,
        System.Windows.Input.Key.End => maximum,
        _ => null,
    };

    /// <summary>Where a jump goes.</summary>
    public enum Route
    {
        /// <summary>Nowhere: nothing plays or is built.</summary>
        None,

        /// <summary>The Fuse or Pulse playback (the tree is made again at that place).</summary>
        Fuse,

        /// <summary>The built song in the player.</summary>
        Audio,
    }

    /// <summary>
    /// Gets where a jump to a place goes: the slider, a click on the timeline and a scrub on the wave strip all use it, so Fuse and Pulse follow too.
    /// </summary>
    /// <param name="fusePlaying">Whether a Fuse or Pulse playback runs.</param>
    /// <param name="audioPlaying">Whether the song player plays.</param>
    /// <param name="built">Whether a built song is loaded.</param>
    /// <returns>The route.</returns>
    public static Route RouteOf(bool fusePlaying, bool audioPlaying, bool built) =>
        fusePlaying && !audioPlaying ? Route.Fuse : built ? Route.Audio : Route.None;

    /// <summary>Gets the seconds one pixel of LCD drag moves: a 400th of the song, but never less than a quarter second.</summary>
    /// <param name="lengthSeconds">The length of the song (0 when unknown).</param>
    /// <returns>Seconds a pixel.</returns>
    public static double SecondsPerPixel(double lengthSeconds) => Math.Max(0.25, lengthSeconds > 0 ? lengthSeconds / 400 : 0);

    /// <summary>Gets where a drag on the LCD ends.</summary>
    /// <param name="startSeconds">The position when the press began.</param>
    /// <param name="dx">Pixels moved to the right (negative: left).</param>
    /// <param name="lengthSeconds">The length of the song (0 when unknown: no upper bound).</param>
    /// <returns>The target in seconds, inside the song.</returns>
    public static double Target(double startSeconds, double dx, double lengthSeconds)
    {
        double target = Math.Max(0, startSeconds + (dx * SecondsPerPixel(lengthSeconds)));
        return lengthSeconds > 0 ? Math.Min(target, lengthSeconds) : target;
    }
}
