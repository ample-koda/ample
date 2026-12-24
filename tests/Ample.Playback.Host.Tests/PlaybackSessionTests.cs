using Ample.Language;
using Ample.Playback.Host.Protocol;

namespace Ample.Playback.Host.Tests;

public class PlaybackSessionTests
{
    private static PlaybackSession Make(ScriptedSource source, IDisposable? cleanup = null) =>
        PlaybackSession.FromSource(source, Fakes.Info(source.Length, source.SampleRate), cleanup);

    [Fact]
    public void The_info_gives_rate_channels_and_duration()
    {
        using PlaybackSession session = Make(new ScriptedSource(44100));
        Assert.Equal((44100, 2, 44100L), (session.Info.SampleRate, session.Info.Channels, session.Info.Frames));
        Assert.Equal(1_000_000L, session.Info.DurationMicroseconds);
    }

    [Fact]
    public void A_session_starts_paused_and_gives_nothing()
    {
        using PlaybackSession session = Make(new ScriptedSource(1000));
        float[] buffer = new float[64];
        ReadResult r = session.Read(buffer);
        Assert.Equal((0, ReadState.Paused), (r.Frames, r.State));
        Assert.Equal(0, session.Position);
    }

    [Fact]
    public void Frames_come_interleaved_as_left_right()
    {
        using PlaybackSession session = Make(new ScriptedSource(1000));
        session.Start();
        float[] buffer = new float[8];
        ReadResult r = session.Read(buffer);
        Assert.Equal((4, ReadState.Data), (r.Frames, r.State));
        Assert.Equal([0f, -0f, 1f, -1f, 2f, -2f, 3f, -3f], buffer);
    }

    [Fact]
    public void An_odd_last_float_is_ignored()
    {
        using PlaybackSession session = Make(new ScriptedSource(1000));
        session.Start();
        ReadResult r = session.Read(new float[7]);
        Assert.Equal(3, r.Frames);
    }

    [Fact]
    public void Partial_reads_continue_where_the_last_stopped()
    {
        using PlaybackSession session = Make(new ScriptedSource(10_000));
        session.Start();
        float[] buffer = new float[2000];
        long expected = 0;
        for (int i = 0; i < 5; i++)
        {
            ReadResult r = session.Read(buffer);
            Assert.Equal(1000, r.Frames);
            Assert.Equal(expected, (long)buffer[0]);
            expected += r.Frames;
        }

        Assert.Equal(5000, session.Position);
    }

    [Fact]
    public void A_slow_start_reports_buffering_counts_the_gap_and_then_recovers()
    {
        ScriptedSource source = new(10_000, notReadyFirst: 2);
        using PlaybackSession session = Make(source);
        session.Start();
        float[] buffer = new float[200];
        Assert.Equal(ReadState.Buffering, session.Read(buffer).State);
        Assert.Equal(ReadState.Buffering, session.Read(buffer).State);
        Assert.Equal(200, session.Underruns);   // two pulls of 100 frames that were asked for and not there
        ReadResult r = session.Read(buffer);
        Assert.Equal((100, ReadState.Data), (r.Frames, r.State));
        Assert.Equal(0f, buffer[0]);   // nothing was skipped while it waited
    }

    [Fact]
    public void A_renderer_slower_than_real_time_still_delivers_every_frame_in_order()
    {
        ScriptedSource source = new(5000, stride: 4);
        using PlaybackSession session = Make(source);
        session.Start();
        float[] buffer = new float[100];
        long next = 0;
        int guard = 0;
        while (guard++ < 10_000)
        {
            ReadResult r = session.Read(buffer);
            if (r.State == ReadState.Ended) break;
            for (int i = 0; i < r.Frames; i++) Assert.Equal(next++, (long)buffer[2 * i]);
        }

        Assert.Equal(5000, next);
        Assert.True(session.Underruns > 0);
    }

    [Theory]
    [InlineData(100, 64)]
    [InlineData(128, 64)]
    [InlineData(1, 64)]
    public void The_end_is_exact_at_and_around_a_buffer_boundary(int length, int chunk)
    {
        using PlaybackSession session = Make(new ScriptedSource(length));
        session.Start();
        float[] buffer = new float[chunk * 2];
        long total = 0;
        ReadResult r;
        int reads = 0;
        while ((r = session.Read(buffer)).State == ReadState.Data && reads++ < 100) total += r.Frames;
        Assert.Equal(length, total);
        Assert.Equal(ReadState.Ended, r.State);
        Assert.Equal(ReadState.Ended, session.Read(buffer).State);   // and it stays ended
    }

