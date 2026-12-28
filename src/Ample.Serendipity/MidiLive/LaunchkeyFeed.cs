using Ample.Serendipity.Screens;

namespace Ample.Serendipity.MidiLive;

/// <summary>What the screens read, from the same places as the pads, the encoders and the lights (M25, LK8).</summary>
/// <param name="studio">The song, the chosen block and Perform.</param>
/// <param name="transport">The transport.</param>
/// <param name="level">The level that the master meter shows, left and right.</param>
/// <param name="countIn">The beats of the count-in that runs, or 0.</param>
public sealed class LaunchkeyFeed(ILaunchkeyStudio studio, IStudioTransport transport, Func<(double Left, double Right)> level, Func<double> countIn) : IScreenFeed
{
    private LaunchkeySet? clips;   // of the last question: IsPlaying belongs to it

    /// <inheritdoc/>
    public string? Block => studio.Block;

    /// <inheritdoc/>
    public string? Song => studio.Song;

    /// <inheritdoc/>
    public string? Sound => studio.Sound;

    /// <summary>Gets what tells how far the sound of the keys is.</summary>
    public Func<LiveStage> StageNow { get; init; } = () => LiveStage.None;

    /// <inheritdoc/>
    public LiveStage Stage => StageNow();

    /// <inheritdoc/>
    public double BeatsPerBar => studio.BeatsPerBar;

    /// <inheritdoc/>
    public double Tempo => transport.Tempo;

    /// <inheritdoc/>
    public double Beat => transport.PositionBeats;

    /// <inheritdoc/>
    public bool Playing => transport.IsPlaying;

    /// <inheritdoc/>
    public bool Recording => transport.IsRecording;

    /// <inheritdoc/>
    public double CountIn => countIn();

    /// <inheritdoc/>
    public (double Left, double Right) Level => transport.IsPlaying ? level() : (0, 0);

    /// <inheritdoc/>
    public ScreenClip? Waiting
    {
        get
        {
            clips = studio.Clips;
            if (clips is null) return null;
            foreach (LaunchkeyScene scene in clips.Scenes) if (scene.State == LaunchkeyClipState.Queued) return new("scene\n" + scene.Id, scene.Name, string.Empty);
            foreach (LaunchkeyLane lane in clips.Lanes)
            {
                foreach (LaunchkeyClip clip in lane.Clips) if (clip.State == LaunchkeyClipState.Queued) return new(lane.Name + "\n" + clip.Id, clip.Id, lane.Name);
            }

            return null;
        }
    }

    /// <inheritdoc/>
    public bool IsPlaying(string id)
    {
        if (clips is null) return false;
        foreach (LaunchkeyScene scene in clips.Scenes) if ("scene\n" + scene.Id == id) return scene.State == LaunchkeyClipState.Playing;
        return clips.Lanes.Any(lane => lane.Clips.Any(clip => lane.Name + "\n" + clip.Id == id && clip.State == LaunchkeyClipState.Playing));
    }
}
