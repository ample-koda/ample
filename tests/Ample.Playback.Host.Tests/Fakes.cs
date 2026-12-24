using System.IO.Pipes;
using Ample.Playback.Host.Protocol;

namespace Ample.Playback.Host.Tests;

/// <summary>A source whose frame <c>i</c> is left <c>i</c>, right <c>-i</c>, so a test can tell where a frame came from.</summary>
internal sealed class ScriptedSource(long length, int rate = 44100, int stride = 1, int notReadyFirst = 0) : IPcmSource
{
    private readonly object gate = new();
    private long position;
    private long pendingSeek = -1;
    private long underruns;
    private int pulls;
    private int notReady = notReadyFirst;

    public int SampleRate => rate;

    public long Length => length;

    public long Position
    {
        get { lock (gate) return position; }
    }

    public long Underruns
    {
        get { lock (gate) return underruns; }
    }

    public bool Finished
    {
        get { lock (gate) return position >= length; }
    }

    public string? Failure { get; set; }

    /// <summary>Gets or sets a value indicating whether no frame is ever ready.</summary>
    public bool NeverReady { get; set; }

    public bool Disposed { get; private set; }

    /// <summary>Gets or sets a value indicating whether a seek waits for the next pull, as the Pulse input does (Position keeps the old place until then).</summary>
    public bool SeekOnPull { get; set; }

    public void Seek(long frame)
    {
        lock (gate)
        {
            if (SeekOnPull) pendingSeek = Math.Clamp(frame, 0, length);
            else position = Math.Clamp(frame, 0, length);
        }
    }

    public int PullFloat(Span<float> left, Span<float> right)
    {
        lock (gate)
        {
            if (pendingSeek >= 0)
            {
                position = pendingSeek;
                pendingSeek = -1;
            }

            int asked = Math.Min(left.Length, right.Length);
            pulls++;
            // a slow render: only every stride-th pull has frames, and the first pulls have none
            if (NeverReady || notReady > 0 || (pulls % stride) != 0)
            {
                if (notReady > 0) notReady--;
                underruns += asked;
                return 0;
            }

            int got = (int)Math.Min(asked, length - position);
            for (int i = 0; i < got; i++)
            {
                left[i] = position + i;
                right[i] = -(position + i);
            }

            position += got;
            return got;
        }
    }

    public void Dispose() => Disposed = true;
}

internal sealed class Flag : IDisposable
{
    public bool Disposed { get; private set; }

    public void Dispose() => Disposed = true;
}

internal static class Fakes
{
    public static PlaybackInfo Info(long frames, int rate = 44100) => new(rate, 2, frames, "fake", PlaybackMode.Exact, false, []);

    public static OpenSession Opening(ScriptedSource source) =>
        (_, _, _) => Task.FromResult(PlaybackSession.FromSource(source, Info(source.Length, source.SampleRate)));

    public static string TempFolder()
    {
        string folder = Path.Combine(Path.GetTempPath(), "ample-vlc-tests-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(folder);
        return folder;
    }

    public static void Delete(string folder)
    {
        try
        {
            Directory.Delete(folder, recursive: true);
        }
        catch (IOException)
        {
            // a temp folder
        }
    }
}

/// <summary>The player side of a real named pipe, with the host connection running on the other end.</summary>
internal sealed class Rig : IAsyncDisposable
{
    private static readonly TimeSpan Limit = TimeSpan.FromSeconds(10);   // test-pattern-ok: liveness bound, not a speed claim
    private readonly NamedPipeServerStream server;
    private readonly CancellationTokenSource stop = new();

    private Rig(NamedPipeServerStream server, NamedPipeClientStream client, OpenSession open, VlcPluginSettings? settings)
    {
        this.server = server;
        Client = client;
        Run = RunThenCloseAsync(new HostConnection(server, open, line => Console.WriteLine("host: " + line), settings), server, stop.Token);
    }

    /// <summary>The host process ends with its connection, and the player then sees the end of the pipe: the same here.</summary>
    private static async Task RunThenCloseAsync(HostConnection connection, NamedPipeServerStream pipe, CancellationToken token)
    {
        try
        {
            await connection.RunAsync(token).ConfigureAwait(false);
        }
        finally
        {
            await pipe.DisposeAsync().ConfigureAwait(false);
        }
    }

    public NamedPipeClientStream Client { get; }

    public Task Run { get; }

    public static async Task<Rig> StartAsync(OpenSession open, VlcPluginSettings? settings = null)
    {
        string name = "ample-vlc-test-" + Guid.NewGuid().ToString("N");
        NamedPipeServerStream server = new(name, PipeDirection.InOut, 1, PipeTransmissionMode.Byte, PipeOptions.Asynchronous);
        NamedPipeClientStream client = new(".", name, PipeDirection.InOut, PipeOptions.Asynchronous);
        Task wait = server.WaitForConnectionAsync();
        await client.ConnectAsync(10_000);
        await wait;
        return new Rig(server, client, open, settings);
    }

    public async Task<Rig> HandshakeAsync()
    {
        await Send(MessageType.Hello, 0, Payloads.Hello(WireFormat.Version, WireFormat.MaxPayload));
        Frame ok = (await Receive())!;
        Assert.Equal(MessageType.HelloOk, ok.Type);
        return this;
    }

    public async Task<Rig> OpenAsync(string path = "x.amplet", PlaybackMode mode = PlaybackMode.FromSong, ulong generation = 1)
    {
        await Send(MessageType.Open, generation, Payloads.Open(mode, false, path));
        return this;
    }

    public Task Send(MessageType type, ulong generation, byte[] payload) => WireFormat.WriteAsync(Client, type, generation, payload, TokenFor());

    public async Task SendRaw(byte[] bytes)
    {
        await Client.WriteAsync(bytes, TokenFor());
        await Client.FlushAsync(TokenFor());
    }

    public Task<Frame?> Receive() => WireFormat.ReadAsync(Client, TokenFor());

    /// <summary>Reads until a frame of one of these types, skipping the others (STATUS above all).</summary>
    public async Task<Frame> Next(params MessageType[] wanted)
    {
        while (true)
        {
            Frame frame = await Receive() ?? throw new InvalidOperationException("the host closed the connection");
            if (wanted.Contains(frame.Type)) return frame;
        }
    }

    public async ValueTask DisposeAsync()
    {
        await stop.CancelAsync();
        Client.Dispose();
        try
        {
            await Run.WaitAsync(Limit);
        }
        catch (Exception e) when (e is TimeoutException or OperationCanceledException or IOException)
        {
            // the assertions of the test decide
        }

        server.Dispose();
        stop.Dispose();
    }

    private static CancellationToken TokenFor() => new CancellationTokenSource(Limit).Token;
}
