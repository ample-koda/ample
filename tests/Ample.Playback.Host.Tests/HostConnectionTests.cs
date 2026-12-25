using Ample.Playback.Host.Protocol;

namespace Ample.Playback.Host.Tests;

/// <summary>The host side of the protocol over a real named pipe, with a fake source: no VLC, no song, no engine.</summary>
public class HostConnectionTests
{
    private static readonly TimeSpan Limit = TimeSpan.FromSeconds(10);   // test-pattern-ok: liveness bound, not a speed claim

    private static async Task<Rig> Playing(ScriptedSource source)
    {
        Rig rig = await Rig.StartAsync(Fakes.Opening(source));
        await rig.HandshakeAsync();
        await rig.OpenAsync();
        Assert.Equal(MessageType.Info, (await rig.Next(MessageType.Info, MessageType.Error)).Type);
        await rig.Send(MessageType.Play, 1, []);
        return rig;
    }

    [Fact]
    public async Task The_handshake_answers_with_the_version()
    {
        await using Rig rig = await Rig.StartAsync(Fakes.Opening(new ScriptedSource(10)));
        await rig.Send(MessageType.Hello, 0, Payloads.Hello(1, 1 << 20));
        Frame ok = (await rig.Receive())!;
        Assert.Equal(MessageType.HelloOk, ok.Type);
        Assert.Equal(WireFormat.Version, Payloads.ParseHello(ok.Payload).Version);
    }

    [Fact]
    public async Task A_player_that_announces_level_2_gets_progress_while_the_song_opens_and_a_last_one_when_it_plays()
    {
        TaskCompletionSource<PlaybackSession> release = new(TaskCreationOptions.RunContinuationsAsynchronously);
        await using Rig rig = await Rig.StartAsync((_, _, _) => release.Task);
        await rig.Send(MessageType.Hello, 0, Payloads.Hello(WireFormat.ProgressLevel, WireFormat.MaxPayload));
        Frame ok = (await rig.Receive())!;
        Assert.Equal(WireFormat.ProgressLevel, Payloads.ParseHello(ok.Payload).Version);
        await rig.OpenAsync();
        ProgressPayload loading = Payloads.ParseProgress((await rig.Next(MessageType.Progress)).Payload);
        Assert.Equal(0, loading.State);
        release.SetResult(PlaybackSession.FromSource(new ScriptedSource(88200), Fakes.Info(88200)));
        Assert.Equal(MessageType.Info, (await rig.Next(MessageType.Info)).Type);
        ProgressPayload playing = Payloads.ParseProgress((await rig.Next(MessageType.Progress)).Payload);
        Assert.Equal((byte)2, playing.State);
        Assert.Equal(88200, playing.Total);
    }

    [Fact]
    public async Task A_player_that_announces_level_1_never_gets_a_progress_message_and_is_answered_with_level_1()
    {
        TaskCompletionSource<PlaybackSession> release = new(TaskCreationOptions.RunContinuationsAsynchronously);
        await using Rig rig = await Rig.StartAsync((_, _, _) => release.Task);
        await rig.HandshakeAsync();
        await rig.OpenAsync();
        await Task.Delay(700);   // test-pattern-ok: a floor, three intervals of the progress loop; it cannot fail by being slow
        release.SetResult(PlaybackSession.FromSource(new ScriptedSource(88200), Fakes.Info(88200)));
        // a player plays only after INFO, as the VLC module does (amplet_client.c waits for it): PLAY before it is a protocol error
        List<MessageType> types = [await NextNotStatus(rig)];
        await rig.Send(MessageType.Play, 1, []);
        await rig.Send(MessageType.PullRequest, 1, Payloads.PullRequest(4096));
        types.Add(await NextNotStatus(rig));

        Assert.Equal([MessageType.Info, MessageType.Pcm], types);   // no PROGRESS before INFO or between them

        static async Task<MessageType> NextNotStatus(Rig rig)
        {
            while (true)
            {
                Frame frame = (await rig.Receive())!;
                if (frame.Type is not MessageType.Status) return frame.Type;
            }
        }
    }

