using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Ample.Audio.IO;
using Ample.Storage.Projects;

namespace Ample.Server.Tests;

/// <summary>The tempo lane, the meter flags and the tempo box of the web Studio write through /api/doc/song-edits (timeline.*); the text of the song is the only thing that changes.</summary>
public sealed class TimelineEditRouteTests : IAsyncLifetime, IDisposable
{
    private const string Song = "composition \"x\" { ample 4  tempo 120  master-seed 1 }\n\nmaster out {\n}\n";

    private string folder = string.Empty;
    private RunningServer server = null!;
    private HttpClient http = null!;

    public async Task InitializeAsync()
    {
        folder = Path.Combine(Path.GetTempPath(), "ample-timeline-edit-" + Guid.NewGuid().ToString("N"));
        using (OpenProject p = await ProjectStore.CreateAsync(new PhysicalFileSystem(), new SystemClock(), new GuidV7Generator(), folder, "demo", null, CancellationToken.None))
        {
        }

        await File.WriteAllTextAsync(Path.Combine(folder, "song.amplet"), Song);
        server = await AmpleServer.StartAsync(new ServerOptions(folder, global::Ample.Testing.RepoRoot.Folder, LibraryHome: folder + "-library"));
        http = new HttpClient { BaseAddress = new Uri(server.Url) };
        http.DefaultRequestHeaders.Add("X-Ample-Token", server.Token);
    }

    public void Dispose() => http?.Dispose();

    public async Task DisposeAsync()
    {
        Dispose();
        await server.DisposeAsync();
        try
        {
            Directory.Delete(folder, true);
            Directory.Delete(folder + "-library", true);
        }
        catch (IOException)
        {
        }
    }

    [Fact]
    [Trait("Tracker", "T-21")]
    public async Task An_entry_is_added_moved_and_taken_away()
    {
        JsonElement doc = await Edited(new { type = "timeline.set", from = string.Empty, to = "tempo 140 at 17" });
        Assert.Contains("tempo 140 at 17", Text(doc), StringComparison.Ordinal);
        JsonElement entry = Assert.Single(doc.GetProperty("project").GetProperty("timeline").EnumerateArray().ToArray());
        Assert.Equal(17, entry.GetProperty("bar").GetInt32());

        doc = await Edited(new { type = "timeline.set", from = "tempo 140 at 17", to = "tempo 140 at 21 over 2" });
        Assert.Contains("tempo 140 at 21 over 2", Text(doc), StringComparison.Ordinal);

        doc = await Edited(new { type = "timeline.tempo", bar = 24.5, tempo = 133.5 });   // the later tempo is in force there
        Assert.Contains("tempo 120  tempo 133.5 at 21 over 2", Text(doc), StringComparison.Ordinal);

        doc = await Edited(new { type = "timeline.set", from = "tempo 133.5 at 21 over 2", to = string.Empty });
        Assert.Equal(Song, Text(doc));

        doc = await Edited(new { type = "timeline.meter", bar = 4, top = 3, bottom = 4 });
        Assert.Contains("meter 3/4", Text(doc), StringComparison.Ordinal);
    }

    [Fact]
    [Trait("Tracker", "T-21")]
    public async Task What_cannot_be_written_is_refused_and_the_song_stays()
    {
        foreach (object op in new object[]
        {
            new { type = "timeline.set", from = "tempo 140 at 17", to = "tempo 150 at 17" },   // not there
            new { type = "timeline.set", from = string.Empty, to = "tempo 9999 at 17" },
            new { type = "timeline.set", from = string.Empty, to = string.Empty },
            new { type = "timeline.tempo", bar = 3, tempo = "fast" },
            new { type = "timeline.meter", bar = 3, top = 4.5, bottom = 4 },
            new { type = "timeline.meter", bar = 3, top = "4", bottom = 4 },
        })
        {
            using HttpResponseMessage refused = await Send(op);
            Assert.False(refused.IsSuccessStatusCode);
            Assert.Contains("AMP5286", await refused.Content.ReadAsStringAsync(), StringComparison.Ordinal);
        }

        Assert.Equal(Song, Text(await Doc()));
    }

    private static string Text(JsonElement doc) => doc.GetProperty("text").GetString()!;

    private async Task<JsonElement> Doc()
    {
        using JsonDocument doc = JsonDocument.Parse(await http.GetStringAsync(new Uri("/api/doc?path=song.amplet", UriKind.Relative)));
        return doc.RootElement.Clone();
    }

    private async Task<HttpResponseMessage> Send(object op) =>
        await http.PostAsJsonAsync("/api/doc/song-edits", new { path = "song.amplet", baseVersion = (await Doc()).GetProperty("version").GetInt64(), ops = new[] { op } });

    private async Task<JsonElement> Edited(object op)
    {
        using HttpResponseMessage response = await Send(op);
        string body = await response.Content.ReadAsStringAsync();
        Assert.True(response.StatusCode == HttpStatusCode.OK, body);
        using JsonDocument doc = JsonDocument.Parse(body);
        return doc.RootElement.GetProperty("doc").Clone();
    }
}
