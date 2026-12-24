using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Ample.Audio.IO;
using Ample.Core.Abstractions;
using Ample.Storage.Projects;

namespace Ample.Server.Tests;

/// <summary>
/// A link inside a project that leads into its private folder (.ample) (security finding 122, issue #2535): the text of <c>notes/x.json</c> does not name the
/// private folder, so every text check passed and the routes read and wrote <c>.ample/x.json</c>. <see cref="ProjectPath.Resolve(IFileSystem, string, string, IReadOnlyCollection{string}?)"/>
/// now decides on where a link really ends, so every caller is covered by one rule. Each case asserts the exact status, the exact code and that nothing was
/// read or written.
/// </summary>
public sealed class LinkIntoPrivateTests : IAsyncLifetime, IDisposable
{
    private const string Marker = "private-marker-122";
    private string folder = string.Empty;
    private RunningServer server = null!;
    private HttpClient http = null!;

    private string Private => Path.Combine(folder, ".ample");

    public async Task InitializeAsync()
    {
        folder = Path.Combine(Path.GetTempPath(), "ample-link-private-" + Guid.NewGuid().ToString("N"));
        using (OpenProject p = await ProjectStore.CreateAsync(new PhysicalFileSystem(), new SystemClock(), new GuidV7Generator(), folder, "demo", null, CancellationToken.None))
        {
            _ = p;
        }

        await File.WriteAllTextAsync(Path.Combine(folder, "song.amplet"), "project demo\n");
        await File.WriteAllTextAsync(Path.Combine(Private, "secret.json"), "{\"x\":\"" + Marker + "\"}");
        await File.WriteAllTextAsync(Path.Combine(Private, "secret.amplet"), "project " + Marker + "\n");
        Directory.CreateDirectory(Path.Combine(Private, "ai"));
        await File.WriteAllTextAsync(Path.Combine(Private, "ai", "grants.json"), "{\"g\":\"" + Marker + "\"}");
        Assert.True(MakeLink(Path.Combine(folder, "notes"), Private), "the test could not make a link (a junction on Windows, a symbolic link elsewhere)");
        Assert.True(MakeLink(Path.Combine(folder, "chain"), Path.Combine(folder, "notes")), "the test could not make a link to a link");
        Assert.True(MakeLink(Path.Combine(folder, "deep"), Path.Combine(Private, "ai")), "the test could not make a link into a folder of .ample");
        server = await AmpleServer.StartAsync(new ServerOptions(folder, FindAmpleRoot(), LibraryHome: folder + "-library"));
        http = new HttpClient { BaseAddress = new Uri(server.Url) };
        http.DefaultRequestHeaders.Add("X-Ample-Token", server.Token);
    }

    public void Dispose() => http?.Dispose();

    public async Task DisposeAsync()
    {
        Dispose();
        await server.DisposeAsync();
        foreach (string link in new[] { "chain", "notes", "deep" })
        {
            try { Directory.Delete(Path.Combine(folder, link)); } catch (IOException) { }   // the link itself, never what it shows
        }

        try
        {
            Directory.Delete(folder, true);
            Directory.Delete(folder + "-library", true);
        }
        catch (IOException)
        {
        }
    }

    public static TheoryData<string> Spellings => new() { "notes/secret.json", "./notes/secret.json", "chain/secret.json", "deep/grants.json", "x/../notes/secret.json" };

    [Theory]
    [MemberData(nameof(Spellings))]
    public async Task A_text_file_through_a_link_into_the_private_folder_is_not_read(string path)
    {
        using HttpResponseMessage r = await http.GetAsync("/api/file?path=" + Uri.EscapeDataString(path));
        await Refused(r, HttpStatusCode.BadRequest, "AMP5202");
    }

