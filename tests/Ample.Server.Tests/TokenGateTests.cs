using System.Collections.Concurrent;
using System.Net;
using System.Net.Sockets;
using System.Net.WebSockets;
using System.Reflection;
using System.Text;
using System.Text.RegularExpressions;
using Ample.Audio.IO;
using Ample.Storage.Projects;

namespace Ample.Server.Tests;

/// <summary>
/// Every route needs the token, however its address is spelled (security finding 145). Routing ignores the case of a path, and the gate compared it with
/// the case, so <c>/API/doc</c> and <c>/LSP</c> reached the handlers with no token and no sign-in.
/// </summary>
public sealed class TokenGateTests : IDisposable
{
    private readonly string folder = Path.Combine(Path.GetTempPath(), "ample-token-gate-" + Guid.NewGuid().ToString("N"));

    /// <summary>The spellings of one address: as declared, all capitals, only the first part in capitals, every other letter, and one letter percent-encoded.</summary>
    private static readonly Func<string, string>[] Spellings =
    [
        p => p,
        p => p.ToUpperInvariant(),
        p => Regex.Replace(p, "^/[a-z]+", m => m.Value.ToUpperInvariant()),
        p => string.Concat(p.Select((c, i) => i % 2 == 0 ? char.ToUpperInvariant(c) : c)),
        p => "/" + Uri.HexEscape(char.ToUpperInvariant(p[1])) + p[2..],
    ];

    public void Dispose()
    {
        foreach (string path in new[] { folder, folder + "-library" })
        {
            try { Directory.Delete(path, true); } catch (IOException) { }
        }
    }

    private async Task<RunningServer> StartAsync(bool login = false, bool liteOnly = false)
    {
        using (OpenProject p = await ProjectStore.CreateAsync(new PhysicalFileSystem(), new SystemClock(), new GuidV7Generator(), folder, "demo", null, CancellationToken.None))
        {
        }

        await File.WriteAllTextAsync(Path.Combine(folder, "song.amplet"), "project demo\n");
        if (login) AuthService.SetPassword(folder + "-library", "koda", "a-long-password");
        ServerOptions options = new(folder, global::Ample.Testing.RepoRoot.Folder, LibraryHome: folder + "-library") { Login = login, LiteOnly = liteOnly };
        return await AmpleServer.StartAsync(options);
    }

    private static async Task<HttpStatusCode> StatusAsync(HttpClient http, string method, string path, params (string Name, string Value)[] headers)
    {
        using HttpRequestMessage request = new(new HttpMethod(method), path);
        foreach ((string name, string value) in headers) request.Headers.Add(name, value);
        using HttpResponseMessage answer = await http.SendAsync(request, HttpCompletionOption.ResponseHeadersRead);   // the event stream never ends
        return answer.StatusCode;
    }

    /// <summary>Stops at the first route that answers: when the gate is broken, the handlers behind it must not all run.</summary>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task Every_route_of_the_catalogue_refuses_a_request_without_a_token_in_every_spelling(bool login)
    {
        await using RunningServer server = await StartAsync(login);
        using HttpClient http = new() { BaseAddress = new Uri(server.Url) };
        (string Method, string Path)[] routes =
        [
            ("GET", "/api/doc"),
            ("GET", "/lsp"),
            ("GET", "/lsp/remix"),
            .. Routes.Catalog.Where(o => o.Path != "/api/ping").Select(o => (o.Method, Regex.Replace(o.Path, @"\{[^}]*\}", "x"))),
        ];
        Assert.True(routes.Length > 100, $"only {routes.Length} routes");
        foreach (Func<string, string> spell in Spellings)
        {
            foreach ((string method, string path) in routes)
            {
                HttpStatusCode status = await StatusAsync(http, method, spell(path));
                Assert.True(status == HttpStatusCode.Unauthorized, $"{method} {spell(path)} without a token: {(int)status}");
            }
        }
    }

