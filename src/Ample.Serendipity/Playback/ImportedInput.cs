namespace Ample.Serendipity.Playback;

/// <summary>
/// The bottom of an import-amplet block that plays its song live (plan/amplet-render-block/pulse-live.md): the song's own branch from the first bar the
/// block plays, for the block's bars, as the block's take is (frame 0 is that bar). It has no take of its own: the block above places it by its bars.
/// </summary>
public sealed class ImportedInput : IFuseInput
{
    private readonly FuseChainVoice branch;
    private readonly long length;
    private readonly long skip;

    /// <summary>Initializes a new instance of the <see cref="ImportedInput"/> class.</summary>
    /// <param name="branch">The branch of the imported song, not placed.</param>
    /// <param name="length">The frames the block plays (its bars), or <see cref="long.MaxValue"/>.</param>
    /// <param name="skip">The frames of the song before the first bar that plays.</param>
    public ImportedInput(FuseChainVoice branch, long length, long skip)
    {
        this.branch = branch ?? throw new ArgumentNullException(nameof(branch));
        this.length = length;
        this.skip = skip;
        if (skip > 0) branch.SeekTo(skip);   // a block that plays later bars of the song: the song from that bar
    }

    private const int Gap = 4096;
    private long frame;   // the frame of the block of the next pull (0: the first bar the block plays)

    /// <summary>Gets the branch of the imported song.</summary>
    public FuseChainVoice Branch => branch;

    /// <inheritdoc/>
    public int Channels => branch.Channels;

    /// <inheritdoc/>
    public TakeStream? FirstTake => null;   // the take of a block inside the song is not the length of this block

    /// <inheritdoc/>
    public int SampleRate => branch.Input.SampleRate;

    /// <inheritdoc/>
    public bool GiveFloat() => branch.GiveFloat();

    /// <inheritdoc/>
    public int Contiguous() => frame >= length ? Gap : branch.Ready() ? (int)Math.Min(Gap, length - frame) : 0;

    /// <inheritdoc/>
    public long NextFrame() => frame < length && !branch.Ready() ? -1 : frame;

    /// <inheritdoc/>
    public int Pull(Span<int> into, int frames)
    {
        if (frame >= length)
        {
            into[..(frames * Channels)].Clear();   // after the block's bars: silence, as its take ends
            frame += frames;
            return frames;
        }

        int got = branch.Pull(into, (int)Math.Min(frames, length - frame));
        if (got > 0) frame += got;
        return got;
    }

    /// <inheritdoc/>
    public void ReadyNow() => branch.Input.ReadyNow();

    /// <inheritdoc/>
    public void RetireAll() => branch.RetireAll();

    /// <inheritdoc/>
    public void SeekTo(long frame)
    {
        this.frame = Math.Max(0, frame);
        branch.SeekTo(Math.Max(0, skip) + Math.Min(this.frame, Math.Max(0, length - 1)));   // the song from the first bar the block plays
        branch.Ready();
    }
}
