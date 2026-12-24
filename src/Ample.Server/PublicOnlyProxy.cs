using System.Globalization;
using System.Net;
using System.Net.Sockets;
using System.Security.Cryptography;
using System.Text;
using Ample.Audio.IO;

namespace Ample.Server;

/// <summary>
/// The only way out for the assistant's browser (finding 161): a small HTTP proxy on 127.0.0.1 that makes every connection itself with <see cref="PublicWeb.ConnectAsync"/>. The name is
/// looked up once, here, and the address that was judged is the address that is connected to; so a redirect, a WebSocket, a worker and a name that changes its address meet the same rule.
/// It asks for a password that only this process and its browser know, so another program on this machine cannot use it.
/// </summary>
internal sealed class PublicOnlyProxy : IAsyncDisposable
{
    private const int HeadLimit = 256 * 1024;
    private static readonly TimeSpan HeadTime = TimeSpan.FromSeconds(60), ConnectTime = TimeSpan.FromSeconds(30), LingerTime = TimeSpan.FromSeconds(10);
    private static readonly string[] OwnHeaders = ["Proxy-Authorization", "Proxy-Connection", "Connection", "Keep-Alive", "Upgrade", "TE"];

    private readonly TcpListener listener = new(IPAddress.Loopback, 0);
    private readonly CancellationTokenSource stop = new();
    private readonly WebReach reach;
    private readonly byte[] expected;
    private readonly Task accepting;

    internal PublicOnlyProxy(WebReach reach)
    {
        this.reach = reach;
        expected = Encoding.ASCII.GetBytes("Basic " + Convert.ToBase64String(Encoding.ASCII.GetBytes(UserName + ":" + Password)));
        listener.Start();
        accepting = AcceptAsync();
    }

    internal string Address => "http://127.0.0.1:" + ((IPEndPoint)listener.LocalEndpoint).Port.ToString(CultureInfo.InvariantCulture);

    internal const string UserName = "ample";

    internal string Password { get; } = Convert.ToHexString(RandomNumberGenerator.GetBytes(24));

    public async ValueTask DisposeAsync()
    {
        await stop.CancelAsync().ConfigureAwait(false);
        listener.Stop();
        await accepting.ConfigureAwait(false);
        stop.Dispose();
    }

    private async Task AcceptAsync()
    {
        CancellationToken ct = stop.Token;
        while (!ct.IsCancellationRequested)
        {
            Socket client;
            try { client = await listener.AcceptSocketAsync(ct).ConfigureAwait(false); }
            catch (Exception ex) when (ex is OperationCanceledException or ObjectDisposedException) { return; }
            catch (SocketException) { continue; }
            // fire-and-forget-ok: one connection of the browser; it ends with the connection or the server, and the browser reports a failure
            _ = ServeAsync(client, ct);
        }
    }

    /// <summary>One connection of the browser: one tunnel or one plain request. It never throws: a connection that fails is closed, and the browser reports that.</summary>
    private async Task ServeAsync(Socket socket, CancellationToken ct)
    {
        try
        {
            using Socket client = socket;
            client.NoDelay = true;
            (string head, byte[] after) = await HeadAsync(client, ct).ConfigureAwait(false);
            string[] lines = head.Split("\r\n");
            string[] request = lines[0].Split(' ');
            if (request.Length != 3) { await SayAsync(client, "400 Bad Request", ct).ConfigureAwait(false); return; }
            if (!Known(lines))
            {
                await SayAsync(client, "407 Proxy Authentication Required", ct, "Proxy-Authenticate: Basic realm=\"AMPLE\"\r\n").ConfigureAwait(false);
                return;
            }

            bool tunnel = request[0] == "CONNECT";
            if (!Uri.TryCreate(tunnel ? "https://" + request[1] : request[1], UriKind.Absolute, out Uri? target)
                || target.Host.Length == 0 || !tunnel && target.Scheme != Uri.UriSchemeHttp)
            {
                await SayAsync(client, "400 Bad Request", ct).ConfigureAwait(false);
                return;
            }

            // no length known: a plain request with a body in pieces does not come from Chromium, and its end could not be told from the next request
            long body = tunnel ? long.MaxValue : BodyLength(lines);
            if (body < 0) { await SayAsync(client, "411 Length Required", ct).ConfigureAwait(false); return; }

            Socket? server = await ReachAsync(target, ct).ConfigureAwait(false);
            if (server is null)
            {
                // a tunnel gets an answer the browser shows as an error; a plain request gets none, because an answer here would look like the answer of that address
                if (tunnel) await SayAsync(client, "403 Forbidden", ct).ConfigureAwait(false);
                return;
            }

            using (server)
            {
                if (tunnel) await SendAsync(client, Encoding.ASCII.GetBytes("HTTP/1.1 200 Connection established\r\n\r\n"), ct).ConfigureAwait(false);
                else await SendAsync(server, Encoding.Latin1.GetBytes(PlainHead(request, target, lines)), ct).ConfigureAwait(false);
                await RelayAsync(client, server, after, body, ct).ConfigureAwait(false);
            }
        }
        catch (Exception ex) when (ex is SocketException or IOException or OperationCanceledException or ObjectDisposedException or InvalidDataException)
        {
            // the browser or the other side went away, or the server stops
        }
    }

