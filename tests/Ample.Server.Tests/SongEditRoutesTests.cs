using System.Net;
using System.Text;
using System.Text.Json;
using Ample.Audio.IO;
using Ample.Storage.Projects;
using Ample.Testing;

namespace Ample.Server.Tests;

/// <summary>
/// The song edits as the web Studio makes them (docs/song-edits.md): every shared case of spec-tests/song-edits through the routes, the version check, one version step per
/// list, and nothing written when an edit is refused.
/// </summary>
public sealed class SongEditRoutesTests : IAsyncLifetime, IDisposable
{
    private string folder = string.Empty;
    private RunningServer server = null!;
    private HttpClient http = null!;

    public async Task InitializeAsync()
    {
        folder = Path.Combine(Path.GetTempPath(), "ample-songedits-" + Guid.NewGuid().ToString("N"));
        using (await ProjectStore.CreateAsync(new PhysicalFileSystem(), new SystemClock(), new GuidV7Generator(), folder, "p", null, CancellationToken.None)) { }
        await File.WriteAllTextAsync(Path.Combine(folder, "song.amplet"), Case("a group goes and the rest of the view stays").Text);
        Directory.CreateDirectory(Path.Combine(folder, "modules"));
        string module = "ample 3\nmodule m version 1.0\n\ndrums a at 1 for 2 {\n}\n\nview {\n  group g1 {\n    member a\n    member b\n  }\n}\n";
        await File.WriteAllTextAsync(Path.Combine(folder, "modules", "m.module"), module);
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
    [Trait("Speed", "Slow")]
    public async Task Every_shared_case_gives_the_same_through_the_routes()
    {
        List<string> wrong = [];
        foreach (SongEditVector v in SongEditVector.All())
        {
            // on the working copy of the song
            (int version, _) = await Doc("/api/doc?path=song.amplet");
            JsonElement put = await Json(HttpStatusCode.OK, HttpMethod.Put, "/api/doc", new { path = "song.amplet", baseVersion = version, text = v.Text });
            version = put.GetProperty("version").GetInt32();
            (HttpStatusCode status, JsonElement answer) = await Send(HttpMethod.Post, "/api/doc/song-edits", new { path = "song.amplet", baseVersion = version, ops = new[] { v.Op } });
            (int after, string text) = await Doc("/api/doc?path=song.amplet");
            if (Compare(v, status, answer, answer.TryGetProperty("doc", out JsonElement d) ? d.GetProperty("text").GetString() : null) is { } one) wrong.Add("song: " + one);
            if (text != (v.Expected ?? v.Text)) wrong.Add($"song: {v.Name}: the working copy is\n{text}");
            if (after != (v.Expected is null || v.Expected == v.Text ? version : version + 1)) wrong.Add($"song: {v.Name}: version {after} after {version}");

            // on a text the page holds
            (status, answer) = await Send(HttpMethod.Post, "/api/text/song-edits", new { text = v.Text, ops = new[] { v.Op } });
            if (Compare(v, status, answer, answer.TryGetProperty("text", out JsonElement t) ? t.GetString() : null) is { } two) wrong.Add("text: " + two);
        }

        Assert.Empty(wrong);
    }

    // the edit writes the notes of the pipeline out, so the route has to hand it the options that read the MIDI file of the project
    [Fact]
    public async Task A_clip_edit_that_writes_out_a_pipeline_reads_the_midi_file_of_the_project()
    {
        // twelve bars at 96 ticks a beat, one note on the first beat of each, going up from C4
        byte[] track = [.. Enumerable.Range(0, 12).SelectMany(i => new byte[] { 0, 0x90, (byte)(60 + i), 100, 96, 0x80, (byte)(60 + i), 0, 0x82, 0x20, 0xB0, 1, 0 }), 0, 0xFF, 0x2F, 0];
        await File.WriteAllBytesAsync(Path.Combine(folder, "tune.mid"), [.. "MThd"u8, 0, 0, 0, 6, 0, 0, 0, 1, 0, 96, .. "MTrk"u8, 0, 0, 0, (byte)track.Length, .. track]);
        string song = "composition \"n\" { ample 4  tempo 120  master-seed 1 }\n\nmidi src {\n  file tune.mid\n}\n\nmidi-clip riff {\n  ppq 480\n"
            + "  notes src.notes\n    |> transpose(+1)\n}\n\nsynth lead at 1 for 4, 5 for 4, 9 for 4 {\n  from riff.notes -> notes\n}\n\nmaster out {\n  from lead.audio -> audio\n}\n";
        object op = new { type = "clip.arrange", block = "lead", clips = new[] { new { clip = 1, at = 5, bars = 4 }, new { clip = 2, at = 9, bars = 4 } } };

        JsonElement answer = await Json(HttpStatusCode.OK, HttpMethod.Post, "/api/text/song-edits", new { text = song, ops = new[] { op } });

        Assert.StartsWith("The notes of riff are written out as a list", answer.GetProperty("summary").GetString(), StringComparison.Ordinal);
    }

    [Fact]
    public async Task An_edit_for_an_older_version_is_refused_also_when_it_would_change_nothing()
    {
        (int version, string text) = await Doc("/api/doc?path=song.amplet");
        foreach (bool on in new[] { true, false })   // true: shown already
        {
            object op = new { type = "view.expand", group = "g1", on };
            await Refused("AMP5280", HttpStatusCode.Conflict, "/api/doc/song-edits", new { path = "song.amplet", baseVersion = version - 1, ops = new[] { op } });
            await Refused("AMP5280", HttpStatusCode.Conflict, "/api/doc/song-edits", new { path = "song.amplet", ops = new[] { op } });
        }

        Assert.Equal((version, text), await Doc("/api/doc?path=song.amplet"));
    }

    [Fact]
    public async Task A_list_is_one_version_step_and_a_refused_edit_in_it_leaves_the_song_as_it_was()
    {
        (int version, string text) = await Doc("/api/doc?path=song.amplet");
        object hide = new { type = "view.expand", group = "g1", on = false }, ungroup = new { type = "view.ungroup", group = "g1" };
        await Refused("AMP5286", HttpStatusCode.BadRequest, "/api/doc/song-edits", new { path = "song.amplet", baseVersion = version, ops = new[] { hide, new { type = "no.such" } } });
        Assert.Equal((version, text), await Doc("/api/doc?path=song.amplet"));

        await Json(HttpStatusCode.OK, HttpMethod.Post, "/api/doc/song-edits", new { path = "song.amplet", baseVersion = version, ops = new[] { hide, ungroup } });
        (int after, string next) = await Doc("/api/doc?path=song.amplet");
        Assert.Equal(version + 1, after);
        Assert.Equal(Case("a group goes and the rest of the view stays").Expected, next);
    }

    [Fact]
    public async Task A_new_sound_its_file_its_bars_and_its_cable_are_one_version_step()
    {
        const string song = "composition \"d\" { ample 4  tempo 120  master-seed 1 }\n\nmixer console {\n  inputs 2\n}\n\nmaster out {\n  from console.audio -> audio\n}\n";
        (int version, _) = await Doc("/api/doc?path=song.amplet");
        await Json(HttpStatusCode.OK, HttpMethod.Put, "/api/doc", new { path = "song.amplet", baseVersion = version, text = song });
        object[] ops =
        [
            new { type = "block.add", blockType = "import-audio", name = "ping", at = 3, bars = 1, values = new[] { new { name = "file", value = "samples/ping.wav" } } },
            new { type = "route.auto", block = "ping", optional = true },
        ];
        JsonElement answer = await Json(HttpStatusCode.OK, HttpMethod.Post, "/api/doc/song-edits", new { path = "song.amplet", baseVersion = version + 1, ops });
        Assert.Contains("console", answer.GetProperty("summary").GetString(), StringComparison.Ordinal);
        (int after, string text) = await Doc("/api/doc?path=song.amplet");
        Assert.Equal(version + 2, after);
        Assert.Contains("import-audio ping at 3 for 1 {", text, StringComparison.Ordinal);
        Assert.Contains("  from ping.audio -> audio1", text, StringComparison.Ordinal);
    }

    [Fact]
    public async Task A_deleted_block_leaves_its_group_in_the_same_version_step_and_a_typed_text_keeps_it()
    {
        const string group = "view {\n  group g1 {\n    # keep me\n    member c\n    member a\n    member b\n    title \"Beat\"\n  }\n}\n";
        string song = "ample 3\ncomposition \"d\" { tempo 120 }\n\ndrums a at 1 for 2 {\n}\ndrums b at 1 for 2 {\n}\ndrums c at 1 for 2 {\n}\n" + group;
        (int version, _) = await Doc("/api/doc?path=song.amplet");
        string typed = song.Replace("drums a at", "drums aa at", StringComparison.Ordinal);   // half typed: no block a now
        await Json(HttpStatusCode.OK, HttpMethod.Put, "/api/doc", new { path = "song.amplet", baseVersion = version, text = typed });
        Assert.Equal((version + 1, typed), await Doc("/api/doc?path=song.amplet"));
        await Json(HttpStatusCode.OK, HttpMethod.Put, "/api/doc", new { path = "song.amplet", baseVersion = version + 1, text = song });

        await Json(HttpStatusCode.OK, HttpMethod.Post, "/api/doc/edits", new { path = "song.amplet", baseVersion = version + 2, ops = new[] { new { type = "removeBlock", block = "a" } } });
        string less = song.Replace("drums a at 1 for 2 {\n}\n", string.Empty, StringComparison.Ordinal).Replace("    member a\n", string.Empty, StringComparison.Ordinal);
        Assert.Equal((version + 3, less), await Doc("/api/doc?path=song.amplet"));
        await Json(HttpStatusCode.OK, HttpMethod.Post, "/api/doc/edit", new { path = "song.amplet", baseVersion = version + 3, op = new { type = "removeBlock", block = "b" } });
        (int after, string last) = await Doc("/api/doc?path=song.amplet");
        Assert.Equal(version + 4, after);
        Assert.DoesNotContain("view {", last, StringComparison.Ordinal);   // one block is no group
    }

    [Fact]
    public async Task A_request_without_its_list_or_its_text_is_refused()
    {
        (int version, _) = await Doc("/api/doc?path=song.amplet");
        await Refused("AMP5285", HttpStatusCode.BadRequest, "/api/doc/song-edits", new { path = "song.amplet", baseVersion = version });
        await Refused("AMP5285", HttpStatusCode.BadRequest, "/api/text/song-edits", new { ops = Array.Empty<object>() });
        await Refused("AMP5286", HttpStatusCode.BadRequest, "/api/text/song-edits", new { text = "x", ops = Array.Empty<object>() });
    }

    [Fact]
    public async Task The_plan_of_a_take_says_how_each_part_gets_its_sound_and_changes_nothing()
    {
        (int version, string shown) = await Doc("/api/doc?path=song.amplet");
        const string text = "composition \"t\" { ample 4 tempo 120 master-seed 1 }\n\nsynth lead {\n}\nmaster out {\n  from lead.audio -> audio\n}\n";
        object font = new { name = "Acoustic Grand Piano", file = "pack:musescore-general", program = 0 };
        JsonElement answer = await Json(HttpStatusCode.OK, HttpMethod.Post, "/api/text/take-plan", new
        {
            text,
            takes = new object[] { new { block = "lead", font, bars = 1 }, new { drums = true, font = new { name = "General MIDI kit", drum = true }, bars = 1 } },
        });
        string[] plans = [.. answer.GetProperty("plans").EnumerateArray().Select(p => p.GetProperty("way").GetString() + ": " + p.GetProperty("words").GetString())];
        Assert.Equal(["connect: lead", "font: General MIDI kit > new mixer"], plans);
        Assert.Equal((version, shown), await Doc("/api/doc?path=song.amplet"));
        await Refused("AMP5285", HttpStatusCode.BadRequest, "/api/text/take-plan", new { text });
        await Refused("AMP5285", HttpStatusCode.BadRequest, "/api/text/take-plan", new { text, takes = new object[] { 1, 2, 3 } });
        await Refused("AMP5286", HttpStatusCode.BadRequest, "/api/text/take-plan", new { text, takes = new object[] { new { block = "lead" } } });   // no font
    }

    [Fact]
    public async Task A_module_takes_the_same_edits_with_its_own_version()
    {
        (int version, string text) = await Doc("/api/module/doc?path=modules/m.module");
        Assert.Contains("group g1", text, StringComparison.Ordinal);
        object ungroup = new { type = "view.ungroup", group = "g1" };
        await Refused("AMP5280", HttpStatusCode.Conflict, "/api/module/doc/song-edits", new { path = "modules/m.module", baseVersion = version + 1, ops = new[] { ungroup } });
        JsonElement answer = await Json(HttpStatusCode.OK, HttpMethod.Post, "/api/module/doc/song-edits", new { path = "modules/m.module", baseVersion = version, ops = new[] { ungroup } });
        Assert.Equal("group", answer.GetProperty("selection").GetProperty("kind").GetString());
        (int after, string next) = await Doc("/api/module/doc?path=modules/m.module");
        Assert.Equal(version + 1, after);
        Assert.DoesNotContain("group g1", next, StringComparison.Ordinal);
        Assert.Contains("drums a at 1 for 2 {", next, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("/api/doc", "song.amplet", false)]
    [InlineData("/api/doc", "song.amplet", true)]   // an edit that changes nothing
    [InlineData("/api/module/doc", "modules/m.module", false)]
    [InlineData("/api/module/doc", "modules/m.module", true)]
    public async Task The_answer_is_the_song_of_this_edit_also_when_another_tab_writes_before_it_is_made(string route, string path, bool same)
    {
        (int version, string text) = await Doc($"{route}?path={path}");
        object op = same ? new { type = "view.expand", group = "g1", on = true } : new { type = "view.ungroup", group = "g1" };
        if (same) await Json(HttpStatusCode.OK, HttpMethod.Post, route + "/song-edits", new { path, baseVersion = version, ops = new[] { op } });   // shown now, so once more is no change
        (version, text) = await Doc($"{route}?path={path}");
        SongEditsApi.AfterEdit = d =>
        {
            if (d.Path != path || d.Text.Contains("another tab", StringComparison.Ordinal)) return;
            lock (d)
            {
                d.Text += "# another tab\n";
                d.Version++;
            }
        };
        try
        {
            JsonElement answer = await Json(HttpStatusCode.OK, HttpMethod.Post, route + "/song-edits", new { path, baseVersion = version, ops = new[] { op } });
            JsonElement doc = answer.GetProperty("doc");
            Assert.Equal(same ? version : version + 1, doc.GetProperty("version").GetInt32());
            Assert.DoesNotContain("another tab", doc.GetProperty("text").GetString(), StringComparison.Ordinal);
            Assert.Equal(same, doc.GetProperty("text").GetString() == text);
        }
        finally { SongEditsApi.AfterEdit = null; }

        (int after, string last) = await Doc($"{route}?path={path}");   // the write of the other tab stays, one version later
        Assert.Equal(same ? version + 1 : version + 2, after);
        Assert.EndsWith("# another tab\n", last, StringComparison.Ordinal);
    }

    [Fact]
    public async Task An_edit_of_the_web_page_and_one_that_the_native_Studio_saved_are_both_kept()
    {
        const string start = "ample 3\ncomposition \"d\" { tempo 120 }\n\ndrums a at 1 for 2 {\n}\ndrums b at 1 for 2 {\n}\n\n# between\n# the two\n# edits\n\n"
            + "view {\n  group g1 {\n    member a\n    member b\n    title \"Beat\"\n  }\n}\n";
        string file = Path.Combine(folder, "both.amplet");
        await File.WriteAllTextAsync(file, start);
        (int version, string text) = await Doc("/api/doc?path=both.amplet");
        object show = new { type = "view.expand", group = "g1", on = true };
        await Json(HttpStatusCode.OK, HttpMethod.Post, "/api/doc/song-edits", new { path = "both.amplet", baseVersion = version, ops = new[] { show } });

        // the native Studio has the song as it is on the disk: it makes its own edit in process and saves
        string native = text.Replace("tempo 120", "tempo 98", StringComparison.Ordinal);
        await File.WriteAllTextAsync(file, native);
        Assert.Equal("merged", (await Json(HttpStatusCode.OK, HttpMethod.Get, "/api/doc/disk?path=both.amplet", null)).GetProperty("state").GetString());
        (int merged, string both) = await Doc("/api/doc?path=both.amplet");
        Assert.Contains("tempo 98", both, StringComparison.Ordinal);
        Assert.Contains("expanded true", both, StringComparison.Ordinal);

        // the page still holds the version from before the merge: its next edit is refused, and made on the version it reads then
        object ungroup = new { type = "view.ungroup", group = "g1" };
        await Refused("AMP5280", HttpStatusCode.Conflict, "/api/doc/song-edits", new { path = "both.amplet", baseVersion = version + 1, ops = new[] { ungroup } });
        await Json(HttpStatusCode.OK, HttpMethod.Post, "/api/doc/song-edits", new { path = "both.amplet", baseVersion = merged, ops = new[] { ungroup } });
        await Json(HttpStatusCode.OK, HttpMethod.Post, "/api/doc/save", new { path = "both.amplet" });
        string saved = await File.ReadAllTextAsync(file);
        Assert.Contains("tempo 98", saved, StringComparison.Ordinal);
        Assert.DoesNotContain("group g1", saved, StringComparison.Ordinal);
    }

    private static SongEditVector Case(string name) => SongEditVector.All().Single(v => v.Name == name);

    private static string? Compare(SongEditVector v, HttpStatusCode status, JsonElement answer, string? text)
    {
        if (status != HttpStatusCode.OK) return v.Wrong(null, null, status == HttpStatusCode.BadRequest ? answer.GetProperty("detail").GetString() : status.ToString());
        (string, IReadOnlyList<string>, int)? chosen = answer.TryGetProperty("selection", out JsonElement s) && s.ValueKind == JsonValueKind.Object
            ? (s.GetProperty("kind").GetString()!, [.. s.GetProperty("names").EnumerateArray().Select(n => n.GetString()!)], s.GetProperty("index").GetInt32())
            : null;
        return v.Wrong(text, chosen, null);
    }

    private async Task<(int Version, string Text)> Doc(string url)
    {
        JsonElement doc = await Json(HttpStatusCode.OK, HttpMethod.Get, url, null);
        return (doc.GetProperty("version").GetInt32(), doc.GetProperty("text").GetString()!);
    }

    private async Task Refused(string code, HttpStatusCode status, string url, object body) =>
        Assert.Equal(code, (await Json(status, HttpMethod.Post, url, body)).GetProperty("code").GetString());

    private async Task<JsonElement> Json(HttpStatusCode status, HttpMethod method, string url, object? body)
    {
        (HttpStatusCode got, JsonElement answer) = await Send(method, url, body);
        Assert.True(got == status, $"{url}: {got}: {answer}");
        return answer;
    }

    private async Task<(HttpStatusCode Status, JsonElement Answer)> Send(HttpMethod method, string url, object? body)
    {
        using HttpRequestMessage request = new(method, url);
        if (body is not null) request.Content = new StringContent(JsonSerializer.Serialize(body), Encoding.UTF8, "application/json");
        using HttpResponseMessage response = await http.SendAsync(request);
        using JsonDocument read = JsonDocument.Parse(await response.Content.ReadAsStringAsync());
        return (response.StatusCode, read.RootElement.Clone());
    }
}
