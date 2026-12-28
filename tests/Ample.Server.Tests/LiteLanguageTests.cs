using System.Net;
using System.Net.Http.Json;
using System.Net.WebSockets;
using System.Text;
using System.Text.Json;
using Ample.Audio.IO;
using Ample.Server.Lite;
using Ample.Storage.Projects;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;

namespace Ample.Server.Tests;

/// <summary>The language tooling of Lite: the language server over the files the page sends, and the component checks with the files in the body. plan/lite/PLAN.md, D5 and D6.</summary>
public sealed class LiteLanguageTests : IAsyncLifetime, IDisposable
{
    private const string UpComponent = """
        ample 1
        component koda.notes.up version 1.0.0 current {
          id "demo.koda.test.up"
          input source: Notes
          output notes: Notes
          process {
            emit source |> transpose(12)
          }
        }
        """;

    private const string UsingSong = """
        composition "t" { ample 1  tempo 120  master-seed 1 }
        import "components/up.amplec"

        midi-clip m at 1 for 1 {
          notes 1:0:1:60:100
        }

        koda.notes.up higher at 1 for 1 {
          from m.notes -> source
        }
        """;

    private const string CallingComponent = """
        ample 1
        import "components/up.amplec"

        component koda.notes.twice version 1.0.0 current {
          id "demo.koda.test.twice"
          input source: Notes
          output notes: Notes
          process {
            emit source |> merge(koda.notes.up(source))
          }
        }
        """;

    private string folder = string.Empty;
    private RunningServer server = null!;
    private HttpClient http = null!;

    public async Task InitializeAsync()
    {
        folder = Path.Combine(Path.GetTempPath(), "ample-litelang-" + Guid.NewGuid().ToString("N"));
        using (OpenProject p = await ProjectStore.CreateAsync(new PhysicalFileSystem(), new SystemClock(), new GuidV7Generator(), folder, "demo", null, CancellationToken.None))
        {
        }

        server = await AmpleServer.StartAsync(new ServerOptions(folder, FindAmpleRoot(), LibraryHome: folder + "-library"));
        http = new HttpClient { BaseAddress = new Uri(server.Url) };
        http.DefaultRequestHeaders.Add("X-Ample-Token", server.Token);
    }

    public void Dispose() => http?.Dispose();

    public async Task DisposeAsync()
    {
        Dispose();
        await server.DisposeAsync();
        foreach (string path in new[] { folder, folder + "-library" })
        {
            try
            {
                Directory.Delete(path, true);
            }
            catch (IOException)
            {
            }
            catch (UnauthorizedAccessException)
            {
            }
        }
    }

    private static string FindAmpleRoot()
    {
        return global::Ample.Testing.RepoRoot.Folder;
    }

    private Uri SocketUrl => new(server.Url.Replace("http", "ws", StringComparison.Ordinal) + "/lsp/remix");

    private static async Task Send(ClientWebSocket socket, object message) => await socket.SendAsync(Encoding.UTF8.GetBytes(JsonSerializer.Serialize(message)), WebSocketMessageType.Text, true, CancellationToken.None);

    private static async Task<JsonElement> Read(ClientWebSocket socket)
    {
        byte[] buffer = new byte[1 << 20];
        using CancellationTokenSource limit = new(TimeSpan.FromSeconds(20));
        WebSocketReceiveResult r = await socket.ReceiveAsync(buffer, limit.Token);
        return JsonDocument.Parse(Encoding.UTF8.GetString(buffer, 0, r.Count)).RootElement.Clone();
    }

