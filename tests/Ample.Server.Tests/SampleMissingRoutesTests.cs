using System.Net;
using System.Text.Json;
using Ample.Audio.IO;
using Ample.Storage.Projects;
using Ample.Testing;

namespace Ample.Server.Tests;

/// <summary>The sample check of the web Studio (GET /api/samples/missing): which files a song names that are not there; it says no path of the machine.</summary>
public sealed class SampleMissingRoutesTests : IAsyncLifetime, IDisposable
{
    private const string Song = """
        composition "p" { ample 4  tempo 100  master-seed 3 }

        sampler gone at 1 for 2 {
          file "takes/gone.wav"
        }
        sampler here at 1 for 2 {
          file "takes/here.wav"
        }
        import-audio out at 1 for 2 {
          file "../outside.wav"
        }
        sampler kit at 1 for 2 {
          set "kits/nothing"
        }
        """;

    private string folder = string.Empty;
    private RunningServer server = null!;
    private HttpClient http = null!;

    public async Task InitializeAsync()
    {
        folder = Path.Combine(Path.GetTempPath(), "ample-samplemissing-" + Guid.NewGuid().ToString("N"));
        using (await ProjectStore.CreateAsync(new PhysicalFileSystem(), new SystemClock(), new GuidV7Generator(), folder, "p", null, CancellationToken.None)) { }
        await File.WriteAllTextAsync(Path.Combine(folder, "song.amplet"), Song);
        Directory.CreateDirectory(Path.Combine(folder, "takes"));
        await File.WriteAllBytesAsync(Path.Combine(folder, "takes", "here.wav"), [1, 2, 3]);
        server = await AmpleServer.StartAsync(new ServerOptions(folder, RepoRoot.Folder, LibraryHome: folder + "-library"));
        http = new HttpClient { BaseAddress = new Uri(server.Url) };
        http.DefaultRequestHeaders.Add("X-Ample-Token", server.Token);
    }

    public void Dispose() => http?.Dispose();

    public async Task DisposeAsync()
    {
        http.Dispose();
        await server.DisposeAsync();
        try { Directory.Delete(folder, true); } catch (IOException) { }
        try { Directory.Delete(folder + "-library", true); } catch (IOException) { }
    }

    [Fact]
    public async Task The_files_that_are_not_there_are_named_with_their_block_and_nothing_else()
    {
        string answer = await http.GetStringAsync("/api/samples/missing?path=song.amplet");

        using JsonDocument json = JsonDocument.Parse(answer);
        string[] files = [.. json.RootElement.GetProperty("files").EnumerateArray()
            .Select(f => f.GetProperty("block").GetString() + " " + f.GetProperty("file").GetString())];
        Assert.Equal(["gone takes/gone.wav", "kit kits/nothing"], files);
        Assert.DoesNotContain(Path.GetFileName(folder), answer, StringComparison.Ordinal);
    }

    [Fact]
    public async Task The_sample_sets_say_voices_layers_and_round_robins_without_a_path_of_the_machine()
    {
        Directory.CreateDirectory(Path.Combine(folder, "kits", "mine"));
        foreach (string name in new[] { "kick_v1_r1", "kick_v1_r2", "kick_v2_r1" })
        {
            await File.WriteAllBytesAsync(Path.Combine(folder, "kits", "mine", name + ".wav"), [1, 2, 3]);
        }

        string answer = await http.GetStringAsync("/api/samples");

        using JsonDocument json = JsonDocument.Parse(answer);
        JsonElement set = json.RootElement.GetProperty("sets").EnumerateArray().Single(s => s.GetProperty("folder").GetString() == "kits/mine");
        JsonElement voice = set.GetProperty("voices")[0];
        Assert.Equal(("kick", 2, 2), (voice.GetProperty("name").GetString(), voice.GetProperty("layers").GetInt32(), voice.GetProperty("roundRobins").GetInt32()));
        Assert.DoesNotContain(Path.GetFileName(folder), answer, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("/api/samples")]
    [InlineData("/API/Samples")]
    [InlineData("/api/samples/missing?path=song.amplet")]
    [InlineData("/API/Samples/Missing?path=song.amplet")]
    public async Task The_route_asks_for_the_token(string url)
    {
        using HttpClient anonymous = new() { BaseAddress = new Uri(server.Url) };
        using HttpResponseMessage response = await anonymous.GetAsync(url);
        Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
    }

    [Theory]
    [InlineData(".ample/x.amplet")]
    [InlineData("../song.amplet")]
    [InlineData("none.amplet")]
    public async Task Another_path_than_a_song_of_the_project_is_refused(string path)
    {
        using HttpResponseMessage response = await http.GetAsync("/api/samples/missing?path=" + Uri.EscapeDataString(path));
        Assert.False(response.IsSuccessStatusCode);
    }
}
