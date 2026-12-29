namespace Ample.Serendipity.Playback;

/// <summary>
/// Plays a <see cref="TakeStream"/> on the <see cref="StudioAudioOutput"/>: play, pause, seek and a loop region on the audio clock, and the seamless swap of Fuse: a new
/// take (already read ahead from the boundary) takes over on the exact frame of the boundary with a short equal-power crossfade, so a rebuilt song comes in without a
/// gap and at the same place. Every request of the UI is a field the audio thread picks up at the start of its next buffer; the audio thread alone changes which
/// stream plays.
/// </summary>
public sealed class TakeVoice : IAudioVoice, MidiLive.ISongVoice
{
    /// <inheritdoc/>
    public bool IsSong { get; init; }

    private const int FadeSlice = 64;

    private readonly float[] scratch;
    private TakeStream current;
    private TakeStream? next;
    private long swapAt;
    private int fadeTotal;
    private int fadeLeft;
    private TakeStream? pendingNext;
    private long pendingAt;
    private int pendingFade;
    private long seekVersion;
    private long seekSeen;
    private long seekFrame;
    private long loopVersion;
    private long loopSeen;
    private long loopFrom;
    private long loopTo;
    private int playing;
    private float gain = 1f;
    private float peakLeft;
    private float peakRight;
    private long swaps;

    /// <summary>Initializes a new instance of the <see cref="TakeVoice"/> class.</summary>
    /// <param name="stream">The first take.</param>
    /// <param name="name">A name for diagnostics.</param>
    /// <param name="maxFrames">The largest buffer the output asks for (the scratch is made once, here).</param>
    public TakeVoice(TakeStream stream, string name = "take", int maxFrames = 16384)
    {
        current = stream ?? throw new ArgumentNullException(nameof(stream));
        Name = name;
        scratch = new float[Math.Max(FadeSlice, maxFrames) * stream.Channels];
    }

    /// <inheritdoc/>
    public string Name { get; }

    /// <summary>Gets what happened to the swaps, for the log.</summary>
    public SwapTrace Trace { get; } = new();

    private int stalled;

    /// <summary>The clock stood still while this counted as playing: noted at the next buffer, or at once when no buffer comes any more.</summary>
    public void Stalled() => Interlocked.Exchange(ref stalled, 1);

    /// <summary>Gets or sets whether it plays (false: paused, the position stays).</summary>
    public bool Playing
    {
        get => Volatile.Read(ref playing) == 1;
        set => Volatile.Write(ref playing, value ? 1 : 0);
    }

    /// <summary>Gets or sets the gain of this voice (0 to 2).</summary>
    public float Gain
    {
        get => Volatile.Read(ref gain);
        set => Volatile.Write(ref gain, float.IsFinite(value) ? Math.Clamp(value, 0f, 2f) : 1f);
    }

    /// <summary>Gets the rate of the frames.</summary>
    public int SampleRate => Volatile.Read(ref current).SampleRate;

    /// <summary>Gets the length of the take that plays, in frames.</summary>
    public long LengthFrames => Volatile.Read(ref current).LengthFrames;

    /// <summary>Gets the frame that plays (a seek on its way counts as done).</summary>
    public long PositionFrames => Interlocked.Read(ref seekVersion) != Interlocked.Read(ref seekSeen) ? Interlocked.Read(ref seekFrame) : Volatile.Read(ref current).PlayedFrame;

    /// <summary>Gets the position in seconds.</summary>
    public TimeSpan Position => TimeSpan.FromSeconds(PositionFrames / (double)SampleRate);

    /// <summary>Gets the length in seconds.</summary>
    public TimeSpan Length => TimeSpan.FromSeconds(LengthFrames / (double)SampleRate);

    /// <summary>Gets whether the take has played to its end (no loop).</summary>
    public bool Finished => Volatile.Read(ref current) is var take && (take.Ended || take.IsRetired) && Volatile.Read(ref next) is null && Volatile.Read(ref pendingNext) is null;

    /// <summary>Gets whether a swap waits for its boundary or is fading.</summary>
    public bool Swapping => Volatile.Read(ref next) is not null || Volatile.Read(ref pendingNext) is not null;

    /// <summary>Gets how many swaps have completed.</summary>
    public long Swaps => Interlocked.Read(ref swaps);

