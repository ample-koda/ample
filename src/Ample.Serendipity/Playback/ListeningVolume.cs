namespace Ample.Serendipity.Playback;

/// <summary>The listening volume (Playback settings): one value for the built song in the player and for everything on the shared output (Fuse, Pulse).</summary>
public static class ListeningVolume
{
    /// <summary>Applies a volume to the player and to the shared output.</summary>
    /// <param name="value">The volume, 0 to 1.</param>
    /// <param name="player">The player of the built song (it plays through the shared output).</param>
    public static void Apply(double value, TakePlayer player)
    {
        ArgumentNullException.ThrowIfNull(player);
        player.Volume = (float)value;
        StudioAudioOutput.Shared.Volume = (float)value;
    }
}