    /// <summary>Opens the socket, sends the snapshot of the files (when given) and opens the song; returns the diagnostics that come back.</summary>
    private async Task<(ClientWebSocket Socket, JsonElement Diagnostics)> OpenSong(bool sendFiles)
    {
        ClientWebSocket socket = new();
        socket.Options.SetRequestHeader("X-Ample-Token", server.Token);
        await socket.ConnectAsync(SocketUrl, CancellationToken.None);
        await Send(socket, new { jsonrpc = "2.0", id = 1, method = "initialize", @params = new { capabilities = new { } } });
        await Read(socket);
        if (sendFiles) await Send(socket, new { jsonrpc = "2.0", method = "ample/lite/files", @params = new { files = new[] { new { path = "components/up.amplec", text = UpComponent } } } });
        await Send(socket, new { jsonrpc = "2.0", method = "textDocument/didOpen", @params = new { textDocument = new { uri = "lite:///song.amplet", languageId = "amplet", version = 1, text = UsingSong } } });
        for (; ; )
        {
            JsonElement message = await Read(socket);
            if (message.TryGetProperty("method", out JsonElement method) && method.GetString() == "textDocument/publishDiagnostics") return (socket, message.GetProperty("params").GetProperty("diagnostics"));
        }
    }

    [Fact]
    public async Task The_language_server_of_lite_reads_the_components_the_page_sent()
    {
        (ClientWebSocket socket, JsonElement diagnostics) = await OpenSong(true);
        using (socket)
        {
            Assert.DoesNotContain(diagnostics.EnumerateArray(), d => d.GetProperty("severity").GetInt32() == 1);
            await Send(socket, new { jsonrpc = "2.0", id = 2, method = "textDocument/hover", @params = new { textDocument = new { uri = "lite:///song.amplet" }, position = new { line = 7, character = 5 } } });
            for (; ; )
            {
                JsonElement message = await Read(socket);
                if (message.TryGetProperty("id", out JsonElement id) && id.GetInt32() == 2)
                {
                    Assert.False(message.TryGetProperty("error", out _));   // answered (a hover text or nothing), not refused
                    break;
                }
            }
        }
    }

    [Fact]
    public async Task Without_the_files_the_import_cannot_be_found_and_no_file_of_the_server_is_read_instead()
    {
        (ClientWebSocket socket, JsonElement diagnostics) = await OpenSong(false);
        using (socket) Assert.Contains(diagnostics.EnumerateArray(), d => d.GetProperty("code").GetString() == "AMP2216");
    }

    [Fact]
    public async Task The_language_socket_needs_the_token()
    {
        using ClientWebSocket anonymous = new();
        await Assert.ThrowsAnyAsync<Exception>(() => anonymous.ConnectAsync(SocketUrl, CancellationToken.None));
    }