    /// <summary>Forms a client library cleans up before it sends them, so they go over a plain socket: none may reach a handler.</summary>
    [Theory]
    [InlineData("//api/project")]
    [InlineData("//API/project")]
    [InlineData("/./API/project")]
    [InlineData("/x/../API/project")]
    [InlineData("/%2e%2e/API/project")]
    [InlineData("/x/%2E%2E/%41PI/project")]
    [InlineData("/%61pi/project")]
    [InlineData("/%41PI/project")]
    [InlineData("/%2541PI/project")]
    [InlineData("/API%2Fproject")]
    [InlineData("/API/project/")]
    [InlineData("/API;x/project")]
    [InlineData("\\API\\project")]
    [InlineData("http://localhost/API/project")]
    public async Task A_raw_path_reaches_no_handler_without_a_token(string target)
    {
        await using RunningServer server = await StartAsync();
        using TcpClient client = new();
        await client.ConnectAsync(IPAddress.Loopback, new Uri(server.Url).Port);
        await using NetworkStream stream = client.GetStream();
        await stream.WriteAsync(Encoding.ASCII.GetBytes($"GET {target} HTTP/1.1\r\nHost: localhost\r\nConnection: close\r\n\r\n"));
        using StreamReader reader = new(stream);
        string answer = await reader.ReadToEndAsync();
        Assert.Matches("^HTTP/1.1 (400|401|404) ", answer);
        Assert.DoesNotContain("masterSeed", answer, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public async Task The_language_server_opens_no_socket_without_a_token_in_any_spelling()
    {
        await using RunningServer server = await StartAsync();
        foreach (string path in new[] { "/lsp", "/LSP", "/Lsp", "/LSP/remix" })
        {
            using ClientWebSocket socket = new();
            Uri address = new(server.Url.Replace("http://", "ws://", StringComparison.Ordinal) + path);
            await Assert.ThrowsAsync<WebSocketException>(() => socket.ConnectAsync(address, CancellationToken.None));
        }
    }

    [Fact]
    public async Task A_right_token_opens_a_route_in_any_spelling_and_only_the_exact_ping_is_public()
    {
        await using RunningServer server = await StartAsync();
        using HttpClient http = new() { BaseAddress = new Uri(server.Url) };
        foreach (string path in new[] { "/api/project", "/API/project", "/Api/Project" })
        {
            Assert.Equal(HttpStatusCode.OK, await StatusAsync(http, "GET", path, ("X-Ample-Token", server.Token)));
            Assert.Equal(HttpStatusCode.Unauthorized, await StatusAsync(http, "GET", path, ("X-Ample-Token", "wrong")));
        }

        Assert.Equal(HttpStatusCode.OK, await StatusAsync(http, "GET", "/api/ping"));
        Assert.Equal(HttpStatusCode.Unauthorized, await StatusAsync(http, "GET", "/API/ping"));
    }

    [Fact]
    public async Task The_token_of_an_assistant_task_opens_no_other_route_in_any_spelling()
    {
        AiTask task = new() { Request = new AiTaskRequest("comment", "file", "x", "song.amplet", "song.amplet", null, null, null, null), Workspace = folder + "-library" };
        FieldInfo field = typeof(AiService).GetField("ContextTokens", BindingFlags.NonPublic | BindingFlags.Static)!;
        ConcurrentDictionary<string, AiTask> tokens = (ConcurrentDictionary<string, AiTask>)field.GetValue(null)!;
        tokens[task.ContextToken] = task;
        try
        {
            await using RunningServer server = await StartAsync();
            using HttpClient http = new() { BaseAddress = new Uri(server.Url) };
            foreach (string path in new[] { "/api/doc", "/API/doc", "/API/AI/tasks", "/api/ai/CONTEXTS", "/LSP" })
            {
                Assert.Equal(HttpStatusCode.Unauthorized, await StatusAsync(http, "GET", path, ("X-Ample-Context", task.ContextToken)));
            }

            Assert.NotEqual(HttpStatusCode.Unauthorized, await StatusAsync(http, "GET", "/api/ai/context/nothing", ("X-Ample-Context", task.ContextToken)));
        }
        finally
        {
            tokens.TryRemove(task.ContextToken, out _);
        }
    }

    [Fact]
    public async Task The_public_Lite_has_no_route_of_the_studio_in_any_spelling()
    {
        await using RunningServer server = await StartAsync(liteOnly: true);
        using HttpClient http = new() { BaseAddress = new Uri(server.Url) };
        Assert.Equal(HttpStatusCode.OK, await StatusAsync(http, "GET", "/api/remix/limits"));
        foreach (Func<string, string> spell in Spellings)
        {
            foreach (ApiOperation o in Routes.Catalog.Where(o => !o.Path.StartsWith("/api/remix", StringComparison.Ordinal)))
            {
                string path = spell(Regex.Replace(o.Path, @"\{[^}]*\}", "x"));
                HttpStatusCode status = await StatusAsync(http, o.Method, path);
                Assert.True(status == HttpStatusCode.NotFound, $"{o.Method} {path} on the public Lite: {(int)status}");
            }
        }
    }

    /// <summary>Security finding 254: the browser sends the cookies of 127.0.0.1 to every port, so the cookie of the page must not open the API.</summary>
    [Fact]
    public async Task The_cookie_of_the_page_holds_a_key_that_opens_the_event_stream_and_nothing_else()
    {
        await using RunningServer server = await StartAsync();
        using HttpClient http = new() { BaseAddress = new Uri(server.Url) };
        using HttpRequestMessage first = new(HttpMethod.Get, "/api/health");
        first.Headers.Add("X-Ample-Token", server.Token);
        using HttpResponseMessage answer = await http.SendAsync(first);
        string cookie = Assert.Single(answer.Headers.GetValues("Set-Cookie"), c => c.StartsWith(StreamCookie.Prefix, StringComparison.Ordinal));
        Assert.DoesNotContain(server.Token, cookie, StringComparison.Ordinal);
        Assert.Contains("httponly", cookie, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("secure", cookie.Replace("httponly", "", StringComparison.OrdinalIgnoreCase), StringComparison.OrdinalIgnoreCase);   // plain http: no Secure flag
        using HttpRequestMessage behindProxy = new(HttpMethod.Get, "/api/health");
        behindProxy.Headers.Add("X-Ample-Token", server.Token);
        behindProxy.Headers.Add("X-Forwarded-Proto", "https");
        using HttpResponseMessage proxied = await http.SendAsync(behindProxy);
        Assert.Contains("; secure", Assert.Single(proxied.Headers.GetValues("Set-Cookie")), StringComparison.OrdinalIgnoreCase);
        string pair = cookie.Split(';')[0];

        Assert.Equal(HttpStatusCode.Unauthorized, await StatusAsync(http, "GET", "/api/project", ("Cookie", pair)));
        Assert.Equal(HttpStatusCode.Unauthorized, await StatusAsync(http, "GET", "/api/docs", ("Cookie", pair)));
        Assert.Equal(HttpStatusCode.OK, await StatusAsync(http, "GET", "/api/events", ("Cookie", pair)));
    }
}
