using NAudio.Wave;

namespace Ample.Serendipity.Playback;

/// <summary>A player that notices by itself that its device stopped asking, and says so with <see cref="IWavePlayer.PlaybackStopped"/>.</summary>
internal interface IOutputWithOwnWatch : IWavePlayer
{
}