    [Fact]
    public async Task The_component_checks_of_lite_use_the_files_in_the_body()
    {
        using HttpResponseMessage with = await http.PostAsJsonAsync("/api/remix/components/check", new { files = new[] { new { path = "components/up.amplec", text = UpComponent } }, text = CallingComponent });
        JsonElement diagnostics = (await with.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("diagnostics");
        Assert.DoesNotContain(diagnostics.EnumerateArray(), d => d.GetProperty("severity").GetInt32() == 1);
        using HttpResponseMessage without = await http.PostAsJsonAsync("/api/remix/components/check", new { files = Array.Empty<object>(), text = CallingComponent });
        JsonElement missing = (await without.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("diagnostics");
        Assert.Contains(missing.EnumerateArray(), d => d.GetProperty("code").GetString() == "AMP2248");   // the called component is not in sight
        using HttpResponseMessage escape = await http.PostAsJsonAsync("/api/remix/components/check", new { files = new[] { new { path = "../up.amplec", text = UpComponent } }, text = CallingComponent });
        JsonElement stillMissing = (await escape.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("diagnostics");
        Assert.Contains(stillMissing.EnumerateArray(), d => d.GetProperty("code").GetString() == "AMP2248");
        using HttpResponseMessage complete = await http.PostAsJsonAsync("/api/remix/components/complete", new { files = Array.Empty<object>(), text = "component koda.x.y version 1.0.0 {\n  #[", line = 1, character = 4 });
        Assert.Equal(HttpStatusCode.OK, complete.StatusCode);
        JsonElement items = (await complete.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("items");
        Assert.True(items.GetArrayLength() > 0);
    }

    private static readonly string[] AskedBlocks = ["high", "theme", "nobody"];

    private const string ChainSong = """
        composition "demo" { ample 1  tempo 100  master-seed 1 }

        midi-clip theme {
          melody "c4:1 d4:1 e4:1 g4:1"
          bars 1
        }

        midi-clip high at 1 for auto {
          notes theme.notes |> transpose(+12) |> repeat(2)
        }
        """;

    [Fact]
    public async Task The_note_origins_of_lite_come_from_the_song_the_page_sends()
    {
        using HttpResponseMessage response = await http.PostAsJsonAsync("/api/remix/notes/origins", new { files = Array.Empty<object>(), text = ChainSong, blocks = AskedBlocks });
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        JsonElement origins = (await response.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("origins");
        static string Show(JsonElement o) => $"{o.GetProperty("source").GetString()}#{o.GetProperty("index").GetInt32()}@{o.GetProperty("lap").GetInt32()}:{o.GetProperty("pitch").GetInt32()}";
        Assert.Equal(
            ["theme#0@0:72", "theme#1@0:74", "theme#2@0:76", "theme#3@0:79", "theme#0@1:72", "theme#1@1:74", "theme#2@1:76", "theme#3@1:79"],
            [.. origins.GetProperty("high").EnumerateArray().Select(Show)]);
        Assert.False(origins.TryGetProperty("theme", out _), "a clip that is not a chain is not listed");
        Assert.False(origins.TryGetProperty("nobody", out _), "a name that is not a clip is not an error");
        Assert.Equal(4_000_000, origins.GetProperty("high")[4].GetProperty("at").GetInt64());   // micro-beats from the start of the clip
    }

    [Fact]
    public async Task The_note_origins_of_lite_work_out_at_most_twelve_clips_per_request()
    {
        string many = ChainSong + string.Concat(Enumerable.Range(0, 14).Select(i => "\nmidi-clip c" + i + " at 1 for auto {\n  notes theme.notes |> transpose(" + (i + 1) + ")\n}\n"));
        using HttpResponseMessage response = await http.PostAsJsonAsync("/api/remix/notes/origins", new { files = Array.Empty<object>(), text = many, blocks = Enumerable.Range(0, 14).Select(i => $"c{i}").ToArray() });
        JsonElement origins = (await response.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("origins");
        Assert.Equal(12, origins.EnumerateObject().Count());
    }

    // two loops of 9,000 turns in each other: hours of work, which limits.fuel lets a song ask for
    private const string EndlessSong = """
        composition "demo" { ample 4  tempo 100  master-seed 1 }
        settings {
          limits.fuel 100000000
        }
        helper work(Notes s) -> Notes {
          var x = 0
          for i in 0..9000 {
            for j in 0..9000 {
              x = x + 1
            }
          }
          return s
        }
        midi-clip theme at 1 for 1 {
          notes 1:0:1:60:100
        }
        midi-clip slow at 1 for auto {
          notes theme.notes |> work()
        }
        """;

    private static readonly string[] SlowBlock = ["slow"];

    [Fact]
    [Trait("Speed", "Slow")]
    public async Task An_endless_song_is_stopped_and_leaves_the_checks_free_for_the_next()
    {
        using HttpResponseMessage response = await http.PostAsJsonAsync("/api/remix/notes/origins", new { files = Array.Empty<object>(), text = EndlessSong, blocks = SlowBlock });
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Empty((await response.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("origins").EnumerateObject());
        await The_note_origins_of_lite_come_from_the_song_the_page_sends();
    }

    // issues 3266, 3267: each of these ended the whole server, for everybody on it
    [Theory]
    [InlineData("sections")]
    [InlineData("chain")]
    [InlineData("calls")]
    public async Task A_text_that_is_nested_without_end_is_answered_and_the_server_stays(string shape)
    {
        const string head = "composition \"t\" { ample 4  tempo 120  master-seed 1 }\n";
        string text = shape switch
        {
            "sections" => head + "synth s at 1 for 1 {\n  " + string.Concat(Enumerable.Repeat("a {", 20_000)),
            "chain" => head + string.Concat(Enumerable.Range(0, 5000).Select(i => $"midi-clip b{i} at 1 for 1 {{\n  notes b{i + 1}.notes |> transpose(0st)\n}}\n")),
            _ => "component koda.notes.a version 1.0.0 {\n  input source: Notes\n  output notes: Notes\n  process {\n    emit "
                + string.Concat(Enumerable.Repeat("koda.notes.a(", 6000)) + "source" + new string(')', 6000) + "\n  }\n}\n",
        };
        foreach (string route in new[] { "components/check", "components/complete", "notes/origins" })
        {
            using HttpResponseMessage response = await http.PostAsJsonAsync(
                "/api/remix/" + route, new { files = Array.Empty<object>(), text, line = 0, character = 0, blocks = SlowBlock });
            Assert.True(response.StatusCode is HttpStatusCode.OK or HttpStatusCode.RequestEntityTooLarge, $"{route}: {response.StatusCode}");
        }

        await The_note_origins_of_lite_come_from_the_song_the_page_sends();
    }

    [Fact]
    public async Task A_text_that_takes_too_long_to_read_is_refused_with_a_reason()
    {
        WebApplicationBuilder builder = WebApplication.CreateSlimBuilder();
        builder.WebHost.UseUrls("http://127.0.0.1:0");
        await using WebApplication app = builder.Build();
        long looks = 0, late = long.MaxValue;   // a clock that stands still, and jumps an hour at one of its readings
        LiteChecks turns = new(LiteLimits.Default, () => ++looks > late ? System.Diagnostics.Stopwatch.Frequency * 3600 : 0);
        LiteLanguage.Map(app, Ample.Docs.SpecRoot.At(FindAmpleRoot()).LoadSpecData(), turns: turns);
        await app.StartAsync();
        using HttpClient own = new() { BaseAddress = new Uri(app.Urls.First()) };
        string text = "composition \"t\" { ample 4  tempo 120  master-seed 1 }\nmidi-clip theme at 1 for 1 {\n  notes 1:0:1:60:100\n}\n"
            + "midi-clip slow at 1 for 1 {\n  notes c0.notes |> transpose(+12st)\n}\n"
            + string.Concat(Enumerable.Range(0, 200).Select(i => $"midi-clip c{i} at 1 for 1 {{\n  notes {(i < 199 ? $"c{i + 1}" : "theme")}.notes |> transpose(0st) |> transpose(0st)\n}}\n"));
        async Task<(HttpStatusCode Status, JsonElement Answer)> Ask(long jump)
        {
            (looks, late) = (0, jump);
            using HttpResponseMessage response = await own.PostAsJsonAsync("/api/remix/notes/origins", new { files = Array.Empty<object>(), text, blocks = SlowBlock });
            return (response.StatusCode, await response.Content.ReadFromJsonAsync<JsonElement>());
        }

        (HttpStatusCode status, JsonElement whole) = await Ask(long.MaxValue);
        Assert.Equal(HttpStatusCode.OK, status);
        Assert.True(whole.GetProperty("origins").TryGetProperty("slow", out _));

        // the last looks of the check are in the notes that are worked out after the parser, which tells such a stop in its own diagnostics
        long all = looks;
        JsonElement? refused = null;
        for (long jump = all - 1; jump > all / 2 && refused is null; jump--)
        {
            (status, JsonElement answer) = await Ask(jump);
            if (status == HttpStatusCode.OK) continue;
            Assert.Equal(HttpStatusCode.RequestEntityTooLarge, status);
            refused = answer.GetProperty("error");
        }

        Assert.Equal("AMPL950", refused?.GetProperty("code").GetString());
        Assert.Contains("not read further", refused?.GetProperty("message").GetString(), StringComparison.Ordinal);
    }

    [Fact]
    public async Task A_song_text_keeps_to_the_size_of_a_text_file()
    {
        string text = new('#', (512 * 1024) + 1);
        foreach (string route in new[] { "components/check", "components/complete", "notes/origins" })
        {
            using HttpResponseMessage response = await http.PostAsJsonAsync("/api/remix/" + route, new { files = Array.Empty<object>(), text, line = 0, character = 0, blocks = SlowBlock });
            Assert.Equal(HttpStatusCode.RequestEntityTooLarge, response.StatusCode);
            Assert.Equal("AMPL905", (await response.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("error").GetProperty("code").GetString());
        }
    }
}
