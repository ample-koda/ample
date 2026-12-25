namespace Ample.Playback.Host.Protocol;

/// <summary>Opens a session for a request (the production one is <see cref="PlaybackSession.OpenAsync"/>).</summary>
/// <param name="request">What to open.</param>
/// <param name="log">Told what is approximated or left out.</param>
/// <param name="token">Stops the open.</param>
/// <returns>The session.</returns>
public delegate Task<PlaybackSession> OpenSession(PlaybackOpenRequest request, Action<string> log, CancellationToken token);

/// <summary>The host side of one connection: reads messages, plays against granted frames, never sends audio of an older place.</summary>
public sealed class HostConnection : IDisposable
{
    private const int ChunkFrames = 4096;
    private static readonly TimeSpan ProgressInterval = TimeSpan.FromMilliseconds(250);

    private readonly Stream stream;
    private readonly OpenSession open;
    private readonly Action<string> log;
    private readonly VlcPluginSettings? settings;
    private readonly SemaphoreSlim writeGate = new(1, 1);
    private readonly SemaphoreSlim wake = new(0, int.MaxValue);
    private readonly object turn = new();   // a seek (its number, the grants, the place) and a read of the pump each happen as a whole
    private PlaybackSession? session;
    private CancellationTokenSource? opening;
    private Task? openTask, pump, progress;
    private long credits;
    private long wireGeneration;
    private int opened;
    private ushort level;

    /// <summary>Initializes a new instance of the <see cref="HostConnection"/> class.</summary>
    /// <param name="stream">The pipe.</param>
    /// <param name="open">How to open a session.</param>
    /// <param name="log">Diagnostics (stderr in the host app).</param>
    /// <param name="settings">The plugin settings of the Tune-up (the mode for a player that names none, the prebuffer), or null for none.</param>
    public HostConnection(Stream stream, OpenSession open, Action<string> log, VlcPluginSettings? settings = null)
    {
        this.stream = stream ?? throw new ArgumentNullException(nameof(stream));
        this.open = open ?? throw new ArgumentNullException(nameof(open));
        this.log = log ?? throw new ArgumentNullException(nameof(log));
        this.settings = settings;
    }

    /// <summary>Serves the connection until it closes, a BYE comes, or the token stops.</summary>
    /// <param name="token">Stops it.</param>
    /// <returns>A task.</returns>
    public async Task RunAsync(CancellationToken token)
    {
        using CancellationTokenSource all = CancellationTokenSource.CreateLinkedTokenSource(token);
        try
        {
            Frame? hello = await WireFormat.ReadAsync(stream, all.Token).ConfigureAwait(false);
            if (hello is null) return;
            if (hello.Type != MessageType.Hello) throw new WireException(WireError.Protocol, "the first message must be HELLO");
            // the level both sides speak: a plugin that announces 1 gets 1 and never a PROGRESS message, one that announces 2 never a META
            level = Math.Clamp(Payloads.ParseHello(hello.Payload).Version, WireFormat.Version, WireFormat.NewestLevel);
            uint? prebuffer = settings is null ? null : (uint)settings.PrebufferSeconds * 1000;
            await SendAsync(MessageType.HelloOk, 0, Payloads.HelloOk(level, WireFormat.MaxPayload, prebuffer), all.Token).ConfigureAwait(false);
            if (level >= WireFormat.ProgressLevel) progress = Task.Run(() => ProgressAsync(Environment.TickCount64, all.Token), all.Token);
            while (true)
            {
                Frame? frame = await WireFormat.ReadAsync(stream, all.Token).ConfigureAwait(false);
                if (frame is null || frame.Type == MessageType.Bye) break;
                Handle(frame, all);
            }
        }
        catch (WireException e)
        {
            log("protocol: " + e.Message);
            await TrySendErrorAsync(e.Code, e.Message).ConfigureAwait(false);
        }
        catch (Exception e) when (e is IOException or OperationCanceledException or ObjectDisposedException)
        {
            // the player went away or the host is stopping
        }
        finally
        {
            await all.CancelAsync().ConfigureAwait(false);
            opening?.Cancel();
            await Quiet(openTask).ConfigureAwait(false);
            await Quiet(pump).ConfigureAwait(false);
            await Quiet(progress).ConfigureAwait(false);
            session?.Dispose();
            opening?.Dispose();
            Dispose();
        }
    }

    /// <inheritdoc/>
    public void Dispose()
    {
        writeGate.Dispose();
        wake.Dispose();
    }