    [Theory]
    [MemberData(nameof(Spellings))]
    public async Task A_text_file_through_a_link_into_the_private_folder_is_not_written(string path)
    {
        string name = Path.GetFileName(path).Replace(".json", "-new.json", StringComparison.Ordinal);
        string written = path[..^Path.GetFileName(path).Length] + name;
        using HttpResponseMessage r = await http.PutAsJsonAsync("/api/file", new { path = written, text = "written" });
        await Refused(r, HttpStatusCode.BadRequest, "AMP5202");
        Assert.Empty(Directory.GetFiles(Private, "*-new.json", SearchOption.AllDirectories));
    }

    [Fact]
    public async Task The_working_copy_routes_refuse_a_path_through_the_link()
    {
        using (HttpResponseMessage get = await http.GetAsync("/api/wc?path=" + Uri.EscapeDataString("notes/secret.json")))
        {
            await Refused(get, HttpStatusCode.BadRequest, "AMP5202");
        }

        using (HttpResponseMessage put = await http.PutAsJsonAsync("/api/wc", new { path = "notes/wc-new.json", text = "draft", baseVersion = 0 }))
        {
            await Refused(put, HttpStatusCode.BadRequest, "AMP5202");
        }

        using (HttpResponseMessage save = await http.PostAsJsonAsync("/api/wc/save", new { path = "notes/wc-new.json" }))
        {
            await Refused(save, HttpStatusCode.BadRequest, "AMP5202");
        }

        Assert.False(File.Exists(Path.Combine(Private, "wc-new.json")));
        Assert.Equal("{\"x\":\"" + Marker + "\"}", await File.ReadAllTextAsync(Path.Combine(Private, "secret.json")));
    }

    [Theory]
    [InlineData(".ample/secret.json")]
    [InlineData("./.AMPLE/secret.json")]
    [InlineData("notes/secret.json")]
    public async Task The_editor_parse_does_not_read_a_bake_file_in_the_private_folder(string file)
    {
        // a bake stage names its file; the editor reads it as the build does (EngineFiles: never the private folder), so it is missing (AMP2033)
        await File.WriteAllTextAsync(Path.Combine(folder, "bake.amplet"), "composition \"x\" { ample 1  tempo 120  master-seed 1 }\n\n"
            + "midi-clip a at 1 for 1 {\n  notes \"1:0:1:60:100\"\n}\n\nmidi-clip b at 2 for 1 {\n  notes a.notes\n    |> bake s {\n      file \"" + file + "\"\n    }\n}\n");
        string text = await http.GetStringAsync("/api/doc?path=bake.amplet");
        Assert.DoesNotContain(Marker, text, StringComparison.Ordinal);
        Assert.Contains("AMP2033", text, StringComparison.Ordinal);

        // the bake route reads the stage's file the same way
        using HttpResponseMessage bake = await http.PostAsJsonAsync("/api/notes/bake", new { path = "bake.amplet", block = "b" });
        Assert.DoesNotContain(Marker, await bake.Content.ReadAsStringAsync(), StringComparison.Ordinal);
    }

    /// <summary>
    /// Security finding 182 (SA-07): the notes the piano roll asks for (origins, steps) and the bake route had a reader of their own that let <c>.ample/x</c>
    /// through. The answers must be the same whether the private file is there or not, so nothing of it, not even that it exists, reaches them.
    /// </summary>
    [Theory]
    [InlineData(".ample/secret.notes")]
    [InlineData("./.ample/secret.notes")]
    [InlineData("x/../.ample/secret.notes")]
    [InlineData("notes/secret.notes")]
    public async Task The_notes_routes_do_not_read_a_bake_file_in_the_private_folder(string file)
    {
        // the control: the same file outside .ample is read, so both answers change with it
        (string[] with, string[] without) = await NotesWithAndWithout("own.notes", Path.Combine(folder, "own.notes"));
        Assert.NotEqual(without[0], with[0]);
        Assert.NotEqual(without[1], with[1]);
        (with, without) = await NotesWithAndWithout(file, Path.Combine(Private, "secret.notes"));
        Assert.Equal(without, with);
    }