    /// <summary>Gets the peak of the left channel of the last buffer.</summary>
    public float PeakLeft => Volatile.Read(ref peakLeft);

    /// <summary>Gets the peak of the right channel of the last buffer.</summary>
    public float PeakRight => Volatile.Read(ref peakRight);

    /// <summary>Gets the channels of the take that plays.</summary>
    public int Channels => Volatile.Read(ref current).Channels;

    /// <summary>Gets the underruns of the take that plays.</summary>
    public long Underruns => Volatile.Read(ref current).Underruns;

    /// <summary>Asks to play from a frame. A swap that waits is carried out at once at that frame.</summary>
    /// <param name="frame">The frame.</param>
    public void Seek(long frame)
    {
        Interlocked.Exchange(ref seekFrame, Math.Max(0, frame));
        Interlocked.Increment(ref seekVersion);
    }

    /// <summary>Sets the loop region in frames (to at or before from: no loop).</summary>
    /// <param name="from">The first frame.</param>
    /// <param name="to">The frame after the last.</param>
    public void SetLoop(long from, long to)
    {
        Interlocked.Exchange(ref loopFrom, Math.Max(0, from));
        Interlocked.Exchange(ref loopTo, to > from ? to : 0);
        Interlocked.Increment(ref loopVersion);
    }

    /// <summary>
    /// Asks to swap to a new take at a boundary frame, with a crossfade. The caller has set the loop of <paramref name="take"/> and asked it to <see cref="TakeStream.Seek"/>
    /// to <paramref name="boundary"/>. A boundary that has passed when the take is ready moves on by the lead time of 150 ms. A swap that waited and was not taken
    /// yet is replaced (its take is retired).
    /// </summary>
    /// <param name="take">The new take.</param>
    /// <param name="boundary">The frame where the new take takes over.</param>
    /// <param name="fadeFrames">The length of the crossfade.</param>
    public void SwapTo(TakeStream take, long boundary, int fadeFrames)
    {
        ArgumentNullException.ThrowIfNull(take);
        Interlocked.Exchange(ref pendingAt, Math.Max(0, boundary));
        Interlocked.Exchange(ref pendingFade, Math.Max(1, fadeFrames));
        Interlocked.Exchange(ref pendingNext, take)?.Retire();
    }

    /// <summary>Retires every take of this voice (after it was taken out of the output).</summary>
    public void Close()
    {
        Interlocked.Exchange(ref pendingNext, null)?.Retire();
        Volatile.Read(ref next)?.Retire();
        Volatile.Read(ref current).Retire();
    }

    /// <inheritdoc/>
    public bool Render(Span<float> interleaved, int frames)
    {
        TakeRequests();
        if (Volatile.Read(ref stalled) == 1 && Interlocked.Exchange(ref stalled, 0) == 1) Trace.Note(SwapEvent.Stalled, current.PlayedFrame, current.LengthFrames,
            next is null ? 0 : 1, current.Underruns);
        current.ReadyNow();   // drops what was read ahead before a seek (also while paused), so the feeder has room for the new place
        if (!Playing) return true;
        int channels = current.Channels;
        float g = Gain, left = 0f, right = 0f;
        int done = 0;
        while (done < frames)
        {
            int n = Math.Min(frames - done, scratch.Length / channels);
            Span<float> own = scratch.AsSpan(0, n * channels);
            own.Clear();
            int made = Step(own, n);
            if (made <= 0) break;
            Span<float> dst = interleaved.Slice(done * channels, made * channels);
            for (int i = 0; i < made * channels; i++)
            {
                float v = own[i] * g;
                dst[i] += v;
                float a = Math.Abs(v);
                if (channels == 1 || i % channels == 0) left = Math.Max(left, a);
                if (channels == 1 || i % channels == 1) right = Math.Max(right, a);
            }

            done += made;
        }

        Volatile.Write(ref peakLeft, Math.Min(1f, left));
        Volatile.Write(ref peakRight, Math.Min(1f, right));
        return true;
    }