    [Fact]
    public void Progress_says_loading_rendering_seeking_or_playing_from_what_the_session_keeps()
    {
        Assert.Equal(new ProgressPayload(0, 0, 0, 5), Payloads.ProgressOf(null, 5));
        ScriptedSource plain = new(1000);
        using PlaybackSession direct = PlaybackSession.FromSource(plain, Fakes.Info(1000));
        Assert.Equal((byte)2, Payloads.ProgressOf(direct, 0).State);   // a source that does not render ahead plays at once
        using KeptSource keptSource = new(new ScriptedSource(1000), 0);
        using PlaybackSession kept = PlaybackSession.FromSource(keptSource, Fakes.Info(1000));
        Assert.Equal(new ProgressPayload(1, 0, 1000, 7), Payloads.ProgressOf(kept, 7));   // nothing rendered yet, at the start: rendering
        keptSource.Rendered = 400;
        Assert.Equal((byte)2, Payloads.ProgressOf(kept, 0).State);   // the place is inside what is kept: from memory
        kept.Seek(600);
        Assert.Equal((byte)3, Payloads.ProgressOf(kept, 0).State);   // the place is past it: the player waits for the renderer
        keptSource.Rendered = 1000;
        Assert.Equal((byte)2, Payloads.ProgressOf(kept, 0).State);   // all kept
    }

    private sealed class KeptSource(ScriptedSource inner, long rendered) : IPcmSource, IRenderProgress
    {
        public long Rendered { get; set; } = rendered;

        public long RenderedFrames => Rendered;

        public int SampleRate => inner.SampleRate;

        public long Length => inner.Length;

        public long Position => inner.Position;

        public long Underruns => inner.Underruns;

        public bool Finished => inner.Finished;

        public string? Failure => inner.Failure;

        public void Seek(long frame) => inner.Seek(frame);

        public int PullFloat(Span<float> left, Span<float> right) => inner.PullFloat(left, right);

        public void Dispose() => inner.Dispose();
    }

    [Fact]
    public async Task A_first_message_that_is_not_hello_is_a_protocol_error_and_the_host_closes()
    {
        await using Rig rig = await Rig.StartAsync(Fakes.Opening(new ScriptedSource(10)));
        await rig.Send(MessageType.Play, 1, []);
        Frame error = (await rig.Receive())!;
        Assert.Equal(WireError.Protocol, Payloads.ParseError(error.Payload).Code);
        Assert.Null(await rig.Receive());
        await rig.Run.WaitAsync(Limit);
    }

    [Fact]
    public async Task Another_header_version_gets_the_version_error()
    {
        await using Rig rig = await Rig.StartAsync(Fakes.Opening(new ScriptedSource(10)));
        byte[] hello = WireFormat.Encode(MessageType.Hello, 0, Payloads.Hello(2, 1 << 20));
        hello[4] = 2;
        await rig.SendRaw(hello[..WireFormat.HeaderSize]);   // the host refuses by the head and reads no more of it
        Frame error = (await rig.Receive())!;
        Assert.Equal(WireError.Version, Payloads.ParseError(error.Payload).Code);
    }

    [Fact]
    public async Task A_bad_magic_and_an_oversize_payload_are_refused()
    {
        await using Rig rig = await Rig.StartAsync(Fakes.Opening(new ScriptedSource(10)));
        byte[] bad = WireFormat.Encode(MessageType.Hello, 0, Payloads.Hello(1, 1 << 20));
        bad[1] = (byte)'?';
        await rig.SendRaw(bad[..WireFormat.HeaderSize]);
        Assert.Equal(WireError.Protocol, Payloads.ParseError((await rig.Receive())!.Payload).Code);

        await using Rig second = await Rig.StartAsync(Fakes.Opening(new ScriptedSource(10)));
        byte[] big = WireFormat.Encode(MessageType.Hello, 0, Payloads.Hello(1, 1 << 20));
        BitConverter.GetBytes(WireFormat.MaxPayload + 1u).CopyTo(big, 8);
        await second.SendRaw(big[..WireFormat.HeaderSize]);
        Assert.Equal(WireError.Protocol, Payloads.ParseError((await second.Receive())!.Payload).Code);
    }

