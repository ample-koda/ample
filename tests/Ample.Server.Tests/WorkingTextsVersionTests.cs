using System.Net;
using System.Text;
using System.Text.Json;
using Ample.Audio.IO;
using Ample.Core.Abstractions;
using Ample.Storage.Projects;

namespace Ample.Server.Tests;

/// <summary>
/// A write of the working copy of a text file takes the version it was made for and raises the next one under the lock of the entry, as a song does (#2729, as #2731).
/// The race test places a second writer at the exact moment the old code was open, with a hook and no wait.
/// </summary>
public sealed class WorkingTextsVersionTests : IAsyncLifetime
{
    private string folder = string.Empty;
    private string library = string.Empty;
    private ProjectSession session = null!;

    public async Task InitializeAsync()
    {
        folder = Path.Combine(Path.GetTempPath(), "ample-wcver-" + Guid.NewGuid().ToString("N"));
        library = folder + "-library";
        using (await ProjectStore.CreateAsync(new PhysicalFileSystem(), new SystemClock(), new GuidV7Generator(), folder, "wcver", null, CancellationToken.None)) { }
        await File.WriteAllTextAsync(Path.Combine(folder, "notes.txt"), "on disk\n");
        string root = global::Ample.Testing.RepoRoot.Folder ?? throw new InvalidOperationException("AMPLE root not found.");
        session = await ProjectSession.OpenAsync(new ServerOptions(folder, root, LibraryHome: library), new EventBus(), CancellationToken.None);
    }

    public async Task DisposeAsync()
    {
        WorkingTexts.BeforeSetLock = null;
        await session.DisposeAsync();
        try { Directory.Delete(folder, true); } catch (IOException) { }
        try { Directory.Delete(library, true); } catch (IOException) { }
    }

    [Fact]
    public void A_write_for_the_version_that_was_read_is_taken_and_raises_the_version()
    {
        long seen = session.Texts.Get("notes.txt").Version;
        (long version, bool dirty, string _) = session.Texts.Set("notes.txt", "mine\n", seen);
        Assert.Equal(seen + 1, version);
        Assert.True(dirty);
        Assert.Equal("mine\n", session.Texts.Read("notes.txt"));
    }

    [Fact]
    public void A_write_for_an_older_version_is_refused_and_the_newer_text_stays()
    {
        long seen = session.Texts.Get("notes.txt").Version;
        session.Texts.Set("notes.txt", "first tab\n", seen);
        AmpleException refused = Assert.Throws<AmpleException>(() => session.Texts.Set("notes.txt", "stale tab\n", seen));
        Assert.Equal("AMP5280", refused.DiagnosticCode);
        Assert.Equal("first tab\n", session.Texts.Read("notes.txt"));
        Assert.Equal(seen + 1, session.Texts.Get("notes.txt").Version);
    }

    [Fact]
    public void A_write_is_refused_when_another_write_came_in_between_the_open_and_the_lock()
    {
        long seen = session.Texts.Get("notes.txt").Version;
        WorkingTexts.BeforeSetLock = entry =>
        {
            WorkingTexts.BeforeSetLock = null;   // the hook runs once, for the second writer's own call
            session.Texts.Set("notes.txt", "other tab\n", seen);   // a writer gets in after the entry was opened and before the lock is taken
        };
        AmpleException refused = Assert.Throws<AmpleException>(() => session.Texts.Set("notes.txt", "my tab\n", seen));
        Assert.Equal("AMP5280", refused.DiagnosticCode);
        Assert.Equal("other tab\n", session.Texts.Read("notes.txt"));   // the other write stays; mine did not overwrite it
        Assert.Equal(seen + 1, session.Texts.Get("notes.txt").Version);
    }

}

/// <summary>The route of the same rule (#2729): PUT /api/wc names the version it read; a stale or a blind write is a conflict.</summary>
public sealed class WorkingTextsRouteVersionTests : IDisposable
{
    private readonly List<string> folders = [];

    public void Dispose()
    {
        foreach (string folder in folders)
        {
            try { Directory.Delete(folder, true); } catch (IOException) { }
            try { Directory.Delete(folder + "-library", true); } catch (IOException) { }
        }
    }

    [Fact]
    public async Task The_route_refuses_a_stale_or_a_blind_write_with_a_conflict_and_takes_the_one_for_the_version_it_read()
    {
        string folder = Path.Combine(Path.GetTempPath(), "ample-wcroute-" + Guid.NewGuid().ToString("N"));
        folders.Add(folder);
        using (await ProjectStore.CreateAsync(new PhysicalFileSystem(), new SystemClock(), new GuidV7Generator(), folder, "wcroute", null, CancellationToken.None)) { }
        await File.WriteAllTextAsync(Path.Combine(folder, "notes.txt"), "on disk\n");
        await using RunningServer server = await AmpleServer.StartAsync(new ServerOptions(folder, global::Ample.Testing.RepoRoot.Folder ?? string.Empty, LibraryHome: folder + "-library"));
        using HttpClient http = new() { BaseAddress = new Uri(server.Url) };
        http.DefaultRequestHeaders.Add("X-Ample-Token", server.Token);

        long version = Version(await http.GetStringAsync("/api/wc?path=notes.txt"));
        using (HttpResponseMessage first = await http.PutAsync("/api/wc", Json(new { path = "notes.txt", text = "first\n", baseVersion = version })))
        {
            Assert.Equal(HttpStatusCode.OK, first.StatusCode);
            Assert.Equal(version + 1, Version(await first.Content.ReadAsStringAsync()));
        }

        using (HttpResponseMessage stale = await http.PutAsync("/api/wc", Json(new { path = "notes.txt", text = "stale\n", baseVersion = version })))
        {
            await Refusal.Is(stale, HttpStatusCode.Conflict, "AMP5280");
        }

        using (HttpResponseMessage blind = await http.PutAsync("/api/wc", Json(new { path = "notes.txt", text = "blind\n" })))
        {
            await Refusal.Is(blind, HttpStatusCode.Conflict, "AMP5280");
        }

        Assert.Contains("first", await http.GetStringAsync("/api/wc?path=notes.txt"), StringComparison.Ordinal);
    }

    private static long Version(string json) => JsonDocument.Parse(json).RootElement.GetProperty("version").GetInt64();

    private static StringContent Json(object value) => new(JsonSerializer.Serialize(value), Encoding.UTF8, "application/json");
}