    /// <summary>The swap boundary at the next bar line at least a lead time ahead, inside the loop when one is set (the loop start when the next bar line falls out of it).</summary>
    /// <param name="frame">The frame that plays.</param>
    /// <param name="framesPerBar">The frames of one bar (0 or less: at once, after the lead).</param>
    /// <param name="leadFrames">The time the new take needs to be read ahead.</param>
    /// <param name="loopFrom">The first frame of the loop.</param>
    /// <param name="loopTo">The frame after the loop (0: no loop).</param>
    /// <returns>The boundary frame.</returns>
    public static long NextBoundary(long frame, double framesPerBar, long leadFrames, long loopFrom = 0, long loopTo = 0)
    {
        long earliest = frame + Math.Max(0, leadFrames);
        if (framesPerBar <= 0) return earliest;
        long bar = (long)Math.Ceiling(earliest / framesPerBar);
        long at = (long)Math.Round(bar * framesPerBar);
        return InLoop(at, loopFrom, loopTo);
    }

    /// <summary>A boundary kept inside the loop: the loop start when it falls out of it.</summary>
    /// <param name="at">The boundary frame.</param>
    /// <param name="loopFrom">The first frame of the loop.</param>
    /// <param name="loopTo">The frame after the loop (0: no loop).</param>
    /// <returns>The boundary frame.</returns>
    public static long InLoop(long at, long loopFrom, long loopTo) => loopTo > loopFrom && (at >= loopTo || at < loopFrom) ? loopFrom : at;

    /// <summary>
    /// A boundary that both takes reach. A bar line at or behind the end of the shorter take is never played: in the last bar, and in a song of one
    /// bar, the new take comes in after the lead time instead.
    /// </summary>
    /// <param name="boundary">The bar line.</param>
    /// <param name="earliest">The frame after the lead time.</param>
    /// <param name="oldLength">The frames of the take that plays.</param>
    /// <param name="newLength">The frames of the new one.</param>
    /// <returns>The boundary; the bar line when neither can be reached (the end of the old take brings the new one in then).</returns>
    public static long InTake(long boundary, long earliest, long oldLength, long newLength)
    {
        long shorter = Math.Min(oldLength, newLength);
        return boundary < shorter ? boundary : earliest < shorter ? earliest : boundary;
    }

    private void TakeRequests()
    {
        if (Volatile.Read(ref pendingNext) is not null)
        {
            TakeStream? picked = Interlocked.Exchange(ref pendingNext, null);
            if (picked is not null)
            {
                if (next is not null && fadeLeft == 0) next.Retire();
                if (fadeLeft > 0 && next is not null)
                {
                    FinishSwap();   // a swap that fades now ends at once; the new one waits for its own boundary
                }

                Volatile.Write(ref next, picked);
                swapAt = Interlocked.Read(ref pendingAt);
                fadeTotal = Volatile.Read(ref pendingFade);
                fadeLeft = 0;
                rescued = false;
                Trace.Note(SwapEvent.Taken, current.PlayedFrame, swapAt, picked.NextFrame(), picked.Available);
            }
        }

        long lv = Interlocked.Read(ref loopVersion);
        if (lv != loopSeen)
        {
            loopSeen = lv;
            long from = Interlocked.Read(ref loopFrom), to = Interlocked.Read(ref loopTo);
            current.SetLoop(from, to);
            next?.SetLoop(from, to);
            if (next is not null && fadeLeft == 0 && to > from && (swapAt >= to || swapAt < from))
            {
                // the boundary of the swap that waits lies outside the new loop: the old take would go round before it for ever and the change never came in. The loop start is reached next
                Trace.Note(SwapEvent.Passed, current.PlayedFrame, swapAt, from, next.NextFrame());
                swapAt = from;
                next.Seek(from);
            }
        }

        long sv = Interlocked.Read(ref seekVersion);
        if (sv != Interlocked.Read(ref seekSeen))
        {
            long at = Interlocked.Read(ref seekFrame);
            if (next is not null)
            {
                if (fadeLeft > 0) FinishSwap();
                else
                {
                    current.Retire();   // a seek while a swap waits: the new take plays from there at once
                    current = next;
                    Volatile.Write(ref next, null);
                    Interlocked.Increment(ref swaps);
                }
            }

            current.Seek(at);
            Interlocked.Exchange(ref seekSeen, sv);
        }
    }

