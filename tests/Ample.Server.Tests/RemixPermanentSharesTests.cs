using System.Net;
using System.Text;
using System.Text.Json;
using Ample.Audio.IO;
using Ample.Server.Lite;
using Ample.Storage.Projects;

namespace Ample.Server.Tests;

/// <summary>Permanent shares of the owner on the hosted Remix: the admin route exists only with AMPLE_REMIX_ADMIN_KEY, from this machine and with the key; its shares never expire and survive every upkeep pass.</summary>
[Collection("RemixAdminKey")]
public sealed class RemixPermanentSharesTests : IAsyncLifetime, IDisposable
{
    private const string Key = "test-admin-key-0123456789";
    private const string Id = "ABCDEF12";

    private const string Song = """
        composition "t" { ample 1  tempo 120  master-seed 1 }

        midi-clip m at 1 for 1 {
          notes 1:0:1:60:100
        }

        synth s at 1 for 1 {
          from m.notes -> notes
        }

        master out {
          from s.audio -> audio
        }
        """;

    private string folder = string.Empty;
    private string home = string.Empty;
    private string? previousKey;
    private RunningServer server = null!;
    private HttpClient http = null!;

    public async Task InitializeAsync()
    {
        previousKey = Environment.GetEnvironmentVariable("AMPLE_REMIX_ADMIN_KEY");
        folder = Path.Combine(Path.GetTempPath(), "ample-permshare-" + Guid.NewGuid().ToString("N"));
        home = folder + "-library";
        using (OpenProject p = await ProjectStore.CreateAsync(new PhysicalFileSystem(), new SystemClock(), new GuidV7Generator(), folder, "none", null, CancellationToken.None))
        {
        }

        server = await AmpleServer.StartAsync(new ServerOptions(folder, FindAmpleRoot(), LibraryHome: home) { LiteOnly = true, LiteBuildsInProcess = true });
        http = new HttpClient { BaseAddress = new Uri(server.Url) };
    }

    public void Dispose() => http?.Dispose();

