using System.Net.WebSockets;
using System.Text;
using System.Text.Json;
using Ample.Language;
using Ample.Server.Lite;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;

namespace Ample.Server.Tests;

/// <summary>Security finding 230: the project texts that the language connections of Remix keep have a total per connection, per client and for the server, and all of it is given back.</summary>
public sealed class LiteTextMemoryTests
{
    private const long Megabyte = 1024 * 1024;
    private static readonly TimeSpan Patience = TimeSpan.FromSeconds(30);   // only so that a broken test ends
    private static readonly string Part = new('x', 1000);
    private static readonly long One = LiteTextMemory.CostOf("a", Part);

    [Fact]
    public void A_connection_keeps_to_its_total_and_a_replaced_or_removed_text_makes_room()
    {
        LiteTextMemory memory = new(new LiteLimits(MaxProjectBytes: 2 * One));
        using LiteTextMemory.Share share = memory.Open(["c:1", "ip:1"]);
        Assert.True(share.Put("a", Part));
        Assert.True(share.Put("b", Part));   // exactly full
        Assert.False(share.Put("c", string.Empty));
        Assert.True(share.Put("a", Part));   // the same again is no more
        Assert.False(share.Put("a", Part + "x"));
        Assert.Equal(2 * One, memory.Total);   // a refusal changes nothing
        Assert.True(share.Put("a", "short"));
        Assert.True(share.Put("c", "short"));
        share.Remove("b");
        share.Remove("never there");
        Assert.True(share.Put("d", "short"));
        share.Clear();
        Assert.Equal(0, memory.Total);
        Assert.True(share.Put("a", Part + Part[..500]));
    }

    [Fact]
    public void The_connections_of_one_client_and_of_the_server_share_a_total()
    {
        string half = new('x', (int)(Megabyte / 4));   // half a megabyte in memory, and a little
        LiteTextMemory memory = new(new LiteLimits(LanguageClientMegabytes: 1, LanguageServerMegabytes: 2));
        using LiteTextMemory.Share one = memory.Open(["c:1", "ip:1"]), same = memory.Open(["c:1", "ip:2"]), near = memory.Open(["c:2", "ip:1"]);
        Assert.True(one.Put("a", half));
        Assert.False(same.Put("a", half));   // the same browser
        Assert.False(near.Put("a", half));   // the same address
        List<LiteTextMemory.Share> others = [.. Enumerable.Range(10, 4).Select(i => memory.Open([$"c:{i}", $"ip:{i}"]))];
        Assert.Equal([true, true, false, false], others.Select(o => o.Put("a", half)));
        one.Dispose();
        Assert.True(near.Put("a", half));
        others.ForEach(o => o.Dispose());
        near.Dispose();
        Assert.Equal(0, memory.Total);
        Assert.False(near.Put("late", "x"));   // a message that was still on its way when the connection ended
        Assert.Equal(0, memory.Total);
    }

    [Fact]
    public async Task Texts_that_come_at_the_same_moment_never_pass_the_total_together()
    {
        const int Threads = 8, Each = 200;
        string part = new('x', 5000);
        LiteTextMemory memory = new(new LiteLimits(LanguageClientMegabytes: 1, LanguageServerMegabytes: 1));
        long cost = LiteTextMemory.CostOf("000", part);
        LiteTextMemory.Share[] shares = [.. Enumerable.Range(0, Threads).Select(i => memory.Open([$"c:{i}", "ip:1"]))];
        using Barrier start = new(Threads);
        int[] kept = await Task.WhenAll(shares.Select(share => Task.Factory.StartNew(
            () =>
            {
                Assert.True(start.SignalAndWait(Patience));
                return Enumerable.Range(0, Each).Count(i => share.Put(i.ToString("000", System.Globalization.CultureInfo.InvariantCulture), part));
            },
            CancellationToken.None, TaskCreationOptions.LongRunning, TaskScheduler.Default)));
        Assert.Equal(Megabyte / cost, kept.Sum());
        Assert.Equal(kept.Sum() * cost, memory.Total);
        foreach (LiteTextMemory.Share share in shares) share.Dispose();
        Assert.Equal(0, memory.Total);
    }
}