    private async Task<Socket?> ReachAsync(Uri target, CancellationToken ct)
    {
        using CancellationTokenSource limit = CancellationTokenSource.CreateLinkedTokenSource(ct);
        limit.CancelAfter(ConnectTime);
        try { return await PublicWeb.ConnectAsync(target.IdnHost.Trim('[', ']'), target.Port, reach, limit.Token).ConfigureAwait(false); }
        catch (Exception ex) when (ex is HttpRequestException or SocketException or ArgumentException or OperationCanceledException && !ct.IsCancellationRequested) { return null; }
    }

    private bool Known(string[] lines)
    {
        string? given = Header(lines, "Proxy-Authorization");
        return given is not null && CryptographicOperations.FixedTimeEquals(Encoding.Latin1.GetBytes(given), expected);
    }

    private static string? Header(string[] lines, string name) =>
        lines.Skip(1).FirstOrDefault(l => IsHeader(l, name))?[(name.Length + 1)..].Trim();

    private static bool IsHeader(string line, string name) =>
        line.Length > name.Length && line[name.Length] == ':' && line.StartsWith(name, StringComparison.OrdinalIgnoreCase);

    private static long BodyLength(string[] lines)
    {
        if (Header(lines, "Transfer-Encoding") is not null) return -1;
        if (Header(lines, "Content-Length") is not { } text) return 0;
        return long.TryParse(text, NumberStyles.None, CultureInfo.InvariantCulture, out long length) ? length : -1;
    }

    /// <summary>The request as the server itself wants it: the path instead of the whole address, no header that was meant for the proxy, and one request per connection.</summary>
    private static string PlainHead(string[] request, Uri target, string[] lines)
    {
        StringBuilder head = new();
        head.Append(request[0]).Append(' ').Append(target.PathAndQuery).Append(" HTTP/1.1\r\n");
        foreach (string line in lines.Skip(1).Where(l => l.Length > 0 && !OwnHeaders.Any(name => IsHeader(l, name)))) head.Append(line).Append("\r\n");
        return head.Append("Connection: close\r\n\r\n").ToString();
    }

    private static async Task<(string Head, byte[] After)> HeadAsync(Socket client, CancellationToken ct)
    {
        using CancellationTokenSource limit = CancellationTokenSource.CreateLinkedTokenSource(ct);
        limit.CancelAfter(HeadTime);
        byte[] buffer = new byte[8192];
        int filled = 0;
        while (true)
        {
            int read = await client.ReceiveAsync(buffer.AsMemory(filled), limit.Token).ConfigureAwait(false);
            if (read == 0) throw new InvalidDataException("The connection ended before the request.");
            int from = Math.Max(0, filled - 3);
            filled += read;
            int end = buffer.AsSpan(from, filled - from).IndexOf("\r\n\r\n"u8);
            if (end >= 0) return (Encoding.Latin1.GetString(buffer, 0, from + end), buffer[(from + end + 4)..filled]);
            if (filled == HeadLimit) throw new InvalidDataException("The head of the request is too long.");
            if (filled == buffer.Length) Array.Resize(ref buffer, buffer.Length * 2);
        }
    }

    private static async Task SayAsync(Socket client, string status, CancellationToken ct, string header = "")
    {
        await SendAsync(client, Encoding.ASCII.GetBytes($"HTTP/1.1 {status}\r\n{header}Content-Length: 0\r\nConnection: close\r\n\r\n"), ct).ConfigureAwait(false);
        client.Shutdown(SocketShutdown.Send);
    }

    private static async Task SendAsync(Socket to, ReadOnlyMemory<byte> bytes, CancellationToken ct)
    {
        while (bytes.Length > 0) bytes = bytes[await to.SendAsync(bytes, ct).ConfigureAwait(false)..];
    }

    /// <summary>Carries the bytes both ways until one side ends, then gives the other a moment to finish. A plain request may send its own body and nothing after it.</summary>
    private static async Task RelayAsync(Socket client, Socket server, byte[] after, long body, CancellationToken ct)
    {
        using CancellationTokenSource both = CancellationTokenSource.CreateLinkedTokenSource(ct);
        Task up = CopyAsync(client, server, after, body, both.Token);
        Task down = CopyAsync(server, client, [], long.MaxValue, both.Token);
        await Task.WhenAny(up, down).ConfigureAwait(false);
        both.CancelAfter(LingerTime);
        await Task.WhenAll(up, down).ConfigureAwait(false);
    }

    private static async Task CopyAsync(Socket from, Socket to, byte[] first, long most, CancellationToken ct)
    {
        byte[] buffer = new byte[32 * 1024];
        ReadOnlyMemory<byte> part = first;
        while (true)
        {
            // a next request on this connection may be for another site, so it is not sent to this one: the connection ends and the browser asks again on a new one
            if (part.Length > most) throw new InvalidDataException("More than one request on a connection.");
            most -= part.Length;
            await SendAsync(to, part, ct).ConfigureAwait(false);
            int read = await from.ReceiveAsync(buffer, ct).ConfigureAwait(false);
            if (read == 0) break;
            part = buffer.AsMemory(0, read);
        }

        to.Shutdown(SocketShutdown.Send);
    }
}
