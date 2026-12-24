namespace Ample.Playback.Host;

/// <summary>A source that can say how much of the song is rendered and ready.</summary>
public interface IRenderProgress
{
    /// <summary>Gets the frames from the start of the song that are rendered and kept (a seek below it is answered at once).</summary>
    long RenderedFrames { get; }
}

/// <summary>
/// Renders the song from its first frame in the background, at full speed, ahead of the play head, and keeps the frames in immutable chunks up to a byte budget
/// (addendum C2). A read or a seek inside the rendered range is answered from memory; one past its edge waits for the renderer (the read gives no frames and counts the
/// gap, <see cref="RenderedFrames"/> says how far it is); past the budget the inner source plays on its own as before. There is one renderer and one pull of the inner
/// source at a time, so no range is rendered twice, and the frames are the ones a straight pull from frame 0 gives (the renderer pulls in order from 0). It is for the exact
/// mode only: a mode that starts with an approximation and swaps to the exact sound later would be frozen at its approximation.
/// </summary>
public sealed class RenderAheadSource : IPcmSource, IRenderProgress
{
    private const int ChunkFrames = 1 << 15;
    private const int BytesPerFrame = 2 * sizeof(float);

    private readonly IPcmSource inner;
    private readonly long limit;
    private readonly float[]?[] chunksLeft, chunksRight;
    private readonly CancellationTokenSource stop = new();
    private readonly Task renderer;
    private readonly object gate = new();
    private long rendered;
    private long position;
    private long underruns;
    private long innerAt = -1;
    private long end = long.MaxValue;   // where the inner source really ended, when that came before its length (the master is cut to its tail while it plays)
    private volatile bool done;
    private volatile string? failed;
    private int disposed;

    /// <summary>Initializes a new instance of the <see cref="RenderAheadSource"/> class and starts the renderer.</summary>
    /// <param name="inner">The source to render; it is pulled from frame 0 by the renderer alone until the renderer is done.</param>
    /// <param name="budgetBytes">The most bytes of frames to keep (8 per frame); 0 keeps none and the inner source plays as it is.</param>
    public RenderAheadSource(IPcmSource inner, long budgetBytes)
    {
        ArgumentNullException.ThrowIfNull(inner);
        this.inner = inner;
        limit = Math.Clamp(budgetBytes / BytesPerFrame, 0, inner.Length);
        int chunks = (int)((limit + ChunkFrames - 1) / ChunkFrames);
        chunksLeft = new float[]?[chunks];
        chunksRight = new float[]?[chunks];
        if (limit == 0)
        {
            done = true;
            renderer = Task.CompletedTask;
        }
        else
        {
            CancellationToken token = stop.Token;
            renderer = Task.Factory.StartNew(() => Render(token), token, TaskCreationOptions.LongRunning, TaskScheduler.Default);
        }
    }

    /// <summary>Gets the most frames the renderer keeps.</summary>
    public long LimitFrames => limit;

    /// <summary>Gets a value indicating whether the renderer has ended (it kept what the budget allows, or it failed or was cancelled).</summary>
    public bool RenderDone => done;

    /// <inheritdoc/>
    public long RenderedFrames => Volatile.Read(ref rendered);

    /// <inheritdoc/>
    public int SampleRate => inner.SampleRate;

    /// <inheritdoc/>
    public long Length => inner.Length;

    /// <inheritdoc/>
    public long Position
    {
        get
        {
            lock (gate) return position;
        }
    }

    /// <inheritdoc/>
    public long Underruns
    {
        get
        {
            lock (gate) return underruns;
        }
    }

    /// <inheritdoc/>
    public bool Finished
    {
        get
        {
            lock (gate) return position >= Math.Min(Length, end);
        }
    }

    /// <inheritdoc/>
    public string? Failure => failed ?? inner.Failure;

    /// <inheritdoc/>
    public void Seek(long frame)
    {
        lock (gate) position = Math.Clamp(frame, 0, Length);
    }

