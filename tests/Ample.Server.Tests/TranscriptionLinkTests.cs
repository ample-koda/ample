using System.Net;
using System.Text.Json;
using Ample.Audio.IO;
using Ample.Storage.Projects;

namespace Ample.Server.Tests;

/// <summary>
/// A stored transcription is read only from real folders of the project (security finding 186): a project of somebody else can bring a link in the place of the
/// folder of the transcription, or of <c>in</c> or <c>out</c> in it, and sounds from outside the project were then shown.
/// </summary>
public sealed class TranscriptionLinkTests : IAsyncLifetime, IDisposable
{
    private readonly string top = Directory.CreateTempSubdirectory("ample-transcription-link-").FullName;
    private readonly string id = Guid.NewGuid().ToString("N");
    private RunningServer server = null!;
    private HttpClient http = null!;

    private string Job => Path.Combine(top, "project", ".ample", "transcriptions", id);

    public async Task InitializeAsync()
    {
        string folder = Path.Combine(top, "project");
        using (OpenProject p = await ProjectStore.CreateAsync(new PhysicalFileSystem(), new SystemClock(), new GuidV7Generator(), folder, "demo", null, CancellationToken.None))
        {
            _ = p;
        }

        foreach (string part in new[] { "in", "out" }) Directory.CreateDirectory(Path.Combine(Job, part));
        byte[] wav = Ample.Audio.Engine.Wav.Encode(new short[4410], 44100);
        await File.WriteAllBytesAsync(Path.Combine(Job, "in", "audio.wav"), wav);
        await File.WriteAllBytesAsync(Path.Combine(Job, "out", "stem.wav"), wav);
        await File.WriteAllTextAsync(Path.Combine(Job, "result.json"), JsonSerializer.Serialize(new
        {
            id,
            resultJson = "{}",
            files = new Dictionary<string, object> { ["stem"] = new { path = "stem.wav", contentType = "audio/wav" } },
        }));
        server = await AmpleServer.StartAsync(new ServerOptions(folder, global::Ample.Testing.RepoRoot.Folder, LibraryHome: Path.Combine(top, "library")));
        http = new HttpClient { BaseAddress = new Uri(server.Url) };
        http.DefaultRequestHeaders.Add("X-Ample-Token", server.Token);
    }

    public void Dispose() => http?.Dispose();

    public async Task DisposeAsync()
    {
        Dispose();
        await server.DisposeAsync();
        foreach (string link in new[] { Job, Path.Combine(Job, "in"), Path.Combine(Job, "out") })
        {
            if (new DirectoryInfo(link).LinkTarget is not null) Directory.Delete(link);   // the link, not what it leads to
        }

        Directory.Delete(top, true);
    }

    [Theory]
    [InlineData("", "/stem", "/source", "/peaks", "/peaks?role=stem", "")]
    [InlineData("out", "/stem", "/peaks?role=stem")]
    [InlineData("in", "/source", "/peaks")]
    public async Task A_folder_that_is_a_link_is_refused(string part, params string[] routes)
    {
        string link = part.Length == 0 ? Job : Path.Combine(Job, part), outside = Path.Combine(top, "outside");
        foreach (string route in routes) Assert.Equal(HttpStatusCode.OK, (await http.GetAsync("/api/audio/transcriptions/" + id + route)).StatusCode);
        Directory.Move(link, outside);
        TestLinks.Folder(link, outside);
        foreach (string route in routes)
        {
            using HttpResponseMessage answer = await http.GetAsync("/api/audio/transcriptions/" + id + route);
            Assert.False(answer.IsSuccessStatusCode, route);
            Assert.Contains("AMP5344", await answer.Content.ReadAsStringAsync(), StringComparison.Ordinal);
        }
    }
}
