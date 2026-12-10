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

    /// <summary>Gets whether a grid is set (something plays on bar lines).</summary>
    public static bool Running => Interlocked.Read(ref origin) != long.MinValue && Interlocked.Read(ref framesPerBar) > 0;

    /// <summary>Sets the grid: bar 1 began at this frame of the mix clock.</summary>
    /// <param name="startFrame">The frame of the mix clock.</param>
    /// <param name="barFrames">The frames of one bar at the output's rate.</param>
    public static void Start(long startFrame, long barFrames)
    {
        Interlocked.Exchange(ref framesPerBar, Math.Max(1, barFrames));
        Interlocked.Exchange(ref origin, startFrame);   // may lie before the clock began (a take that starts in its middle)
    }

    /// <summary>The frame of the take (from bar 1) at a frame of the mix clock; 0 when no grid is set.</summary>
    /// <param name="clock">A frame of the mix clock.</param>
    /// <returns>The take frame.</returns>
    public static long TakeFrameAt(long clock) => Interlocked.Read(ref origin) is var o && o != long.MinValue ? Math.Max(0, clock - o) : 0;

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
        long since = now - o;
        return o + ((since + bar - 1) / bar * bar);
    }
}

/// <summary>
/// A voice that comes in at a frame of the mix clock and can go out at another (W14, Z44): silent before its start, the inner voice from that very frame on, and
/// silent again (ended) from its stop frame on, inside a buffer when either falls there. Two of them hand a chain over on one frame without a gap.
/// </summary>
/// <param name="inner">The voice.</param>
/// <param name="startFrame">The frame of the mix clock it starts at; <see cref="Now"/> for at once.</param>
/// <param name="channels">The channels of the mix.</param>
public sealed class QuantizedStart(IAudioVoice inner, long startFrame, int channels) : IAudioVoice, IClockedVoice
{
    private long bufferStart = -1;
    private long rendered;
    private long stopFrame = long.MaxValue;

    /// <summary>The start frame that means "at once".</summary>
    public const long Now = long.MinValue;

    /// <summary>Lets the voice end at a frame of the mix clock (any thread; Z44: the old chain plays until the new one comes in).</summary>
    /// <param name="frame">The frame of the mix clock.</param>
    public void StopAt(long frame) => Interlocked.Exchange(ref stopFrame, frame);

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
        long stop = Interlocked.Read(ref stopFrame);
        if (at >= stop) return false;   // ended: the mix takes it out
        int from = startFrame == Now ? 0 : (int)Math.Clamp(startFrame - at, 0, frames);
        int to = (int)Math.Clamp(stop - at, 0, frames);
        if (from >= frames) return true;   // not yet
        bool on = to <= from || inner.Render(interleaved.Slice(from * channels, (to - from) * channels), to - from);
        return on && at + frames < stop;
    }
}
