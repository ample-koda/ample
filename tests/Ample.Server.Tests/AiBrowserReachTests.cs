using System.Collections.Concurrent;
using System.Net;
using System.Net.Sockets;
using System.Reflection;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json.Nodes;
using Ample.Audio.IO;
using Ample.Storage.Projects;
using Microsoft.Playwright;

namespace Ample.Server.Tests;

/// <summary>
/// Security finding 161: the assistant's browser reaches public addresses only, whatever brings it there. A real Chromium, started by <see cref="AiService"/> itself, meets two local
/// servers: 127.0.0.2 plays the part of the internet (the test's own <see cref="WebReach"/> allows it), 127.0.0.3 that of a device at home.
/// </summary>
[System.Diagnostics.CodeAnalysis.SuppressMessage("Reliability", "CA1001:Types that own disposable fields should be disposable", Justification = "xunit calls IAsyncLifetime.DisposeAsync.")]
public sealed class AiBrowserReachTests : IAsyncLifetime
{
    private static readonly IPAddress Open = IPAddress.Parse("127.0.0.2"), Home = IPAddress.Parse("127.0.0.3");
    private readonly string top = Directory.CreateTempSubdirectory("ample-browser-reach-").FullName;
    private readonly LocalSite open = new(Open), home = new(Home);
    private readonly ConcurrentDictionary<string, int> lookups = new(StringComparer.Ordinal);
    private ProjectSession session = null!;
    private AiService ai = null!;
    private AiTask task = null!;

    public async Task InitializeAsync()
    {
        string folder = Path.Combine(top, "live");
        using (await ProjectStore.CreateAsync(new PhysicalFileSystem(), new SystemClock(), new GuidV7Generator(), folder, "reach", null, CancellationToken.None))
        {
        }

        session = await ProjectSession.OpenAsync(new ServerOptions(folder, global::Ample.Testing.RepoRoot.Folder, LibraryHome: Path.Combine(top, "library")), new EventBus(), CancellationToken.None);
        ai = new AiService(session) { BrowserReach = new WebReach { Resolve = Resolve, Allowed = Open.Equals } };
        task = new()
        {
            Request = new AiTaskRequest("custom", "project", "x", "song.amplet", "song.amplet", null, null, null, null),
            Workspace = Path.Combine(top, "work"),
            BrowserAllowedForTask = true,
        };
        FieldInfo tokens = typeof(AiService).GetField("ContextTokens", BindingFlags.NonPublic | BindingFlags.Static)!;
        ((ConcurrentDictionary<string, AiTask>)tokens.GetValue(null)!)[task.ContextToken] = task;
        home.Pages["/secret"] = "<title>secret</title>HOME-SECRET";
        open.Pages["/ok"] = "<title>ok</title>OPEN-PAGE";
        open.Redirects["/away"] = home.Url("/secret");
    }

    public async Task DisposeAsync()
    {
        await ai.DisposeAsync();
        await session.DisposeAsync();
        await open.DisposeAsync();
        await home.DisposeAsync();
        try { Directory.Delete(top, recursive: true); } catch (IOException) { }
    }

    /// <summary>rebind.test is a public name for the checks before the load, and names the device at home from then on; rebind-first.test does so from the second lookup on.</summary>
    private Task<IPAddress[]> Resolve(string host, CancellationToken ct)
    {
        int nth = lookups.AddOrUpdate(host, 1, static (_, n) => n + 1);
        return host switch
        {
            "open.test" => Task.FromResult(new[] { Home, Open }),
            "rebind.test" => Task.FromResult(new[] { nth <= 2 ? Open : Home }),
            _ => Dns.GetHostAddressesAsync(host, ct),
        };
    }

    private Task<JsonObject> OpenAsync(string url) => ai.BrowserOpenAsync(task.ContextToken, url, "test", CancellationToken.None);

    private async Task<string> ScriptAsync(string script)
    {
        JsonObject answer = await ai.BrowserRunJavaScriptAsync(task.ContextToken, script, CancellationToken.None).WaitAsync(TimeSpan.FromSeconds(60));
        return answer["result"]!.ToJsonString();
    }