    /// <inheritdoc/>
    public int PullFloat(Span<float> left, Span<float> right)
    {
        int asked = Math.Min(left.Length, right.Length);
        lock (gate)
        {
            if (position >= Math.Min(Length, end) || asked == 0) return 0;
            long ready = Volatile.Read(ref rendered);
            if (position < ready)
            {
                int n = (int)Math.Min(asked, ready - position);
                Copy(position, left[..n], right[..n]);
                position += n;
                return n;
            }

            if (!done)
            {
                underruns += asked;   // the renderer has not got here yet: the player shows buffering
                return 0;
            }

            // the budget is used up (or the renderer ended early): the inner source plays on from here, one place at a time
            if (innerAt != position)
            {
                inner.Seek(position);
                innerAt = position;
            }

            int got = inner.PullFloat(left[..asked], right[..asked]);
            if (got == 0) underruns += asked;
            position += got;
            innerAt += got;
            return got;
        }
    }

    /// <inheritdoc/>
    public void Dispose()
    {
        if (Interlocked.Exchange(ref disposed, 1) != 0) return;
        stop.Cancel();
        try
        {
            renderer.Wait(TimeSpan.FromSeconds(10));   // a pull of the inner source gives back at once; the renderer looks at the token between pulls
        }
        catch (AggregateException e) when (e.InnerExceptions.All(x => x is OperationCanceledException))
        {
            // the renderer ended on the stop it was just given, possibly before it ever started
        }

        done = true;
        inner.Dispose();
        stop.Dispose();
    }

    private void Copy(long from, Span<float> left, Span<float> right)
    {
        int copied = 0;
        while (copied < left.Length)
        {
            long at = from + copied;
            int chunk = (int)(at / ChunkFrames), offset = (int)(at % ChunkFrames);
            int n = Math.Min(left.Length - copied, ChunkFrames - offset);
            float[] l = Volatile.Read(ref chunksLeft[chunk])!, r = Volatile.Read(ref chunksRight[chunk])!;
            l.AsSpan(offset, n).CopyTo(left[copied..]);
            r.AsSpan(offset, n).CopyTo(right[copied..]);
            copied += n;
        }
    }

    private void Render(CancellationToken token)
    {
        try
        {
            inner.Seek(0);
            float[] l = new float[ChunkFrames], r = new float[ChunkFrames];
            long at = 0;
            while (at < limit && !token.IsCancellationRequested)
            {
                int want = (int)Math.Min(ChunkFrames, limit - at), got = 0;
                while (got < want && !token.IsCancellationRequested)
                {
                    int n = inner.PullFloat(l.AsSpan(got, want - got), r.AsSpan(got, want - got));
                    if (n > 0) got += n;
                    else if (inner.Failure is not null || inner.Finished) break;
                    else token.WaitHandle.WaitOne(1);   // nothing is ready yet: a host thread waits, never the reader
                }

                bool ended = got < want && inner.Failure is null && inner.Finished && !token.IsCancellationRequested;
                if (got < want && !ended) break;   // failed or cancelled: what is kept stays, the rest plays from the inner source
                int chunk = (int)(at / ChunkFrames);
                Volatile.Write(ref chunksLeft[chunk], l.AsSpan(0, got).ToArray());   // the last piece of a song is shorter than a chunk
                Volatile.Write(ref chunksRight[chunk], r.AsSpan(0, got).ToArray());
                at += got;
                if (ended)
                {
                    lock (gate) end = at;   // the song ended here: the reader reports the end, it never waits for frames that will not come
                }

                Volatile.Write(ref rendered, at);
                if (ended) break;
            }
        }
        catch (Exception e) when (e is InvalidOperationException or ObjectDisposedException or OperationCanceledException)
        {
            if (!token.IsCancellationRequested) failed = "the render ahead stopped: " + e.Message;
        }
        finally
        {
            lock (gate) innerAt = -1;   // the inner source stands wherever the renderer left it
            done = true;
        }
    }
}