    [Fact]
    public async Task A_player_that_disappears_inside_a_message_ends_the_host()
    {
        await using Rig rig = await Rig.StartAsync(Fakes.Opening(new ScriptedSource(10)));
        await rig.SendRaw(WireFormat.Encode(MessageType.Hello, 0, Payloads.Hello(1, 1 << 20))[..9]);
        rig.Client.Dispose();
        await rig.Run.WaitAsync(Limit);
    }

    [Fact]
    public async Task Open_gives_the_info_of_the_session()
    {
        await using Rig rig = await Rig.StartAsync(Fakes.Opening(new ScriptedSource(88200)));
        await rig.HandshakeAsync();
        await rig.OpenAsync();
        PlaybackInfo info = Payloads.ParseInfo((await rig.Next(MessageType.Info)).Payload);
        Assert.Equal((44100, 2, 88200L), (info.SampleRate, info.Channels, info.Frames));
    }

    [Fact]
    public async Task A_failed_open_reaches_the_player_with_its_code_and_text()
    {
        OpenSession failing = (_, _, _) => throw new PlaybackException(WireError.OpenFailed, "missing sample kick.wav");
        await using Rig rig = await Rig.StartAsync(failing);
        await rig.HandshakeAsync();
        await rig.OpenAsync();
        (WireError code, string text) = Payloads.ParseError((await rig.Next(MessageType.Error)).Payload);
        Assert.Equal(WireError.OpenFailed, code);
        Assert.Contains("kick.wav", text);
    }

    [Fact]
    public async Task An_unexpected_failure_while_opening_is_an_internal_error_and_not_a_crash()
    {
        OpenSession failing = (_, _, _) => throw new InvalidOperationException("boom");
        await using Rig rig = await Rig.StartAsync(failing);
        await rig.HandshakeAsync();
        await rig.OpenAsync();
        Assert.Equal(WireError.Internal, Payloads.ParseError((await rig.Next(MessageType.Error)).Payload).Code);
    }

    [Fact]
    public async Task Jam_through_the_real_open_is_an_unsupported_mode_error()
    {
        await using Rig rig = await Rig.StartAsync((request, log, token) => PlaybackSession.OpenAsync(request, log, token));
        await rig.HandshakeAsync();
        await rig.OpenAsync("never-read.amplet", PlaybackMode.Jam);
        Assert.Equal(WireError.UnsupportedMode, Payloads.ParseError((await rig.Next(MessageType.Error)).Payload).Code);
    }

    [Fact]
    public async Task A_second_open_and_a_play_before_open_are_protocol_errors()
    {
        await using Rig early = await Rig.StartAsync(Fakes.Opening(new ScriptedSource(10)));
        await early.HandshakeAsync();
        await early.Send(MessageType.Play, 1, []);
        Assert.Equal(WireError.Protocol, Payloads.ParseError((await early.Next(MessageType.Error)).Payload).Code);

        await using Rig twice = await Rig.StartAsync(Fakes.Opening(new ScriptedSource(10)));
        await twice.HandshakeAsync();
        await twice.OpenAsync();
        await twice.Next(MessageType.Info);
        await twice.OpenAsync();
        Assert.Equal(WireError.Protocol, Payloads.ParseError((await twice.Next(MessageType.Error)).Payload).Code);
    }