    [Fact]
    public void Twenty_minutes_are_read_to_the_last_frame_without_a_full_render()
    {
        long length = 44100L * 60 * 20;
        using PlaybackSession session = Make(new ScriptedSource(length));
        session.Start();
        float[] buffer = new float[4096 * 2];
        long total = 0;
        ReadResult r;
        while ((r = session.Read(buffer)).State == ReadState.Data) total += r.Frames;
        Assert.Equal(length, total);
    }

    [Fact]
    public void A_seek_forward_and_back_moves_the_place_and_the_generation()
    {
        using PlaybackSession session = Make(new ScriptedSource(100_000));
        session.Start();
        float[] buffer = new float[16];
        Assert.Equal(1, session.Generation);
        int g1 = session.Seek(50_000);
        ReadResult a = session.Read(buffer);
        Assert.Equal((2, 2, 50_000f), (g1, a.Generation, buffer[0]));
        int g2 = session.Seek(10);
        ReadResult b = session.Read(buffer);
        Assert.Equal((3, 3, 10f), (g2, b.Generation, buffer[0]));
    }

    [Fact]
    public void The_last_of_many_quick_seeks_wins()
    {
        using PlaybackSession session = Make(new ScriptedSource(1_000_000));
        session.Start();
        for (int i = 1; i <= 200; i++) session.Seek(i * 1000L);
        float[] buffer = new float[16];
        ReadResult r = session.Read(buffer);
        Assert.Equal((201, 200_000f), (r.Generation, buffer[0]));
    }

    [Fact]
    public void A_seek_outside_the_song_is_clamped()
    {
        using PlaybackSession session = Make(new ScriptedSource(1000));
        session.Start();
        session.Seek(-50);
        Assert.Equal(0, session.Position);
        session.Seek(long.MaxValue);
        Assert.Equal(1000, session.Position);
        Assert.Equal(ReadState.Ended, session.Read(new float[16]).State);
    }

    [Fact]
    public async Task A_reader_never_gets_frames_of_the_old_place_after_a_seek_returned()
    {
        const int Step = 10_000;
        using PlaybackSession session = Make(new ScriptedSource((long)Step * 400));
        session.Start();
        int seeked = 0;
        bool done = false;
        List<string> stale = [];
        Task reader = Task.Run(() =>
        {
            float[] buffer = new float[16];
            while (!Volatile.Read(ref done))
            {
                ReadResult r = session.Read(buffer);
                // place k (generation k + 1) starts at k * Step; a frame below that came from an older place
                if (r.Frames > 0 && buffer[0] < Step * (long)(r.Generation - 1)) stale.Add($"generation {r.Generation} gave frame {buffer[0]}");
            }
        });
        for (int k = 1; k <= 300; k++)
        {
            Assert.Equal(k + 1, session.Seek((long)k * Step));
            seeked = k;
            if (k % 8 == 0) Thread.Yield();
        }

        Volatile.Write(ref done, true);
        await reader.WaitAsync(TimeSpan.FromSeconds(10));   // test-pattern-ok: liveness bound
        Assert.Equal(300, seeked);
        Assert.Empty(stale);
    }

    [Fact]
    public void Pause_gives_nothing_and_resume_goes_on_without_a_gap()
    {
        using PlaybackSession session = Make(new ScriptedSource(10_000));
        session.Start();
        float[] buffer = new float[200];
        Assert.Equal(100, session.Read(buffer).Frames);
        session.Pause();
        Assert.True(session.IsPaused);
        Assert.Equal((0, ReadState.Paused), (session.Read(buffer).Frames, session.Read(buffer).State));
        Assert.Equal(100, session.Position);
        session.Resume();
        Assert.Equal(100, session.Read(buffer).Frames);
        Assert.Equal(100f, buffer[0]);
    }

    [Fact]
    public void Cancel_ends_the_reads()
    {
        using PlaybackSession session = Make(new ScriptedSource(10_000));
        session.Start();
        session.Cancel();
        Assert.Equal(ReadState.Ended, session.Read(new float[16]).State);
    }

    [Fact]
    public void Dispose_releases_the_source_and_the_cleanup_and_stops_the_reads()
    {
        ScriptedSource source = new(1000);
        Flag cleanup = new();
        PlaybackSession session = Make(source, cleanup);
        session.Dispose();
        session.Dispose();
        Assert.True(source.Disposed);
        Assert.True(cleanup.Disposed);
        Assert.Throws<ObjectDisposedException>(() => session.Read(new float[16]));
        Assert.Throws<ObjectDisposedException>(() => session.Seek(5));
    }

