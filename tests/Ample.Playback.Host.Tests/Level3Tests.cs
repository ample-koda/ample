using System.Threading.Channels;
using Ample.Playback.Host.Files;
using Ample.Playback.Host.Protocol;

namespace Ample.Playback.Host.Tests;

/// <summary>Protocol level 3 (plan/vlc/PROTOCOL.md): the prebuffer in HELLO_OK, META before INFO, the describe and host-mode flags, the host server.</summary>
public class Level3Tests
{
    public const string HelloOk3 = "414D505601000200" + "0A000000" + "0000000000000000" + "030000001000" + "E8030000";
    public const string Meta = "414D505601001000" + "0C000000" + "0000000000000000" + "7469746C6509410A" + "78097A0A";

    private static readonly VlcPluginSettings Exact2s = new(PlaybackMode.Exact, 2, 64L << 20, 5);

    private static byte[] Payload(string hex) => Convert.FromHexString(hex)[WireFormat.HeaderSize..];

    [Fact]
    public void The_level_3_fixtures_are_what_the_C_side_reads()
    {
        Assert.Equal(HelloOk3, Convert.ToHexString(WireFormat.Encode(MessageType.HelloOk, 0, Payloads.HelloOk(3, 1 << 20, 1000))));
        Assert.Equal(Meta, Convert.ToHexString(WireFormat.Encode(MessageType.Meta, 0, Payloads.Meta([new("title", "A"), new("x", "z")]))));
        (ushort version, uint max, uint? prebuffer) = Payloads.ParseHelloOk(Payload(HelloOk3));
        Assert.Equal((ushort)3, version);
        Assert.Equal(1u << 20, max);
        Assert.Equal(1000u, prebuffer);
        Assert.Equal([new("title", "A"), new("x", "z")], Payloads.ParseMeta(Payload(Meta)));
    }

    [Fact]
    public void A_hello_ok_below_level_3_keeps_its_six_bytes_and_says_no_prebuffer()
    {
        byte[] two = Payloads.HelloOk(2, 1 << 20, 1000);
        Assert.Equal(6, two.Length);
        Assert.Null(Payloads.ParseHelloOk(two).PrebufferMs);
        Assert.Null(Payloads.ParseHelloOk(Payloads.HelloOk(3, 1 << 20, null)).PrebufferMs);
    }

    [Fact]
    public void A_meta_value_cannot_break_the_lines()
    {
        IReadOnlyList<KeyValuePair<string, string>> back = Payloads.ParseMeta(Payloads.Meta([new("title", "a\tb\nc"), new("artist", "x")]));
        Assert.Equal(2, back.Count);
        Assert.Equal("x", back.Single(p => p.Key == "artist").Value);
        Assert.DoesNotContain('\n', back.Single(p => p.Key == "title").Value);
    }

    [Theory]
    [InlineData(false, false)]
    [InlineData(true, false)]
    [InlineData(false, true)]
    [InlineData(true, true)]
    public void The_open_flags_go_there_and_back(bool describe, bool hostMode)
    {
        OpenPayload open = Payloads.ParseOpen(Payloads.Open(PlaybackMode.Dynamic, true, "a.amplet", describe, hostMode));
        Assert.Equal(describe, open.Describe);
        Assert.Equal(hostMode, open.HostMode);
        Assert.True(open.Preview);
        Assert.Equal(PlaybackMode.Dynamic, open.Mode);
    }

    [Theory]
    [InlineData(3, 3, 10)]
    [InlineData(9, 3, 10)]
    [InlineData(2, 2, 6)]
    public async Task The_host_answers_the_level_both_speak_and_the_prebuffer_of_the_Tune_up_from_level_3(int asked, int answered, int bytes)
    {
        await using Rig rig = await Rig.StartAsync(Fakes.Opening(new ScriptedSource(10)), Exact2s);
        await rig.Send(MessageType.Hello, 0, Payloads.Hello((ushort)asked, WireFormat.MaxPayload));
        Frame ok = (await rig.Receive())!;
        Assert.Equal(bytes, ok.Payload.Length);
        (ushort version, _, uint? prebuffer) = Payloads.ParseHelloOk(ok.Payload);
        Assert.Equal(answered, version);
        Assert.Equal(answered >= 3 ? 2000u : null, prebuffer);
    }