    private int Step(Span<float> own, int n)
    {
        if (next is null) return current.ReadAdd(own, n);
        if (fadeLeft > 0) return Fade(own, n);
        next.ReadyNow();   // drops what the new take read before its seek, so it can read ahead from the boundary while the old take plays
        long at = current.NextFrame();
        if (at < 0) return current.Ended || current.IsRetired ? Rescue(own, n) : current.ReadAdd(own, n);   // the ring is empty: nothing to compare yet
        long until = swapAt - at;
        if (until < 0)
        {
            // the boundary passed. When the old take loops and the boundary lies inside its loop (a swap at the loop return), it comes round again: a new take that is ready on it waits for that
            long loopStart = current.LoopStart, loopEnd = current.LoopEnd;
            bool looping = loopEnd > loopStart;
            if (looping && swapAt >= loopStart && swapAt < loopEnd && next.ReadyNow() && next.NextFrame() == swapAt)
            {
                // up to the end of the loop and no further: a read over it lands behind the boundary, and the new take would wait for ever
                return current.ReadAdd(own, at < loopEnd ? (int)Math.Min(n, loopEnd - at) : n);
            }

            // otherwise the new take cannot come in on it (it was not ready, or the old take does not come round to it): a new boundary a little later; before this a take that was ready
            // on the boundary frame waited for a frame that never came again. When the old take wraps before that point, the boundary is the loop start, which the old take reaches next.
            long lead = current.SampleRate * 150L / 1000;
            long passed = swapAt;
            swapAt = looping && at + lead >= loopEnd ? loopStart : at + lead;
            Trace.Note(SwapEvent.Passed, at, passed, swapAt, next.NextFrame());
            next.Seek(swapAt);
            return current.ReadAdd(own, n);
        }

        if (until == 0)
        {
            if (!next.ReadyNow() || next.NextFrame() != swapAt) return current.ReadAdd(own, Math.Min(n, 1));   // not ready: play on, the boundary passes
            fadeLeft = fadeTotal;
            Trace.Note(SwapEvent.Fades, at, swapAt, fadeTotal);
            return Fade(own, n);
        }

        return current.ReadAdd(own, (int)Math.Min(n, until));
    }

    private bool rescued;

    // The old take has nothing more to give before the boundary: it ended (the boundary lay behind its end) or it cannot be read any more. The new take comes in as soon as it is read ahead; without
    // this nothing ever took over, the voice counted as playing and its clock stood still.
    private int Rescue(Span<float> own, int n)
    {
        TakeStream incoming = next!;
        if (!rescued)
        {
            rescued = true;
            Trace.Note(SwapEvent.Rescued, current.PlayedFrame, swapAt, current.Ended ? 1 : 2, incoming.NextFrame());
            if (!current.Ended && swapAt != current.PlayedFrame)
            {
                swapAt = current.PlayedFrame;   // it broke off: go on where it was heard last
                incoming.Seek(swapAt);
                return 0;
            }
        }

        if (!incoming.ReadyNow() && !incoming.Ended && !incoming.IsRetired) return 0;   // a few buffers at most: the feeder reads it now
        FinishSwap();
        return current.ReadAdd(own, n);
    }

    private int Fade(Span<float> own, int n)
    {
        TakeStream incoming = next!;
        int run = Math.Min(Math.Min(n, fadeLeft), FadeSlice);
        int a = current.Contiguous(), b = incoming.Contiguous();
        if (b <= 0)
        {
            FinishSwap();
            return current.ReadAdd(own, n);
        }

        run = Math.Min(run, b);
        if (a > 0) run = Math.Min(run, a);
        double t0 = 1.0 - (fadeLeft / (double)fadeTotal), t1 = 1.0 - ((fadeLeft - run) / (double)fadeTotal);
        float outFrom = (float)Math.Cos(t0 * Math.PI / 2), outTo = (float)Math.Cos(t1 * Math.PI / 2);
        float inFrom = (float)Math.Sin(t0 * Math.PI / 2), inTo = (float)Math.Sin(t1 * Math.PI / 2);
        if (a > 0) current.ReadAdd(own, run, outFrom, outTo);
        int made = incoming.ReadAdd(own, run, inFrom, inTo);
        fadeLeft -= run;
        if (fadeLeft <= 0) FinishSwap();
        return Math.Max(1, made);
    }

    private void FinishSwap()
    {
        if (next is null) return;
        current.Retire();
        Volatile.Write(ref current, next);
        Volatile.Write(ref next, null);
        fadeLeft = 0;
        Interlocked.Increment(ref swaps);
        Trace.Note(SwapEvent.Done, current.PlayedFrame, current.LengthFrames);
    }
}
