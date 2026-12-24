namespace Ample.Playback.Host.Tests;

/// <summary>A source that gives frames only up to a limit the test moves, and records how the renderer used it: frame <c>i</c> is left <c>i</c>, right <c>-i</c>.</summary>
internal sealed class GatedSource(long length) : IPcmSource
{
    private readonly object gate = new();
    private long position;
    private long allowed;

    public int SampleRate => 44100;

    public long Length => length;

    public long Position
    {
        get { lock (gate) return position; }
    }

    public long Underruns => 0;

    public bool Finished
    {
        get { lock (gate) return position >= length; }
    }

    public string? Failure { get; set; }

    public bool Disposed { get; private set; }

    /// <summary>Gets every place the source was moved to, in order.</summary>
    public List<long> Seeks { get; } = [];

    /// <summary>Sets how many frames from the start may be given.</summary>
    /// <param name="frames">The frames.</param>
    public void Allow(long frames)
    {
        lock (gate) allowed = frames;
    }

    public void Seek(long frame)
    {
        lock (gate)
        {
            Seeks.Add(frame);
            position = Math.Clamp(frame, 0, length);
        }
    }

    public int PullFloat(Span<float> left, Span<float> right)
    {
        lock (gate)
        {
            int n = (int)Math.Max(0, Math.Min(Math.Min(left.Length, right.Length), Math.Min(allowed, length) - position));
            for (int i = 0; i < n; i++)
            {
                left[i] = position + i;
                right[i] = -(position + i);
            }

            position += n;
            return n;
        }
    }

    public void Dispose() => Disposed = true;
}

/// <summary>Addendum C2: the renderer that runs ahead of the play head. Every test fails on main: the type does not exist there.</summary>
public class RenderAheadTests
{
    private const long ChunkBytes = (1 << 15) * 8;   // one chunk of frames, as the source keeps them

    private static void WaitFor(Func<bool> condition) =>
        Assert.True(SpinWait.SpinUntil(condition, TimeSpan.FromSeconds(20)), "the renderer did not get there");   // test-pattern-ok: liveness bound, not a speed claim

    private static (int Frames, float First, float Last) Pull(RenderAheadSource source, int frames)
    {
        float[] l = new float[frames], r = new float[frames];
        int got = source.PullFloat(l, r);
        for (int i = 0; i < got; i++) Assert.Equal(-l[i], r[i]);
        return (got, got > 0 ? l[0] : -1, got > 0 ? l[got - 1] : -1);
    }

    [Fact]
    public void Everything_that_was_rendered_comes_back_as_a_straight_pull_gives_it()
    {
        using RenderAheadSource source = new(new ScriptedSource(200_000), 1L << 30);
        WaitFor(() => source.RenderDone);
        Assert.Equal(200_000, source.RenderedFrames);
        long next = 0;
        while (true)
        {
            (int frames, float first, float last) = Pull(source, 777);
            if (frames == 0) break;
            Assert.Equal(next, (long)first);
            Assert.Equal(next + frames - 1, (long)last);
            next += frames;
        }

        Assert.Equal(200_000, next);
        Assert.True(source.Finished);
    }

    [Fact]
    public void A_seek_into_the_rendered_range_is_answered_without_asking_the_inner_source_again()
    {
        GatedSource inner = new(300_000);
        inner.Allow(300_000);
        using RenderAheadSource source = new(inner, 1L << 30);
        WaitFor(() => source.RenderDone);
        source.Seek(123_457);
        (int frames, float first, _) = Pull(source, 1000);
        Assert.Equal((1000, 123_457f), (frames, first));
        source.Seek(5);
        Assert.Equal(5f, Pull(source, 10).First);
        Assert.Equal([0L], inner.Seeks);   // one render, from frame 0: nothing was rendered twice
    }

    [Fact]
    public void A_seek_past_the_edge_waits_for_the_renderer_and_then_gets_the_frames()
    {
        GatedSource inner = new(300_000);
        inner.Allow(100_000);
        using RenderAheadSource source = new(inner, 1L << 30);
        WaitFor(() => source.RenderedFrames >= 98_304);   // three whole chunks
        source.Seek(50_000);
        Assert.Equal(50_000f, Pull(source, 100).First);

        source.Seek(200_000);
        Assert.Equal(0, Pull(source, 100).Frames);
        Assert.Equal(100, source.Underruns);   // the gap is counted: the player shows buffering
        Assert.True(source.RenderedFrames < 200_000);

        inner.Allow(300_000);
        WaitFor(() => source.RenderDone);
        (int frames, float first, _) = Pull(source, 100);
        Assert.Equal((100, 200_000f), (frames, first));
        Assert.Equal([0L], inner.Seeks);
    }

