namespace Ample.Serendipity.Playback;

/// <summary>
/// The bottom of a chain that the build places at a bar of the song (an input of a mixer or bus, BuildEngine.PlacedAt): silent before that frame, then
/// its source from the source's frame 0, and silent again after the source's own length, as the build places a take of the block's own length. Its frames
/// are song frames, so the inputs of a live sum stay on the same song frame; the effects of the chain get the frames of its own time
/// (<see cref="FuseChainVoice.PlacedAt"/>). Without it a placed part would sound from bar 1 (Pulse plays the whole song live).
/// </summary>
/// <param name="inner">The source on its own time (a take, a live instrument, a silent stand-in).</param>
/// <param name="at">The song frame it is placed at.</param>
/// <param name="length">The frames of its own time it lasts (the take's length; an instrument's), or <see cref="long.MaxValue"/>.</param>
public sealed class PlacedInput(IFuseInput inner, long at, long length) : IFuseInput
{
    private const int Gap = 4096;
    private long frame;   // the song frame of the next pull

    /// <summary>Gets the source on its own time.</summary>
    public IFuseInput Inner => inner;

    /// <summary>Gets the song frame it is placed at.</summary>
    public long At => at;

    /// <inheritdoc/>
    public int Channels => inner.Channels;

    /// <inheritdoc/>
    public TakeStream? FirstTake => inner.FirstTake;

    /// <inheritdoc/>
    public bool GiveFloat() => inner.GiveFloat();

    /// <inheritdoc/>
    public int SampleRate => inner.SampleRate;

    private long End => length >= long.MaxValue - at ? long.MaxValue : at + length;

    /// <inheritdoc/>
    public int Contiguous()
    {
        if (frame < at) return (int)Math.Min(Gap, at - frame);
        if (frame >= End) return Gap;
        int ready = inner.Contiguous();
        return ready <= 0 ? 0 : (int)Math.Min(ready, End - frame);
    }

    /// <inheritdoc/>
    public long NextFrame() => frame >= at && frame < End && inner.NextFrame() < 0 ? -1 : frame;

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

        int got = inner.Pull(into, (int)Math.Min(frames, End - frame));
        if (got > 0) frame += got;
        return got;
    }

    /// <inheritdoc/>
    public void ReadyNow() => inner.ReadyNow();

    /// <inheritdoc/>
    public void RetireAll() => inner.RetireAll();

    /// <inheritdoc/>
    public void SeekTo(long songFrame)
    {
        frame = Math.Max(0, songFrame);
        long own = frame - at;
        inner.SeekTo(own > 0 && own < length ? own : 0);   // before its place: ready at its start
    }
}
