namespace Ample.Tracker;

// The public surface of the player; the constructor and everything private are in Playing/TrackerPlayer.*.cs:
//   public TrackerPlayer(TrackerPlan plan, ITrackerPlugins? plugins = null, ITrackerEvents? events = null, ITrackerControls? controls = null)

/// <summary>Plays one plan. Belongs to one thread at a time.</summary>
public sealed partial class TrackerPlayer
{
    /// <summary>Goes up when any sample of any module changes; part of a cache key.</summary>
    public const int EngineRevision = Playing.Score.Revision;

    /// <summary>Walks the whole song once without sound: its length, its end and where it loops.</summary>
    /// <param name="module">The module.</param>
    /// <param name="options">How it is played.</param>
    /// <param name="limits">What it may cost.</param>
    /// <param name="token">Stops the work.</param>
    /// <returns>The plan.</returns>
    /// <exception cref="ArgumentException">An option is outside its range, or the notes are not sorted.</exception>
    public static partial TrackerPlan Prepare(TrackerModule module, TrackerPlayOptions options, TrackerLimits limits, CancellationToken token);

    /// <summary>The plan of a song that begins at a row of another plan, at any of its passes: with the speed, the tempo, the volumes and the values,
    /// programs and controllers of the plugins as they are there. Notes, echoes and effect memories from before are missing.</summary>
    /// <param name="whole">The plan from the start.</param>
    /// <param name="frame">The frame of that plan at which the row starts (<see cref="TrackerTimeline.Rows"/>).</param>
    /// <param name="options">How it is played from there; StartOrder and StartRow name the row.</param>
    /// <param name="limits">What it may cost.</param>
    /// <param name="token">Stops the work.</param>
    /// <returns>The plan; its frame 0 is that row.</returns>
    /// <exception cref="ArgumentException">An option is outside its range, or the notes are not sorted.</exception>
    public static partial TrackerPlan PrepareFrom(TrackerPlan whole, long frame, TrackerPlayOptions options, TrackerLimits limits, CancellationToken token);

    /// <summary>The exact length of the plan.</summary>
    public partial long LengthFrames { get; }

    /// <summary>The next frame that Render gives.</summary>
    public partial long Position { get; }

    /// <summary>Writes the next frames. Allocates nothing; any block length gives the same samples; silence past the end.</summary>
    /// <param name="stereo">Interleaved, 2 values per frame.</param>
    /// <param name="frames">How many.</param>
    public partial void Render(Span<float> stereo, int frames);

    /// <summary>Writes the next frames and those of the lanes. The main output does not depend on the lanes.</summary>
    /// <param name="stereo">Interleaved, 2 values per frame.</param>
    /// <param name="lanes">Up to 8 outputs; the first is lane 1; null leaves one out.</param>
    /// <param name="frames">How many.</param>
    public partial void Render(Span<float> stereo, ReadOnlySpan<float[]?> lanes, int frames);

    /// <summary>Goes to frame 0.</summary>
    public partial void Restart();

    /// <summary>True at frame 0 and at the frame the player stands on; false says that <see cref="RestoreState"/> must
    /// follow.</summary>
    /// <param name="frame">The wanted frame.</param>
    /// <returns>Whether the player is there.</returns>
    public partial bool SkipTo(long frame);

    /// <summary>The whole state at Position. Allocates: never on the audio thread.</summary>
    /// <returns>Words below 2^53.</returns>
    public partial long[] SaveState();

    /// <summary>Goes to the place of a saved state.</summary>
    /// <param name="state">From <see cref="SaveState"/> of a player of the same plan.</param>
    /// <exception cref="Core.Abstractions.AmpleException">AMP5801: not a state of this plan; the player is unchanged.</exception>
    public partial void RestoreState(long[] state);

    /// <summary>Takes the state of another version of the module, from before the first difference.</summary>
    /// <param name="state">The state.</param>
    /// <param name="from">The plan it was made with.</param>
    /// <exception cref="Core.Abstractions.AmpleException">AMP5802: the state lies after <see cref="TrackerPlan.SameUntil"/>.</exception>
    public partial void AdoptState(long[] state, TrackerPlan from);

    /// <summary>The highest level of every channel since the last call. Allocates nothing.</summary>
    /// <param name="peaks">One value per channel of the module.</param>
    public partial void ChannelPeaks(Span<float> peaks);

    /// <summary>The length that <see cref="SaveState"/> would give now.</summary>
    public partial int StateWords { get; }

    /// <summary>The last tick start at or before a frame: the cheapest place to save a state.</summary>
    /// <param name="frame">The frame.</param>
    /// <returns>The tick start.</returns>
    public partial long RestorePoint(long frame);

    /// <summary>Plays on without output, exactly.</summary>
    /// <param name="frames">How many frames.</param>
    /// <param name="token">Stops the work; the player then stands somewhere in between.</param>
    public partial void Advance(long frames, CancellationToken token);

    /// <summary>Mutes a channel while it plays, with a glide of 10 ms.</summary>
    /// <param name="channel">From 1.</param>
    /// <param name="muted">On or off.</param>
    public partial void SetMute(int channel, bool muted);

    /// <summary>The place of the last frame that was given.</summary>
    public partial TrackerPosition Now { get; }

    /// <summary>Voices that sound now.</summary>
    public partial int VoicesInUse { get; }

    /// <summary>Strikes a note for the ear only, on a virtual channel; it is not in a saved state.</summary>
    /// <param name="channel">1 to 64.</param>
    /// <param name="cell">The note.</param>
    public partial void PlayNote(int channel, TrackerCell cell);

    /// <summary>Releases a note of <see cref="PlayNote"/>; a repeating sample without an instrument is cut.</summary>
    /// <param name="channel">1 to 64.</param>
    public partial void StopNote(int channel);
}
