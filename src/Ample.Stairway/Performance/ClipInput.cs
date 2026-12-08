using Ample.Stairway.Playback;

namespace Ample.Stairway.Performance;

/// <summary>
/// The bottom of a lane's branch (plan/native-studio-performance.md 3): a clip's branch from its own start on the frame of the set it was launched on.
/// Silent before that frame and after one lap; frame <c>at</c> of the set is frame <see cref="FuseChainVoice.PlacedAt"/> of the branch (the block's own
/// start, also when the build places it later in the song). The next lap is another branch that comes in on the lane (a hand-over), so the audio
/// thread never seeks. Its frames are frames of the set, as every lane's.
/// </summary>
/// <param name="branch">The clip's branch (the song's chain of its block, a take or live).</param>
/// <param name="at">The frame of the set it starts on.</param>
/// <param name="length">The frames of one lap.</param>
/// <param name="skip">The frames of the clip that are left out at the start of a lap (the cue of a deck): the lap plays from there.</param>
public sealed class ClipInput(FuseChainVoice branch, long at, long length, long skip = 0) : IFuseInput
{
    private const int Gap = 4096;
    private long frame;   // the frame of the set of the next pull

    /// <summary>Gets the clip's branch.</summary>
    public FuseChainVoice Branch => branch;

    /// <summary>Gets the frame of the set the lap starts on.</summary>
    public long At => at;

    /// <summary>Gets the frame of the set the lap ends on.</summary>
    public long End => length >= long.MaxValue - at ? long.MaxValue : at + length;

    /// <inheritdoc/>
    public int Channels => branch.Channels;

    /// <inheritdoc/>
    public TakeStream? FirstTake => branch.Source;

    /// <inheritdoc/>
    public bool GiveFloat() => branch.GiveFloat();

    /// <inheritdoc/>
    public int SampleRate => branch.Input.SampleRate;

    /// <inheritdoc/>
    public int Contiguous()
    {
        if (frame < at) return (int)Math.Min(Gap, at - frame);
        if (frame >= End) return Gap;
        return branch.Ready() ? (int)Math.Min(Gap, End - frame) : 0;
    }

    /// <inheritdoc/>
    public long NextFrame() => frame >= at && frame < End && !branch.Ready() ? -1 : frame;

    /// <inheritdoc/>
    public int Pull(Span<int> into, int frames)
    {
        int c = Channels;
        if (frame < at || frame >= End)
        {
            int n = frame < at ? (int)Math.Min(frames, at - frame) : frames;
            into[..(n * c)].Clear();
            frame += n;
            return n;
        }

        int got = branch.Pull(into, (int)Math.Min(frames, End - frame));
        if (got > 0) frame += got;
        return got;
    }

    /// <inheritdoc/>
    public void ReadyNow() => branch.Input.ReadyNow();

    /// <inheritdoc/>
    public void RetireAll() => branch.RetireAll();

    /// <inheritdoc/>
    public void SeekTo(long songFrame)
    {
        frame = Math.Max(0, songFrame);
        long own = Math.Clamp(frame - at, 0, Math.Max(0, length - 1));
        branch.SeekTo(PlacedOf(branch) + Math.Max(0, skip) + own);   // before its frame: ready at its start
        // the take read ahead of the place before the seek: only its reader drops those chunks, and the feeder cannot read the new place into a full
        // ring before that; nobody pulls this branch yet (it comes in later), so it is dropped here and the new place is read ahead in time
        branch.Ready();
    }

    /// <summary>The song frame a branch is placed at; for a Pulse branch that comes in later, the one of the branch it plays now.</summary>
    /// <param name="branch">The branch.</param>
    /// <returns>The frame, 0 when it is not placed.</returns>
    public static long PlacedOf(FuseChainVoice branch)
    {
        ArgumentNullException.ThrowIfNull(branch);
        return branch.PlacedAt > 0 ? branch.PlacedAt : branch.Input is SwapInput later ? later.Current.PlacedAt : 0;
    }
}

/// <summary>Silence as the input of a chain (a lane that plays nothing, a stop): always ready, any length.</summary>
/// <param name="rate">The rate.</param>
/// <param name="channels">The channels.</param>
public sealed class SilenceInput(int rate, int channels) : IFuseInput
{
    private long frame;

    /// <inheritdoc/>
    public int Channels => channels;

    /// <inheritdoc/>
    public TakeStream? FirstTake => null;

    /// <inheritdoc/>
    public int SampleRate => rate;

    /// <inheritdoc/>
    public int Contiguous() => 4096;

    /// <inheritdoc/>
    public long NextFrame() => frame;

    /// <inheritdoc/>
    public int Pull(Span<int> into, int frames)
    {
        into[..(frames * channels)].Clear();
        frame += frames;
        return frames;
    }

    /// <inheritdoc/>
    public void ReadyNow()
    {
    }

    /// <inheritdoc/>
    public void RetireAll()
    {
    }

    /// <inheritdoc/>
    public void SeekTo(long songFrame) => frame = Math.Max(0, songFrame);
}