    [Fact]
    [Trait("Speed", "Slow")]
    public async Task A_public_page_loads_with_its_requests_and_its_websocket()
    {
        JsonObject answer = await OpenAsync(open.Url("/ok"));
        Assert.Equal("ok", answer["title"]?.GetValue<string>());
        Assert.Contains("open", await ScriptAsync(SocketScript(open)), StringComparison.Ordinal);
        Assert.Contains("OPEN-PAGE", await ScriptAsync("fetch('/ok').then(r => r.text())"), StringComparison.Ordinal);
        string text = new('x', 200_000);
        Assert.Contains("200000", await ScriptAsync($"fetch('/echo-length', {{ method: 'POST', body: 'x'.repeat({text.Length}) }}).then(r => r.text())"), StringComparison.Ordinal);
        Assert.Empty(home.Seen);
    }

    [Fact]
    public async Task A_redirect_does_not_reach_a_private_address()
    {
        JsonObject answer = await OpenAsync(open.Url("/away"));
        Assert.Contains("GET /away", open.Seen);
        Assert.DoesNotContain("secret", answer["title"]?.GetValue<string>() ?? string.Empty, StringComparison.Ordinal);
        Assert.Empty(home.Seen);
    }

    [Fact]
    [Trait("Speed", "Slow")]
    public async Task A_script_of_a_public_page_reaches_no_private_address()
    {
        using UdpClient udp = new(new IPEndPoint(Home, 0));
        Task<UdpReceiveResult> packet = udp.ReceiveAsync();
        int port = ((IPEndPoint)udp.Client.LocalEndPoint!).Port;
        await OpenAsync(open.Url("/ok"));
        Assert.Contains("error", await ScriptAsync(SocketScript(home)), StringComparison.Ordinal);
        await ScriptAsync("fetch('/away', { mode: 'no-cors' }).then(() => 'answer', () => 'error')");
        await ScriptAsync($$"""
            new Promise(done => {
              const code = `fetch('{{open.Url("/away")}}', { mode: 'no-cors' }).catch(() => 0).then(() => postMessage('x'))`;
              const worker = new Worker(URL.createObjectURL(new Blob([code])));
              worker.onmessage = () => done('worker');
              setTimeout(() => done('late'), 5000);
            })
            """);
        await ScriptAsync($$"""
            (async () => {
              const peer = new RTCPeerConnection({ iceServers: [{ urls: 'stun:{{Home}}:{{port}}' }, { urls: 'turn:{{Home}}:{{home.Port}}?transport=tcp', username: 'a', credential: 'b' }] });
              peer.createDataChannel('x');
              await peer.setLocalDescription(await peer.createOffer());
              if (window.WebTransport) { try { await new WebTransport('https://{{Home}}:{{port}}/x').ready; } catch { } }
              await new Promise(done => setTimeout(done, 3000));
              peer.close();
              return 'done';
            })()
            """);
        Assert.False(packet.IsCompleted, "a UDP packet reached the private address");
        Assert.Empty(home.Seen);
    }

    [Fact]
    public async Task A_name_that_changes_its_address_after_the_check_does_not_reach_a_private_address()
    {
        await OpenAsync($"http://rebind.test:{home.Port}/secret");
        // the third lookup is the one of the connection: made here and judged here, not by the browser
        Assert.True(lookups.GetValueOrDefault("rebind.test") >= 3, "the connection did not go through the rule");
        Assert.Empty(home.Seen);
    }

    [Fact]
    public async Task The_download_of_a_sample_with_the_browsers_session_follows_no_redirect_to_a_private_address()
    {
        await OpenAsync(open.Url("/ok"));
        IAPIResponse fine = await task.BrowserContext!.APIRequest.GetAsync(open.Url("/ok"));
        Assert.Contains("OPEN-PAGE", await fine.TextAsync(), StringComparison.Ordinal);
        try { await task.BrowserContext.APIRequest.GetAsync(open.Url("/away"), new APIRequestContextOptions { MaxRedirects = 4 }); }
        catch (PlaywrightException) { }
        Assert.Empty(home.Seen);
    }

