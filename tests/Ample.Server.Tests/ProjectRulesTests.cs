using System.Net;
using System.Net.Http.Json;
using System.Net.WebSockets;
using System.Text;
using System.Text.Json;
using Ample.Testing;

namespace Ample.Server.Tests;

/// <summary>Every place of the server that reads a song of the project does so with the rules of the project as they are now (one factory of parse options).</summary>
public sealed class ProjectRulesTests : IAsyncLifetime, IDisposable
{
    private readonly string folder = Path.Combine(Path.GetTempPath(), "ample-rules-" + Guid.NewGuid().ToString("N"));
    private RunningServer server = null!;
    private HttpClient http = null!;

    public async Task InitializeAsync()
    {
        RuledProject.Create(folder);
        server = await AmpleServer.StartAsync(new ServerOptions(folder, RepoRoot.Folder, LibraryHome: folder + "-library"));
        http = new HttpClient { BaseAddress = new Uri(server.Url) };
        http.DefaultRequestHeaders.Add("X-Ample-Token", server.Token);
    }

    public void Dispose() => http?.Dispose();

    public async Task DisposeAsync()
    {
        http.Dispose();
        await server.DisposeAsync();
        foreach (string f in new[] { folder, folder + "-library" })
        {
            try { Directory.Delete(f, true); }
            catch (IOException) { }   // a file the server still holds
        }
    }

    private static IEnumerable<(int Line, string Code, string Message)> Of(JsonElement answer) =>
        [.. answer.GetProperty("diagnostics").EnumerateArray().Select(d => (d.GetProperty("line").GetInt32(), d.GetProperty("code").GetString()!, d.GetProperty("message").GetString()!))];

    private async Task<JsonElement> Post(string path, object body)
    {
        using HttpResponseMessage r = await http.PostAsJsonAsync(path, body, CancellationToken.None);
        string text = await r.Content.ReadAsStringAsync(CancellationToken.None);
        Assert.True(r.StatusCode == HttpStatusCode.OK, text);
        return JsonDocument.Parse(text).RootElement.Clone();
    }

    [Fact]
    public async Task The_document_and_the_typed_text_report_what_the_project_does_not_allow_with_the_settings_of_now()
    {
        async Task<IEnumerable<(int, string, string)>> Doc() => Of(await http.GetFromJsonAsync<JsonElement>("/api/doc?path=song.amplet", CancellationToken.None));

        Assert.Empty(RuledProject.Missing(await Doc()));
        Assert.Empty(RuledProject.Missing(Of(await Post("/api/doc/parse", new { text = RuledProject.Song }))));

        RuledProject.WriteSettings(folder, string.Empty);   // project.json changed by hand while the server runs
        Assert.Equal(RuledProject.Problems.Count, RuledProject.Missing(await Doc()).Count);
        RuledProject.WriteSettings(folder, RuledProject.Rules);
        Assert.Empty(RuledProject.Missing(await Doc()));
    }

    [Fact]
    public async Task The_language_server_of_the_page_reports_the_same()
    {
        using ClientWebSocket ws = new();
        ws.Options.SetRequestHeader("Cookie", "ample-token=" + server.Token);
        using CancellationTokenSource limit = new(TimeSpan.FromMinutes(1));
        await ws.ConnectAsync(new Uri(server.Url.Replace("http://", "ws://", StringComparison.Ordinal) + "/lsp"), limit.Token);
        async Task Send(object o) => await ws.SendAsync(Encoding.UTF8.GetBytes(JsonSerializer.Serialize(o)), WebSocketMessageType.Text, true, limit.Token);
        async Task<JsonElement> Receive()
        {
            using MemoryStream all = new();
            byte[] part = new byte[16 * 1024];
            WebSocketReceiveResult r;
            do
            {
                r = await ws.ReceiveAsync(part, limit.Token);
                all.Write(part, 0, r.Count);
            }
            while (!r.EndOfMessage);
            return JsonDocument.Parse(Encoding.UTF8.GetString(all.ToArray())).RootElement.Clone();
        }

        await Send(new { jsonrpc = "2.0", id = 1, method = "initialize", @params = new { capabilities = new { } } });
        _ = await Receive();
        await Send(new
        {
            jsonrpc = "2.0",
            method = "textDocument/didOpen",
            @params = new { textDocument = new { uri = "file:///song.amplet", languageId = "amplet", version = 1, text = RuledProject.Song } },
        });
        JsonElement diag;
        do diag = await Receive();
        while (!(diag.TryGetProperty("method", out JsonElement m) && m.GetString() == "textDocument/publishDiagnostics"));
        Assert.Empty(RuledProject.Missing(diag.GetProperty("params").GetProperty("diagnostics").EnumerateArray().Select(d => (
            d.GetProperty("range").GetProperty("start").GetProperty("line").GetInt32() + 1, d.GetProperty("code").GetString()!, d.GetProperty("message").GetString()!))));
    }

