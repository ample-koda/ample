using System.Net.Http.Json;
using System.Text.Json;
using System.Text.Json.Nodes;
using Ample.Audio.IO;
using Ample.Storage.Projects;

namespace Ample.Server.Tests;

/// <summary>
/// POST /api/doc/save where the history cannot make its lock file: the answer is the saved song, as always, with one field beside it that says why there is no
/// checkpoint. The first time only.
/// </summary>
public sealed class SaveAnswerWithoutCheckpointTests : IAsyncLifetime, IDisposable
{
    private readonly string folder = Directory.CreateTempSubdirectory("ample-save-answer-").FullName;
    private RunningServer server = null!;
    private HttpClient http = null!;

    private string Root => Path.Combine(folder, "project");

    public async Task InitializeAsync()
    {
        using (await ProjectStore.CreateAsync(new PhysicalFileSystem(), new SystemClock(), new GuidV7Generator(), Root, "answer", null, CancellationToken.None))
        {
        }

        await File.WriteAllTextAsync(Path.Combine(Root, "song.amplet"), "project answer\n");
        string file = Path.Combine(Root, ProjectLayout.AmpleFolder, ProjectLayout.ProjectFile);
        JsonNode project = JsonNode.Parse(await File.ReadAllTextAsync(file))!;
        project["settings"]!["autoCheckpoint"] = new JsonObject { ["enabled"] = true, ["minutes"] = 10 };
        await File.WriteAllTextAsync(file, project.ToJsonString());
        server = await AmpleServer.StartAsync(new ServerOptions(Root, global::Ample.Testing.RepoRoot.Folder, LibraryHome: Path.Combine(folder, "home")), CancellationToken.None);
        http = new HttpClient { BaseAddress = new Uri(server.Url) };
        http.DefaultRequestHeaders.Add("X-Ample-Token", server.Token);
    }

    public void Dispose() => http?.Dispose();

    public async Task DisposeAsync()
    {
        await server.DisposeAsync();
        try { Directory.Delete(folder, true); }
        catch (IOException) { /* a file of the project is still held */ }
    }

    // a change of the working copy, then the save
    private async Task<JsonElement> SaveAsync()
    {
        JsonElement doc = await http.GetFromJsonAsync<JsonElement>("/api/doc?path=song.amplet");
        using HttpResponseMessage put = await http.PutAsJsonAsync(
            "/api/doc", new { path = "song.amplet", text = doc.GetProperty("text").GetString() + "# a line\n", baseVersion = doc.GetProperty("version").GetInt32() });
        Assert.True(put.IsSuccessStatusCode, await put.Content.ReadAsStringAsync());
        using HttpResponseMessage answer = await http.PostAsJsonAsync("/api/doc/save", new { path = "song.amplet" });
        Assert.True(answer.IsSuccessStatusCode, await answer.Content.ReadAsStringAsync());
        return await answer.Content.ReadFromJsonAsync<JsonElement>();
    }

    [Fact]
    public async Task Every_save_answers_as_saved_with_a_warning_beside_it_for_as_long_as_no_checkpoint_can_be_made()
    {
        Assert.Equal(JsonValueKind.Null, (await SaveAsync()).GetProperty("warning").ValueKind);   // it looked and the lock file can be made: null, so the line goes

        string lockFile = Path.Combine(Root, ProjectLayout.AmpleFolder, "locks", "history.lock");
        if (File.Exists(lockFile)) File.Delete(lockFile);
        Directory.CreateDirectory(lockFile);
        // a save that nobody shows (the draft of the code view sends suppressCheckpoint) asks for no checkpoint and says nothing about one
        using (HttpResponseMessage quiet = await http.PostAsJsonAsync("/api/doc/save", new { path = "song.amplet", suppressCheckpoint = true }))
        {
            Assert.False((await quiet.Content.ReadFromJsonAsync<JsonElement>()).TryGetProperty("warning", out _));
        }

        foreach (int _ in new[] { 1, 2, 3 })
        {
            JsonElement answer = await SaveAsync();   // not once: whoever saves first cannot take the line away from the next
            Assert.False(answer.GetProperty("dirty").GetBoolean());
            Assert.Equal("song.amplet", answer.GetProperty("path").GetString());
            Assert.StartsWith("No checkpoint: AMPLE cannot make its lock file in ", answer.GetProperty("warning").GetString(), StringComparison.Ordinal);
        }

        // a text file that is not a song has the same line
        using (HttpResponseMessage file = await http.PutAsJsonAsync("/api/file", new { path = "notes.txt", text = "first\n" }))
        {
            Assert.True(file.IsSuccessStatusCode, await file.Content.ReadAsStringAsync());
        }

        JsonElement copy = await http.GetFromJsonAsync<JsonElement>("/api/wc?path=notes.txt");
        using (HttpResponseMessage put = await http.PutAsJsonAsync("/api/wc", new { path = "notes.txt", text = "first\nsecond\n", baseVersion = copy.GetProperty("version").GetInt64() }))
        {
            Assert.True(put.IsSuccessStatusCode, await put.Content.ReadAsStringAsync());
        }

        using (HttpResponseMessage saved = await http.PostAsJsonAsync("/api/wc/save", new { path = "notes.txt" }))
        {
            Assert.True(saved.IsSuccessStatusCode, await saved.Content.ReadAsStringAsync());
            Assert.StartsWith("No checkpoint: ", (await saved.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("warning").GetString(), StringComparison.Ordinal);
        }

        Directory.Delete(lockFile);
        Assert.Equal(JsonValueKind.Null, (await SaveAsync()).GetProperty("warning").ValueKind);   // the folder works again: said no longer
    }

    // checkpoints switched off while the line stands: the next save looked (there is nothing to make), so the line goes away
    [Fact]
    public async Task With_checkpoints_switched_off_a_save_takes_the_line_away()
    {
        string lockFile = Path.Combine(Root, ProjectLayout.AmpleFolder, "locks", "history.lock");
        if (File.Exists(lockFile)) File.Delete(lockFile);
        Directory.CreateDirectory(lockFile);
        Assert.Equal(JsonValueKind.String, (await SaveAsync()).GetProperty("warning").ValueKind);
        string file = Path.Combine(Root, ProjectLayout.AmpleFolder, ProjectLayout.ProjectFile);
        JsonNode project = JsonNode.Parse(await File.ReadAllTextAsync(file))!;
        project["settings"]!["autoCheckpoint"] = new JsonObject { ["enabled"] = false, ["minutes"] = 10 };
        await File.WriteAllTextAsync(file, project.ToJsonString());
        Assert.Equal(JsonValueKind.Null, (await SaveAsync()).GetProperty("warning").ValueKind);
    }

    // the look is beside the save, never in its way: the song is written, and the answer says so
    [Fact]
    public async Task A_look_that_fails_does_not_fail_the_answer_of_a_save_that_was_written()
    {
        server.Session.AutoCheckpoint!.Look = () => throw new IOException("the folder cannot be read (test)");
        JsonElement answer = await SaveAsync();
        Assert.False(answer.GetProperty("dirty").GetBoolean());
        Assert.False(answer.TryGetProperty("warning", out _));   // not looked: the line of the page stays as it was
        Assert.EndsWith("# a line\n", await File.ReadAllTextAsync(Path.Combine(Root, "song.amplet")), StringComparison.Ordinal);
    }
}