    public async Task DisposeAsync()
    {
        Environment.SetEnvironmentVariable("AMPLE_REMIX_ADMIN_KEY", previousKey);
        await server.DisposeAsync();
        foreach (string path in new[] { folder, home })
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

    [Fact]
    public async Task Without_a_key_the_route_does_not_exist()
    {
        Environment.SetEnvironmentVariable("AMPLE_REMIX_ADMIN_KEY", null);
        using HttpResponseMessage answer = await Post("My song", Key);
        Assert.Equal(HttpStatusCode.NotFound, answer.StatusCode);
    }

    [Fact]
    public async Task A_wrong_key_or_none_is_a_404()
    {
        Environment.SetEnvironmentVariable("AMPLE_REMIX_ADMIN_KEY", Key);
        using HttpResponseMessage wrong = await Post("My song", "not-the-key");
        Assert.Equal(HttpStatusCode.NotFound, wrong.StatusCode);
        using HttpResponseMessage none = await Post("My song", null);
        Assert.Equal(HttpStatusCode.NotFound, none.StatusCode);
    }

    /// <summary>Security findings 52 and 180: the reverse proxy runs on this machine too, so what it passes on looked like a request of the owner.</summary>
    [Theory]
    [InlineData("X-Forwarded-For", "203.0.113.7")]
    [InlineData("X-Forwarded-For", "127.0.0.1")]
    [InlineData("X-Forwarded-Proto", "https")]
    [InlineData("x-real-ip", "203.0.113.7")]
    [InlineData("Forwarded", "for=203.0.113.7")]
    public async Task The_right_key_through_a_proxy_is_a_404_in_every_spelling_of_the_route(string header, string value)
    {
        Environment.SetEnvironmentVariable("AMPLE_REMIX_ADMIN_KEY", Key);
        foreach (string path in new[] { "/api/remix/admin/shares", "/api/remix/Admin/shares", "/API/REMIX/ADMIN/SHARES", "/api/remix/admin/shares/" })
        {
            using HttpRequestMessage request = new(HttpMethod.Post, path) { Content = new StringContent("{}", Encoding.UTF8, "application/json") };
            request.Headers.Add("X-Ample-Admin", Key);
            request.Headers.Add(header, value);
            using HttpResponseMessage answer = await http.SendAsync(request);
            Assert.Equal(HttpStatusCode.NotFound, answer.StatusCode);
        }
    }

    [Fact]
    public async Task After_ten_wrong_keys_in_a_minute_no_key_is_right_until_the_minute_is_over()
    {
        DateTime now = new(2026, 12, 23, 12, 0, 0, DateTimeKind.Utc);
        LiteAdmin admin = new(() => now);
        int right = 0;
        Task[] tries = [.. Enumerable.Range(0, 200).Select(i => Task.Run(() => { if (admin.KeyIsRight("guess-" + i, Key)) Interlocked.Increment(ref right); }))];
        await Task.WhenAll(tries);
        Assert.Equal(0, right);
        Assert.False(admin.KeyIsRight(Key, Key));
        now = now.AddSeconds(59);
        Assert.False(admin.KeyIsRight(Key, Key));
        now = now.AddSeconds(2);
        Assert.True(admin.KeyIsRight(Key, Key));
        for (int i = 0; i < LiteAdmin.WrongKeysPerMinute - 1; i++) Assert.False(admin.KeyIsRight("x", Key));
        Assert.True(admin.KeyIsRight(Key, Key));   // nine mistakes do not lock the owner out, and a right key is never counted
    }

    [Fact]
    public async Task The_right_key_from_loopback_makes_a_permanent_share_and_a_second_post_replaces_it()
    {
        Environment.SetEnvironmentVariable("AMPLE_REMIX_ADMIN_KEY", Key);
        using (HttpResponseMessage made = await Post("First", Key))
        {
            Assert.Equal(HttpStatusCode.OK, made.StatusCode);
            using JsonDocument body = JsonDocument.Parse(await made.Content.ReadAsStringAsync());
            Assert.Equal(Id, body.RootElement.GetProperty("id").GetString());
            Assert.True(body.RootElement.GetProperty("permanent").GetBoolean());
            Assert.Equal(JsonValueKind.Null, body.RootElement.GetProperty("expires").ValueKind);
            Assert.Equal("/mix/" + Id, body.RootElement.GetProperty("url").GetString());
        }

        using (JsonDocument shown = JsonDocument.Parse(await http.GetStringAsync($"/api/remix/shares/{Id}")))
        {
            Assert.True(shown.RootElement.GetProperty("permanent").GetBoolean());
            Assert.Equal(JsonValueKind.Null, shown.RootElement.GetProperty("expires").ValueKind);
            Assert.Equal("available", shown.RootElement.GetProperty("state").GetString());
            Assert.Equal("First", shown.RootElement.GetProperty("title").GetString());
        }

        using (HttpResponseMessage again = await Post("Second", Key))
        {
            Assert.Equal(HttpStatusCode.OK, again.StatusCode);
        }

        using (JsonDocument shown = JsonDocument.Parse(await http.GetStringAsync($"/api/remix/shares/{Id}")))
        {
            Assert.Equal("Second", shown.RootElement.GetProperty("title").GetString());
        }

        // no management code: the maker's route does not know it
        using StringContent manage = new(JsonSerializer.Serialize(new { code = "x", action = "delete" }), Encoding.UTF8, "application/json");
        using HttpResponseMessage managed = await http.PostAsync($"/api/remix/shares/{Id}/manage", manage);
        Assert.Equal(HttpStatusCode.NotFound, managed.StatusCode);
    }

    [Fact]
    public void The_expiry_and_upkeep_passes_keep_a_permanent_share()
    {
        DateTime clock = new(2026, 11, 1, 12, 0, 0, DateTimeKind.Utc);
        string root = Path.Combine(Path.GetTempPath(), "ample-permstore-" + Guid.NewGuid().ToString("N"));
        try
        {
            LiteShares store = new(root, new ShareLimits(64, 1024 * 1024, 1024 * 1024), () => clock);
            store.PutPermanent(Id, "Kept", "koda", string.Empty, "song.amplet", [("song.amplet", Encoding.UTF8.GetBytes(Song))]);
            clock = clock.AddDays(400);
            store.Maintain();
            Assert.Equal("available", store.Find(Id)!.Value.State);
            Assert.Null(store.Find(Id)!.Value.Share.Expires);

            // a reopened store reads the flag back
            LiteShares reopened = new(root, new ShareLimits(64, 1024 * 1024, 1024 * 1024), () => clock);
            reopened.Maintain();
            Assert.True(reopened.Find(Id)!.Value.Share.Permanent);
            Assert.Equal("available", reopened.Find(Id)!.Value.State);
        }
        finally
        {
            try
            {
                Directory.Delete(root, true);
            }
            catch (IOException)
            {
            }
        }
    }

    private async Task<HttpResponseMessage> Post(string title, string? key)
    {
        string json = JsonSerializer.Serialize(new
        {
            id = Id,
            title,
            author = "koda",
            description = "A permanent demo.",
            entry = "song.amplet",
            files = new[] { new { path = "song.amplet", text = Song } },
        });
        using HttpRequestMessage request = new(HttpMethod.Post, "/api/remix/admin/shares") { Content = new StringContent(json, Encoding.UTF8, "application/json") };
        if (key is not null) request.Headers.Add("X-Ample-Admin", key);
        return await http.SendAsync(request);
    }

    private static string FindAmpleRoot()
    {
        return global::Ample.Testing.RepoRoot.Folder;
    }
}
