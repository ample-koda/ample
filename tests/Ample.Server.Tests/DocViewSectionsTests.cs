using System.Net;
using System.Text.Json;
using System.Text.Json.Nodes;
using Ample.Audio.IO;
using Ample.Storage.Projects;

namespace Ample.Server.Tests;

/// <summary>
/// Review 3 of #2021: the browser decides from the document view whether a block has sections (graph.js hasSections), and a block with sections is read as
/// the current version (blockVersion, AmpleVersions.OfBlock). The view must carry the sections, or the browser preview of an ample 1 song reads a sampler 2.0
/// with the ample 1 steps (ties restrike) while the build joins its ties, and plays it as a 1.x sampler.
/// </summary>
public sealed class DocViewSectionsTests : IAsyncLifetime, IDisposable
{
    private string folder = string.Empty;
    private RunningServer server = null!;
    private HttpClient http = null!;

    private const string Song = "composition \"x\" { ample 1  tempo 100  master-seed 1 }\n\nmidi-clip line {\n  melody c4:1 e4:1\n}\n\n"
        + "sampler pluck {\n  file samples/missing.wav\n  root 60\n  amp { attack 3 ms  release 250 ms }\n  from line.notes -> notes\n}\n\n"
        + "sampler plain {\n  file samples/missing.wav\n  root 60\n  from line.notes -> notes\n}\n";

    public async Task InitializeAsync()
    {
        folder = Path.Combine(Path.GetTempPath(), "ample-docsections-" + Guid.NewGuid().ToString("N"));
        using (OpenProject p = await ProjectStore.CreateAsync(new PhysicalFileSystem(), new SystemClock(), new GuidV7Generator(), folder, "demo", null, CancellationToken.None))
        {
        }

        // the project switches the sections on, as the experimental songs of the docs ask
        string manifest = Path.Combine(folder, ".ample", "project.json");
        JsonNode project = JsonNode.Parse(await File.ReadAllTextAsync(manifest))!;
        project["settings"]!["experimental"] = new JsonArray("sections");
        await File.WriteAllTextAsync(manifest, project.ToJsonString());
        await File.WriteAllTextAsync(Path.Combine(folder, "song.amplet"), Song);
        server = await AmpleServer.StartAsync(new ServerOptions(folder, FindAmpleRoot(), LibraryHome: folder + "-library"));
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
    public async Task The_document_view_says_which_blocks_have_sections()
    {
        using HttpResponseMessage response = await http.GetAsync(new Uri("/api/doc?path=song.amplet", UriKind.Relative));
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        using JsonDocument doc = JsonDocument.Parse(await response.Content.ReadAsStringAsync());
        Assert.DoesNotContain(doc.RootElement.GetProperty("diagnostics").EnumerateArray(), d => d.GetProperty("code").GetString() == "AMP6020");   // AMP6021 says the switch is on
        JsonElement Block(string name) => doc.RootElement.GetProperty("blocks").EnumerateArray().Single(b => b.GetProperty("name").GetString() == name);
        Assert.True(Block("pluck").TryGetProperty("sections", out JsonElement sections), "the view has no sections for a sampler 2.0");
        Assert.Equal("amp", Assert.Single(sections.EnumerateArray()).GetProperty("kind").GetString());
        Assert.Empty(Block("plain").GetProperty("sections").EnumerateArray());
    }

    private static string FindAmpleRoot()
    {
        string? dir = AppContext.BaseDirectory;
        while (dir is not null && !File.Exists(Path.Combine(dir, "global.json"))) dir = Path.GetDirectoryName(dir);
        return dir ?? throw new InvalidOperationException("global.json not found.");
    }
}