    [Fact]
    public async Task Notes_are_not_baked_with_a_capability_the_project_switched_off()
    {
        using (HttpResponseMessage refused = await http.PostAsJsonAsync("/api/notes/bake", new { path = "song.amplet", block = RuledProject.Clip }, CancellationToken.None))
        {
            Assert.NotEqual(HttpStatusCode.OK, refused.StatusCode);
            Assert.Contains("clock", await refused.Content.ReadAsStringAsync(CancellationToken.None), StringComparison.Ordinal);
        }

        RuledProject.WriteSettings(folder, string.Empty);
        Assert.Equal(1, (await Post("/api/notes/bake", new { path = "song.amplet", block = RuledProject.Clip })).GetProperty("notes").GetInt32());
    }

    // what the web's piano roll shows of a pipeline, and where each note comes from
    [Fact]
    public async Task The_piano_roll_does_not_run_what_the_project_does_not_allow()
    {
        const string ask = "/api/midi/clip-notes";
        object body = new { path = "song.amplet", block = RuledProject.Clip, origins = true, steps = true };
        using (HttpResponseMessage answer = await http.PostAsJsonAsync(ask, body, CancellationToken.None))
        {
            Assert.Equal(HttpStatusCode.BadRequest, answer.StatusCode);   // no notes: the clip has the problem the editor shows (AMP2077)
        }

        RuledProject.WriteSettings(folder, string.Empty);
        JsonElement made = await Post(ask, body);
        Assert.NotEqual(string.Empty, made.GetProperty("stepsText").GetString());
        Assert.Equal(1, made.GetProperty("origins").GetArrayLength());
    }

    [Fact]
    [Trait("Speed", "Slow")]
    public async Task A_song_that_imports_one_that_breaks_the_rules_is_not_built()
    {
        await File.WriteAllTextAsync(Path.Combine(folder, "outer.amplet"), RuledProject.Importing);
        object build = new { path = "outer.amplet", intent = "bake" };
        using (HttpResponseMessage answer = await http.PostAsJsonAsync("/api/build", build, CancellationToken.None))
        {
            Assert.Contains("disabled by project policy", await answer.Content.ReadAsStringAsync(CancellationToken.None), StringComparison.Ordinal);
        }

        RuledProject.WriteSettings(folder, string.Empty);
        JsonElement built = await Post("/api/build", build);
        Assert.Contains(built.GetProperty("blocks").EnumerateArray(), b => b.GetProperty("block").GetString() == "intro" && b.GetProperty("status").GetString() == "rendered");
    }

    // docs/history.md: a saved state has its own files, the rules are those of the project now (they are no part of a state); its text never changes by them
    [Fact]
    public async Task A_state_of_the_history_is_read_with_its_own_files_and_the_rules_of_now()
    {
        string clip = "composition \"then\" { ample 3  tempo 120  master-seed 1 }\n\nimport \"part\"\n\n" + RuledProject.Song[RuledProject.Song.IndexOf("midi-clip", StringComparison.Ordinal)..]
            .Replace(" |> transpose(hourOf())", string.Empty, StringComparison.Ordinal);
        const string part = "component Part version 1.0.0 current {\n  id \"t.part\"\n  input audio: Audio\n  output audio: Audio\n  process {\n    emit audio\n  }\n}\n";
        await File.WriteAllTextAsync(Path.Combine(folder, "then.amplet"), clip);
        await File.WriteAllTextAsync(Path.Combine(folder, "part.amplec"), part);
        string node = (await Post("/api/history/checkpoint", new { message = "then" })).GetProperty("node").GetString()!;
        File.Delete(Path.Combine(folder, "part.amplec"));   // the project goes on without it

        async Task<string[]> Codes(string? reference) =>
            [.. Of(await Post("/api/doc/parse", new { path = "then.amplet", text = clip, @ref = reference })).Select(d => d.Code).Where(c => c is "AMP1126" or "AMP2216")];
        string[] now = await Codes(null);
        Assert.Contains("AMP1126", now);
        Assert.Equal(["AMP1126"], await Codes(node));   // the limit of the project; the import is there, as it was then
        Assert.True(now.Length > 1, "the import is missing in the project of now");
        RuledProject.WriteSettings(folder, string.Empty);
        Assert.Empty(await Codes(node));
    }

