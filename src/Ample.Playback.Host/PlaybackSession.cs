namespace Ample.Playback.Host;

/// <summary>A source of float frames; the Pulse input in production, a fake in tests.</summary>
public interface IPcmSource : IDisposable
{
    /// <summary>Gets the frames per second.</summary>
    int SampleRate { get; }

    /// <summary>Gets the length in frames.</summary>
    long Length { get; }

    /// <summary>Gets the frame the next pull reads from.</summary>
    long Position { get; }

    /// <summary>Gets the frames that were asked for and not there.</summary>
    long Underruns { get; }

    /// <summary>Gets a value indicating whether the end was read.</summary>
    bool Finished { get; }

    /// <summary>Gets why nothing can be played any more, or null.</summary>
    string? Failure { get; }

    /// <summary>Moves the place; any thread.</summary>
    /// <param name="frame">The frame.</param>
    void Seek(long frame);

    /// <summary>Copies the frames that are there (never pads).</summary>
    /// <param name="left">Left.</param>
    /// <param name="right">Right.</param>
    /// <returns>The frames written.</returns>
    int PullFloat(Span<float> left, Span<float> right);
}

/// <summary>What a read found.</summary>
public enum ReadState
{
    /// <summary>Frames were returned.</summary>
    Data,

    /// <summary>Nothing is ready yet (a start, a seek, a slow render).</summary>
    Buffering,

    /// <summary>Paused or not started.</summary>
    Paused,

    /// <summary>The end was reached or the session was cancelled.</summary>
    Ended,
}

/// <summary>The result of one <see cref="PlaybackSession.Read"/>.</summary>
/// <param name="Frames">The frames written.</param>
/// <param name="State">What the read found.</param>
/// <param name="Generation">The place the frames belong to (changes with every seek).</param>
/// <param name="Start">The frame of the first frame written; taken after the read, since a source may move to a seek only when it is read.</param>
public readonly record struct ReadResult(int Frames, ReadState State, int Generation, long Start = 0);

/// <summary>Frame conversions.</summary>
public static class PcmConvert
{
    /// <summary>Writes two channels as interleaved frames.</summary>
    /// <param name="left">Left.</param>
    /// <param name="right">Right.</param>
    /// <param name="frames">How many frames.</param>
    /// <param name="interleaved">At least twice <paramref name="frames"/> floats.</param>
    public static void Interleave(ReadOnlySpan<float> left, ReadOnlySpan<float> right, int frames, Span<float> interleaved)
    {
        for (int i = 0; i < frames; i++)
        {
            interleaved[2 * i] = left[i];
            interleaved[(2 * i) + 1] = right[i];
        }
    }

    /// <summary>The float of a 16-bit sample.</summary>
    /// <param name="sample">The sample.</param>
    /// <returns>A value from -1 up to just under 1.</returns>
    public static float FromShort(short sample) => sample / 32768f;
}

/// <summary>
/// A song opened for playing by another program: it pulls interleaved float32 stereo frames, seeks to a frame, pauses and resumes. It starts paused.
/// One reader thread calls <see cref="Read"/>; <see cref="Seek"/>, <see cref="Pause"/> and <see cref="Start"/> may come from any thread.
/// </summary>
public sealed partial class PlaybackSession : IDisposable
{
    private readonly IPcmSource source;
    private readonly IDisposable? cleanup;
    private readonly object gate = new();
    private int generation = 1;
    private volatile bool paused = true;
    private volatile bool cancelled;
    private int disposed;
    private float[] left = [], right = [];

    private PlaybackSession(IPcmSource source, PlaybackInfo info, IDisposable? cleanup)
    {
        this.source = source;
        this.cleanup = cleanup;
        Info = info;
    }

    /// <summary>Gets what a player needs to know.</summary>
    public PlaybackInfo Info { get; }

    /// <summary>Gets the number of the current place; it changes with every seek.</summary>
    public int Generation => Volatile.Read(ref generation);

    /// <summary>Gets a value indicating whether reads give no frames.</summary>
    public bool IsPaused => paused;

    /// <summary>Gets the frame the next read starts at.</summary>
    public long Position => source.Position;

    /// <summary>Gets the length as the source knows it now: the end of a song is known once the tail of its master is rendered, and is often shorter than <see cref="PlaybackInfo.Frames"/>.</summary>
    public long Length => source.Length;

    /// <summary>Gets the frames that were asked for and were not there.</summary>
    public long Underruns => source.Underruns;

    /// <summary>Gets why nothing can be played any more, or null.</summary>
    public string? Failure => source.Failure;

    /// <summary>Gets the frames from the start that are rendered and kept (a seek below it is answered at once), or null when the source does not render ahead.</summary>
    public long? RenderedFrames => source is IRenderProgress progress ? progress.RenderedFrames : null;

    /// <summary>Makes a session over a source (tests, and the Pulse adapter).</summary>
    /// <param name="source">The frames.</param>
    /// <param name="info">What to tell.</param>
    /// <param name="cleanup">Disposed with the session, or null.</param>
    /// <returns>The session.</returns>
    public static PlaybackSession FromSource(IPcmSource source, PlaybackInfo info, IDisposable? cleanup = null)
    {
        ArgumentNullException.ThrowIfNull(source);
        ArgumentNullException.ThrowIfNull(info);
        return new PlaybackSession(source, info, cleanup);
    }

    /// <summary>Starts or resumes.</summary>
    public void Start()
    {
        ThrowIfDisposed();
        paused = false;
    }

    /// <summary>Resumes (same as <see cref="Start"/>).</summary>
    public void Resume() => Start();

    /// <summary>Pauses: reads give no frames until <see cref="Start"/>.</summary>
    public void Pause()
    {
        ThrowIfDisposed();
        paused = true;
    }

    /// <summary>Stops rendering for good: reads report the end.</summary>
    public void Cancel() => cancelled = true;

    /// <summary>Moves to a frame; frames of the old place are never returned again.</summary>
    /// <param name="frame">The frame (clamped to the length).</param>
    /// <returns>The new generation.</returns>
    public int Seek(long frame)
    {
        ThrowIfDisposed();
        lock (gate)
        {
            int next = Interlocked.Increment(ref generation);
            source.Seek(Math.Clamp(frame, 0, source.Length));
            return next;
        }
    }

    /// <summary>Reads interleaved frames.</summary>
    /// <param name="interleaved">Room for L, R, L, R...; an odd last float is ignored.</param>
    /// <returns>The frames written, what the read found and the place.</returns>
    public ReadResult Read(Span<float> interleaved)
    {
        ThrowIfDisposed();
        int frames = interleaved.Length / 2;
        if (cancelled) return new ReadResult(0, ReadState.Ended, Generation);
        if (paused || frames == 0) return new ReadResult(0, ReadState.Paused, Generation);
        lock (gate)
        {
            if (left.Length < frames)
            {
                left = new float[frames];
                right = new float[frames];
            }

            int place = generation;
            int n = source.PullFloat(left.AsSpan(0, frames), right.AsSpan(0, frames));
            PcmConvert.Interleave(left, right, n, interleaved);
            ReadState state = n > 0 ? ReadState.Data : source.Finished ? ReadState.Ended : ReadState.Buffering;
            return new ReadResult(n, state, place, source.Position - n);
        }
    }

    /// <inheritdoc/>
    public void Dispose()
    {
        if (Interlocked.Exchange(ref disposed, 1) != 0) return;
        cancelled = true;
        source.Dispose();
        cleanup?.Dispose();
    }

    private void ThrowIfDisposed() => ObjectDisposedException.ThrowIf(Volatile.Read(ref disposed) != 0, this);
}
