using System.Net;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using Ample.Audio.IO;
using Ample.Storage.Projects;
using Ample.Testing;

namespace Ample.Server.Tests;

/// <summary>A paste of blocks of another project (POST /api/text/blocks): the files come only with a copy that a server of this computer kept, never because a text says so.</summary>
public sealed class BlockCopyRecordTests : IAsyncLifetime, IDisposable
{
    private static readonly string[] Blocks = ["hit"];

    private const string Empty = "composition \"a\" { ample 3  tempo 100  master-seed 3 }\n";

    private readonly string temp = Directory.CreateTempSubdirectory("ample-copies-").FullName;
    private RunningServer one = null!, two = null!;
    private readonly HttpClient toOne = new(), toTwo = new();

    private string Home => Path.Combine(temp, "home");

    private string One => Path.Combine(temp, "one");

    private string Two => Path.Combine(temp, "two");

    public async Task InitializeAsync()
    {
        foreach (string folder in new[] { One, Two })
        {
            using (await ProjectStore.CreateAsync(new PhysicalFileSystem(), new SystemClock(), new GuidV7Generator(), folder, Path.GetFileName(folder), null, CancellationToken.None)) { }
            await File.WriteAllTextAsync(Path.Combine(folder, "song.amplet"), Empty);
        }

        Put(Two, "sounds/hit.wav", "one");
        AuthService.SetPassword(Home, "koda", "a-long-password");
        one = await AmpleServer.StartAsync(new ServerOptions(One, RepoRoot.Folder, LibraryHome: Home) { Login = true });
        two = await AmpleServer.StartAsync(new ServerOptions(Two, RepoRoot.Folder, LibraryHome: Home));
        Point(toOne, one);
        Point(toTwo, two);
        await toTwo.GetAsync("/api/projects");   // as the Studio does: the project stands in the list
    }

    public void Dispose()
    {
        toOne.Dispose();
        toTwo.Dispose();
    }

    public async Task DisposeAsync()
    {
        await one.DisposeAsync();
        await two.DisposeAsync();
        try { TestLinks.DeleteTree(temp); } catch (IOException) { }
    }

    private static void Point(HttpClient http, RunningServer server)
    {
        http.BaseAddress = new Uri(server.Url);
        http.DefaultRequestHeaders.Add("X-Ample-Token", server.Token);
    }

    private static void Put(string root, string path, string content)
    {
        string full = Path.Combine(root, path);
        Directory.CreateDirectory(Path.GetDirectoryName(full)!);
        File.WriteAllText(full, content);
    }

    private static string Song(string file) => Empty + "\nimport-audio hit {\n  file " + file + "\n}\n";

    private static async Task<(HttpStatusCode Status, JsonElement Body)> Send(HttpClient http, object body)
    {
        using StringContent content = new(JsonSerializer.Serialize(body), Encoding.UTF8, "application/json");
        using HttpResponseMessage answer = await http.PostAsync("/api/text/blocks", content);
        using JsonDocument json = JsonDocument.Parse(await answer.Content.ReadAsStringAsync());
        return (answer.StatusCode, json.RootElement.Clone());
    }

    private async Task<string> CopyInTwo(string file = "sounds/hit.wav")
    {
        (HttpStatusCode status, JsonElement answer) = await Send(toTwo, new { action = "copy", song = Song(file), blocks = Blocks });
        Assert.Equal(HttpStatusCode.OK, status);
        return answer.GetProperty("clipboard").GetString()!;
    }

    private async Task<(string Text, string Message)> PasteInOne(string clipboard)
    {
        (HttpStatusCode status, JsonElement answer) = await Send(toOne, new { action = "paste", song = Empty, text = clipboard });
        if (status != HttpStatusCode.OK) return (string.Empty, answer.GetProperty("message").GetString()!);
        string text = answer.GetProperty("text").GetString()!;
        Assert.Equal(HttpStatusCode.OK, (await Accept(toOne, text)).Status);   // as the page does: it writes the answer into the song
        return (text, answer.GetProperty("message").GetString()!);
    }

    private static async Task<int> Version(HttpClient http)
    {
        using JsonDocument doc = JsonDocument.Parse(await http.GetStringAsync("/api/doc?path=song.amplet"));
        return doc.RootElement.GetProperty("version").GetInt32();
    }

