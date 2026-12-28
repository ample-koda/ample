namespace Ample.Serendipity.Playback;

/// <summary>The listening volume (Playback settings): one value for the built song in the player and for everything on the shared output (Fuse, Pulse).</summary>
public static class ListeningVolume
{
    /// <summary>The most: twice the level of the song (+6 dB). Above 1 the safety stage of the output holds the peaks (<see cref="AudioMix.Safety"/>).</summary>
    public const double Most = 2;

    /// <summary>Holds a volume within its limits; one that is no number is 1.</summary>
    /// <param name="value">The volume.</param>
    /// <returns>The volume, 0 to <see cref="Most"/>.</returns>
    public static float Held(double value) => double.IsFinite(value) ? (float)Math.Clamp(value, 0, Most) : 1f;

    /// <summary>The volume as a text: "130 %".</summary>
    /// <param name="value">The volume.</param>
    /// <returns>The text.</returns>
    public static string Percent(double value) => (100 * value).ToString("0", System.Globalization.CultureInfo.InvariantCulture) + " %";

    /// <summary>Applies a volume to the shared output. The player plays through that output, so it stays at 1: the volume counts once.</summary>
    /// <param name="value">The volume, 0 to <see cref="Most"/>.</param>
    /// <param name="player">The player of the built song (it plays through the shared output).</param>
    public static void Apply(double value, TakePlayer player)
    {
        ArgumentNullException.ThrowIfNull(player);
        player.Volume = 1f;
        StudioAudioOutput.Shared.Volume = Held(value);
    }
}