    // the clean-up before a build read the song without the project, found nothing wrong and the build was refused with "fix them first"
    [Fact]
    [Trait("Speed", "Slow")]
    public async Task A_build_leaves_out_the_block_that_breaks_a_limit_and_builds_the_rest()
    {
        RuledProject.WriteSettings(folder, "\"limits\": { \"oscillators\": \"2\" }");
        const string song = "composition \"skip\" { ample 3  tempo 120  master-seed 1 }\n\nmidi-clip a at 1 for 1 {\n  notes 1:0:1:60:100\n}\n\n"
            + "synth big at 1 for 1 {\n  osc 1 { wave saw }\n  osc 2 { wave square }\n  osc 3 { wave sine }\n  from a.notes -> notes\n}\n\n"
            + "synth small at 1 for 1 {\n  wave saw\n  from a.notes -> notes\n}\n\nmaster m {\n  from small.audio -> audio\n}\n";
        await File.WriteAllTextAsync(Path.Combine(folder, "skip.amplet"), song);
        JsonElement built = await Post("/api/build", new { path = "skip.amplet", intent = "bake" });
        JsonElement skipped = Assert.Single(built.GetProperty("skippedBlocks").EnumerateArray());
        Assert.Equal("big", skipped.GetProperty("block").GetString());
        Assert.Equal("AMP1126", skipped.GetProperty("code").GetString());
        Assert.Contains(built.GetProperty("blocks").EnumerateArray(), b => b.GetProperty("block").GetString() == "small" && b.GetProperty("status").GetString() == "rendered");
    }

    [Fact]
    public async Task The_settings_answer_holds_what_a_mirror_needs_to_check_a_song_as_the_server_does()
    {
        JsonElement language = (await http.GetFromJsonAsync<JsonElement>("/api/project/settings", CancellationToken.None)).GetProperty("language");
        Assert.Equal("off", language.GetProperty("capabilities").GetProperty("clock").GetString());
        Assert.Equal("2", language.GetProperty("limits").GetProperty("oscillators").GetString());
        Assert.False(language.GetProperty("strict").GetBoolean());
        Assert.Equal(0, language.GetProperty("experimental").GetArrayLength());
        Assert.Equal(JsonValueKind.Object, language.GetProperty("observation").ValueKind);
    }

    [Fact]
    public async Task A_proposal_of_the_assistant_is_checked_with_the_rules_of_the_project()
    {
        string own = Path.Combine(folder, "own");   // a project of its own: the server of this test has the other one open
        RuledProject.Create(own);
        await using ProjectSession session = await ProjectSession.OpenAsync(
            new ServerOptions(own, RepoRoot.Folder, LibraryHome: folder + "-library"), new EventBus(), CancellationToken.None);
        AiTask task = new() { Request = new AiTaskRequest("modify-file", "file", "prompt", "new.amplet", "new.amplet", null, null, null, null), Status = "ready" };
        task.Baseline["new.amplet"] = "\n";
        task.Changes.Add(new AiChange { Path = "new.amplet", Before = "\n", After = RuledProject.Song });
        await session.Ai.ValidateAsync(task);
        foreach ((_, string code, string says) in RuledProject.Problems)
        {
            Assert.Contains(task.Diagnostics, d => d.Contains(code, StringComparison.Ordinal) && d.Contains(says, StringComparison.Ordinal));
        }
    }
}