    [Fact]
    public async Task Frames_flow_only_against_granted_frames_and_in_order()
    {
        await using Rig rig = await Playing(new ScriptedSource(100_000));
        await rig.Send(MessageType.PullRequest, 1, Payloads.PullRequest(5000));
        long next = 0;
        while (next < 5000)
        {
            Frame pcm = await rig.Next(MessageType.Pcm);
            long start = Payloads.ParsePcm(pcm.Payload, out float[] samples);
            Assert.Equal((next, 1UL), (start, pcm.Generation));
            Assert.Equal((float)start, samples[0]);
            next += samples.Length / 2;
        }

        Assert.Equal(5000, next);   // exactly what was granted: 4096 and 904
        await rig.Send(MessageType.PullRequest, 1, Payloads.PullRequest(1));
        Frame one = await rig.Next(MessageType.Pcm);   // nothing extra was sent in between: this one is the next frame
        Assert.Equal(5000, Payloads.ParsePcm(one.Payload, out float[] single));
        Assert.Equal(2, single.Length);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]   // quick mode: the Pulse input moves at the next pull, so the place before the read is the old one
    public async Task After_a_seek_only_the_new_generation_arrives_and_it_starts_at_the_target(bool seekOnPull)
    {
        await using Rig rig = await Playing(new ScriptedSource(1_000_000) { SeekOnPull = seekOnPull });
        await rig.Send(MessageType.PullRequest, 1, Payloads.PullRequest(100_000));
        await rig.Send(MessageType.Seek, 2, Payloads.Seek(500_000));
        await rig.Send(MessageType.PullRequest, 2, Payloads.PullRequest(8192));
        ulong last = 0;
        long newFrames = 0, expected = 500_000;
        while (newFrames < 8192)
        {
            Frame pcm = await rig.Next(MessageType.Pcm);
            Assert.True(pcm.Generation >= last, "a frame of an older place came after a newer one");
            last = pcm.Generation;
            long start = Payloads.ParsePcm(pcm.Payload, out float[] samples);
            if (pcm.Generation == 2)
            {
                Assert.Equal(expected, start);
                Assert.Equal(start, (long)samples[0]);   // the stamp is the frame the samples are
                expected += samples.Length / 2;
                newFrames += samples.Length / 2;
            }
        }

        Assert.Equal(2UL, last);
    }

    // The seek comes in while the pump is anywhere in its turn. Each of the three old faults needs its own moment, so there are many seeks: the first
    // frames of the new place were lost, frames of the old place came under the new number, or a grant was taken twice and the player waited for good.
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task Many_seeks_while_frames_flow_each_start_at_their_target_and_give_what_was_granted(bool seekOnPull)
    {
        await using Rig rig = await Playing(new ScriptedSource(1_000_000_000) { SeekOnPull = seekOnPull });
        await rig.Send(MessageType.PullRequest, 1, Payloads.PullRequest(100_000));
        for (ulong place = 2; place < 3000; place++)
        {
            long expected = (long)place * 100_000, end = expected + 4096;
            await rig.Send(MessageType.Seek, place, Payloads.Seek(expected));
            await rig.Send(MessageType.PullRequest, place, Payloads.PullRequest(4096));
            while (expected < end)
            {
                Frame pcm = await rig.Next(MessageType.Pcm);
                if (pcm.Generation != place) continue;
                long start = Payloads.ParsePcm(pcm.Payload, out float[] samples);
                Assert.Equal((place, expected), (pcm.Generation, start));
                expected += samples.Length / 2;
            }

            await rig.Send(MessageType.PullRequest, place, Payloads.PullRequest(20_000));   // frames flow again when the next seek comes
        }
    }

    [Fact]
    public async Task A_seek_with_nothing_granted_sends_nothing_old()
    {
        await using Rig rig = await Playing(new ScriptedSource(100_000));
        await rig.Send(MessageType.PullRequest, 1, Payloads.PullRequest(100));
        Assert.Equal(0, Payloads.ParsePcm((await rig.Next(MessageType.Pcm)).Payload, out _));
        await rig.Send(MessageType.Seek, 2, Payloads.Seek(70_000));
        await rig.Send(MessageType.PullRequest, 2, Payloads.PullRequest(10));
        Frame pcm = await rig.Next(MessageType.Pcm);
        Assert.Equal((2UL, 70_000L), (pcm.Generation, Payloads.ParsePcm(pcm.Payload, out _)));
    }

    [Fact]
    public async Task Pause_holds_the_place_and_play_goes_on_from_it()
    {
        await using Rig rig = await Playing(new ScriptedSource(100_000));
        await rig.Send(MessageType.PullRequest, 1, Payloads.PullRequest(100));
        Assert.Equal(0, Payloads.ParsePcm((await rig.Next(MessageType.Pcm)).Payload, out _));
        await rig.Send(MessageType.Pause, 1, []);
        await rig.Send(MessageType.PullRequest, 1, Payloads.PullRequest(50));
        await rig.Send(MessageType.Play, 1, []);
        Frame pcm = await rig.Next(MessageType.Pcm);
        Assert.Equal(100, Payloads.ParsePcm(pcm.Payload, out float[] samples));
        Assert.Equal(50, samples.Length / 2);
    }

