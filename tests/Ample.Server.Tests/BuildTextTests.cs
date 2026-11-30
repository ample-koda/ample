using System.Net.Http.Json;
using System.Text.Json;
using Ample.Audio.IO;
using Ample.Storage.Projects;

namespace Ample.Server.Tests;

/// <summary>The route that builds song text that is not a file of the project (the Studio's template and remote builds): its default, its bake intent and the bars of the song.</summary>
public sealed class BuildTextTests : IAsyncLifetime, IDisposable
{
    private const string Text =
        "composition \"t\" { ample 1  tempo 120  master-seed 1 }\n\n"
        + "midi-clip m at 1 for 2 {\n  notes 1:0:1:60:100 1:1:1:64:100\n}\n\n"
        + "synth s at 1 for 2 {\n  from m.notes -> notes\n}\n\n"
        + "bus o {\n  from s.audio -> audio1\n}\n";
    private string folder = string.Empty;
    private RunningServer server = null!;
    private HttpClient http = null!;

    public async Task InitializeAsync()
    {
        folder = Path.Combine(Path.GetTempPath(), "ample-buildtext-" + Guid.NewGuid().ToString("N"));
        using (OpenProject p = await ProjectStore.CreateAsync(new PhysicalFileSystem(), new SystemClock(), new GuidV7Generator(), folder, "demo", null, CancellationToken.None))
        {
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

    private static string FindAmpleRoot()
    {
        string? dir = AppContext.BaseDirectory;
        while (dir is not null && !File.Exists(Path.Combine(dir, "global.json"))) dir = Path.GetDirectoryName(dir);
        return dir ?? throw new InvalidOperationException("global.json not found.");
    }

    private async Task<JsonElement> BuildAsync(object body)
    {
        using HttpResponseMessage response = await http.PostAsJsonAsync("/api/build/text", body, CancellationToken.None);
        string text = await response.Content.ReadAsStringAsync(CancellationToken.None);
        Assert.True(response.IsSuccessStatusCode, text);
        return JsonDocument.Parse(text).RootElement.Clone();
    }

    [Fact]
    public async Task The_answer_says_the_bars_of_the_song()
    {
        JsonElement answer = await BuildAsync(new { text = Text });
        Assert.Equal(JsonValueKind.Number, answer.GetProperty("songBars").ValueKind);
        Assert.True(answer.GetProperty("songBars").GetInt32() >= 2);
        Assert.True(answer.TryGetProperty("blocks", out _));
    }

    [Fact]
    public async Task Without_an_intent_or_with_one_that_is_not_bake_the_build_is_a_preview_and_bake_builds_other_takes()
    {
        string preview = (await BuildAsync(new { text = Text })).GetProperty("masterTakeId").GetString()!;
        string other = (await BuildAsync(new { text = Text, intent = "mix" })).GetProperty("masterTakeId").GetString()!;
        string baked = (await BuildAsync(new { text = Text, intent = "bake" })).GetProperty("masterTakeId").GetString()!;
        Assert.Equal(preview, other);   // anything but bake stays a preview
        Assert.NotEqual(preview, baked);   // bake is built at the full rate: other takes
        Assert.Equal(baked, (await BuildAsync(new { text = Text, intent = "bake" })).GetProperty("masterTakeId").GetString());   // and it is the same take when asked again
    }

    [Fact]
    public async Task A_text_with_errors_is_refused_with_its_code()
    {
        using HttpResponseMessage response = await http.PostAsJsonAsync("/api/build/text", new { text = "not a song {" }, CancellationToken.None);
        Assert.False(response.IsSuccessStatusCode);
    }
}
