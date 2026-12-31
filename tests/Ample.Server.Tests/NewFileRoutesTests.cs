using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Ample.Audio.IO;
using Ample.Storage.Projects;

namespace Ample.Server.Tests;

/// <summary>
/// POST /api/file/new makes a text file only when it is not there, and POST /api/file/remove-new takes it away only for who made it, while it is as it was made.
/// An empty file is not a missing file: another window can have made it and be typing in it. The check and the write are one step under the gate of the path.
/// </summary>
public sealed class NewFileRoutesTests : IAsyncLifetime, IDisposable
{
    private string folder = string.Empty;
    private RunningServer server = null!;
    private HttpClient http = null!;

    public async Task InitializeAsync()
    {
        folder = Path.Combine(Path.GetTempPath(), "ample-newfile-" + Guid.NewGuid().ToString("N"));
        using (OpenProject p = await ProjectStore.CreateAsync(new PhysicalFileSystem(), new SystemClock(), new GuidV7Generator(), folder, "demo", null, CancellationToken.None))
        {
        }

        await File.WriteAllTextAsync(Path.Combine(folder, "song.amplet"), "project demo\n");
        server = await AmpleServer.StartAsync(new ServerOptions(folder, global::Ample.Testing.RepoRoot.Folder, LibraryHome: folder + "-library"));
        http = new HttpClient { BaseAddress = new Uri(server.Url) };
        http.DefaultRequestHeaders.Add("X-Ample-Token", server.Token);
    }

    public void Dispose() => http?.Dispose();

    public async Task DisposeAsync()
    {
        await server.DisposeAsync();
        foreach (string path in new[] { folder, folder + "-library" })
        {
            try { Directory.Delete(path, true); } catch (IOException) { }
        }
    }

    private Task<HttpResponseMessage> New(string path) => http.PostAsJsonAsync("/api/file/new", new { path });