    [Fact]
    public async Task The_end_is_told_once_and_then_the_host_closes_on_bye()
    {
        await using Rig rig = await Playing(new ScriptedSource(5000));
        await rig.Send(MessageType.PullRequest, 1, Payloads.PullRequest(20_000));
        long frames = 0;
        Frame end;
        while ((end = await rig.Next(MessageType.Pcm, MessageType.End)).Type == MessageType.Pcm)
        {
            Payloads.ParsePcm(end.Payload, out float[] samples);
            frames += samples.Length / 2;
        }

        Assert.Equal((5000L, 1UL), (frames, end.Generation));
        await rig.Send(MessageType.Bye, 1, []);
        int more = 0;
        Frame? tail;
        while ((tail = await rig.Receive()) is not null) more += tail.Type == MessageType.End ? 1 : 0;
        Assert.Equal(0, more);
        await rig.Run.WaitAsync(Limit);
    }

    [Fact]
    public async Task A_slow_start_is_told_as_buffering_and_the_frames_follow()
    {
        await using Rig rig = await Playing(new ScriptedSource(10_000, notReadyFirst: 3));
        await rig.Send(MessageType.PullRequest, 1, Payloads.PullRequest(100));
        bool buffering = false;
        Frame frame;
        while ((frame = await rig.Next(MessageType.Status, MessageType.Pcm)).Type == MessageType.Status)
        {
            buffering |= Payloads.ParseStatus(frame.Payload).State == 0;
        }

        Assert.True(buffering);
        Assert.Equal(0, Payloads.ParsePcm(frame.Payload, out _));
    }

    [Fact]
    public async Task A_failure_that_stops_the_engine_is_told_as_an_error()
    {
        ScriptedSource source = new(10_000) { NeverReady = true, Failure = "the master cannot be made" };
        await using Rig rig = await Playing(source);
        await rig.Send(MessageType.PullRequest, 1, Payloads.PullRequest(100));
        (WireError code, string text) = Payloads.ParseError((await rig.Next(MessageType.Error)).Payload);
        Assert.Equal(WireError.Internal, code);
        Assert.Contains("master", text);
    }

    [Fact]
    public async Task Cancel_during_the_open_stops_it_with_the_cancelled_code()
    {
        TaskCompletionSource started = new(TaskCreationOptions.RunContinuationsAsynchronously);
        OpenSession slow = async (_, _, token) =>
        {
            started.SetResult();
            await Task.Delay(Timeout.Infinite, token);
            throw new InvalidOperationException("unreachable");
        };
        await using Rig rig = await Rig.StartAsync(slow);
        await rig.HandshakeAsync();
        await rig.OpenAsync();
        await started.Task.WaitAsync(Limit);
        await rig.Send(MessageType.Cancel, 1, []);
        Assert.Equal(WireError.Cancelled, Payloads.ParseError((await rig.Next(MessageType.Error)).Payload).Code);
    }

    [Fact]
    public async Task A_disconnect_during_the_open_cancels_it_and_ends_the_host()
    {
        TaskCompletionSource started = new(TaskCreationOptions.RunContinuationsAsynchronously);
        TaskCompletionSource cancelled = new(TaskCreationOptions.RunContinuationsAsynchronously);
        OpenSession slow = async (_, _, token) =>
        {
            started.SetResult();
            try
            {
                await Task.Delay(Timeout.Infinite, token);
            }
            catch (OperationCanceledException)
            {
                cancelled.SetResult();
                throw;
            }

            throw new InvalidOperationException("unreachable");
        };
        await using Rig rig = await Rig.StartAsync(slow);
        await rig.HandshakeAsync();
        await rig.OpenAsync();
        await started.Task.WaitAsync(Limit);
        rig.Client.Dispose();
        await cancelled.Task.WaitAsync(Limit);
        await rig.Run.WaitAsync(Limit);
    }

    [Fact]
    public async Task A_crashed_player_disposes_the_session()
    {
        ScriptedSource source = new(100_000);
        Rig rig = await Playing(source);
        await rig.Send(MessageType.PullRequest, 1, Payloads.PullRequest(100));
        await rig.Next(MessageType.Pcm);
        rig.Client.Dispose();
        await rig.Run.WaitAsync(Limit);
        Assert.True(source.Disposed);
        await rig.DisposeAsync();
    }
}