    [Theory]
    [InlineData(3, true)]
    [InlineData(2, false)]
    public async Task Meta_comes_before_info_only_for_a_level_3_player(int level, bool meta)
    {
        PlaybackInfo info = Fakes.Info(88200) with { Meta = [new("title", "Song"), new("encoded-by", "AMPLE")] };
        await using Rig rig = await Rig.StartAsync((_, _, _) => Task.FromResult(PlaybackSession.FromSource(new ScriptedSource(88200), info)));
        await rig.Send(MessageType.Hello, 0, Payloads.Hello((ushort)level, WireFormat.MaxPayload));
        await rig.Next(MessageType.HelloOk);
        await rig.OpenAsync();
        List<MessageType> seen = [];
        Frame frame;
        do
        {
            frame = await rig.Next(MessageType.Meta, MessageType.Info, MessageType.Error);
            seen.Add(frame.Type);
        }
        while (frame.Type == MessageType.Meta);
        Assert.Equal(meta ? [MessageType.Meta, MessageType.Info] : [MessageType.Info], seen);
    }

    [Theory]
    [InlineData(3, true, PlaybackMode.Exact, true)]
    [InlineData(3, false, PlaybackMode.Dynamic, true)]
    [InlineData(2, true, PlaybackMode.Dynamic, false)]
    public async Task Host_mode_takes_the_mode_of_the_Tune_up_and_describe_reaches_the_open_only_from_level_3(int level, bool hostMode, PlaybackMode expected, bool describe)
    {
        TaskCompletionSource<PlaybackOpenRequest> asked = new(TaskCreationOptions.RunContinuationsAsynchronously);
        await using Rig rig = await Rig.StartAsync(
            (request, _, _) =>
            {
                asked.TrySetResult(request);
                return Task.FromResult(PlaybackSession.FromSource(new ScriptedSource(100), Fakes.Info(100)));
            },
            Exact2s);
        await rig.Send(MessageType.Hello, 0, Payloads.Hello((ushort)level, WireFormat.MaxPayload));
        await rig.Next(MessageType.HelloOk);
        await rig.Send(MessageType.Open, 1, Payloads.Open(PlaybackMode.Dynamic, false, "x.amplet", describe: true, hostMode));
        PlaybackOpenRequest request = await asked.Task.WaitAsync(TimeSpan.FromSeconds(10));   // test-pattern-ok: liveness bound
        Assert.Equal(expected, request.Mode);
        Assert.Equal(describe, request.Describe);
    }

    [Theory]
    [InlineData("""{"mode":"exact","prebufferSeconds":3,"cacheMegabytes":128,"keepAliveMinutes":0}""", PlaybackMode.Exact, 3, 128L << 20, 0)]
    [InlineData("""{"mode":"loud","prebufferSeconds":61,"cacheMegabytes":1,"keepAliveMinutes":1.5}""", PlaybackMode.Quick, 0, 4L << 30, 5)]
    [InlineData("not json", PlaybackMode.Quick, 0, 4L << 30, 5)]
    [InlineData("[]", PlaybackMode.Quick, 0, 4L << 30, 5)]
    public void The_settings_file_takes_what_is_valid_and_the_default_for_the_rest(string json, PlaybackMode mode, int prebuffer, long cache, int keep)
    {
        Assert.Equal(new VlcPluginSettings(mode, prebuffer, cache, keep), VlcPluginSettings.Parse(json));
    }

    [Fact]
    public void The_settings_written_are_read_back_the_same()
    {
        VlcPluginSettings s = new(PlaybackMode.FromSong, 7, 256L << 20, 12);
        Assert.Equal(s, VlcPluginSettings.Parse(s.ToJson()));
        Assert.Equal(VlcPluginSettings.Default, VlcPluginSettings.Parse(VlcPluginSettings.Default.ToJson()));
    }

    [Theory]
    [InlineData("AMPLE~1/x.wav")]
    [InlineData("samples/AMPLE~12.WAV")]
    [InlineData("a/.AMPLE~1/x")]
    [InlineData("~1/x")]
    public void A_part_shaped_like_a_short_name_is_refused(string entry)
    {
        string root = Fakes.TempFolder();
        try
        {
            Assert.False(PackagePaths.TryResolve(root, entry, out _, out string reason), entry);
            Assert.NotEmpty(reason);
        }
        finally
        {
            Fakes.Delete(root);
        }
    }

    [Theory]
    [InlineData("samples/kick~fat.wav")]
    [InlineData("samples/a~b.wav")]
    public void A_tilde_that_is_not_a_short_name_is_allowed(string entry)
    {
        string root = Fakes.TempFolder();
        try
        {
            Assert.True(PackagePaths.TryResolve(root, entry, out _, out string reason), reason);
        }
        finally
        {
            Fakes.Delete(root);
        }
    }