    // the answers of the two routes (a new bake stage after the first reads the first) for a clip whose baked notes are in this file, first with the file and then without it
    private async Task<(string[] With, string[] Without)> NotesWithAndWithout(string file, string onDisk)
    {
        string song = "baked-" + Guid.NewGuid().ToString("N") + ".amplet";   // a name of its own: the server keeps the text of a song it has open
        await File.WriteAllTextAsync(Path.Combine(folder, song), "composition \"x\" { ample 1  tempo 120  master-seed 1 }\n\n"
            + "midi-clip a at 1 for 1 {\n  notes \"1:0:1:60:100\"\n}\n\nmidi-clip b at 2 for 1 {\n  notes a.notes\n    |> bake s {\n      file \"" + file
            + "\"\n    }\n}\n");
        await File.WriteAllTextAsync(onDisk, "1:0:1:61:77\n");
        string[] with = await NotesOf(song);
        File.Delete(onDisk);
        return (with, await NotesOf(song));
    }

    private async Task<string[]> NotesOf(string song)
    {
        using HttpResponseMessage clip = await http.PostAsJsonAsync("/api/midi/clip-notes", new { path = song, block = "b", origins = true, steps = true });
        using HttpResponseMessage bake = await http.PostAsJsonAsync("/api/notes/bake", new { path = song, block = "b", stage = "after" });
        return [await clip.Content.ReadAsStringAsync(), await bake.Content.ReadAsStringAsync()];
    }

