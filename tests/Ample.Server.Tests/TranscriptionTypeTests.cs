using System.Net;
using System.Text.Json;
using Ample.Audio.IO;
using Ample.Storage.Projects;

namespace Ample.Server.Tests;

/// <summary>
/// The type of a stored transcription file comes from its extension, never from <c>result.json</c> (security finding 184, SA-08): that file lies in the project,
/// so a project of somebody else could name <c>text/html</c> and have a page of its own run as a page of AMPLE, next to the cookie with the token.
/// </summary>
public sealed class TranscriptionTypeTests : IAsyncLifetime, IDisposable
{
    private const string Page = "<!doctype html><script>document.title = document.cookie</script>";
    private readonly string id = Guid.NewGuid().ToString("N");
    private string folder = string.Empty;
    private RunningServer server = null!;
    private HttpClient http = null!;

    private string Job => Path.Combine(folder, ".ample", "transcriptions", id);

    public async Task InitializeAsync()
    {
        folder = Path.Combine(Path.GetTempPath(), "ample-transcription-type-" + Guid.NewGuid().ToString("N"));
        using (OpenProject p = await ProjectStore.CreateAsync(
            new PhysicalFileSystem(), new SystemClock(), new GuidV7Generator(), folder, "demo", null, CancellationToken.None))
        {
            _ = p;
        }

        Directory.CreateDirectory(Path.Combine(Job, "out"));
        server = await AmpleServer.StartAsync(new ServerOptions(folder, global::Ample.Testing.RepoRoot.Folder, LibraryHome: folder + "-library"));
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
            try { Directory.Delete(path, true); } catch (IOException) { }
        }
    }

    [Theory]
    [InlineData("x.html", "text/html")]
    [InlineData("x.html", "audio/wav")]
    [InlineData("x.svg", "image/svg+xml")]
    [InlineData("x.wav.htm", "audio/wav")]
    [InlineData("x", "text/html")]
    public async Task A_file_that_is_no_audio_or_midi_is_not_shown(string file, string claimed)
    {
        await StoreAsync(file, claimed);
        foreach (string route in new[] { "/stem", "/peaks?role=stem", "" })
        {
            using HttpResponseMessage r = await http.GetAsync("/api/audio/transcriptions/" + id + route);
            string body = await r.Content.ReadAsStringAsync();
            Assert.False(r.IsSuccessStatusCode, route + ": " + body);
            Assert.Contains("AMP5344", body, StringComparison.Ordinal);
            Assert.DoesNotContain("<script>", body, StringComparison.Ordinal);
        }
    }

    [Theory]
    [InlineData("x.wav", "text/html", "audio/wav")]
    [InlineData("x.WAV", "text/html", "audio/wav")]
    [InlineData("x.mid", "text/html", "audio/midi")]
    [InlineData("x.midi", "audio/midi", "audio/midi")]
    public async Task The_type_comes_from_the_extension_whatever_the_project_says(string file, string claimed, string expected)
    {
        await StoreAsync(file, claimed);
        using HttpResponseMessage r = await http.GetAsync("/api/audio/transcriptions/" + id + "/stem");
        Assert.Equal(HttpStatusCode.OK, r.StatusCode);
        Assert.Equal(expected, r.Content.Headers.ContentType?.ToString());
        Assert.Equal("nosniff", r.Headers.GetValues("X-Content-Type-Options").Single());
        string view = await http.GetStringAsync("/api/audio/transcriptions/" + id);
        Assert.DoesNotContain("text/html", view, StringComparison.Ordinal);
        Assert.Contains(expected, view, StringComparison.Ordinal);
    }

    private async Task StoreAsync(string file, string claimed)
    {
        await File.WriteAllTextAsync(Path.Combine(Job, "out", file), Page);
        await File.WriteAllTextAsync(Path.Combine(Job, "result.json"), JsonSerializer.Serialize(new
        {
            id,
            resultJson = "{}",
            files = new Dictionary<string, object> { ["stem"] = new { path = file, contentType = claimed } },
        }));
    }
}
