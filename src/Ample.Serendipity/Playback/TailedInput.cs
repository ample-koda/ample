namespace Ample.Serendipity.Playback;

/// <summary>
/// The take of a chain's source with silence after it, up to the length of the target's own take (Z99): a reverb or a delay whose take is longer than
/// its input (its tail) is pulled with silence after the input ends, so the live chain rings out as the build does, and the lap of the loop is the
/// target's length. The take frames go on through the tail (the input's length and up); after the tail the take starts its next lap at frame 0.
/// </summary>
public sealed class TailedInput : IFuseInput
{
    private readonly TakeInput inner;
    private readonly long innerLength;
    private readonly long total;
    private long tail = -1;   // frames of the tail given so far, or -1 while the take itself plays

    /// <summary>Initializes a new instance of the <see cref="TailedInput"/> class.</summary>
    /// <param name="inner">The take of the source (it loops over its own length).</param>
    /// <param name="innerLength">The take's length in frames.</param>
    /// <param name="totalLength">The target's take length in frames (longer than the input; a shorter one gives no tail).</param>
    public TailedInput(TakeInput inner, long innerLength, long totalLength)
    {
        this.inner = inner ?? throw new ArgumentNullException(nameof(inner));
        this.innerLength = Math.Max(1, innerLength);
        total = Math.Max(this.innerLength, totalLength);
    }

    /// <summary>Gets the take of the source.</summary>
    public TakeInput Inner => inner;

    /// <summary>Gets the length of the loop with its tail, in frames.</summary>
    public long TotalFrames => total;

    /// <summary>Gets the frames of silence after the take.</summary>
    public long TailFrames => total - innerLength;

    /// <inheritdoc/>
    public int Channels => inner.Channels;

    /// <inheritdoc/>
    public TakeStream? FirstTake => inner.FirstTake;

    /// <inheritdoc/>
    public bool GiveFloat() => inner.GiveFloat();

    /// <inheritdoc/>
    public int SampleRate => inner.SampleRate;

    /// <inheritdoc/>
    public long LapStart => inner.LapStart;

    /// <inheritdoc/>
    public int Contiguous()
    {
        if (tail >= 0) return (int)Math.Max(1, Math.Min(TakeStream.ChunkFrames, TailFrames - tail));
        int c = inner.Contiguous();
        long next = inner.NextFrame();
        return next >= 0 && TailFrames > 0 ? (int)Math.Max(0, Math.Min(c, innerLength - next)) : c;
    }

    /// <inheritdoc/>
    public long NextFrame() => tail >= 0 ? innerLength + tail : inner.NextFrame();

    /// <inheritdoc/>
    public int Pull(Span<int> into, int frames)
    {
        if (tail < 0)
        {
            long next = inner.NextFrame();
            int n = next >= 0 && TailFrames > 0 ? (int)Math.Max(0, Math.Min(frames, innerLength - next)) : frames;
            if (n == 0 && next >= innerLength)
            {
                tail = 0;   // the take stands at its end (it waits for its lap): the tail begins
                return Pull(into, frames);
            }

            int got = inner.Pull(into, n);
            if (TailFrames > 0 && next >= 0 && next + got >= innerLength) tail = 0;   // the take ended (it is at its lap start now): the tail comes next
            return got;
        }

        int rest = (int)Math.Min(frames, TailFrames - tail);
        into[..(rest * Channels)].Clear();
        tail += rest;
        if (tail >= TailFrames) tail = -1;   // the tail is over: the take plays its next lap from frame 0
        return rest;
    }

    /// <inheritdoc/>
    public void ReadyNow() => inner.ReadyNow();

    /// <inheritdoc/>
    public void RetireAll() => inner.RetireAll();

    /// <inheritdoc/>
    public void SeekTo(long frame)
    {
        long f = ((frame % total) + total) % total;
        if (f >= innerLength)
        {
            tail = f - innerLength;   // into the tail: silence from there, the take waits at its start for the next lap
            inner.SeekTo(0);
        }
        else
        {
            tail = -1;
            inner.SeekTo(f);
        }
    }
}