    [Fact]
    public async Task The_language_server_parses_with_the_project_layers_and_never_reads_the_private_folder()
    {
        // the project allows 2 oscillators; the language server's parse must say so (AMP1126) as the editor parse does, and a bake file in .ample is missing
        string projectFile = Path.Combine(Private, ProjectLayout.ProjectFile);
        ProjectManifest m = ProjectFile.Parse(await File.ReadAllTextAsync(projectFile));
        await File.WriteAllTextAsync(projectFile, ProjectFile.Serialize(m with { Settings = m.Settings with { Limits = new Dictionary<string, string> { ["oscillators"] = "2" } } }));
        string song = "composition \"x\" { ample 3  tempo 120  master-seed 1 }\n\nmidi-clip a at 1 for 1 {\n  notes \"1:0:1:60:100\"\n}\n\n"
            + "midi-clip b at 2 for 1 {\n  notes a.notes\n    |> bake s {\n      file \".ample/secret.json\"\n    }\n}\n\n"
            + "synth s3 at 1 for 1 {\n  osc 1 { wave saw }\n  osc 2 { wave square }\n  osc 3 { wave sine }\n}\n";

        using System.Net.WebSockets.ClientWebSocket ws = new();
        ws.Options.SetRequestHeader("Cookie", "ample-token=" + server.Token);
        await ws.ConnectAsync(new Uri(server.Url.Replace("http://", "ws://", StringComparison.Ordinal) + "/lsp"), CancellationToken.None);
        async Task SendAsync(object o) =>
            await ws.SendAsync(System.Text.Encoding.UTF8.GetBytes(JsonSerializer.Serialize(o)), System.Net.WebSockets.WebSocketMessageType.Text, true, CancellationToken.None);
        async Task<string> ReceiveAsync(string method)
        {
            byte[] buf = new byte[256 * 1024];
            for (; ; )
            {
                System.Net.WebSockets.WebSocketReceiveResult r = await ws.ReceiveAsync(buf, CancellationToken.None).WaitAsync(TimeSpan.FromSeconds(20));
                string text = System.Text.Encoding.UTF8.GetString(buf, 0, r.Count);
                if (text.Contains("\"" + method + "\"", StringComparison.Ordinal) || method.Length == 0) return text;
            }
        }

        await SendAsync(new { jsonrpc = "2.0", id = 1, method = "initialize", @params = new { capabilities = new { } } });
        _ = await ReceiveAsync(string.Empty);
        var document = new { uri = "file:///layers.amplet", languageId = "amplet", version = 1, text = song };
        await SendAsync(new { jsonrpc = "2.0", method = "textDocument/didOpen", @params = new { textDocument = document } });
        string diagnostics = await ReceiveAsync("textDocument/publishDiagnostics");
        Assert.DoesNotContain(Marker, diagnostics, StringComparison.Ordinal);
        Assert.Contains("AMP2033", diagnostics, StringComparison.Ordinal);
        Assert.Contains("AMP1126", diagnostics, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("notes/secret.amplet")]
    [InlineData("chain/secret.amplet")]
    [InlineData(".ample/secret.amplet")]
    [InlineData("./.AMPLE/secret.amplet")]
    public async Task A_song_in_the_private_folder_is_not_opened_by_its_text_nor_through_a_link(string path)
    {
        using HttpResponseMessage r = await http.GetAsync("/api/doc?path=" + Uri.EscapeDataString(path));
        await Refused(r, HttpStatusCode.BadRequest, "AMP5202");
    }

    [Fact]
    public void The_assistant_reads_no_text_file_through_the_link()
    {
        ProjectSession session = (ProjectSession)typeof(RunningServer).GetField("session", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance)!
            .GetValue(server)!;   // the session of the running server: a second session would open the project a second time
        AmpleException ex = Assert.Throws<AmpleException>(() => AiContext.File_(session, "notes/secret.json", 0));
        Assert.Equal("AMP5202", ex.DiagnosticCode);
        Assert.DoesNotContain(Marker, ex.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void The_one_rule_refuses_the_link_and_keeps_the_text_of_the_private_folder_to_its_callers()
    {
        PhysicalFileSystem fs = new();
        foreach (string path in new[] { "notes/secret.json", "chain/secret.json", "deep/grants.json", "notes/missing/new.json", "notes" })
        {
            Assert.Equal("AMP5202", Assert.Throws<AmpleException>(() => ProjectPath.Resolve(fs, folder, path)).DiagnosticCode);
        }

        // a path whose text names the private folder is left to the caller's own text rule (the server itself keeps its files there)
        Assert.Equal(Path.Combine(Private, "secret.json"), ProjectPath.Resolve(fs, folder, ".ample/secret.json"));
        Assert.Equal(Path.Combine(folder, "song.amplet"), ProjectPath.Resolve(fs, folder, "song.amplet"));
    }

    [Fact]
    public void A_walk_of_the_project_leaves_the_links_into_the_private_folder_out()
    {
        string[] files = [.. LinkWalk.Files(folder).Select(f => Path.GetRelativePath(folder, f).Replace('\\', '/'))];
        Assert.Contains(".ample/secret.json", files);
        Assert.DoesNotContain(files, f => f.StartsWith("notes/", StringComparison.Ordinal) || f.StartsWith("chain/", StringComparison.Ordinal) || f.StartsWith("deep/", StringComparison.Ordinal));
        string[] left = [.. LinkWalk.LeftOut(folder).Select(l => Path.GetFileName(l)).Order(StringComparer.Ordinal)];
        Assert.Equal(["chain", "deep", "notes"], left);
    }

    private static async Task Refused(HttpResponseMessage r, HttpStatusCode status, string code)
    {
        string body = await r.Content.ReadAsStringAsync();
        Assert.Equal(status, r.StatusCode);
        using JsonDocument json = JsonDocument.Parse(body);
        Assert.Equal(code, json.RootElement.GetProperty("code").GetString());
        Assert.DoesNotContain(Marker, body, StringComparison.Ordinal);
    }

    private static bool MakeLink(string link, string target)
    {
        if (OperatingSystem.IsWindows())
        {
            return Junction.TryCreate(link, target);
        }

        Directory.CreateSymbolicLink(link, target);
        return Directory.Exists(link);
    }

    private static string FindAmpleRoot()
    {
        string? dir = global::Ample.Testing.RepoRoot.Folder;
        return dir ?? throw new InvalidOperationException("global.json not found.");
    }
}