    private void Handle(Frame frame, CancellationTokenSource all)
    {
        switch (frame.Type)
        {
            case MessageType.Open:
                {
                    OpenPayload request = Payloads.ParseOpen(frame.Payload);
                    if (Interlocked.Exchange(ref opened, 1) != 0) throw new WireException(WireError.Protocol, "a file is already open");
                    Interlocked.Exchange(ref wireGeneration, (long)frame.Generation);
                    opening = CancellationTokenSource.CreateLinkedTokenSource(all.Token);
                    // the level 3 flags count only from a plugin that announced level 3; a player that names no mode gets the Tune-up's
                    bool describe = level >= WireFormat.MetaLevel && request.Describe;
                    PlaybackMode mode = level >= WireFormat.MetaLevel && request.HostMode && settings is not null ? settings.Mode : request.Mode;
                    log($"open: mode {mode} (the player asked {request.Mode}, host setting {(request.HostMode ? "used" : "not asked")}, level {level})");
                    PlaybackOpenRequest plain = new(request.Path, mode, request.Preview) { Describe = describe };
                    openTask = Task.Run(() => OpenGuardedAsync(plain, opening.Token, all.Token), all.Token);
                    break;
                }

            case MessageType.Play:
                Ready().Start();
                wake.Release();
                break;
            case MessageType.Pause:
                Ready().Pause();
                break;
            case MessageType.Seek:
                {
                    long target = Payloads.ParseSeek(frame.Payload);
                    PlaybackSession s = Ready();
                    lock (turn)
                    {
                        Interlocked.Exchange(ref wireGeneration, (long)frame.Generation);
                        Interlocked.Exchange(ref credits, 0);
                        s.Seek(target);
                    }

                    wake.Release();
                    break;
                }

            case MessageType.PullRequest:
                Ready();
                Interlocked.Add(ref credits, Payloads.ParsePullRequest(frame.Payload));
                wake.Release();
                break;
            case MessageType.Cancel:
                opening?.Cancel();
                session?.Cancel();
                break;
            case MessageType.Progress:
                break;   // a message of the host's own kind: a plugin has no reason to send it, and it is left alone

            default:
                throw new WireException(WireError.Protocol, $"{frame.Type} is not a message the host takes");
        }
    }

    private PlaybackSession Ready() => Volatile.Read(ref session) ?? throw new WireException(WireError.Protocol, "nothing is open yet");

    private async Task OpenGuardedAsync(PlaybackOpenRequest request, CancellationToken openToken, CancellationToken all)
    {
        try
        {
            PlaybackSession s = await open(request, log, openToken).ConfigureAwait(false);
            if (openToken.IsCancellationRequested)
            {
                s.Dispose();
                await TrySendErrorAsync(WireError.Cancelled, "cancelled while opening").ConfigureAwait(false);
                return;
            }

            Volatile.Write(ref session, s);
            if (level >= WireFormat.MetaLevel && s.Info.Meta.Count > 0)
            {
                await SendAsync(MessageType.Meta, (ulong)Interlocked.Read(ref wireGeneration), Payloads.Meta(s.Info.Meta), all).ConfigureAwait(false);
            }

            await SendAsync(MessageType.Info, (ulong)Interlocked.Read(ref wireGeneration), Payloads.Info(s.Info), all).ConfigureAwait(false);
            pump = Task.Run(() => PumpAsync(s, all), all);
        }
        catch (OperationCanceledException)
        {
            await TrySendErrorAsync(WireError.Cancelled, "cancelled while opening").ConfigureAwait(false);
        }
        catch (PlaybackException e)
        {
            await TrySendErrorAsync(e.Code, e.Message).ConfigureAwait(false);
        }
        catch (WireException e)
        {
            await TrySendErrorAsync(e.Code, e.Message).ConfigureAwait(false);
        }
        catch (IOException)
        {
            // the pipe is gone
        }
        catch (Exception e) when (e is not OutOfMemoryException)
        {
            // an engine failure while opening is told to the player as text, never as a crash of the host
            await TrySendErrorAsync(WireError.Internal, e.Message).ConfigureAwait(false);
        }
    }