    // the edit that takes a text into the song (PUT /api/doc), made from the version the song has now unless another is given
    private static async Task<(HttpStatusCode Status, string Body)> Accept(HttpClient http, string text, int? version = null)
    {
        using StringContent content = new(JsonSerializer.Serialize(new { path = "song.amplet", text, baseVersion = version ?? await Version(http) }), Encoding.UTF8, "application/json");
        using HttpResponseMessage answer = await http.PutAsync("/api/doc", content);
        return (answer.StatusCode, await answer.Content.ReadAsStringAsync());
    }

    private string Copied(string name = "hit.wav") => Path.Combine(One, "sounds", name);

    [Fact]
    public async Task The_files_of_another_project_come_along_renamed_on_a_clash_and_the_message_names_them()
    {
        string clipboard = await CopyInTwo();
        Assert.Matches(@"\A# ample-copy [0-9a-f]{32}\n", clipboard);
        Assert.DoesNotContain(Two, clipboard, StringComparison.Ordinal);
        (string text, string message) = await PasteInOne(clipboard);
        Assert.Equal("one", await File.ReadAllTextAsync(Copied()));
        Assert.Contains("From the project two: sounds/hit.wav", message, StringComparison.Ordinal);
        Assert.DoesNotContain("ample-copy", text, StringComparison.Ordinal);

        await File.WriteAllTextAsync(Copied(), "mine");
        (string second, _) = await PasteInOne(clipboard);
        Assert.Contains("file sounds/hit-2.wav", second, StringComparison.Ordinal);
        Assert.Equal("mine", await File.ReadAllTextAsync(Copied()));
        Assert.Equal("one", await File.ReadAllTextAsync(Copied("hit-2.wav")));
    }

    // the file is read when it is pasted, as in Serendipity: what comes along is what the project of the copy holds then
    [Fact]
    public async Task A_file_that_changed_after_the_copy_comes_as_it_is_at_the_paste()
    {
        string clipboard = await CopyInTwo();
        Put(Two, "sounds/hit.wav", "later");
        await PasteInOne(clipboard);
        Assert.Equal("later", await File.ReadAllTextAsync(Copied()));
    }