    [Fact]
    public void Sessions_play_on_their_own()
    {
        using PlaybackSession a = Make(new ScriptedSource(1000));
        using PlaybackSession b = Make(new ScriptedSource(1000));
        a.Start();
        a.Seek(500);
        b.Start();
        float[] buffer = new float[8];
        a.Read(buffer);
        Assert.Equal(500f, buffer[0]);
        b.Read(buffer);
        Assert.Equal(0f, buffer[0]);
        Assert.Equal((2, 1), (a.Generation, b.Generation));
    }

    [Fact]
    public void A_16_bit_sample_becomes_a_float_in_range()
    {
        Assert.Equal(-1f, PcmConvert.FromShort(short.MinValue));
        Assert.Equal(0f, PcmConvert.FromShort(0));
        Assert.True(PcmConvert.FromShort(short.MaxValue) < 1f);
        Assert.Equal(0.5f, PcmConvert.FromShort(16384));
    }

    [Fact]
    public void Interleave_keeps_the_channels_apart()
    {
        float[] output = new float[6];
        PcmConvert.Interleave([1f, 2f, 3f], [-1f, -2f, -3f], 3, output);
        Assert.Equal([1f, -1f, 2f, -2f, 3f, -3f], output);
    }

    [Fact]
    public void Jam_and_a_song_that_says_jam_are_refused_not_switched()
    {
        PlaybackException asked = Assert.Throws<PlaybackException>(() => PlaybackModes.Resolve(PlaybackMode.Jam, PulseMode.Exact));
        PlaybackException song = Assert.Throws<PlaybackException>(() => PlaybackModes.Resolve(PlaybackMode.FromSong, PulseMode.Jam));
        Assert.Equal((WireError.UnsupportedMode, WireError.UnsupportedMode), (asked.Code, song.Code));
    }

    [Theory]
    [InlineData(PlaybackMode.FromSong, PulseMode.Exact, PulseMode.Exact)]
    [InlineData(PlaybackMode.FromSong, PulseMode.Quick, PulseMode.Quick)]
    [InlineData(PlaybackMode.Exact, PulseMode.Quick, PulseMode.Exact)]
    [InlineData(PlaybackMode.Dynamic, PulseMode.Exact, PulseMode.Dynamic)]
    [InlineData(PlaybackMode.Quick, PulseMode.Dynamic, PulseMode.Quick)]
    public void A_request_beats_the_song_and_an_absent_request_follows_it(PlaybackMode asked, PulseMode song, PulseMode expected)
    {
        Assert.Equal(expected, PlaybackModes.Resolve(asked, song));
        Assert.Equal(PlaybackModes.ToPlayback(expected), PlaybackModes.ToPlayback(PlaybackModes.Resolve(asked, song)));
    }

    [Fact]
    public async Task Opening_with_jam_or_the_preview_is_refused_before_any_file_is_touched()
    {
        PlaybackException jam = await Assert.ThrowsAsync<PlaybackException>(
            () => PlaybackSession.OpenAsync(new PlaybackOpenRequest("does-not-exist.amplet", PlaybackMode.Jam), null, CancellationToken.None));
        PlaybackException preview = await Assert.ThrowsAsync<PlaybackException>(
            () => PlaybackSession.OpenAsync(new PlaybackOpenRequest("does-not-exist.amplet", PlaybackMode.Exact, UsePreview: true), null, CancellationToken.None));
        Assert.Equal((WireError.UnsupportedMode, WireError.UnsupportedMode), (jam.Code, preview.Code));
    }

    [Theory]
    [InlineData(44100, 44100, 1_000_000L)]
    [InlineData(1, 48000, 20L)]
    [InlineData(0, 44100, 0L)]
    [InlineData(44100L * 3600 * 24 * 365, 44100, 31_536_000_000_000L)]
    public void Frames_become_microseconds_without_overflow(long frames, int rate, long expected)
    {
        Assert.Equal(expected, TimeMath.FramesToMicroseconds(frames, rate));
    }

    [Fact]
    public void Microseconds_become_frames_and_back_within_one_frame()
    {
        Assert.Equal(44100, TimeMath.MicrosecondsToFrames(1_000_000, 44100));
        for (long frame = 0; frame < 200_000; frame += 7919)
        {
            long back = TimeMath.MicrosecondsToFrames(TimeMath.FramesToMicroseconds(frame, 44100), 44100);
            Assert.InRange(frame - back, 0, 1);
        }

        Assert.Throws<ArgumentOutOfRangeException>(() => TimeMath.FramesToMicroseconds(1, 0));
        Assert.Throws<ArgumentOutOfRangeException>(() => TimeMath.MicrosecondsToFrames(1, -1));
    }
}