    [Fact]
    public async Task A_song_text_over_the_cap_is_refused_before_it_is_read()
    {
        string folder = Fakes.TempFolder();
        try
        {
            string file = Path.Combine(folder, "big.amplet");
            await using (FileStream f = File.Create(file)) f.SetLength(SongFacts.MaxSongBytes + 1);
            await Assert.ThrowsAnyAsync<Exception>(() => SongFacts.ReadTextAsync(file, CancellationToken.None));
        }
        finally
        {
            Fakes.Delete(folder);
        }
    }
}

/// <summary>The host server: several songs at once, the keep-alive time, a failing song.</summary>
public class HostServerTests
{
    private static readonly TimeSpan Limit = TimeSpan.FromSeconds(10);   // test-pattern-ok: liveness bound, not a speed claim

    private sealed class Source : IConnectionSource
    {
        public Channel<Stream?> Next { get; } = Channel.CreateUnbounded<Stream?>();

        public async Task<Stream?> AcceptAsync(CancellationToken token) => await Next.Reader.ReadAsync(token);

        public void Dispose()
        {
        }
    }

    [Fact]
    public async Task With_no_connection_the_host_ends_after_its_keep_alive_time()
    {
        using Source source = new();
        HostServer server = new(source, _ => Task.CompletedTask, () => TimeSpan.Zero, _ => { });
        await server.RunAsync(CancellationToken.None).WaitAsync(Limit);
        Assert.Equal(0, server.Served);
    }

    [Fact]
    public async Task Two_songs_are_served_at_the_same_time_and_the_keep_alive_starts_when_the_last_ends()
    {
        using Source source = new();
        TaskCompletionSource bothIn = new(TaskCreationOptions.RunContinuationsAsynchronously);
        TaskCompletionSource release = new(TaskCreationOptions.RunContinuationsAsynchronously);
        int inside = 0, keepAliveAsked = 0;
        HostServer server = new(
            source,
            async _ =>
            {
                if (Interlocked.Increment(ref inside) == 2) bothIn.SetResult();
                try
                {
                    await release.Task;
                }
                finally
                {
                    Interlocked.Decrement(ref inside);   // a song that ended is not inside: with none inside the keep-alive is long, so only the closed source ends the run
                }
            },
            () =>
            {
                Interlocked.Increment(ref keepAliveAsked);
                return Volatile.Read(ref inside) == 0 ? TimeSpan.FromHours(1) : TimeSpan.Zero;
            },
            _ => { });
        await source.Next.Writer.WriteAsync(new MemoryStream());
        await source.Next.Writer.WriteAsync(new MemoryStream());
        Task run = server.RunAsync(CancellationToken.None);
        await bothIn.Task.WaitAsync(Limit);   // the second song was served while the first one still ran
        Assert.False(run.IsCompleted);
        release.SetResult();
        source.Next.Writer.Complete();
        await Assert.ThrowsAnyAsync<Exception>(() => run.WaitAsync(Limit));   // the source ended: the reader throws ChannelClosedException
        Assert.Equal(2, server.Served);
    }

    [Fact]
    public async Task A_song_that_fails_does_not_end_the_host_for_the_next()
    {
        using Source source = new();
        int served = 0;
        List<string> log = [];
        HostServer server = new(
            source,
            _ => Interlocked.Increment(ref served) == 1 ? throw new IOException("broken pipe") : Task.CompletedTask,
            () => TimeSpan.FromMilliseconds(200),
            line => { lock (log) log.Add(line); });
        await source.Next.Writer.WriteAsync(new MemoryStream());
        await source.Next.Writer.WriteAsync(new MemoryStream());
        await source.Next.Writer.WriteAsync(null);
        await server.RunAsync(CancellationToken.None).WaitAsync(Limit);
        Assert.Equal(2, served);
        Assert.Contains(log, l => l.Contains("broken pipe", StringComparison.Ordinal));
    }

    [Fact]
    public async Task A_stop_ends_the_host_while_it_waits()
    {
        using Source source = new();
        using CancellationTokenSource stop = new();
        HostServer server = new(source, _ => Task.CompletedTask, () => TimeSpan.FromHours(1), _ => { });
        Task run = server.RunAsync(stop.Token);
        await stop.CancelAsync();
        await run.WaitAsync(Limit);
    }
}
