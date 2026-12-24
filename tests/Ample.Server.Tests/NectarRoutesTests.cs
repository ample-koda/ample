using System.Net;
using System.Text;
using System.Text.Json;
using Ample.Audio.IO;
using Ample.Storage.Projects;

namespace Ample.Server.Tests;

/// <summary>What the workflow asks of the server: a new song from a template, the start with a beat, the preference of a project, the sound packs and the assistant for other programs.</summary>
public sealed class NectarRoutesTests : IDisposable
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
    public async Task A_song_is_made_from_the_template_that_is_asked_for_and_a_song_that_is_there_is_not_touched()
    {
        string folder = await NewProjectAsync();
        await using RunningServer server = await StartAsync(folder);
        using HttpClient http = Client(server);
        using HttpResponseMessage made = await http.PostAsync("/api/songs", Body(new { name = "first", template = "beat" }));
        Assert.Equal(HttpStatusCode.OK, made.StatusCode);
        string file = Path.Combine(folder, "first.amplet"), text = await File.ReadAllTextAsync(file);
        Assert.Contains("kit ample-circuit", text, StringComparison.Ordinal);
        using HttpResponseMessage again = await http.PostAsync("/api/songs", Body(new { name = "first" }));
        Assert.False(again.IsSuccessStatusCode);
        Assert.Equal(text, await File.ReadAllTextAsync(file));
    }

    [Theory]
    [InlineData(null)]
    [InlineData("songs")]
    public async Task A_new_song_of_the_project_panel_says_that_it_opens(string? inFolder)
    {
        string folder = await NewProjectAsync();
        Directory.CreateDirectory(Path.Combine(folder, "songs"));
        await using RunningServer server = await StartAsync(folder);
        using HttpClient http = Client(server);
        JsonElement made = await Post(http, "/api/project/new", inFolder is null ? new { kind = "song", name = "beat2" } : new { kind = "song", name = "beat2", folder = inFolder });
        Assert.Equal("song", made.GetProperty("open").GetString());
        Assert.False(made.GetProperty("isFolder").GetBoolean());
        string path = made.GetProperty("path").GetString()!;
        Assert.EndsWith("beat2.amplet", path, StringComparison.Ordinal);
        Assert.True(File.Exists(Path.Combine(folder, path)));
        JsonElement plain = await Post(http, "/api/songs", new { name = "beat3" });
        Assert.True(plain.TryGetProperty("path", out _) && plain.TryGetProperty("settings", out _));
    }

    [Fact]
    public async Task The_templates_are_listed_with_the_beat()
    {
        await using RunningServer server = await StartAsync(await NewProjectAsync());
        using HttpClient http = Client(server);
        Assert.Contains("\"beat\"", await http.GetStringAsync("/api/songs/templates"), StringComparison.Ordinal);
    }

    [Fact]
    public async Task The_first_start_can_end_in_a_song_with_a_beat()
    {
        string folder = await NewProjectAsync();
        await using RunningServer server = await StartAsync(folder);
        using HttpClient http = Client(server);
        JsonElement done = await Post(http, "/api/project/first-run/complete", new { start = "beat" });
        string open = done.GetProperty("open").GetString()!;
        Assert.Contains("kit ample-circuit", await File.ReadAllTextAsync(Path.Combine(folder, open)), StringComparison.Ordinal);
    }

    [Fact]
    public async Task A_project_can_prefer_a_workflow_and_an_unknown_one_is_refused()
    {
        string folder = await NewProjectAsync();
        await using RunningServer server = await StartAsync(folder);
        using HttpClient http = Client(server);
        string file = Path.Combine(folder, ProjectLayout.AmpleFolder, ProjectLayout.ProjectFile);
        Assert.Null(ProjectFile.Parse(await File.ReadAllTextAsync(file)).Settings.Workflow);
        await Post(http, "/api/project/settings", new { workflow = "nectar" });
        Assert.Equal("nectar", ProjectFile.Parse(await File.ReadAllTextAsync(file)).Settings.Workflow);
        await Post(http, "/api/project/settings", new { kodaLanguage = "nl" });
        Assert.Equal("nectar", ProjectFile.Parse(await File.ReadAllTextAsync(file)).Settings.Workflow);   // another setting leaves it
        using HttpResponseMessage wrong = await http.PostAsync("/api/project/settings", Body(new { workflow = "pumpkin" }));
        Assert.False(wrong.IsSuccessStatusCode);
        using HttpResponseMessage cleared = await http.PostAsync("/api/project/settings", new StringContent("{\"workflow\":null}", Encoding.UTF8, "application/json"));
        Assert.True(cleared.IsSuccessStatusCode);
        Assert.Null(ProjectFile.Parse(await File.ReadAllTextAsync(file)).Settings.Workflow);
    }

    [Theory]
    [InlineData("no-such-pack")]
    [InlineData("../../etc")]
    [InlineData("https://example.org/pack.zip")]
    public async Task Only_a_pack_of_the_own_list_is_fetched(string pack)
    {
        await using RunningServer server = await StartAsync(await NewProjectAsync());
        using HttpClient http = Client(server);
        using HttpResponseMessage answer = await http.PostAsync("/api/packs/install", Body(new { pack }));
        Assert.False(answer.IsSuccessStatusCode);
        JsonElement now = JsonDocument.Parse(await http.GetStringAsync("/api/packs/install")).RootElement;
        Assert.Equal("idle", now.GetProperty("state").GetString());
    }

    [Fact]
    public async Task The_assistant_makes_a_song_from_a_wav_of_the_project_and_refuses_other_files()
    {
        string folder = await NewProjectAsync();
        Directory.CreateDirectory(Path.Combine(folder, "assets"));
        await File.WriteAllBytesAsync(Path.Combine(folder, "assets", "voice.wav"), Wav());
        await File.WriteAllTextAsync(Path.Combine(folder, "assets", "notes.txt"), "no sound");
        await using RunningServer server = await StartAsync(folder);
        using HttpClient http = Client(server);
        JsonElement made = await Post(http, "/api/migrate/song", new { name = "old", audio = new[] { new { name = "Voice", path = "assets/voice.wav" } } });
        Assert.Equal("old.amplet", made.GetProperty("path").GetString());
        Assert.Contains("import-audio", await File.ReadAllTextAsync(Path.Combine(folder, "old.amplet")), StringComparison.Ordinal);
        foreach (string path in new[] { "../outside.wav", ".ample/project.json", "assets/notes.txt", "assets/gone.wav" })
        {
            using HttpResponseMessage refused = await http.PostAsync("/api/migrate/song", Body(new { name = "bad", audio = new[] { new { name = "x", path } } }));
            Assert.False(refused.IsSuccessStatusCode, path);
        }

        Assert.False(File.Exists(Path.Combine(folder, "bad.amplet")));
        using HttpResponseMessage twice = await http.PostAsync("/api/migrate/song", Body(new { name = "old", audio = new[] { new { name = "Voice", path = "assets/voice.wav" } } }));
        Assert.False(twice.IsSuccessStatusCode);
        using HttpResponseMessage noMidi = await http.PostAsync("/api/migrate/midi", new ByteArrayContent("not midi"u8.ToArray()));
        Assert.False(noMidi.IsSuccessStatusCode);
    }

    // one second of silence, 44.1 kHz, 16 bit, mono
    private static byte[] Wav()
    {
        using MemoryStream stream = new();
        using BinaryWriter writer = new(stream);
        writer.Write("RIFF"u8);
        writer.Write(36 + 88200);
        writer.Write("WAVEfmt "u8);
        writer.Write(16);
        writer.Write((short)1);
        writer.Write((short)1);
        writer.Write(44100);
        writer.Write(88200);
        writer.Write((short)2);
        writer.Write((short)16);
        writer.Write("data"u8);
        writer.Write(88200);
        writer.Write(new byte[88200]);
        writer.Flush();
        return stream.ToArray();
    }

    private static StringContent Body(object value) => new(JsonSerializer.Serialize(value), Encoding.UTF8, "application/json");

    private static HttpClient Client(RunningServer server)
    {
        HttpClient http = new() { BaseAddress = new Uri(server.Url) };
        http.DefaultRequestHeaders.Add("X-Ample-Token", server.Token);
        return http;
    }

    private static async Task<JsonElement> Post(HttpClient http, string path, object body)
    {
        using HttpResponseMessage response = await http.PostAsync(path, Body(body));
        string text = await response.Content.ReadAsStringAsync();
        Assert.True(response.IsSuccessStatusCode, path + ": " + text);
        return JsonDocument.Parse(text).RootElement.Clone();
    }

    private async Task<string> NewProjectAsync()
    {
        string folder = Path.Combine(Path.GetTempPath(), "ample-nectar-" + Guid.NewGuid().ToString("N"));
        folders.Add(folder);
        using (await ProjectStore.CreateAsync(new PhysicalFileSystem(), new SystemClock(), new GuidV7Generator(), folder, "p", null, CancellationToken.None)) { }
        return folder;
    }

    private static Task<RunningServer> StartAsync(string folder) =>
        AmpleServer.StartAsync(new ServerOptions(folder, global::Ample.Testing.RepoRoot.Folder, LibraryHome: folder + "-library"));
}