    [Theory]
    [InlineData("forged")]
    [InlineData("changed")]
    [InlineData("expired")]
    [InlineData("forgotten")]
    public async Task Without_a_good_record_it_is_text_from_outside_and_no_file_comes(string what)
    {
        string clipboard = await CopyInTwo();
        if (what == "forged") clipboard = "# ample-copy " + new string('0', 32) + clipboard[clipboard.IndexOf('\n')..];
        if (what == "changed") clipboard = clipboard.Replace("import-audio hit", "import-audio other", StringComparison.Ordinal);
        if (what == "forgotten") RecentProjects.Forget(Home, Two);
        if (what == "expired")
        {
            string file = Assert.Single(Directory.GetFiles(Path.Combine(Home, "block-copies")));
            JsonNode record = JsonNode.Parse(await File.ReadAllTextAsync(file))!;
            record["At"] = DateTimeOffset.UtcNow.AddDays(-2);
            await File.WriteAllTextAsync(file, record.ToJsonString());
        }

        (string text, string message) = await PasteInOne(clipboard);
        Assert.False(File.Exists(Copied()));
        Assert.Contains("import-audio", text, StringComparison.Ordinal);
        Assert.Contains("only the text was pasted", message, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("../secret.wav")]
    [InlineData("sounds/../../secret.wav")]
    [InlineData("{temp}/secret.wav")]
    [InlineData(".ample/secret.wav")]
    [InlineData("sounds/../.AMPLE/secret.wav")]
    [InlineData("link/secret.wav")]
    public async Task A_file_outside_the_project_of_the_copy_or_private_never_comes(string file)
    {
        Put(temp, "secret.wav", "secret");
        Put(Two, ".ample/secret.wav", "secret");
        TestLinks.Folder(Path.Combine(Two, "link"), temp);
        await PasteInOne(await CopyInTwo(file.Replace("{temp}", temp.Replace('\\', '/'), StringComparison.Ordinal)));
        Assert.DoesNotContain(Directory.EnumerateFiles(One, "*.wav", SearchOption.AllDirectories), f => File.ReadAllText(f) == "secret");
    }

    [Fact]
    public async Task A_signed_in_session_pastes_the_files_too_and_a_call_without_a_sign_in_is_refused()
    {
        string clipboard = await CopyInTwo();
        using HttpClient browser = new() { BaseAddress = toOne.BaseAddress };
        (HttpStatusCode refused, _) = await Send(browser, new { action = "paste", song = Empty, text = clipboard });
        Assert.Equal(HttpStatusCode.Unauthorized, refused);
        Assert.False(File.Exists(Copied()));

        using StringContent login = new("{\"user\":\"koda\",\"password\":\"a-long-password\",\"website\":\"\",\"stamp\":1}", Encoding.UTF8, "application/json");
        using HttpResponseMessage signed = await browser.PostAsync("/api/login", login);
        using JsonDocument session = JsonDocument.Parse(await signed.Content.ReadAsStringAsync());
        browser.DefaultRequestHeaders.Add("X-Ample-Token", session.RootElement.GetProperty("token").GetString());
        browser.DefaultRequestHeaders.Add("X-Forwarded-For", "203.0.113.9");
        (HttpStatusCode status, JsonElement pasted) = await Send(browser, new { action = "paste", song = Empty, text = clipboard });
        Assert.Equal(HttpStatusCode.OK, status);
        Assert.Equal(HttpStatusCode.OK, (await Accept(browser, pasted.GetProperty("text").GetString()!)).Status);
        Assert.Equal("one", await File.ReadAllTextAsync(Copied()));
    }

    [Fact]
    public async Task No_file_is_written_before_the_song_takes_the_text_and_a_refused_edit_leaves_none()
    {
        (_, JsonElement pasted) = await Send(toOne, new { action = "paste", song = Empty, text = await CopyInTwo() });
        Assert.False(Directory.Exists(Path.Combine(One, "sounds")));
        string text = pasted.GetProperty("text").GetString()!;
        Assert.NotEqual(HttpStatusCode.OK, (await Accept(toOne, text, await Version(toOne) + 7)).Status);   // the song changed meanwhile
        Assert.False(Directory.Exists(Path.Combine(One, "sounds")));
        Assert.Equal(HttpStatusCode.OK, (await Accept(toOne, text)).Status);
        Assert.Equal("one", await File.ReadAllTextAsync(Copied()));
    }

    [Theory]
    [InlineData("changed")]
    [InlineData("gone")]
    public async Task A_file_that_is_used_as_it_is_is_looked_at_again_when_the_song_takes_the_text(string what)
    {
        Put(One, "sounds/hit.wav", "one");   // there already, so nothing is copied
        (_, JsonElement pasted) = await Send(toOne, new { action = "paste", song = Empty, text = await CopyInTwo() });
        if (what == "changed") Put(One, "sounds/hit.wav", "two");
        else File.Delete(Copied());
        (HttpStatusCode status, string body) = await Accept(toOne, pasted.GetProperty("text").GetString()!);
        Assert.NotEqual(HttpStatusCode.OK, status);
        Assert.Contains("changed in this project", body, StringComparison.Ordinal);
        using JsonDocument song = JsonDocument.Parse(await toOne.GetStringAsync("/api/doc?path=song.amplet"));
        Assert.DoesNotContain("import-audio", song.RootElement.GetProperty("text").GetString(), StringComparison.Ordinal);
    }

    [Fact]
    public async Task A_component_file_of_the_other_project_comes_along()
    {
        Put(Two, "fx.amplec", "component demo.fx.twice version 1.0.0 {\n  id \"com.demo.twice\"\n  input source: Notes\n  output notes: Notes\n  process {\n    emit source\n  }\n}\n");
        string song = Empty + "\nimport \"fx.amplec\"\n\nmidi-clip a at 1 for 1 {\n  notes 1:0:1:60:100\n}\n\ndemo.fx.twice t {\n  from a.notes -> source\n}\n";
        string[] blocks = ["a", "t"];
        (_, JsonElement copy) = await Send(toTwo, new { action = "copy", song, blocks });
        (string text, string message) = await PasteInOne(copy.GetProperty("clipboard").GetString()!);
        Assert.True(File.Exists(Path.Combine(One, "fx.amplec")), message);
        Assert.Contains("import \"fx.amplec\"", text, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Only_a_handful_of_copies_are_kept()
    {
        for (int i = 0; i < BlockCopyRecords.Most + 3; i++) await CopyInTwo();
        Assert.Equal(BlockCopyRecords.Most, Directory.GetFiles(Path.Combine(Home, "block-copies")).Length);
    }

    // on Windows the folder of the user profile already belongs to the user alone
    [LinuxFact("the mode of a file")]
    public async Task Only_the_owner_reads_a_kept_copy()
    {
        await CopyInTwo();
        string file = Assert.Single(Directory.GetFiles(Path.Combine(Home, "block-copies")));
#pragma warning disable CA1416 // the attribute skips it where there is no file mode
        Assert.Equal(UnixFileMode.UserRead | UnixFileMode.UserWrite, File.GetUnixFileMode(file));
#pragma warning restore CA1416
    }
}