/// <summary>The same finding through a real connection: what does not fit the project total is not kept for the language server.</summary>
public sealed class LiteLanguageMemoryTests : IAsyncLifetime
{
    private const string Component =
        "ample 1\ncomponent koda.notes.up version 1.0.0 current {\n  id \"demo.koda.test.up\"\n  input source: Notes\n  output notes: Notes\n"
        + "  process {\n    emit source |> transpose(12)\n  }\n}\n";

    private const string Song =
        "composition \"t\" { ample 1  tempo 120  master-seed 1 }\nimport \"components/up.amplec\"\n\nmidi-clip m at 1 for 1 {\n  notes 1:0:1:60:100\n}\n\n"
        + "koda.notes.up higher at 1 for 1 {\n  from m.notes -> source\n}\n";

    private WebApplication app = null!;

    public async Task InitializeAsync()
    {
        WebApplicationBuilder builder = WebApplication.CreateSlimBuilder();
        builder.WebHost.UseUrls("http://127.0.0.1:0");
        app = builder.Build();
        app.UseWebSockets();
        string spec = Path.Combine(global::Ample.Testing.RepoRoot.Folder, "spec");
        SpecData data = SpecData.FromFiles(
            Directory.GetFiles(spec, "*.json", SearchOption.AllDirectories).ToDictionary(f => Path.GetRelativePath(spec, f).Replace('\\', '/'), File.ReadAllText));
        LiteLanguage.Map(app, data, new LiteLimits(MaxProjectBytes: 100_000));
        await app.StartAsync();
    }

    public async Task DisposeAsync() => await app.DisposeAsync();

    private static Task SendAsync(ClientWebSocket socket, string method, object body) =>
        socket.SendAsync(JsonSerializer.SerializeToUtf8Bytes(new { jsonrpc = "2.0", method, @params = body }), WebSocketMessageType.Text, true, CancellationToken.None);

    private static object Text(string path, int length) => new { path, text = new string('#', length) };

    // whether the component that came last is one the language server can read
    private static async Task<bool> FoundAsync(ClientWebSocket socket, int version)
    {
        object document = new { uri = $"lite:///song{version}.amplet", languageId = "amplet", version, text = Song };
        await SendAsync(socket, "textDocument/didOpen", new { textDocument = document });
        byte[] buffer = new byte[1 << 20];
        using CancellationTokenSource limit = new(TimeSpan.FromSeconds(30));
        for (; ; )
        {
            WebSocketReceiveResult r = await socket.ReceiveAsync(buffer, limit.Token);
            JsonElement message = JsonDocument.Parse(Encoding.UTF8.GetString(buffer, 0, r.Count)).RootElement;
            if (!message.TryGetProperty("params", out JsonElement p) || !p.TryGetProperty("diagnostics", out JsonElement list)) continue;
            if (p.GetProperty("uri").GetString() != $"lite:///song{version}.amplet") continue;
            return list.EnumerateArray().All(d => d.GetProperty("code").GetString() != "AMP2216");
        }
    }

    [Fact]
    public async Task What_passes_the_project_total_is_left_out_and_a_removed_file_makes_room()
    {
        using ClientWebSocket socket = new();
        await socket.ConnectAsync(new Uri(app.Urls.First().Replace("http", "ws", StringComparison.Ordinal) + "/lsp/remix"), CancellationToken.None);
        await socket.SendAsync("""{"jsonrpc":"2.0","id":1,"method":"initialize","params":{"capabilities":{}}}"""u8.ToArray(), WebSocketMessageType.Text, true, CancellationToken.None);
        object up = new { path = "components/up.amplec", text = Component };
        // four texts of 12,000 characters are almost 97,000 bytes in memory, and one that grows takes the rest: the component does not fit beside them
        await SendAsync(socket, "ample/lite/files", new { files = Enumerable.Range(0, 4).Select(i => Text($"notes/{i}.txt", 12_000)).ToArray() });
        await SendAsync(socket, "ample/lite/file", Text("notes/0.txt", 13_400));
        await SendAsync(socket, "ample/lite/file", up);
        Assert.False(await FoundAsync(socket, 1));
        await SendAsync(socket, "ample/lite/file", new { path = "notes/1.txt", deleted = true });
        await SendAsync(socket, "ample/lite/file", up);
        Assert.True(await FoundAsync(socket, 2));
        // a new snapshot takes the place of all of it
        await SendAsync(socket, "ample/lite/files", new { files = new[] { Text("notes/big.txt", 45_000), up } });
        Assert.True(await FoundAsync(socket, 3));
    }
}