    private async Task<string> MadeAsync(string path)
    {
        using HttpResponseMessage answer = await New(path);
        Assert.True(answer.IsSuccessStatusCode, await answer.Content.ReadAsStringAsync());
        return (await answer.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("created").GetString()!;
    }

    private async Task<(bool Removed, string? Why)> RemoveAsync(string path, string created)
    {
        using HttpResponseMessage answer = await http.PostAsJsonAsync("/api/file/remove-new", new { path, created });
        Assert.True(answer.IsSuccessStatusCode, await answer.Content.ReadAsStringAsync());
        JsonElement said = await answer.Content.ReadFromJsonAsync<JsonElement>();
        return (said.GetProperty("removed").GetBoolean(), said.TryGetProperty("why", out JsonElement why) ? why.GetString() : null);
    }

    private async Task TypeIntoAsync(string path, string text)
    {
        JsonElement copy = await http.GetFromJsonAsync<JsonElement>("/api/wc?path=" + Uri.EscapeDataString(path));
        using HttpResponseMessage put = await http.PutAsJsonAsync("/api/wc", new { path, text, baseVersion = copy.GetProperty("version").GetInt64() });
        Assert.True(put.IsSuccessStatusCode, await put.Content.ReadAsStringAsync());
    }

    [Fact]
    public async Task A_file_that_is_not_there_is_made_empty()
    {
        Assert.Equal(32, (await MadeAsync("notes/new.txt")).Length);
        Assert.Equal(string.Empty, await File.ReadAllTextAsync(Path.Combine(folder, "notes", "new.txt")));
    }

    [Theory]
    [InlineData("made in between")]
    [InlineData("")]
    public async Task A_file_that_is_there_is_refused_and_not_touched_also_an_empty_one(string text)
    {
        string file = Path.Combine(folder, "new.txt");
        await File.WriteAllTextAsync(file, text);
        DateTime written = File.GetLastWriteTimeUtc(file);
        await Refusal.Is(await New("new.txt"), HttpStatusCode.Conflict, "AMP5280");
        Assert.Equal(text, await File.ReadAllTextAsync(file));
        Assert.Equal(written, File.GetLastWriteTimeUtc(file));
    }

    [Fact]
    public async Task A_path_with_unsaved_text_is_somebody_elses_also_without_a_file()
    {
        await TypeIntoAsync("draft.txt", "typed in another window, never saved");
        await Refusal.Is(await New("draft.txt"), HttpStatusCode.Conflict, "AMP5280");
        Assert.False(File.Exists(Path.Combine(folder, "draft.txt")));
    }

    [Fact]
    public async Task Only_a_text_file_inside_the_project_is_made_or_taken_away()
    {
        await Refusal.Is(await New("take.wav"), HttpStatusCode.BadRequest, "AMP5285");
        await Refusal.Is(await New("../escape.txt"), HttpStatusCode.BadRequest, "AMP5201");
        await Refusal.Is(await New("ample.lock"), HttpStatusCode.BadRequest, "AMP5285");
        await Refusal.Is(await http.PostAsJsonAsync("/api/file/remove-new", new { path = "../escape.txt", created = "x" }), HttpStatusCode.BadRequest, "AMP5201");
        await Refusal.Is(await http.PostAsJsonAsync("/api/file/remove-new", new { path = "take.wav", created = "x" }), HttpStatusCode.BadRequest, "AMP5285");
        Assert.False(File.Exists(Path.Combine(Path.GetDirectoryName(folder)!, "escape.txt")));
    }

    // two proposals, in one page or in two, that make the same file: one makes it
    [Fact]
    public async Task Of_many_requests_for_the_same_new_file_at_the_same_moment_one_makes_it()
    {
        using HttpClient other = new() { BaseAddress = new Uri(server.Url) };
        other.DefaultRequestHeaders.Add("X-Ample-Token", server.Token);
        HttpResponseMessage[] answers = await Task.WhenAll(Enumerable.Range(0, 24).Select(i => (i % 2 == 0 ? http : other).PostAsJsonAsync("/api/file/new", new { path = "same.txt" })));
        try
        {
            Assert.Single(answers, a => a.IsSuccessStatusCode);
            Assert.Equal(23, answers.Count(a => a.StatusCode == HttpStatusCode.Conflict));
        }
        finally
        {
            foreach (HttpResponseMessage answer in answers) answer.Dispose();
        }
    }

    // The look and the write are one step under the gate of the path: a writer that has the gate first (a save of that file) is waited for, and what it wrote is
    // seen. With the look outside the gate the file of that writer would be emptied.
    [Fact]
    public async Task The_look_and_the_write_are_one_step_under_the_gate_of_the_path()
    {
        string file = Path.Combine(folder, "gated.txt");
        Task<HttpResponseMessage> asked;
        using (await Routes.UploadGates.EnterAsync(file, CancellationToken.None))
        {
            asked = New("gated.txt");
            await Task.Delay(300);   // test-pattern-ok: a request that does not wait for the gate has answered long before this
            Assert.False(asked.IsCompleted, "the request did not wait for the gate of the path");
            await File.WriteAllTextAsync(file, "written by who had the gate");
        }

        await Refusal.Is(await asked.WaitAsync(TimeSpan.FromMinutes(1)), HttpStatusCode.Conflict, "AMP5280");
        Assert.Equal("written by who had the gate", await File.ReadAllTextAsync(file));
    }

    [Fact]
    public async Task A_new_file_is_taken_away_for_who_made_it_while_it_is_as_it_was_made()
    {
        string created = await MadeAsync("gone.txt");
        Assert.Equal((false, "it was not made by this request, or was written since"), await RemoveAsync("gone.txt", "another word"));
        Assert.Equal((false, "it was not made by this request, or was written since"), await RemoveAsync("gone.txt", string.Empty));
        Assert.True(File.Exists(Path.Combine(folder, "gone.txt")));
        Assert.Equal((true, null), await RemoveAsync("gone.txt", created));
        Assert.False(File.Exists(Path.Combine(folder, "gone.txt")));
        Assert.False((await RemoveAsync("gone.txt", created)).Removed);   // not twice, and not a file of that name that somebody makes later
        await File.WriteAllTextAsync(Path.Combine(folder, "gone.txt"), string.Empty);
        Assert.False((await RemoveAsync("gone.txt", created)).Removed);
        Assert.True(File.Exists(Path.Combine(folder, "gone.txt")));
    }

    [Theory]
    [InlineData("a text on the disk")]
    [InlineData("unsaved text")]
    [InlineData("a write through the server")]
    [InlineData("a save of its working copy")]
    public async Task A_new_file_that_somebody_touched_stays(string touch)
    {
        string created = await MadeAsync("kept.txt"), file = Path.Combine(folder, "kept.txt");
        switch (touch)
        {
            case "a text on the disk":
                await File.WriteAllTextAsync(file, "saved by another program");
                break;
            case "unsaved text":
                await TypeIntoAsync("kept.txt", "typed in another window");
                break;
            case "a write through the server":
                using (HttpResponseMessage put = await http.PutAsJsonAsync("/api/file", new { path = "kept.txt", text = string.Empty }))   // empty again, but somebody's now
                {
                    Assert.True(put.IsSuccessStatusCode);
                }

                break;
            default:
                await TypeIntoAsync("kept.txt", "typed and saved");
                using (HttpResponseMessage saved = await http.PostAsJsonAsync("/api/wc/save", new { path = "kept.txt", suppressCheckpoint = true }))
                {
                    Assert.True(saved.IsSuccessStatusCode, await saved.Content.ReadAsStringAsync());
                }

                await File.WriteAllTextAsync(file, string.Empty);   // and emptied on the disk: still not the file that was made
                break;
        }

        (bool removed, string? why) = await RemoveAsync("kept.txt", created);
        Assert.False(removed);
        Assert.NotNull(why);
        Assert.True(File.Exists(file));
    }
}
