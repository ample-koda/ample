namespace Ample.Serendipity.Playback;

/// <summary>A voice that wants to know the audio clock of each buffer (W14): the mix tells it the frame its buffer starts at, before it renders.</summary>
public interface IClockedVoice
{
    /// <summary>The frame of the mix clock the next buffer starts at (the audio thread).</summary>
    /// <param name="frame">The frame.</param>
    void BufferStartsAt(long frame);
}

/// <summary>
/// The shared transport clock of the Studio (W14): the frame of the mix clock where bar 1 of what plays began, and the frames of a bar, so a voice that starts
/// later can come in on a bar line of what already plays (Performance, Playlist, Patterns, a Fuse chain made again).
/// </summary>
public static class StudioTransport
{
    private static long origin = long.MinValue;   // not set
    private static long framesPerBar;
    private static long edge;   // the frame of the mix clock up to which the song has been mixed
    private static long speedBits = BitConverter.DoubleToInt64Bits(1);   // the frames of the take per frame of the clock after it
    private static Func<long, long>? lines;   // a song whose bars differ: the first bar line at or after a take frame

    /// <summary>Gets whether a grid is set (something plays on bar lines).</summary>
    public static bool Running => Interlocked.Read(ref origin) != long.MinValue && Interlocked.Read(ref framesPerBar) > 0;

    /// <summary>Sets the grid: bar 1 began at this frame of the mix clock.</summary>
    /// <param name="startFrame">The frame of the mix clock.</param>
    /// <param name="barFrames">The frames of one bar at the output's rate (the first bar's when the bars differ).</param>
    /// <param name="nextLine">In a song whose bars differ: the first bar line at or after a frame of the take, in frames of the output; else null.</param>
    public static void Start(long startFrame, long barFrames, Func<long, long>? nextLine = null)
    {
        Volatile.Write(ref lines, nextLine);
        Interlocked.Exchange(ref framesPerBar, Math.Max(1, barFrames));
        Interlocked.Exchange(ref speedBits, BitConverter.DoubleToInt64Bits(1));   // the next buffer says it when the song plays at another one
        Interlocked.Exchange(ref origin, startFrame);   // may lie before the clock began (a take that starts in its middle)
    }

    /// <summary>The song played other frames than the device in a buffer (another speed, a start that waited): the grid goes along (the audio thread).</summary>
    /// <param name="clock">The frame of the mix clock after the buffer.</param>
    /// <param name="more">How many frames of the song more than of the device; negative for fewer.</param>
    /// <param name="speed">The speed from here on.</param>
    internal static void Shift(long clock, long more, double speed)
    {
        if (Interlocked.Read(ref origin) == long.MinValue) return;
        Interlocked.Add(ref origin, -more);
        Interlocked.Exchange(ref edge, clock);
        Interlocked.Exchange(ref speedBits, BitConverter.DoubleToInt64Bits(speed));
    }

    // how much further the take will be at a later frame of the clock than at its own speed
    private static long Gained(long clock)
    {
        double speed = BitConverter.Int64BitsToDouble(Interlocked.Read(ref speedBits));
        long after = clock - Interlocked.Read(ref edge);
        return speed == 1 || after <= 0 ? 0 : (long)Math.Round(after * (speed - 1));
    }

    /// <summary>The frame of the take (from bar 1) at a frame of the mix clock; 0 when no grid is set.</summary>
    /// <param name="clock">A frame of the mix clock.</param>
    /// <returns>The take frame.</returns>
    public static long TakeFrameAt(long clock) => Interlocked.Read(ref origin) is var o && o != long.MinValue ? Math.Max(0, clock - o + Gained(clock)) : 0;

    /// <summary>Forgets the grid (nothing plays on bar lines any more).</summary>
    public static void Stop() => Interlocked.Exchange(ref origin, long.MinValue);

    /// <summary>The first bar line at or after a frame of the mix clock; the frame itself when no grid is set.</summary>
    /// <param name="now">A frame of the mix clock.</param>
    /// <returns>The frame of the bar line.</returns>
    public static long NextBarLine(long now)
    {
        long o = Interlocked.Read(ref origin), bar = Interlocked.Read(ref framesPerBar);
        if (o == long.MinValue || bar <= 0) return now;
        if (now <= o) return o;
        double speed = BitConverter.Int64BitsToDouble(Interlocked.Read(ref speedBits));
        long since = now - o + Gained(now), line = Volatile.Read(ref lines) is { } next ? next(since) : (since + bar - 1) / bar * bar;
        return speed == 1 ? o + line : now + (long)Math.Round((line - since) / speed);
    }
}