    [Fact]
    public async Task The_proxy_serves_only_the_browser_that_knows_its_password()
    {
        await using PublicOnlyProxy proxy = new(new WebReach { Resolve = Resolve, Allowed = Open.Equals });
        string request = $"GET {open.Url("/ok")} HTTP/1.1\r\nHost: x\r\n";
        Assert.StartsWith("HTTP/1.1 407 ", await RawAsync(proxy, request + "\r\n"), StringComparison.Ordinal);
        string wrong = Convert.ToBase64String("ample:wrong"u8.ToArray());
        Assert.StartsWith("HTTP/1.1 407 ", await RawAsync(proxy, request + $"Proxy-Authorization: Basic {wrong}\r\n\r\n"), StringComparison.Ordinal);
        Assert.Empty(open.Seen);
        Assert.Contains("OPEN-PAGE", await RawAsync(proxy, request + Password(proxy) + "\r\n"), StringComparison.Ordinal);
        // the password stays here
        Assert.DoesNotContain(open.Heads, h => h.Contains("Proxy-", StringComparison.OrdinalIgnoreCase));
    }

    [Fact]
    public async Task The_proxy_takes_the_public_address_of_a_name_and_refuses_every_spelling_of_a_private_one()
    {
        await using PublicOnlyProxy proxy = new(new WebReach { Resolve = Resolve, Allowed = Open.Equals });
        Assert.Contains("OPEN-PAGE", await RawAsync(proxy, $"GET http://open.test:{open.Port}/ok HTTP/1.1\r\nHost: x\r\n{Password(proxy)}\r\n"), StringComparison.Ordinal);
        foreach (string host in new[] { "127.0.0.3", "127.3", "0x7f000003", "2130706435", "[::ffff:127.0.0.3]", "127.0.0.3." })
        {
            Assert.StartsWith("HTTP/1.1 4", await RawAsync(proxy, $"CONNECT {host}:{home.Port} HTTP/1.1\r\n{Password(proxy)}\r\n"), StringComparison.Ordinal);
            Assert.DoesNotContain("HOME-SECRET", await RawAsync(proxy, $"GET http://{host}:{home.Port}/secret HTTP/1.1\r\n{Password(proxy)}\r\n"), StringComparison.Ordinal);
        }

        Assert.Empty(home.Seen);
    }

    [Fact]
    public async Task A_second_request_on_a_plain_connection_is_not_sent_to_the_site_of_the_first()
    {
        await using PublicOnlyProxy proxy = new(new WebReach { Resolve = Resolve, Allowed = Open.Equals });
        string first = $"GET {open.Url("/ok")} HTTP/1.1\r\nHost: x\r\n{Password(proxy)}\r\n";
        await RawAsync(proxy, first + "GET http://other.test/private HTTP/1.1\r\nCookie: a=b\r\n\r\n");
        Assert.DoesNotContain(open.Heads, h => h.Contains("Cookie", StringComparison.Ordinal));
        Assert.DoesNotContain("GET /private", open.Seen);
    }

    private static string Password(PublicOnlyProxy proxy) =>
        $"Proxy-Authorization: Basic {Convert.ToBase64String(Encoding.ASCII.GetBytes(PublicOnlyProxy.UserName + ":" + proxy.Password))}\r\n";

    private static async Task<string> RawAsync(PublicOnlyProxy proxy, string request)
    {
        using CancellationTokenSource limit = new(TimeSpan.FromSeconds(30));
        using TcpClient client = new();
        await client.ConnectAsync(IPAddress.Loopback, new Uri(proxy.Address).Port, limit.Token);
        await client.GetStream().WriteAsync(Encoding.ASCII.GetBytes(request), limit.Token);
        using StreamReader reader = new(client.GetStream());
        try { return await reader.ReadToEndAsync(limit.Token); }
        catch (IOException) { return string.Empty; }
    }

    private static string SocketScript(LocalSite site) => $$"""
        new Promise(done => {
          const socket = new WebSocket('ws://{{site.Address}}:{{site.Port}}/ws');
          socket.onopen = () => done('open');
          socket.onerror = () => done('error');
        })
        """;

