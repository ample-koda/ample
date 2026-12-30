namespace Ample.Serendipity.Playback;

/// <summary>
/// The bottom of a chain that the build places at a bar of the song (an input of a mixer or bus, BuildEngine.PlacedAt): silent before that frame, then
/// its source from the source's frame 0, and silent again after the source's own length, as the build places a take of the block's own length. Its frames
/// are song frames, so the inputs of a live sum stay on the same song frame; the effects of the chain get the frames of its own time
/// (<see cref="FuseChainVoice.PlacedAt"/>). Without it a placed part would sound from bar 1 (Pulse plays the whole song live), and one that is over would begin again
/// at its own end. With a lap it begins again with the song.
/// </summary>
/// <param name="inner">The source on its own time (a take, a live instrument, a silent stand-in).</param>
/// <param name="at">The song frame it is placed at.</param>
/// <param name="length">The frames of its own time it lasts (the take's length; an instrument's), or <see cref="long.MaxValue"/>.</param>
/// <param name="lap">
/// The frames of the song, after which it plays from the start of the song again; 0 when they are not known: it is then silent after its end. The source must stand
/// at its own start when it has given its length, as a take and an instrument do: nothing seeks on the audio thread.
/// </param>
public sealed class PlacedInput(IFuseInput inner, long at, long length, long lap = 0) : IFuseInput
{
    private const int Gap = 4096;
    private long frame;   // the song frame of the next pull

    /// <summary>Gets the source on its own time.</summary>
    public IFuseInput Inner => inner;

    /// <summary>Gets the song frame it is placed at.</summary>
    public long At => at;

    /// <summary>Gets the frames of the song after which it begins again, or 0: a lap that would cut the sound off is none.</summary>
    public long Lap { get; } = lap > 0 && length <= lap - at ? lap : 0;

    /// <summary>The same sound at the same place in a longer song.</summary>
    /// <param name="longer">The frames after which it begins again.</param>
    /// <returns>The input.</returns>
    internal PlacedInput Until(long longer) => new(inner, at, length, longer) { RingsTo = RingsTo };

    /// <summary>Gets the end of the take of the last block of the chain when that is longer than what it reads (it rings on in the silence after it), or 0.</summary>
    public long RingsTo { get; init; }

    /// <inheritdoc/>
    public int Channels => inner.Channels;

    /// <inheritdoc/>
    public TakeStream? FirstTake => inner.FirstTake;

    /// <inheritdoc/>
    public bool GiveFloat() => inner.GiveFloat();

    /// <inheritdoc/>
    public int SampleRate => inner.SampleRate;

    private long ToLap => Lap > 0 ? Lap - frame : long.MaxValue;   // never 0: the lap starts as soon as it is reached

    /// <summary>Gets the song frame after its last one, or <see cref="long.MaxValue"/>.</summary>
    public long End => length >= long.MaxValue - at ? long.MaxValue : at + length;

    /// <inheritdoc/>
    public int Contiguous()
    {
        if (frame < at) return (int)Math.Min(Gap, at - frame);
        if (frame >= End) return (int)Math.Min(Gap, ToLap);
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
            int n = (int)Math.Min(frames, frame < at ? at - frame : ToLap);
            into[..(n * c)].Clear();
            Moved(n);
            return n;
        }

        int got = inner.Pull(into, (int)Math.Min(frames, End - frame));
        if (got > 0) Moved(got);
        return got;
    }

    private void Moved(int frames)
    {
        frame += frames;
        if (Lap > 0 && frame >= Lap) frame = 0;
    }

    /// <inheritdoc/>
    public void ReadyNow() => inner.ReadyNow();

    /// <inheritdoc/>
    public void RetireAll() => inner.RetireAll();

    /// <inheritdoc/>
    public void SeekTo(long songFrame)
    {
        frame = Lap > 0 ? ((songFrame % Lap) + Lap) % Lap : Math.Max(0, songFrame);
        long own = frame - at;
        inner.SeekTo(own > 0 && own < length ? own : 0);   // before its place: ready at its start
    }
}