/// <summary>
/// A voice that comes in at a frame of the mix clock and can go out at another (W14, Z44): silent before its start, the inner voice from that very frame on, and
/// silent again (ended) from its stop frame on, inside a buffer when either falls there. Two of them hand a chain over on one frame without a gap. With a fade
/// (<see cref="FadeInFrames"/> of the new one, the same number at <see cref="StopAt"/> of the old one) both play over it and their shares add up to one: equal
/// chains sound as one, and chains that differ (a turned knob, an echo that did not warm up as far back) give no click.
/// </summary>
/// <param name="inner">The voice.</param>
/// <param name="startFrame">The frame of the mix clock it starts at; <see cref="Now"/> for at once.</param>
/// <param name="channels">The channels of the mix.</param>
public sealed class QuantizedStart(IAudioVoice inner, long startFrame, int channels) : IAudioVoice, IClockedVoice, MidiLive.ISongVoice
{
    /// <inheritdoc/>
    public bool IsSong { get; init; }

    private long bufferStart = -1;
    private long rendered;
    private long stopFrame = long.MaxValue;
    private int fadeOut;   // written before the stop frame, read after it
    private readonly float[] scratch = new float[FadeChunk * Math.Max(1, channels)];
    private const int FadeChunk = 256;

    /// <summary>Gets how many frames the voice rises over from its start frame; 0: it is full at once.</summary>
    public int FadeInFrames { get; init; }

    /// <summary>The start frame that means "at once".</summary>
    public const long Now = long.MinValue;

    /// <summary>Lets the voice end at a frame of the mix clock (any thread; Z44: the old chain plays until the new one comes in).</summary>
    /// <param name="frame">The frame of the mix clock.</param>
    /// <param name="fade">How many frames it goes down over from that frame on; 0: it is silent at once.</param>
    public void StopAt(long frame, int fade = 0)
    {
        Volatile.Write(ref fadeOut, Math.Max(0, fade));
        Interlocked.Exchange(ref stopFrame, frame);
    }

    /// <inheritdoc/>
    public string Name => inner.Name + " (on the bar line)";

    /// <summary>Gets the voice that comes in.</summary>
    public IAudioVoice Inner => inner;

    /// <inheritdoc/>
    public void BufferStartsAt(long frame) => bufferStart = frame;

    /// <inheritdoc/>
    public bool Render(Span<float> interleaved, int frames)
    {
        long at = bufferStart >= 0 ? bufferStart : (startFrame == Now ? rendered : startFrame + rendered);   // without a clock it counts its own frames
        bufferStart = -1;
        rendered += frames;
        long down = Interlocked.Read(ref stopFrame);
        long stop = down == long.MaxValue ? down : down + Volatile.Read(ref fadeOut);
        if (at >= stop) return false;   // ended: the mix takes it out
        int from = startFrame == Now ? 0 : (int)Math.Clamp(startFrame - at, 0, frames);
        int to = (int)Math.Clamp(stop - at, 0, frames);
        if (from >= frames) return true;   // not yet
        bool on = true;
        for (int done = from; done < to && on;)
        {
            long now = at + done;
            long risen = startFrame == Now ? long.MinValue : startFrame + FadeInFrames;   // at once: nothing rises, and the voice is asked for the whole buffer
            if (now < risen || now >= down)
            {
                int n = Math.Min(to - done, FadeChunk);
                on = Faded(interleaved.Slice(done * channels, n * channels), n, now, down, stop);
                done += n;
                continue;
            }

            int whole = (int)Math.Min(to - done, down - now);   // up to where it goes down
            on = inner.Render(interleaved.Slice(done * channels, whole * channels), whole);
            done += whole;
        }

        return on && at + frames < stop;
    }

    // the voice adds to what is in the mix already, so its share is taken on a buffer of its own
    private bool Faded(Span<float> into, int frames, long now, long down, long stop)
    {
        Span<float> own = scratch.AsSpan(0, frames * channels);
        own.Clear();
        bool on = inner.Render(own, frames);
        for (int f = 0; f < frames; f++)
        {
            long frame = now + f;
            double share = 1;
            if (startFrame != Now && frame < startFrame + FadeInFrames) share = (double)(frame - startFrame) / FadeInFrames;
            if (frame >= down) share *= 1 - ((double)(frame - down) / (stop - down));
            for (int c = 0; c < channels; c++) into[(f * channels) + c] += (float)(own[(f * channels) + c] * share);
        }

        return on;
    }
}