    /// <summary>A small site on one local address that remembers what was asked.</summary>
    private sealed class LocalSite : IAsyncDisposable
    {
        private readonly TcpListener listener;
        private readonly CancellationTokenSource stop = new();

        internal LocalSite(IPAddress address)
        {
            Address = address;
            listener = new TcpListener(address, 0);
            listener.Start();
            _ = Task.Run(async () =>
            {
                while (true) _ = AnswerAsync(await listener.AcceptTcpClientAsync(stop.Token));
            });
        }

        internal IPAddress Address { get; }

        internal int Port => ((IPEndPoint)listener.LocalEndpoint).Port;

        internal ConcurrentDictionary<string, string> Pages { get; } = new(StringComparer.Ordinal);

        internal ConcurrentDictionary<string, string> Redirects { get; } = new(StringComparer.Ordinal);

        internal ConcurrentQueue<string> Seen { get; } = new();

        internal ConcurrentQueue<string> Heads { get; } = new();

        internal string Url(string path) => $"http://{Address}:{Port}{path}";

        public ValueTask DisposeAsync()
        {
            stop.Cancel();
            listener.Stop();
            return ValueTask.CompletedTask;
        }

        [System.Diagnostics.CodeAnalysis.SuppressMessage("Security", "CA5350:Do Not Use Weak Cryptographic Algorithms", Justification = "The WebSocket handshake asks for SHA-1.")]
        private async Task AnswerAsync(TcpClient client)
        {
            try
            {
                using TcpClient _ = client;
                Seen.Enqueue("connection");   // also one that says nothing the site understands
                NetworkStream stream = client.GetStream();
                StringBuilder head = new();
                byte[] one = new byte[1];
                while (!head.ToString().EndsWith("\r\n\r\n", StringComparison.Ordinal) && await stream.ReadAsync(one, stop.Token) == 1) head.Append((char)one[0]);
                string[] lines = head.ToString().Split("\r\n");
                string path = lines[0].Split(' ').ElementAtOrDefault(1) ?? string.Empty;
                Seen.Enqueue(string.Join(' ', lines[0].Split(' ').Take(2)));
                Heads.Enqueue(head.ToString());
                string Value(string name) => lines.FirstOrDefault(l => l.StartsWith(name + ":", StringComparison.OrdinalIgnoreCase))?[(name.Length + 1)..].Trim() ?? string.Empty;
                string answer;
                if (path == "/ws")
                {
                    string key = Convert.ToBase64String(SHA1.HashData(Encoding.ASCII.GetBytes(Value("Sec-WebSocket-Key") + "258EAFA5-E914-47DA-95CA-C5AB0DC85B11")));
                    answer = $"HTTP/1.1 101 Switching Protocols\r\nUpgrade: websocket\r\nConnection: Upgrade\r\nSec-WebSocket-Accept: {key}\r\n\r\n";
                }
                else if (Redirects.TryGetValue(path, out string? to))
                {
                    answer = $"HTTP/1.1 302 Found\r\nLocation: {to}\r\nContent-Length: 0\r\nConnection: close\r\n\r\n";
                }
                else
                {
                    string page = path == "/echo-length" ? await LengthAsync(stream, int.Parse(Value("Content-Length"), System.Globalization.CultureInfo.InvariantCulture))
                        : Pages.GetValueOrDefault(path, "nothing here");
                    answer = $"HTTP/1.1 200 OK\r\nContent-Type: text/html\r\nContent-Length: {page.Length}\r\nConnection: close\r\n\r\n{page}";
                }

                await stream.WriteAsync(Encoding.ASCII.GetBytes(answer), stop.Token);
                if (path == "/ws") await stream.ReadExactlyAsync(one, stop.Token);
            }
            catch (Exception ex) when (ex is IOException or SocketException or OperationCanceledException)
            {
                // the browser went away
            }
        }

        private async Task<string> LengthAsync(NetworkStream stream, int length)
        {
            byte[] body = new byte[length];
            await stream.ReadExactlyAsync(body, stop.Token);
            return length.ToString(System.Globalization.CultureInfo.InvariantCulture);
        }
    }
}
