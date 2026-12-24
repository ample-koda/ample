using System.Net.Http.Json;
using System.Text;
using Ample.Audio.IO;
using Ample.Storage.Projects;

namespace Ample.Server.Tests;

/// <summary>Security finding 174 through the route: the package file a person sends to somebody holds nothing of this machine's plugin settings.</summary>
public sealed class PackagePluginSettingsTests : IAsyncLifetime, IDisposable
{
    private readonly string folder = Path.Combine(Path.GetTempPath(), "ample-package-settings-" + Guid.NewGuid().ToString("N"));
    private RunningServer server = null!;
    private HttpClient http = null!;

    public async Task InitializeAsync()
    {
        using (OpenProject p = await ProjectStore.CreateAsync(new PhysicalFileSystem(), new SystemClock(), new GuidV7Generator(), folder, "demo", null, CancellationToken.None))
        {
            await File.WriteAllTextAsync(Path.Combine(folder, "song.amplet"), "composition \"demo\" { ample 3  tempo 100  master-seed 1 }\nmidi-clip melody at 1 for 1 {\n  notes 1:0:1:60:100\n}\n"
                + "piano lead at 1 for 1 {\n  from melody.notes -> notes\n}\nmaster out {\n  from lead.audio -> audio\n}\n");
            await File.WriteAllTextAsync(
                Path.Combine(folder, ".ample", "plugin-settings.json"),
                "{\"voice-clone\":{\"python\":\"D:/work/someone/python.exe\"},\"acestep\":{\"endpoint\":\"http://studio-pc:8001\"}}");
        }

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
            try { Directory.Delete(path, true); } catch (IOException) { /* a locked file must not fail the run */ }
        }
    }

    [Theory]
    [InlineData("full")]
    [InlineData("derived")]
    [Trait("Speed", "Slow")]
    public async Task A_package_of_a_song_without_plugins_holds_no_plugin_settings(string mode)
    {
        using HttpResponseMessage r = await http.PostAsJsonAsync("/api/tx/export", new { path = "song.amplet", mode, name = "shared-" + mode, includeMaster = false });
        string body = await r.Content.ReadAsStringAsync();
        Assert.True(r.IsSuccessStatusCode, body);
        string file = Path.Combine(folder, "exports", "shared-" + mode + ".ampletx");
        string text = Encoding.Latin1.GetString(await File.ReadAllBytesAsync(file));   // an .ampletx names every file it holds in plain text
        Assert.Contains("song.amplet", text, StringComparison.Ordinal);
        Assert.DoesNotContain("plugin-settings", text, StringComparison.Ordinal);
        Assert.DoesNotContain("someone", text, StringComparison.Ordinal);
        Assert.DoesNotContain("studio-pc", text, StringComparison.Ordinal);
        Assert.DoesNotContain("someone", body, StringComparison.Ordinal);
        Assert.Contains("Plugin settings", body, StringComparison.Ordinal);   // the person is told
    }
}
