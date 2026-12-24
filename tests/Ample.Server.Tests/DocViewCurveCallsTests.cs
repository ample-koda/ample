using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Ample.Audio.IO;
using Ample.Storage.Projects;

namespace Ample.Server.Tests;

/// <summary>
/// The document view the browser editors and previews read: a curve written with a space before its bracket (<c>gain auto (1:-3, 5:-6)</c>) is shown as the curve it
/// is in an ample 4 song, and as written in an ample 3 song (it plays as no curve there).
/// </summary>
public sealed class DocViewCurveCallsTests : IAsyncLifetime, IDisposable
{
    private string folder = string.Empty;
    private RunningServer server = null!;
    private HttpClient http = null!;

    private const string Blocks = "\nvolume v {\n  gain auto (1:-3, 5:-6)\n}\n\nspeech talk {\n  text env (the rain)\n}\n";

    public async Task InitializeAsync()
    {
        folder = Path.Combine(Path.GetTempPath(), "ample-docsections-" + Guid.NewGuid().ToString("N"));
        using (OpenProject p = await ProjectStore.CreateAsync(new PhysicalFileSystem(), new SystemClock(), new GuidV7Generator(), folder, "demo", null, CancellationToken.None))
        {
        }

        foreach (int version in new[] { 3, 4 })
        {
            await File.WriteAllTextAsync(Path.Combine(folder, $"song{version}.amplet"), $"composition \"x\" {{ ample {version}  tempo 100  master-seed 1 }}\n{Blocks}");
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
        try
        {
            Directory.Delete(folder, true);
            Directory.Delete(folder + "-library", true);
        }
        catch (IOException)
        {
        }
    }

    [Theory]
    [InlineData(4, "auto(1:-3, 5:-6)")]
    [InlineData(3, "auto (1:-3, 5:-6)")]
    public async Task A_spaced_curve_is_shown_as_the_version_reads_it(int version, string gain)
    {
        using HttpResponseMessage response = await http.GetAsync(new Uri($"/api/doc?path=song{version}.amplet", UriKind.Relative));
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        using JsonDocument doc = JsonDocument.Parse(await response.Content.ReadAsStringAsync());
        string Value(string block, string name) => doc.RootElement.GetProperty("blocks").EnumerateArray().Single(b => b.GetProperty("name").GetString() == block)
            .GetProperty("parameters").EnumerateArray().Single(p => p.GetProperty("name").GetString() == name).GetProperty("value").GetString()!.Trim();
        Assert.Equal(gain, Value("v", "gain"));
        Assert.Equal("env (the rain)", Value("talk", "text"));   // a text is never a curve
    }

    private static string FindAmpleRoot()
    {
        return global::Ample.Testing.RepoRoot.Folder;
    }

    [Fact]
    public async Task The_templates_list_the_curve_calls_word_for_the_blocks_that_can_take_a_curve()
    {
        JsonElement t = await http.GetFromJsonAsync<JsonElement>("/api/templates", CancellationToken.None);
        JsonElement Parameter(string type) => t.GetProperty("templates").EnumerateArray().Single(x => x.GetProperty("id").GetString() == type).GetProperty("parameters").EnumerateArray()
            .FirstOrDefault(p => p.GetProperty("name").GetString() == "curve-calls");
        JsonElement volume = Parameter("volume");
        Assert.Equal("ample-legacy-v0.3.0", volume.GetProperty("options")[0].GetString());
        Assert.Contains("ample 3", volume.GetProperty("documentation").GetString(), StringComparison.Ordinal);
        Assert.Equal(JsonValueKind.Undefined, Parameter("lyrics").ValueKind);   // a block with nothing that takes a curve has no such line to offer
    }
}