    private async Task PumpAsync(PlaybackSession s, CancellationToken token)
    {
        float[] buffer = new float[ChunkFrames * 2];
        long endSentFor = -1;
        int lastState = -1;
        string? failureSent = null;
        try
        {
            while (!token.IsCancellationRequested)
            {
                long want = Interlocked.Read(ref credits);
                if (want <= 0 || s.IsPaused)
                {
                    if (s.IsPaused) lastState = await StatusAsync(s, 2, lastState, token).ConfigureAwait(false);
                    await Idle(token).ConfigureAwait(false);
                    continue;
                }

                long place;
                ReadResult r;
                lock (turn)
                {
                    // the frames read, their number and the grant they use belong together: a seek comes before all of it or after all of it
                    want = Interlocked.Read(ref credits);
                    if (want <= 0) continue;
                    place = Interlocked.Read(ref wireGeneration);
                    r = s.Read(buffer.AsSpan(0, (int)Math.Min(want, ChunkFrames) * 2));
                    Interlocked.Add(ref credits, -r.Frames);
                }

                if (place != Interlocked.Read(ref wireGeneration)) continue;   // a seek came in after the read: these frames are of the old place
                switch (r.State)
                {
                    case ReadState.Data:
                        await SendAsync(MessageType.Pcm, (ulong)place, Payloads.Pcm(r.Start, buffer.AsSpan(0, r.Frames * 2)), token).ConfigureAwait(false);
                        lastState = await StatusAsync(s, 1, lastState, token).ConfigureAwait(false);
                        break;
                    case ReadState.Buffering:
                        if (s.Failure is { } why && why != failureSent)
                        {
                            failureSent = why;
                            await SendAsync(MessageType.Error, (ulong)place, Payloads.Error(WireError.Internal, why), token).ConfigureAwait(false);
                        }

                        lastState = await StatusAsync(s, 0, lastState, token).ConfigureAwait(false);
                        await Idle(token).ConfigureAwait(false);
                        break;
                    case ReadState.Ended:
                        if (endSentFor != place)
                        {
                            endSentFor = place;
                            await SendAsync(MessageType.End, (ulong)place, [], token).ConfigureAwait(false);
                            lastState = await StatusAsync(s, 3, -1, token).ConfigureAwait(false);
                        }

                        await Idle(token).ConfigureAwait(false);
                        break;
                    default:
                        await Idle(token).ConfigureAwait(false);
                        break;
                }
            }
        }
        catch (Exception e) when (e is OperationCanceledException or IOException or ObjectDisposedException)
        {
            // closing
        }
    }

    // about four times a second while the player waits (loading, rendering, seeking); one message when it plays from memory again, then silence,
    // and one more when the real end of the song becomes known (the player shows the length from it)
    private async Task ProgressAsync(long startTicks, CancellationToken token)
    {
        byte last = byte.MaxValue;
        long lastTotal = -1;
        try
        {
            while (!token.IsCancellationRequested)
            {
                ProgressPayload now = Payloads.ProgressOf(Volatile.Read(ref session), Environment.TickCount64 - startTicks);
                if (now.State != 2 || last != 2 || (now.Total != lastTotal && lastTotal >= 0))
                {
                    await SendAsync(MessageType.Progress, (ulong)Interlocked.Read(ref wireGeneration), Payloads.Progress(now), token).ConfigureAwait(false);
                }

                last = now.State;
                lastTotal = now.Total;
                await Task.Delay(ProgressInterval, token).ConfigureAwait(false);
            }
        }
        catch (Exception e) when (e is OperationCanceledException or IOException or ObjectDisposedException)
        {
            // closing
        }
    }

    // waits for a message to wake the pump; the short limit also retries a read that found nothing ready
    private async Task Idle(CancellationToken token) => await wake.WaitAsync(TimeSpan.FromMilliseconds(20), token).ConfigureAwait(false);

    private async Task<int> StatusAsync(PlaybackSession s, byte state, int last, CancellationToken token)
    {
        if (state == last) return last;
        await SendAsync(MessageType.Status, (ulong)Interlocked.Read(ref wireGeneration), Payloads.Status(new StatusPayload(state, s.Underruns, s.Position)), token).ConfigureAwait(false);
        return state;
    }

    private async Task SendAsync(MessageType type, ulong generation, byte[] payload, CancellationToken token)
    {
        await writeGate.WaitAsync(token).ConfigureAwait(false);
        try
        {
            await WireFormat.WriteAsync(stream, type, generation, payload, token).ConfigureAwait(false);
        }
        finally
        {
            writeGate.Release();
        }
    }

    private async Task TrySendErrorAsync(WireError code, string text)
    {
        try
        {
            using CancellationTokenSource limit = new(TimeSpan.FromSeconds(2));
            await SendAsync(MessageType.Error, (ulong)Interlocked.Read(ref wireGeneration), Payloads.Error(code, text), limit.Token).ConfigureAwait(false);
        }
        catch (Exception e) when (e is IOException or OperationCanceledException or ObjectDisposedException)
        {
            // nobody to tell
        }
    }

    private static async Task Quiet(Task? task)
    {
        if (task is null) return;
        try
        {
            await task.ConfigureAwait(false);
        }
        catch (Exception e) when (e is OperationCanceledException or IOException or ObjectDisposedException)
        {
            // closing
        }
    }
}
