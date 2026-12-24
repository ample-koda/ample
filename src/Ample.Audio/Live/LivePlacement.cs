namespace Ample.Audio.Live;

/// <summary>
/// Where a live note falls inside a buffer (plan M25, LK4). Everything that came in while the previous buffer was made is played in this one, at the same place, so
/// every note waits one buffer and the time between two notes is the time between two keys, whatever the size of the buffer. The buffers are asked for a little early
/// or late by the device; the start of the window follows them slowly, so that does not move the notes. The audio thread only.
/// </summary>
public sealed class LivePlacement
{
    private const int Slowness = 16;   // the part of the difference that is followed per buffer

    private readonly double ticksPerFrame;
    private readonly long most;   // a jump of more than this is a new start (the device stood still)
    private double start;
    private double length;
    private long now;
    private bool running;

    /// <summary>Initializes a new instance of the <see cref="LivePlacement"/> class.</summary>
    /// <param name="rate">The rate of the output.</param>
    /// <param name="ticksPerSecond">The ticks of a second (<see cref="System.Diagnostics.Stopwatch.Frequency"/>).</param>
    public LivePlacement(int rate, long ticksPerSecond)
    {
        ticksPerFrame = ticksPerSecond / (double)Math.Max(1, rate);
        most = ticksPerSecond / 100;
    }

    /// <summary>Starts a buffer.</summary>
    /// <param name="ticks">The time now.</param>
    /// <param name="frames">The frames of the buffer.</param>
    public void Begin(long ticks, double frames)
    {
        double wanted = ticks - (frames * ticksPerFrame), expected = start + length;
        now = ticks;
        length = frames * ticksPerFrame;
        double off = wanted - expected;
        bool jumped = !running || Math.Abs(off) > most + (2 * length);
        start = jumped ? wanted : expected + (off / Slowness);
        running = true;
    }

    /// <summary>The moment a key is pressed to sound on a frame of this buffer (the other way of <see cref="FrameOf"/>).</summary>
    /// <param name="frame">The frame.</param>
    /// <returns>The ticks.</returns>
    public long TicksOf(int frame) => (long)(start + (frame * ticksPerFrame));

    /// <summary>The frame of this buffer a moment falls on.</summary>
    /// <param name="ticks">The moment; one after the start of this buffer counts as its start.</param>
    /// <returns>The frame, 0 for one that is late; at or past the frames of the buffer when it belongs in the next one.</returns>
    public int FrameOf(long ticks) => (int)Math.Clamp((Math.Min(ticks, now) - start) / ticksPerFrame, 0, int.MaxValue);
}