    [Fact]
    public void The_budget_is_respected_and_the_rest_plays_from_the_inner_source()
    {
        const long Keep = 3 * ChunkBytes;
        GatedSource inner = new(1_000_000);
        inner.Allow(1_000_000);
        using RenderAheadSource source = new(inner, Keep);
        WaitFor(() => source.RenderDone);
        Assert.Equal(98_304, source.LimitFrames);
        Assert.Equal(98_304, source.RenderedFrames);
        Assert.True(source.LimitFrames * 8 <= Keep);

        source.Seek(500_000);
        (int frames, float first, _) = Pull(source, 100);
        Assert.Equal((100, 500_000f), (frames, first));
        source.Seek(10);   // and the kept part still answers
        Assert.Equal(10f, Pull(source, 10).First);
        Assert.Equal([0L, 500_000L], inner.Seeks);
    }

    [Fact]
    public void A_song_longer_than_the_budget_is_read_in_order_across_the_edge()
    {
        using RenderAheadSource source = new(new ScriptedSource(150_000), 3 * ChunkBytes);
        WaitFor(() => source.RenderDone);
        long next = 0;
        int guard = 0;
        while (guard++ < 1000)
        {
            (int frames, float first, _) = Pull(source, 1000);
            if (frames == 0) break;
            Assert.Equal(next, (long)first);
            next += frames;
        }

        Assert.Equal(150_000, next);
    }

    [Fact]
    public void No_budget_means_no_renderer_and_the_inner_source_plays_as_before()
    {
        GatedSource inner = new(10_000);
        inner.Allow(10_000);
        using RenderAheadSource source = new(inner, 0);
        Assert.True(source.RenderDone);
        Assert.Equal(0, source.RenderedFrames);
        source.Seek(4000);
        Assert.Equal(4000f, Pull(source, 10).First);
        Assert.Equal([4000L], inner.Seeks);
    }

    [Fact]
    public void Closing_stops_the_renderer_and_releases_the_inner_source()
    {
        GatedSource inner = new(1_000_000);   // nothing is allowed: the renderer waits for frames that never come
        RenderAheadSource source = new(inner, 1L << 30);
        Assert.False(source.RenderDone);
        source.Dispose();
        source.Dispose();
        Assert.True(source.RenderDone);
        Assert.True(inner.Disposed);
    }

    [Fact]
    public void A_failure_of_the_inner_source_is_the_failure_of_the_source_and_ends_the_renderer()
    {
        GatedSource inner = new(1_000_000) { Failure = "the sound font is missing" };
        using RenderAheadSource source = new(inner, 1L << 30);
        WaitFor(() => source.RenderDone);
        Assert.Equal("the sound font is missing", source.Failure);
    }

    [Fact]
    public void A_session_reports_how_far_the_render_is_and_a_plain_source_reports_nothing()
    {
        using RenderAheadSource ahead = new(new ScriptedSource(100_000), 1L << 30);
        using PlaybackSession withIt = PlaybackSession.FromSource(ahead, Fakes.Info(100_000));
        WaitFor(() => withIt.RenderedFrames == 100_000);
        using PlaybackSession plain = PlaybackSession.FromSource(new ScriptedSource(1000), Fakes.Info(1000));
        Assert.Null(plain.RenderedFrames);
    }

    [Fact]
    public void A_seek_through_a_session_into_the_rendered_range_gives_the_frames_of_that_place()
    {
        using PlaybackSession session = PlaybackSession.FromSource(new RenderAheadSource(new ScriptedSource(100_000), 1L << 30), Fakes.Info(100_000));
        WaitFor(() => session.RenderedFrames == 100_000);
        session.Start();
        session.Seek(77_777);
        float[] buffer = new float[8];
        ReadResult r = session.Read(buffer);
        Assert.Equal((4, ReadState.Data, 77_777f, -77_777f), (r.Frames, r.State, buffer[0], buffer[1]));
    }
}
