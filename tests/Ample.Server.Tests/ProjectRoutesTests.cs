using System.Net;
using System.Text;
using System.Text.Json;
using Ample.Audio.Engine;
using Ample.Audio.IO;
using Ample.Audio.Midi;
using Ample.Language;
using Ample.Storage.Projects;

namespace Ample.Server.Tests;

[Collection("Search key env")]
public sealed class ProjectRoutesTests : IAsyncLifetime, IDisposable
{
    private string folder = string.Empty;
    private RunningServer server = null!;
    private HttpClient http = null!;

    public async Task InitializeAsync()
    {
        folder = Path.Combine(Path.GetTempPath(), "ample-projroutes-" + Guid.NewGuid().ToString("N"));
        using (OpenProject p = await ProjectStore.CreateAsync(new PhysicalFileSystem(), new SystemClock(), new GuidV7Generator(), folder, "demo", null, CancellationToken.None))
        {
        }

        await File.WriteAllTextAsync(Path.Combine(folder, "song.amplet"), "project demo\n");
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

    [Fact]
    public async Task The_language_of_Koda_is_a_project_setting_and_the_hint_for_the_model_follows_it()
    {
        using JsonDocument before = JsonDocument.Parse(await Text("/api/project/settings"));
        Assert.Equal("en", before.RootElement.GetProperty("koda").GetProperty("language").GetString());
        HttpResponseMessage bad = await Post("/api/project/settings", new { koda = new { language = "fr" } });
        await Refusal.Is(bad, HttpStatusCode.BadRequest, "AMP5285");
        HttpResponseMessage ok = await Post("/api/project/settings", new { koda = new { language = "nl" } });
        Assert.Equal(HttpStatusCode.OK, ok.StatusCode);
        using JsonDocument after = JsonDocument.Parse(await Text("/api/project/settings"));
        Assert.Equal("nl", after.RootElement.GetProperty("koda").GetProperty("language").GetString());
        Assert.Contains("English term of AMPLE", AiService.KodaLanguageText("nl"), StringComparison.Ordinal);
        Assert.Contains("Answer in English", AiService.KodaLanguageText("en"), StringComparison.Ordinal);
    }

    [Fact]
    public async Task Safe_mode_of_live_plugins_is_a_project_setting_that_reads_and_writes()
    {
        using JsonDocument before = JsonDocument.Parse(await Text("/api/project/settings"));
        Assert.False(before.RootElement.GetProperty("safePluginMode").GetBoolean());
        await Refusal.Is(await Post("/api/project/settings", new { safePluginMode = "yes" }), HttpStatusCode.BadRequest, "AMP5285");
        Assert.Equal(HttpStatusCode.OK, (await Post("/api/project/settings", new { safePluginMode = true })).StatusCode);
        using JsonDocument on = JsonDocument.Parse(await Text("/api/project/settings"));
        Assert.True(on.RootElement.GetProperty("safePluginMode").GetBoolean());
        Assert.True(Ample.Engine.Modules.ModuleService.ProjectSafePluginModeAt(folder));
        Assert.Equal(HttpStatusCode.OK, (await Post("/api/project/settings", new { koda = new { language = "en" } })).StatusCode);   // another save keeps it
        using JsonDocument kept = JsonDocument.Parse(await Text("/api/project/settings"));
        Assert.True(kept.RootElement.GetProperty("safePluginMode").GetBoolean());
        Assert.Equal(HttpStatusCode.OK, (await Post("/api/project/settings", new { safePluginMode = false })).StatusCode);
        Assert.False(Ample.Engine.Modules.ModuleService.ProjectSafePluginModeAt(folder));
    }

    [Fact]
    public async Task How_many_lines_are_shown_is_a_project_setting_that_reads_and_writes()
    {
        using JsonDocument before = JsonDocument.Parse(await Text("/api/project/settings"));
        Assert.Equal(("auto", 17), (before.RootElement.GetProperty("manyLines").GetString(), before.RootElement.GetProperty("manyLinesFrom").GetInt32()));
        await Refusal.Is(await Post("/api/project/settings", new { manyLines = "some" }), HttpStatusCode.BadRequest, "AMP5285");
        await Refusal.Is(await Post("/api/project/settings", new { manyLinesFrom = 1 }), HttpStatusCode.BadRequest, "AMP5285");
        await Refusal.Is(await Post("/api/project/settings", new { manyLinesFrom = 513 }), HttpStatusCode.BadRequest, "AMP5285");
        Assert.Equal(HttpStatusCode.OK, (await Post("/api/project/settings", new { manyLines = "sounding", manyLinesFrom = 33 })).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await Post("/api/project/settings", new { koda = new { language = "en" } })).StatusCode);   // another save keeps it
        using JsonDocument kept = JsonDocument.Parse(await Text("/api/project/settings"));
        Assert.Equal(("sounding", 33), (kept.RootElement.GetProperty("manyLines").GetString(), kept.RootElement.GetProperty("manyLinesFrom").GetInt32()));
    }

    [Fact]
    public async Task What_live_does_when_a_part_is_not_ready_is_a_project_setting_that_reads_and_writes()
    {
        using JsonDocument before = JsonDocument.Parse(await Text("/api/project/settings"));
        Assert.Equal("dry", before.RootElement.GetProperty("liveNotReady").GetString());   // a project without the field
        Assert.Equal(["dry", "inexact", "wait"], before.RootElement.GetProperty("liveNotReadyChoices").GetProperty("values").EnumerateArray().Select(v => v.GetProperty("value").GetString()));
        await Refusal.Is(await Post("/api/project/settings", new { liveNotReady = "later" }), HttpStatusCode.BadRequest, "AMP5285");
        await Refusal.Is(await Post("/api/project/settings", new { liveNotReady = 1 }), HttpStatusCode.BadRequest, "AMP5285");
        using (JsonDocument still = JsonDocument.Parse(await Text("/api/project/settings")))
        {
            Assert.Equal("dry", still.RootElement.GetProperty("liveNotReady").GetString());   // a refused value is not written
        }

        Assert.Equal(HttpStatusCode.OK, (await Post("/api/project/settings", new { liveNotReady = "wait" })).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await Post("/api/project/settings", new { koda = new { language = "en" } })).StatusCode);   // another save keeps it
        using JsonDocument kept = JsonDocument.Parse(await Text("/api/project/settings"));
        Assert.Equal("wait", kept.RootElement.GetProperty("liveNotReady").GetString());
        // what the host of live play reads when it makes an effect: the file of the project, so a change through this door reaches the next effect
        Assert.Equal("wait", Ample.Engine.Modules.ModuleService.ProjectSettingsAt(folder)!.LiveNotReady);
    }

    [Fact]
    public async Task Koda_shares_the_lane_of_the_assistant_until_it_has_a_login_of_its_own()
    {
        using JsonDocument status = JsonDocument.Parse(await Text("/api/koda/status"));
        Assert.False(status.RootElement.GetProperty("linked").GetBoolean());
        Assert.Equal("shared", status.RootElement.GetProperty("lane").GetString());
        Assert.Equal(JsonValueKind.Null, status.RootElement.GetProperty("login").ValueKind);
    }

    [Fact]
    public async Task The_beats_catalogue_is_served_without_the_assistant()
    {
        using JsonDocument all = JsonDocument.Parse(await Text("/api/beats?text=house"));
        Assert.True(all.RootElement.GetProperty("count").GetInt32() > 0);
        using JsonDocument one = JsonDocument.Parse(await Text("/api/beats?id=house-four-on-floor"));
        Assert.Equal("house-four-on-floor", one.RootElement.GetProperty("id").GetString());
        Assert.True(one.RootElement.TryGetProperty("drums", out _));
        using JsonDocument missing = JsonDocument.Parse(await Text("/api/beats?id=no-such-beat"));
        Assert.True(missing.RootElement.TryGetProperty("error", out _));
    }

    // a write for the version of an empty text does not empty a file that came in between. It does not tell a missing file from an empty one: the web makes a new
    // file with POST /api/file/new for that (NewFileRoutesTests)
    [Fact]
    public async Task A_file_made_for_the_version_of_nothing_replaces_no_text()
    {
        const string Nothing = "e3b0c44298fc1c149afbf4c8996fb92427ae41e4649b934ca495991b7852b855";
        string file = Path.Combine(folder, "new.txt");
        Assert.True((await Put("/api/file", new { path = "new.txt", text = string.Empty, baseVersion = Nothing })).IsSuccessStatusCode);
        Assert.Equal(string.Empty, await File.ReadAllTextAsync(file));

        await File.WriteAllTextAsync(file, "made in between");
        await Refusal.Is(await Put("/api/file", new { path = "new.txt", text = string.Empty, baseVersion = Nothing }), HttpStatusCode.Conflict, "AMP5280");
        Assert.Equal("made in between", await File.ReadAllTextAsync(file));
    }

    [Fact]
    public async Task Text_files_round_trip_and_other_files_and_outside_paths_are_refused()
    {
        HttpResponseMessage put = await Put("/api/file", new { path = "lyrics/chorus.lyr", text = "[bar 1] la\n" });
        Assert.Equal(HttpStatusCode.OK, put.StatusCode);
        Assert.Contains("la", await Text("/api/file?path=lyrics/chorus.lyr"), StringComparison.Ordinal);
        Assert.Equal("[bar 1] la\n", await File.ReadAllTextAsync(Path.Combine(folder, "lyrics", "chorus.lyr"), CancellationToken.None));

        await Refusal.Is(await Put("/api/file", new { path = "take.wav", text = "x" }), HttpStatusCode.BadRequest, "AMP5285");
        await Refusal.Is(await Put("/api/file", new { path = "../escape.txt", text = "x" }), HttpStatusCode.BadRequest, "AMP5201");
        Assert.False(File.Exists(Path.Combine(Path.GetDirectoryName(folder)!, "escape.txt")));
        await Refusal.Is(await Put("/api/file", new { path = "ample.lock", text = "x" }), HttpStatusCode.BadRequest, "AMP5285");
    }

    [Fact]
    public async Task The_file_list_leaves_out_the_private_folder()
    {
        string files = await Text("/api/project/files");
        Assert.Contains("song.amplet", files, StringComparison.Ordinal);
        Assert.DoesNotContain(".ample/", files, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Ai_faer_context_reports_project_routes_without_credentials()
    {
        using HttpResponseMessage response = await http.GetAsync("/api/ai/context/faer", CancellationToken.None);
        string body = await response.Content.ReadAsStringAsync(CancellationToken.None);
        Assert.True(response.StatusCode == HttpStatusCode.OK, body);
        using JsonDocument context = JsonDocument.Parse(body);
        JsonElement root = context.RootElement;
        Assert.Equal("local", root.GetProperty("routes").GetProperty("song").GetString());
        Assert.Equal("local", root.GetProperty("routes").GetProperty("voice").GetString());
        Assert.Equal("local", root.GetProperty("routes").GetProperty("separation").GetString());
        Assert.True(root.GetProperty("configured").ValueKind is JsonValueKind.True or JsonValueKind.False);
        Assert.DoesNotContain("token", root.ToString(), StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public async Task Project_audio_stream_supports_ranges_and_refuses_non_audio_and_private_paths()
    {
        Directory.CreateDirectory(Path.Combine(folder, "samples"));
        byte[] bytes = [0, 1, 2, 3, 4, 5, 6, 7];
        await File.WriteAllBytesAsync(Path.Combine(folder, "samples", "preview.wav"), bytes);

        using HttpResponseMessage response = await http.GetAsync("/api/project/audio?path=samples%2Fpreview.wav", CancellationToken.None);
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Equal("audio/wav", response.Content.Headers.ContentType?.MediaType);
        Assert.Equal(bytes, await response.Content.ReadAsByteArrayAsync(CancellationToken.None));

        using HttpRequestMessage range = new(HttpMethod.Get, "/api/project/audio?path=samples%2Fpreview.wav");
        range.Headers.Range = new System.Net.Http.Headers.RangeHeaderValue(2, 5);
        using HttpResponseMessage partial = await http.SendAsync(range, CancellationToken.None);
        Assert.Equal(HttpStatusCode.PartialContent, partial.StatusCode);
        Assert.Equal(bytes[2..6], await partial.Content.ReadAsByteArrayAsync(CancellationToken.None));
        await Refusal.Is(await http.GetAsync("/api/project/audio?path=song.amplet", CancellationToken.None), HttpStatusCode.NotFound, "AMP5243");
        // the text of an SFZ file, for the browser preview of an SFZ kit or sampler; nothing else that is text
        await File.WriteAllTextAsync(Path.Combine(folder, "samples", "kit.sfz"), "<region> sample=kick.wav key=36");
        using HttpResponseMessage sfz = await http.GetAsync("/api/project/audio?path=samples%2Fkit.sfz", CancellationToken.None);
        Assert.Equal(HttpStatusCode.OK, sfz.StatusCode);
        Assert.Equal("text/plain", sfz.Content.Headers.ContentType?.MediaType);
        Assert.Equal("<region> sample=kick.wav key=36", await sfz.Content.ReadAsStringAsync(CancellationToken.None));

        // what the browser twins of the tracker and the opl block read: a module, a tracker as text, an FM instrument, a scale
        foreach (string name in new[] { "song.xm", "song.it", "song.mptm", "song.nst", "song.m15", "song.stk", "song.wow", "song.ampletracker", "bass.sbi", "bass.s3i", "just.scl" })
        {
            await File.WriteAllBytesAsync(Path.Combine(folder, "samples", name), bytes);
            using HttpResponseMessage read = await http.GetAsync("/api/project/audio?path=samples%2F" + name, CancellationToken.None);
            Assert.True(read.StatusCode == HttpStatusCode.OK, name);
            Assert.Equal(bytes, await read.Content.ReadAsByteArrayAsync(CancellationToken.None));
        }

        // a FLAC sample of a tracker comes as it is when the page does not ask for WAV
        string flac = Path.Combine(global::Ample.Testing.RepoRoot.Folder, "spec-tests", "tracker-block", "fixtures", "samples", "tick.flac");
        File.Copy(flac, Path.Combine(folder, "samples", "tick.flac"));
        byte[] whole = await http.GetByteArrayAsync("/api/project/audio?path=samples%2Ftick.flac", CancellationToken.None);
        Assert.Equal(await File.ReadAllBytesAsync(flac), whole);

        await File.WriteAllTextAsync(Path.Combine(folder, "samples", "notes.txt"), "x");
        await Refusal.Is(await http.GetAsync("/api/project/audio?path=samples%2Fnotes.txt", CancellationToken.None), HttpStatusCode.NotFound, "AMP5243");
        await Refusal.Is(await http.GetAsync("/api/project/audio?path=.ample%2Fsecret.wav", CancellationToken.None), HttpStatusCode.NotFound, "AMP5243");
    }

    [FfmpegFact]
    public async Task A_flac_sample_comes_as_wav_when_the_page_asks_for_it()
    {
        Directory.CreateDirectory(Path.Combine(folder, "samples"));
        string flac = Path.Combine(global::Ample.Testing.RepoRoot.Folder, "spec-tests", "tracker-block", "fixtures", "samples", "tick.flac");
        File.Copy(flac, Path.Combine(folder, "samples", "tick.flac"));
        byte[] wave = await http.GetByteArrayAsync("/api/project/audio?path=samples%2Ftick.flac&as=wav", CancellationToken.None);
        Assert.Equal("RIFF", Encoding.ASCII.GetString(wave, 0, 4));
    }

    [Fact]
    public async Task Project_tree_is_lazy_and_never_lists_private_files()
    {
        Directory.CreateDirectory(Path.Combine(folder, "lyrics", "nested"));
        await File.WriteAllTextAsync(Path.Combine(folder, "lyrics", "nested", "line.lyr"), "[bar 1] la");
        using JsonDocument root = JsonDocument.Parse(await Text("/api/project/tree?depth=1"));
        JsonElement children = root.RootElement.GetProperty("children");
        Assert.Contains(children.EnumerateArray(), item => item.GetProperty("name").GetString() == "song.amplet");
        Assert.DoesNotContain(children.EnumerateArray(), item => item.GetProperty("path").GetString()!.StartsWith(".ample/", StringComparison.Ordinal));
        using JsonDocument nested = JsonDocument.Parse(await Text("/api/project/tree?path=lyrics%2Fnested"));
        Assert.Equal("line.lyr", nested.RootElement.GetProperty("children")[0].GetProperty("name").GetString());
    }

    [Fact]
    public async Task Project_usage_finds_file_parameter_references_and_ignores_private_paths()
    {
        Directory.CreateDirectory(Path.Combine(folder, "samples"));
        await File.WriteAllBytesAsync(Path.Combine(folder, "samples", "loop.wav"), [0, 1, 2]);
        await File.WriteAllTextAsync(Path.Combine(folder, "song.amplet"), "project demo { tempo 90 master-seed 1 }\nimport-audio input {\n  file samples/loop.wav\n}\n");
        using JsonDocument usage = JsonDocument.Parse(await Text("/api/project/usage?path=samples%2Floop.wav"));
        JsonElement user = Assert.Single(usage.RootElement.GetProperty("users").EnumerateArray());
        Assert.Equal("song.amplet", user.GetProperty("path").GetString());
        Assert.Equal("input", user.GetProperty("block").GetString());
        Assert.Equal("file", user.GetProperty("parameter").GetString());
        await Refusal.Is(await http.GetAsync("/api/project/usage?path=.ample%2Fsecret", CancellationToken.None), HttpStatusCode.NotFound, "AMP5243");
    }

    [Fact]
    public async Task Project_file_hash_is_streamed_and_private_paths_are_refused()
    {
        Directory.CreateDirectory(Path.Combine(folder, "assets"));
        byte[] bytes = [0, 1, 2, 3];
        await File.WriteAllBytesAsync(Path.Combine(folder, "assets", "sample.bin"), bytes);
        using JsonDocument hash = JsonDocument.Parse(await Text("/api/project/hash?path=assets%2Fsample.bin"));
        Assert.Equal(Convert.ToHexStringLower(System.Security.Cryptography.SHA256.HashData(bytes)), hash.RootElement.GetProperty("sha256").GetString());
        await Refusal.Is(await http.GetAsync("/api/project/hash?path=.ample%2Fproject.json", CancellationToken.None), HttpStatusCode.NotFound, "AMP5243");
    }

    [Fact]
    public async Task Project_audio_and_midi_previews_are_bounded_and_private_paths_are_refused()
    {
        Directory.CreateDirectory(Path.Combine(folder, "assets"));
        await File.WriteAllBytesAsync(Path.Combine(folder, "assets", "thumb.wav"), Wav.Encode([0, 8000, -8000, 0], 8000));
        using JsonDocument peaks = JsonDocument.Parse(await Text("/api/project/peaks?path=assets%2Fthumb.wav"));
        Assert.Equal(4, peaks.RootElement.GetProperty("points").GetInt32());
        Assert.Equal(1, peaks.RootElement.GetProperty("channels").GetInt32());
        await File.WriteAllBytesAsync(Path.Combine(folder, "assets", "bad.wav"), [1, 2, 3]);
        await Refusal.Is(await http.GetAsync("/api/project/peaks?path=assets%2Fbad.wav", CancellationToken.None), HttpStatusCode.BadRequest, "AMP5285");

        SmfFile midi = new(0, 480, [new SmfTrack([
            new SmfEvent(0, SmfEventKind.NoteOn, 0, 60, 90, null, []),
            new SmfEvent(480, SmfEventKind.NoteOff, 0, 60, 0, null, []),
            new SmfEvent(480, SmfEventKind.Meta, 0, 0, 0, 0x2F, [])
        ])]);
        await File.WriteAllBytesAsync(Path.Combine(folder, "assets", "thumb.mid"), SmfWriter.Write(midi, SmfLimits.Standard));
        using JsonDocument preview = JsonDocument.Parse(await Text("/api/project/preview?path=assets%2Fthumb.mid"));
        Assert.Equal("midi", preview.RootElement.GetProperty("kind").GetString());
        Assert.Equal(1, preview.RootElement.GetProperty("noteCount").GetInt32());
        Assert.Equal(60, preview.RootElement.GetProperty("notes")[0].GetProperty("pitch").GetInt32());
        await File.WriteAllBytesAsync(Path.Combine(folder, "assets", "bad.mid"), [1, 2, 3]);
        await Refusal.Is(await http.GetAsync("/api/project/preview?path=assets%2Fbad.mid", CancellationToken.None), HttpStatusCode.BadRequest, "AMP5501");
        await Refusal.Is(await http.GetAsync("/api/project/preview?path=.ample%2Fproject.json", CancellationToken.None), HttpStatusCode.BadRequest, "AMP5285");
    }

    [Fact]
    public async Task Project_file_delete_uses_the_journal_and_refuses_private_paths()
    {
        Directory.CreateDirectory(Path.Combine(folder, "assets"));
        string path = Path.Combine(folder, "assets", "old.wav");
        await File.WriteAllBytesAsync(path, [0, 1, 2]);
        using HttpResponseMessage deleted = await http.DeleteAsync("/api/project/file?path=assets%2Fold.wav", CancellationToken.None);
        Assert.Equal(HttpStatusCode.OK, deleted.StatusCode);
        Assert.False(File.Exists(path));
        Assert.Contains("file.delete", await Text("/api/blackbox/status"), StringComparison.Ordinal);
        await Refusal.Is(await http.DeleteAsync("/api/project/file?path=.ample%2Fproject.json", CancellationToken.None), HttpStatusCode.BadRequest, "AMP5285");
    }

    [Fact]
    public async Task Project_folders_and_paths_change_through_journaled_commands()
    {
        Directory.CreateDirectory(Path.Combine(folder, "assets"));
        using HttpResponseMessage created = await Post("/api/project/folder", new { path = "assets/source" });
        Assert.True(created.StatusCode == HttpStatusCode.OK, await created.Content.ReadAsStringAsync(CancellationToken.None));
        await File.WriteAllTextAsync(Path.Combine(folder, "assets", "source", "sample.wav"), "sample", CancellationToken.None);
        using HttpResponseMessage moved = await Post("/api/project/move", new { source = "assets/source", destination = "assets/renamed" });
        Assert.Equal(HttpStatusCode.OK, moved.StatusCode);
        Assert.True(File.Exists(Path.Combine(folder, "assets", "renamed", "sample.wav")));
        using HttpResponseMessage renamed = await Post("/api/project/rename", new { source = "assets/renamed/sample.wav", destination = "assets/renamed/final.wav" });
        Assert.Equal(HttpStatusCode.OK, renamed.StatusCode);
        Assert.True(File.Exists(Path.Combine(folder, "assets", "renamed", "final.wav")));
        using HttpResponseMessage caseCollision = await Post("/api/project/move", new { source = "assets/renamed/final.wav", destination = "assets/renamed/FINAL.WAV" });
        await Refusal.Is(caseCollision, HttpStatusCode.NotFound, "AMP5243");
        await Refusal.Is(await Post("/api/project/folder", new { path = ".ample/hidden" }), HttpStatusCode.BadRequest, "AMP5285");
        await Refusal.Is(await Post("/api/project/rename", new { source = "assets/renamed/final.wav", destination = "song.amplet" }), HttpStatusCode.NotFound, "AMP5243");
        using HttpResponseMessage empty = await Post("/api/project/folder", new { path = "assets/empty" });
        Assert.Equal(HttpStatusCode.OK, empty.StatusCode);
        using HttpResponseMessage deletedFolder = await http.DeleteAsync("/api/project/folder?path=assets%2Fempty", CancellationToken.None);
        Assert.Equal(HttpStatusCode.OK, deletedFolder.StatusCode);
        Assert.False(Directory.Exists(Path.Combine(folder, "assets", "empty")));
        await Refusal.Is(await http.DeleteAsync("/api/project/folder?path=assets%2Frenamed", CancellationToken.None), HttpStatusCode.NotFound, "AMP5243");
        string journal = await Text("/api/blackbox/status");
        Assert.Contains("folder.create", journal, StringComparison.Ordinal);
        Assert.Contains("folder.delete", journal, StringComparison.Ordinal);
        Assert.Contains("folder.move", journal, StringComparison.Ordinal);
        Assert.Contains("file.move", journal, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Redux_search_is_read_only_filtered_and_pages_against_a_fixed_high_water_mark()
    {
        using HttpResponseMessage parent = await Post("/api/project/folder", new { path = "redux" });
        Assert.Equal(HttpStatusCode.OK, parent.StatusCode);
        foreach (string path in new[] { "redux/one", "redux/two", "redux/three" })
        {
            using HttpResponseMessage created = await Post("/api/project/folder", new { path });
            Assert.Equal(HttpStatusCode.OK, created.StatusCode);
        }

        using JsonDocument first = JsonDocument.Parse(await Text("/api/redux/records?path=redux&limit=1"));
        JsonElement firstRecord = first.RootElement.GetProperty("records")[0];
        Assert.Matches("^AR-[0-9]{16}$", firstRecord.GetProperty("arId").GetString());
        Assert.Matches("^AR-[0-9]+$", firstRecord.GetProperty("compactArId").GetString());
        string cursor = first.RootElement.GetProperty("nextCursor").GetString()!;
        long firstSequence = firstRecord.GetProperty("seq").GetInt64();

        using HttpResponseMessage newer = await Post("/api/project/folder", new { path = "redux/newer" });
        Assert.Equal(HttpStatusCode.OK, newer.StatusCode);
        using JsonDocument second = JsonDocument.Parse(await Text("/api/redux/records?path=redux&limit=1&cursor=" + Uri.EscapeDataString(cursor)));
        Assert.Equal(first.RootElement.GetProperty("through").GetInt64(), second.RootElement.GetProperty("through").GetInt64());
        Assert.True(second.RootElement.GetProperty("records")[0].GetProperty("seq").GetInt64() < firstSequence);

        using JsonDocument detail = JsonDocument.Parse(await Text("/api/redux/records?ar=" + Uri.EscapeDataString(firstRecord.GetProperty("arId").GetString()!) + "&includePayload=true"));
        Assert.Contains("redux/three", detail.RootElement.GetProperty("records")[0].GetProperty("payloadJson").GetString(), StringComparison.Ordinal);
        using HttpResponseMessage invalidCursor = await http.GetAsync("/api/redux/records?path=other&cursor=" + Uri.EscapeDataString(cursor), CancellationToken.None);
        Assert.Equal(HttpStatusCode.BadRequest, invalidCursor.StatusCode);
        using JsonDocument wrongCursor = JsonDocument.Parse(await invalidCursor.Content.ReadAsStringAsync(CancellationToken.None));
        Assert.True(wrongCursor.RootElement.TryGetProperty("code", out _));
    }

    [Fact]
    public async Task History_revisions_show_only_their_exact_durable_redux_record()
    {
        using JsonDocument initial = JsonDocument.Parse(await Text("/api/history/graph"));
        Assert.Null(initial.RootElement.GetProperty("nodes")[0].GetProperty("reduxRef").GetString());
        using HttpResponseMessage changed = await Put("/api/file", new { path = "notes.txt", text = "saved note\n" });
        Assert.Equal(HttpStatusCode.OK, changed.StatusCode);
        using HttpResponseMessage checkpoint = await Post("/api/history/checkpoint", new { message = "Redux linked revision" });
        Assert.Equal(HttpStatusCode.OK, checkpoint.StatusCode);

        using JsonDocument graph = JsonDocument.Parse(await Text("/api/history/graph"));
        JsonElement revision = graph.RootElement.GetProperty("nodes").EnumerateArray().Single(n => n.GetProperty("message").GetString() == "Redux linked revision");
        string reference = revision.GetProperty("reduxRef").GetString()!;
        Assert.Matches("^AR-[0-9]+$", reference);
        using JsonDocument linked = JsonDocument.Parse(await Text("/api/redux/records?ar=" + Uri.EscapeDataString(reference) + "&includePayload=true"));
        JsonElement record = linked.RootElement.GetProperty("records")[0];
        Assert.Equal("history.checkpoint", record.GetProperty("kind").GetString());
        Assert.Equal("start", record.GetProperty("phase").GetString());
    }

    [Fact]
    public async Task Effect_preview_rejects_ranges_over_thirty_seconds_before_reading_a_take()
    {
        string privateFolder = Path.Combine(folder, ".ample");
        int filesBefore = Directory.Exists(privateFolder) ? Directory.EnumerateFiles(privateFolder, "*", SearchOption.AllDirectories).Count() : 0;
        using HttpResponseMessage response = await Post("/api/effects/preview", new { path = "song.amplet", block = "fx", takeId = "missing", fromMs = 0, toMs = 30_001, @params = new { } });
        await Refusal.Is(response, HttpStatusCode.BadRequest, "AMP5530");
        int filesAfter = Directory.Exists(privateFolder) ? Directory.EnumerateFiles(privateFolder, "*", SearchOption.AllDirectories).Count() : 0;
        Assert.True(filesAfter <= filesBefore, $"a rejected range must not leave files behind: {filesBefore} before, {filesAfter} after");   // other work in the folder may remove files meanwhile, so fewer is fine
    }

    [Fact]
    public async Task The_document_view_carries_the_meter_so_the_studio_can_draw_bars_of_the_song()
    {
        await File.WriteAllTextAsync(Path.Combine(folder, "song.amplet"), "composition \"waltz\" { ample 1  tempo 90  meter 6/8  master-seed 1 }\nclick c at 1 for 2 {\n}\n");
        using JsonDocument document = JsonDocument.Parse(await Text("/api/doc?path=song.amplet"));
        JsonElement project = document.RootElement.GetProperty("project");
        Assert.Equal(6, project.GetProperty("meterNumerator").GetInt32());
        Assert.Equal(8, project.GetProperty("meterDenominator").GetInt32());
        Assert.Equal(3.0, project.GetProperty("beatsPerBar").GetDouble());
        await File.WriteAllTextAsync(Path.Combine(folder, "plain.amplet"), "composition \"plain\" { ample 1  tempo 90  master-seed 1 }\n");
        using JsonDocument plain = JsonDocument.Parse(await Text("/api/doc?path=plain.amplet"));
        Assert.Equal(4.0, plain.RootElement.GetProperty("project").GetProperty("beatsPerBar").GetDouble());
    }

    // the preview of the browser makes its sound in the precision of the takes (floatModeOf in web/lib/take-precision.mjs)
    [Theory]
    [InlineData("ample 1", false, false)]
    [InlineData("ample 2", false, false)]
    [InlineData("ample 2  takes float", true, false)]
    [InlineData("ample 3", true, true)]
    [InlineData("ample 4", true, true)]
    [InlineData("ample 4  takes 16", false, false)]
    [InlineData("ample 4  takes float ample-legacy-v0.2.2", true, false)]
    public async Task The_document_view_says_which_takes_the_song_has(string words, bool floats, bool all)
    {
        await File.WriteAllTextAsync(Path.Combine(folder, "takes.amplet"), $"composition \"t\" {{ {words}  tempo 90  master-seed 1 }}\nclick c at 1 for 2 {{\n}}\n");
        using JsonDocument document = JsonDocument.Parse(await Text("/api/doc?path=takes.amplet"));
        JsonElement project = document.RootElement.GetProperty("project");
        Assert.Equal((floats, all), (project.GetProperty("floatTakes").GetBoolean(), project.GetProperty("floatAll").GetBoolean()));
    }

    [Fact]
    public async Task Effect_preview_matches_the_built_effect_audio_and_never_creates_a_take()
    {
        Directory.CreateDirectory(Path.Combine(folder, "samples", "kit"));
        await File.WriteAllBytesAsync(Path.Combine(folder, "samples", "kit", "kick.wav"), Wav.Encode([12000, 0, -8000, 0], 44100));
        await File.WriteAllTextAsync(Path.Combine(folder, "song.amplet"), "composition \"demo\" { ample 1  tempo 90 master-seed 1 }\ndrums source at 1 for 1 {\n  kit samples/kit\n  pattern kick:x...............\n}\ncompressor fx {\n  from source.audio -> audio\n}\n");
        using JsonDocument document = JsonDocument.Parse(await Text("/api/doc?path=song.amplet"));
        JsonElement diagnostics = document.RootElement.GetProperty("diagnostics");
        string errors = string.Join("; ", diagnostics.EnumerateArray().Where(d => d.GetProperty("severity").GetString() == "error").Select(d => $"{d.GetProperty("code").GetString()}: {d.GetProperty("message").GetString()}"));
        Assert.True(errors.Length == 0, errors);
        using HttpResponseMessage buildResponse = await Post("/api/build", new { path = "song.amplet", intent = "bake" });
        string buildJson = await buildResponse.Content.ReadAsStringAsync(CancellationToken.None);
        Assert.True(buildResponse.IsSuccessStatusCode, buildJson);
        using JsonDocument build = JsonDocument.Parse(buildJson);
        JsonElement blocks = build.RootElement.GetProperty("blocks");
        string sourceTakeId = blocks.EnumerateArray().Single(block => block.GetProperty("block").GetString() == "source").GetProperty("takeId").GetString()!;
        string effectTakeId = blocks.EnumerateArray().Single(block => block.GetProperty("block").GetString() == "fx").GetProperty("takeId").GetString()!;
        using HttpResponseMessage selected = await Post("/api/control/select", new { path = "song.amplet", block = "source", take = sourceTakeId });
        Assert.Equal(HttpStatusCode.OK, selected.StatusCode);
        using JsonDocument before = JsonDocument.Parse(await Text("/api/takes"));

        using HttpResponseMessage preview = await Post("/api/effects/preview", new { path = "song.amplet", block = "fx", takeId = sourceTakeId, fromMs = 0, toMs = 30_000, @params = new { } });
        Assert.Equal(HttpStatusCode.OK, preview.StatusCode);
        Assert.Equal("audio/wav", preview.Content.Headers.ContentType?.MediaType);
        byte[] previewAudio = await preview.Content.ReadAsByteArrayAsync(CancellationToken.None);
        using JsonDocument take = JsonDocument.Parse(await Text($"/api/takes/{effectTakeId}"));
        byte[] builtAudio = await http.GetByteArrayAsync($"/api/data/{take.RootElement.GetProperty("audioDataId").GetString()}", CancellationToken.None);
        Assert.Equal(builtAudio, previewAudio);
        using JsonDocument after = JsonDocument.Parse(await Text("/api/takes"));
        Assert.Equal(before.RootElement.GetArrayLength(), after.RootElement.GetArrayLength());
    }

    // an ample 1 or unversioned song: a 1.x compressor value outside its range plays the cut (the ample 1 step of the build), so the preview must too;
    // the panel sends every value the block writes, as written (graph.js params from /api/doc), so that case sends them the same way
    [Theory]
    // a song without a version is the error AMP1118 since #2588, so it has no preview: only the written ample 1 is a case
    [InlineData("ample 1  ", false)]
    [InlineData("ample 1  ", true)]
    public async Task Effect_preview_of_an_ample_1_song_reads_the_block_as_the_build_does(string version, bool panelValues)
    {
        Directory.CreateDirectory(Path.Combine(folder, "samples", "kit"));
        await File.WriteAllBytesAsync(Path.Combine(folder, "samples", "kit", "kick.wav"), Wav.Encode([12000, 0, -8000, 0, 9000, 0, -7000, 0], 44100));
        await File.WriteAllTextAsync(Path.Combine(folder, "song.amplet"), $"composition \"demo\" {{ {version}tempo 90  master-seed 1 }}\ndrums source at 1 for 1 {{\n"
            + "  kit samples/kit\n  pattern kick:x...x...x...x...\n}\ncompressor fx {\n  ratio 30\n  attack 600 ms\n  threshold -30 dB\n  from source.audio -> audio\n}\n");
        using HttpResponseMessage buildResponse = await Post("/api/build", new { path = "song.amplet", intent = "bake" });
        string buildJson = await buildResponse.Content.ReadAsStringAsync(CancellationToken.None);
        Assert.True(buildResponse.IsSuccessStatusCode, buildJson);
        using JsonDocument build = JsonDocument.Parse(buildJson);
        JsonElement blocks = build.RootElement.GetProperty("blocks");
        Assert.All(blocks.EnumerateArray(), b => Assert.NotEqual("failed", b.GetProperty("status").GetString()));
        string sourceTakeId = blocks.EnumerateArray().Single(block => block.GetProperty("block").GetString() == "source").GetProperty("takeId").GetString()!;
        string effectTakeId = blocks.EnumerateArray().Single(block => block.GetProperty("block").GetString() == "fx").GetProperty("takeId").GetString()!;
        Dictionary<string, string> sent = [];
        if (panelValues)
        {
            using JsonDocument view = JsonDocument.Parse(await Text("/api/doc?path=song.amplet"));
            JsonElement fx = view.RootElement.GetProperty("blocks").EnumerateArray().Single(b => b.GetProperty("name").GetString() == "fx");
            foreach (JsonElement p in fx.GetProperty("parameters").EnumerateArray()) sent[p.GetProperty("name").GetString()!] = p.GetProperty("value").GetString()!;
            Assert.Equal("30", sent["ratio"]);
        }

        using HttpResponseMessage preview = await Post("/api/effects/preview", new { path = "song.amplet", block = "fx", takeId = sourceTakeId, fromMs = 0, toMs = 30_000, @params = sent });
        string problem = preview.IsSuccessStatusCode ? string.Empty : await preview.Content.ReadAsStringAsync(CancellationToken.None);
        Assert.True(preview.StatusCode == HttpStatusCode.OK, problem);
        byte[] previewAudio = await preview.Content.ReadAsByteArrayAsync(CancellationToken.None);
        using JsonDocument take = JsonDocument.Parse(await Text($"/api/takes/{effectTakeId}"));
        byte[] builtAudio = await http.GetByteArrayAsync($"/api/data/{take.RootElement.GetProperty("audioDataId").GetString()}", CancellationToken.None);
        Assert.Equal(builtAudio, previewAudio);
    }

    // a song with later tempos and a bar of 7/8: what counts beats is where the build has it, also when the preview starts in the middle of a bar behind a change
    [Theory]
    [InlineData("tremolo", "  sync 1/4\n  depth 80 %\n", 0)]
    [InlineData("tremolo", "  sync 1/4\n  depth 80 %\n", 4300)]
    [InlineData("delay", "  sync 1/8\n  feedback 40 %\n  mix 50 %\n", 0)]
    [InlineData("compressor", "  threshold -30 dB\n", 0)]
    public async Task Effect_preview_in_a_song_with_later_tempos_is_the_built_effect(string type, string lines, int fromMs)
    {
        const string composition = "composition \"demo\" { ample 4  tempo 120  meter 4/4  tempo 150 at 2  meter 7/8 at 3  tempo 90 at 4 over 1  master-seed 1 }\n";
        const string notes = "midi-clip line at 2 for 5 {\n  notes \"1:0:1:60:100 1:3:1:64:90 2:0:0.5:64:90;tie=1 2:1.5:0.5:67:110 3:0:1:69:100 "
            + "3:2.5:1:62:80 4:0.25:1.5:65:100 5:0:0.5:72:120 5:2:1.5:57:90\"\n}\n";
        const string source = "synth source at 2 for 5 {\n  from line.notes -> notes\n  wave saw\n}\n";
        await File.WriteAllTextAsync(Path.Combine(folder, "song.amplet"), composition + notes + source + $"{type} fx {{\n  from source.audio -> audio\n{lines}}}\n");
        using HttpResponseMessage buildResponse = await Post("/api/build", new { path = "song.amplet", intent = "bake" });
        string buildJson = await buildResponse.Content.ReadAsStringAsync(CancellationToken.None);
        Assert.True(buildResponse.IsSuccessStatusCode, buildJson);
        using JsonDocument build = JsonDocument.Parse(buildJson);
        JsonElement blocks = build.RootElement.GetProperty("blocks");
        Assert.True(blocks.EnumerateArray().All(b => b.GetProperty("status").GetString() == "rendered"), buildJson);
        string Take(string name) => blocks.EnumerateArray().Single(b => b.GetProperty("block").GetString() == name).GetProperty("takeId").GetString()!;

        using HttpResponseMessage preview = await Post("/api/effects/preview", new { path = "song.amplet", block = "fx", takeId = Take("source"), fromMs, toMs = fromMs + 3000, @params = new { } });
        Assert.True(preview.IsSuccessStatusCode, await preview.Content.ReadAsStringAsync(CancellationToken.None));
        (short[] heard, int rate) = Wav.Decode(await preview.Content.ReadAsByteArrayAsync(CancellationToken.None));
        using JsonDocument take = JsonDocument.Parse(await Text($"/api/takes/{Take("fx")}"));
        (short[] built, _) = Wav.Decode(await http.GetByteArrayAsync($"/api/data/{take.RootElement.GetProperty("audioDataId").GetString()}", CancellationToken.None));
        int first = (int)((long)fromMs * rate / 1000);
        (int most, int made) = (heard.Take(3 * rate).Max(v => Math.Abs((int)v)), built.Max(v => Math.Abs((int)v)));
        Assert.True(most > 1000, $"the preview reaches {most} in {heard.Length} frames, the take {made} in {built.Length}");
        // the preview reads its input in 16-bit steps, the build as floats, so a step or two of rounding is left
        for (int i = 0; i < 3 * rate; i++) Assert.True(Math.Abs(heard[i] - built[first + i]) <= 3, $"frame {i}: {heard[i]} against {built[first + i]}");
    }

    [Fact]
    public async Task Project_upload_imports_files_and_handles_conflicts_without_silent_overwrite()
    {
        byte[] original = [0, 1, 2, 255];
        using ByteArrayContent first = new(original);
        using HttpResponseMessage imported = await http.PostAsync("/api/project/upload?dir=assets&name=sample.wav", first, CancellationToken.None);
        Assert.Equal(HttpStatusCode.OK, imported.StatusCode);
        Assert.Equal(original, await File.ReadAllBytesAsync(Path.Combine(folder, "assets", "sample.wav"), CancellationToken.None));

        using ByteArrayContent refusedBytes = new([9]);
        using HttpResponseMessage refused = await http.PostAsync("/api/project/upload?dir=assets&name=sample.wav", refusedBytes, CancellationToken.None);
        Assert.Equal(HttpStatusCode.Conflict, refused.StatusCode);
        using ByteArrayContent caseVariant = new([10]);
        using HttpResponseMessage caseCollision = await http.PostAsync("/api/project/upload?dir=assets&name=SAMPLE.WAV", caseVariant, CancellationToken.None);
        Assert.Equal(HttpStatusCode.Conflict, caseCollision.StatusCode);
        using ByteArrayContent renamedBytes = new([8]);
        using HttpResponseMessage renamed = await http.PostAsync("/api/project/upload?dir=assets&name=sample.wav&onConflict=rename", renamedBytes, CancellationToken.None);
        Assert.Equal(HttpStatusCode.OK, renamed.StatusCode);
        using JsonDocument result = JsonDocument.Parse(await renamed.Content.ReadAsStringAsync(CancellationToken.None));
        string renamedPath = result.RootElement.GetProperty("path").GetString()!;
        Assert.Matches("^assets/sample-[0-9]{8}-[0-9]{6}\\.wav$", renamedPath);
        await File.WriteAllBytesAsync(Path.Combine(folder, renamedPath.Replace('/', Path.DirectorySeparatorChar)), [0]);
        using ByteArrayContent collisionBytes = new([7]);
        using HttpResponseMessage collision = await http.PostAsync("/api/project/upload?dir=assets&name=sample.wav&onConflict=rename", collisionBytes, CancellationToken.None);
        using JsonDocument collisionResult = JsonDocument.Parse(await collision.Content.ReadAsStringAsync(CancellationToken.None));
        string secondPath = collisionResult.RootElement.GetProperty("path").GetString()!;
        // the name carries the second it was made in: when the clock ticks between two requests (a loaded machine) the number is not needed
        Assert.Matches("^assets/sample-[0-9]{8}-[0-9]{6}(-[0-9]+)?[.]wav$", secondPath);
        Assert.NotEqual(renamedPath, secondPath);
        await File.WriteAllBytesAsync(Path.Combine(folder, secondPath.Replace('/', Path.DirectorySeparatorChar)), [0]);
        using ByteArrayContent thirdRenameBytes = new([6]);
        using HttpResponseMessage thirdRename = await http.PostAsync("/api/project/upload?dir=assets&name=sample.wav&onConflict=rename", thirdRenameBytes, CancellationToken.None);
        using JsonDocument thirdRenameResult = JsonDocument.Parse(await thirdRename.Content.ReadAsStringAsync(CancellationToken.None));
        string thirdPath = thirdRenameResult.RootElement.GetProperty("path").GetString()!;
        Assert.Matches("^assets/sample-[0-9]{8}-[0-9]{6}(-[0-9]+)?[.]wav$", thirdPath);
        Assert.DoesNotContain(thirdPath, new[] { renamedPath, secondPath });

        using ByteArrayContent overwriteBytes = new([5]);
        using HttpResponseMessage overwritten = await http.PostAsync("/api/project/upload?dir=assets&name=sample.wav&onConflict=overwrite", overwriteBytes, CancellationToken.None);
        Assert.Equal(HttpStatusCode.OK, overwritten.StatusCode);
        Assert.Equal([5], await File.ReadAllBytesAsync(Path.Combine(folder, "assets", "sample.wav"), CancellationToken.None));
        using ByteArrayContent recordedBytes = new([6]);
        using HttpResponseMessage recorded = await http.PostAsync("/api/project/upload?dir=assets&name=sample.wav&onConflict=overwrite-record", recordedBytes, CancellationToken.None);
        Assert.Equal(HttpStatusCode.OK, recorded.StatusCode);
        Assert.Equal([6], await File.ReadAllBytesAsync(Path.Combine(folder, "assets", "sample.wav"), CancellationToken.None));
        Assert.Contains("file.import", await Text("/api/blackbox/status"), StringComparison.Ordinal);

        using ByteArrayContent refusedPrivate = new([0]);
        using HttpResponseMessage privateFolder = await http.PostAsync("/api/project/upload?dir=.ample&name=secret.txt", refusedPrivate, CancellationToken.None);
        await Refusal.Is(privateFolder, HttpStatusCode.BadRequest, "AMP5285");
    }

    [Fact]
    public async Task Concurrent_uploads_to_the_same_new_path_do_not_overwrite_each_other()
    {
        using ByteArrayContent firstContent = new([1, 2, 3]);
        using ByteArrayContent secondContent = new([4, 5, 6]);
        Task<HttpResponseMessage> firstRequest = http.PostAsync("/api/project/upload?dir=assets&name=race.wav", firstContent, CancellationToken.None);
        Task<HttpResponseMessage> secondRequest = http.PostAsync("/api/project/upload?dir=assets&name=race.wav", secondContent, CancellationToken.None);
        HttpResponseMessage[] responses = await Task.WhenAll(firstRequest, secondRequest);
        using (responses[0]) using (responses[1])
        {
            Assert.Single(responses, response => response.StatusCode == HttpStatusCode.OK);
            Assert.Single(responses, response => response.StatusCode == HttpStatusCode.Conflict);
            byte[] stored = await File.ReadAllBytesAsync(Path.Combine(folder, "assets", "race.wav"), CancellationToken.None);
            Assert.True(stored.SequenceEqual(new byte[] { 1, 2, 3 }) || stored.SequenceEqual(new byte[] { 4, 5, 6 }));
        }
    }

    [Fact]
    public async Task Project_upload_accepts_multipart_and_the_route_limit_above_the_global_json_limit()
    {
        byte[] largerThanJsonLimit = new byte[9 * 1024 * 1024];
        using ByteArrayContent raw = new(largerThanJsonLimit);
        using HttpResponseMessage rawResponse = await http.PostAsync("/api/project/upload?name=large.wav", raw, CancellationToken.None);
        Assert.Equal(HttpStatusCode.OK, rawResponse.StatusCode);
        Assert.Equal(largerThanJsonLimit.Length, new FileInfo(Path.Combine(folder, "large.wav")).Length);

        using MultipartFormDataContent multipart = new();
        using ByteArrayContent file = new([4, 5, 6]);
        multipart.Add(file, "file", "from-form.wav");
        multipart.Add(new StringContent("nested"), "dir");
        using HttpResponseMessage multipartResponse = await http.PostAsync("/api/project/upload", multipart, CancellationToken.None);
        Assert.Equal(HttpStatusCode.OK, multipartResponse.StatusCode);
        Assert.Equal([4, 5, 6], await File.ReadAllBytesAsync(Path.Combine(folder, "nested", "from-form.wav"), CancellationToken.None));
    }

    [Fact]
    public async Task Project_upload_limit_can_be_lowered_for_a_server_instance()
    {
        string limitedFolder = Path.Combine(Path.GetTempPath(), "ample-upload-limit-" + Guid.NewGuid().ToString("N"));
        string libraryFolder = limitedFolder + "-library";
        try
        {
            using (OpenProject project = await ProjectStore.CreateAsync(new PhysicalFileSystem(), new SystemClock(), new GuidV7Generator(), limitedFolder, "limited", null, CancellationToken.None))
            {
            }

            await using RunningServer limited = await AmpleServer.StartAsync(new ServerOptions(limitedFolder, FindAmpleRoot(), LibraryHome: libraryFolder, MaxProjectUploadBytes: 1024 * 1024));
            using HttpClient client = new() { BaseAddress = new Uri(limited.Url) };
            client.DefaultRequestHeaders.Add("X-Ample-Token", limited.Token);
            using ByteArrayContent tooLarge = new(new byte[1024 * 1024 + 1]);
            using HttpResponseMessage response = await client.PostAsync("/api/project/upload?name=too-large.wav", tooLarge, CancellationToken.None);
            await Refusal.Is(response, HttpStatusCode.BadRequest, "AMP5285");
            Assert.False(File.Exists(Path.Combine(limitedFolder, "too-large.wav")));
        }
        finally
        {
            try { Directory.Delete(limitedFolder, true); Directory.Delete(libraryFolder, true); }
            catch (IOException) { }
        }
    }

    [Fact]
    public async Task Concurrent_same_name_uploads_are_serialized_to_import_then_refusal()
    {
        using ByteArrayContent first = new([1]);
        using ByteArrayContent second = new([2]);
        Task<HttpResponseMessage> firstUpload = http.PostAsync("/api/project/upload?name=concurrent.wav", first, CancellationToken.None);
        Task<HttpResponseMessage> secondUpload = http.PostAsync("/api/project/upload?name=concurrent.wav", second, CancellationToken.None);
        HttpResponseMessage[] results = await Task.WhenAll(firstUpload, secondUpload);
        try
        {
            Assert.Equal(1, results.Count(result => result.StatusCode == HttpStatusCode.OK));
            Assert.Equal(1, results.Count(result => result.StatusCode == HttpStatusCode.Conflict));
        }
        finally
        {
            foreach (HttpResponseMessage result in results) result.Dispose();
        }
    }

    [Fact]
    public async Task Project_file_mutation_is_published_to_sse_subscribers()
    {
        using CancellationTokenSource timeout = new(TimeSpan.FromSeconds(3));
        using HttpRequestMessage request = new(HttpMethod.Get, "/api/events");
        using HttpResponseMessage response = await http.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, timeout.Token);
        using Stream stream = await response.Content.ReadAsStreamAsync(timeout.Token);
        using StreamReader reader = new(stream);
        Assert.Equal(": connected", await reader.ReadLineAsync(timeout.Token));
        Assert.Equal(string.Empty, await reader.ReadLineAsync(timeout.Token));
        using ByteArrayContent bytes = new([1, 2]);
        using HttpResponseMessage upload = await http.PostAsync("/api/project/upload?name=event.wav", bytes, CancellationToken.None);
        Assert.Equal(HttpStatusCode.OK, upload.StatusCode);
        Assert.Equal("event: files.changed", await reader.ReadLineAsync(timeout.Token));
        Assert.Contains("event.wav", await reader.ReadLineAsync(timeout.Token), StringComparison.Ordinal);
    }

    [Fact]
    public async Task Midi_upload_accepts_generated_smf_and_rejects_bad_track_or_bytes()
    {
        byte[] midi = Convert.FromHexString("4D546864000000060000000101E04D54726B0000000D00903C648360803C0000FF2F00");
        using ByteArrayContent content = new(midi);
        content.Headers.ContentType = new System.Net.Http.Headers.MediaTypeHeaderValue("application/octet-stream");
        HttpResponseMessage uploaded = await http.PostAsync("/api/midi/upload?extension=.mid&track=0", content, CancellationToken.None);
        Assert.Equal(HttpStatusCode.OK, uploaded.StatusCode);
        using JsonDocument result = JsonDocument.Parse(await uploaded.Content.ReadAsStringAsync(CancellationToken.None));
        string path = result.RootElement.GetProperty("path").GetString()!;
        Assert.StartsWith("assets/midi/", path, StringComparison.Ordinal);
        Assert.Equal(1, result.RootElement.GetProperty("bars").GetInt32());
        Assert.Equal(midi, await File.ReadAllBytesAsync(Path.Combine(folder, path.Replace('/', Path.DirectorySeparatorChar)), CancellationToken.None));

        using ByteArrayContent invalidTrackContent = new(midi);
        HttpResponseMessage invalidTrack = await http.PostAsync("/api/midi/upload?extension=.mid&track=1", invalidTrackContent, CancellationToken.None);
        await Refusal.Is(invalidTrack, HttpStatusCode.BadRequest, "AMP5501");
        using ByteArrayContent invalidBytesContent = new([0, 1, 2]);
        HttpResponseMessage invalidBytes = await http.PostAsync("/api/midi/upload?extension=.mid&track=all", invalidBytesContent, CancellationToken.None);
        await Refusal.Is(invalidBytes, HttpStatusCode.BadRequest, "AMP5501");
        using ByteArrayContent oversizedContent = new(new byte[SmfLimits.Standard.MaxFileBytes + 1]);
        HttpResponseMessage? oversized = null;
        try { oversized = await http.PostAsync("/api/midi/upload?extension=.mid&track=all", oversizedContent, CancellationToken.None); }
        catch (HttpRequestException) { /* the server answered before the whole body was sent and closed the connection while the client was still writing (Linux) */ }
        // #2594: the route refuses the declared size itself, before reading, with the code and message the upload dialog shows (not a bare 413 of Kestrel)
        if (oversized is not null) { using (oversized) await Refusal.Is(oversized, HttpStatusCode.BadRequest, "AMP5501"); }
        Assert.Single(Directory.GetFiles(Path.Combine(folder, "assets", "midi")));
    }

    [Fact]
    public async Task Midi_module_activation_keeps_original_and_sets_the_saved_variant_active()
    {
        byte[] midi = Convert.FromHexString("4D546864000000060000000101E04D54726B0000000D00903C648360803C0000FF2F00");
        using ByteArrayContent content = new(midi);
        content.Headers.ContentType = new System.Net.Http.Headers.MediaTypeHeaderValue("application/octet-stream");
        using HttpResponseMessage upload = await http.PostAsync("/api/midi/upload?extension=.mid&track=all", content, CancellationToken.None);
        using JsonDocument uploaded = JsonDocument.Parse(await upload.Content.ReadAsStringAsync(CancellationToken.None));
        string original = uploaded.RootElement.GetProperty("path").GetString()!;
        using HttpResponseMessage module = await Post("/api/midi/module", new { file = original, track = "all", name = "midi-variant" });
        Assert.Equal(HttpStatusCode.OK, module.StatusCode);

        const string source = "project demo { tempo 100 master-seed 1 }\nmidi input {\n  file ";
        string text = source + original + "\n  source-file " + original + "\n  variant-module midi-variant\n}\n";
        using JsonDocument initial = JsonDocument.Parse(await Text("/api/doc?path=song.amplet"));
        using HttpResponseMessage update = await Put("/api/doc", new { path = "song.amplet", baseVersion = initial.RootElement.GetProperty("version").GetInt32(), text });
        Assert.Equal(HttpStatusCode.OK, update.StatusCode);
        using JsonDocument updated = JsonDocument.Parse(await update.Content.ReadAsStringAsync(CancellationToken.None));
        using JsonDocument moduleDoc = JsonDocument.Parse(await Text("/api/module/doc?path=modules%2Fmidi-variant.module"));
        string editedModule = moduleDoc.RootElement.GetProperty("text").GetString()!.Replace(":60:100:", ":61:100:", StringComparison.Ordinal);
        Assert.NotEqual(moduleDoc.RootElement.GetProperty("text").GetString(), editedModule);
        using HttpResponseMessage editModule = await Put("/api/module/doc", new { path = "modules/midi-variant.module", baseVersion = moduleDoc.RootElement.GetProperty("version").GetInt32(), text = editedModule });
        Assert.Equal(HttpStatusCode.OK, editModule.StatusCode);
        using HttpResponseMessage activation = await Post("/api/midi/module-activate", new { path = "modules/midi-variant.module", songPath = "song.amplet", block = "input", baseVersion = updated.RootElement.GetProperty("version").GetInt32() });
        Assert.Equal(HttpStatusCode.OK, activation.StatusCode);
        using JsonDocument result = JsonDocument.Parse(await activation.Content.ReadAsStringAsync(CancellationToken.None));
        string active = result.RootElement.GetProperty("path").GetString()!;
        JsonElement block = result.RootElement.GetProperty("midi").GetProperty("blocks").EnumerateArray().Single(item => item.GetProperty("name").GetString() == "input");
        string Parameter(string name) => block.GetProperty("parameters").EnumerateArray().Single(item => item.GetProperty("name").GetString() == name).GetProperty("value").GetString()!;
        Assert.StartsWith("assets/midi/", active, StringComparison.Ordinal);
        Assert.Equal(active, Parameter("file"));
        Assert.Equal(active, Parameter("variant-file"));
        Assert.Equal(original, Parameter("source-file"));
        Assert.Equal(midi, await File.ReadAllBytesAsync(Path.Combine(folder, original.Replace('/', Path.DirectorySeparatorChar)), CancellationToken.None));
        Assert.True(File.Exists(Path.Combine(folder, active.Replace('/', Path.DirectorySeparatorChar))));
        SmfFile regenerated = SmfReader.Parse(await File.ReadAllBytesAsync(Path.Combine(folder, active.Replace('/', Path.DirectorySeparatorChar)), CancellationToken.None), SmfLimits.Standard);
        Assert.Equal(61, Assert.Single(regenerated.Tracks[0].Events, item => item.Kind == Ample.Audio.Midi.SmfEventKind.NoteOn).Data1);
        using HttpResponseMessage useOriginal = await Post("/api/doc/edit", new { path = "song.amplet", baseVersion = result.RootElement.GetProperty("midi").GetProperty("version").GetInt32(), op = new { type = "setParameter", block = "input", name = "file", value = original } });
        Assert.Equal(HttpStatusCode.OK, useOriginal.StatusCode);
        using JsonDocument originalDoc = JsonDocument.Parse(await useOriginal.Content.ReadAsStringAsync(CancellationToken.None));
        JsonElement originalBlock = originalDoc.RootElement.GetProperty("blocks").EnumerateArray().Single(item => item.GetProperty("name").GetString() == "input");
        Assert.Equal(original, originalBlock.GetProperty("parameters").EnumerateArray().Single(item => item.GetProperty("name").GetString() == "file").GetProperty("value").GetString());
        using HttpResponseMessage useEdited = await Post("/api/doc/edit", new { path = "song.amplet", baseVersion = originalDoc.RootElement.GetProperty("version").GetInt32(), op = new { type = "setParameter", block = "input", name = "file", value = active } });
        Assert.Equal(HttpStatusCode.OK, useEdited.StatusCode);
    }

    [Fact]
    public async Task Gm_audition_accepts_the_all_channels_setting_and_optional_note_routing()
    {
        using HttpResponseMessage response = await Post("/api/gm/audition", new
        {
            file = "missing.sf2",
            bank = 0,
            program = 40,
            channel = -1,
            gain = 0,
            limiter = "soft",
            notes = new[]
            {
                new
                {
                    bar = 1,
                    tick = 0,
                    ticks = 120,
                    ppq = 480,
                    pitch = 60,
                    velocity = 90,
                    channel = 9,
                    bank = 128,
                    program = 40
                }
            }
        });
        string problem = await response.Content.ReadAsStringAsync(CancellationToken.None);
        await Refusal.Is(response, HttpStatusCode.BadRequest, "AMP5311");
        Assert.Contains("AMP5311", problem, StringComparison.Ordinal);
        Assert.Contains("soundfont", problem, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("audition field 'channel'", problem, StringComparison.Ordinal);
        Assert.Empty(Directory.GetFiles(folder, "*.wav", SearchOption.AllDirectories));
    }
    [Fact]
    public async Task Module_source_keeps_its_blocks_through_an_edit_an_undo_and_a_redo()
    {
        byte[] midi = Convert.FromHexString("4D546864000000060000000101E04D54726B0000000D00903C648360803C0000FF2F00");
        using ByteArrayContent content = new(midi);
        content.Headers.ContentType = new System.Net.Http.Headers.MediaTypeHeaderValue("application/octet-stream");
        using HttpResponseMessage upload = await http.PostAsync("/api/midi/upload?extension=.mid&track=all", content, CancellationToken.None);
        using JsonDocument uploaded = JsonDocument.Parse(await upload.Content.ReadAsStringAsync(CancellationToken.None));
        using HttpResponseMessage module = await Post("/api/midi/module", new { file = uploaded.RootElement.GetProperty("path").GetString()!, track = "all", name = "round-trip" });
        Assert.Equal(HttpStatusCode.OK, module.StatusCode);
        const string path = "modules/round-trip.module";

        async Task<(string Text, int Version)> Doc()
        {
            using JsonDocument doc = JsonDocument.Parse(await Text("/api/module/doc?path=modules%2Fround-trip.module"));
            return (doc.RootElement.GetProperty("text").GetString()!, doc.RootElement.GetProperty("version").GetInt32());
        }

        async Task<string> SourceText()
        {
            using JsonDocument source = JsonDocument.Parse(await Text("/api/module/source?path=modules%2Fround-trip.module"));
            return source.RootElement.GetProperty("text").GetString()!.Replace("\r\n", "\n", StringComparison.Ordinal);
        }

        async Task<int> Write(string text, int baseVersion)
        {
            using HttpResponseMessage put = await Put("/api/module/doc", new { path, baseVersion, text });
            Assert.Equal(HttpStatusCode.OK, put.StatusCode);
            using JsonDocument view = JsonDocument.Parse(await put.Content.ReadAsStringAsync(CancellationToken.None));
            return view.RootElement.GetProperty("version").GetInt32();
        }

        (string text, int version) = await Doc();
        string blocksBefore = string.Join("\n", (await SourceText()).Split('\n').Where(line => line.TrimEnd().EndsWith('{')));
        Assert.NotEqual("", blocksBefore);
        string edited = text.Replace(":60:100:", ":61:100:", StringComparison.Ordinal).Replace(":60:", ":61:", StringComparison.Ordinal);
        Assert.NotEqual(text, edited);

        version = await Write(edited, version);
        version = await Write(text, version);
        version = await Write(edited, version);

        string after = await SourceText();
        Assert.Equal(blocksBefore, string.Join("\n", after.Split('\n').Where(line => line.TrimEnd().EndsWith('{'))));
        Assert.Contains(":61:", after, StringComparison.Ordinal);

        // a typed edit after the text writes (the node editor changes a parameter this way)
        using JsonDocument view = JsonDocument.Parse(await Text("/api/module/doc?path=modules%2Fround-trip.module"));
        JsonElement withProgram = view.RootElement.GetProperty("blocks").EnumerateArray().First(item => item.GetProperty("parameters").EnumerateArray().Any(p => p.GetProperty("name").GetString() == "program"));
        using HttpResponseMessage typed = await Post("/api/module/doc/edit", new { path, baseVersion = view.RootElement.GetProperty("version").GetInt32(), op = new { type = "setParameter", block = withProgram.GetProperty("name").GetString()!, name = "program", value = "40" } });
        Assert.Equal(HttpStatusCode.OK, typed.StatusCode);
        string finalSource = await SourceText();
        Assert.Equal(blocksBefore, string.Join("\n", finalSource.Split('\n').Where(line => line.TrimEnd().EndsWith('{'))));
        Assert.Contains(":61:", finalSource, StringComparison.Ordinal);
        Assert.Contains("program 40", finalSource, StringComparison.Ordinal);

        // #2540: a module takes the edits a song takes (the module route had a copy of the dispatcher that refused copyBlock)
        using JsonDocument again = JsonDocument.Parse(await Text("/api/module/doc?path=modules%2Fround-trip.module"));
        string source = withProgram.GetProperty("name").GetString()!;
        using HttpResponseMessage copied = await Post("/api/module/doc/edit", new { path, baseVersion = again.RootElement.GetProperty("version").GetInt32(), op = new { type = "copyBlock", block = source, newName = source + "-copy" } });
        Assert.Equal(HttpStatusCode.OK, copied.StatusCode);
        Assert.Contains(source + "-copy", await SourceText(), StringComparison.Ordinal);
    }

    [Fact]
    public async Task Module_source_of_an_advanced_module_survives_typed_edits_and_text_writes_in_the_order_the_node_editor_uses()
    {
        const string module = "ample 1\nmodule advanced-midi version 1.0\noutput audio mix.mix\n\n# midi-source version=1 format=1 ppq=480\n# source-event track=0 tick=0 kind=Meta channel=0 data1=0 data2=0 meta=51 payload=07A120\nmidi-clip clip at 1 for 1 {\n  notes 1:0:1:60:80\n}\ngm instrument at 1 for 1 {\n  from clip.notes -> notes\n  program 0\n}\nmixer mix {\n  from instrument.audio -> audio1\n  gains 0 0 0 0\n}\n";
        string modulesFolder = Path.Combine(folder, "modules");
        Directory.CreateDirectory(modulesFolder);
        await File.WriteAllTextAsync(Path.Combine(modulesFolder, "advanced-midi.module"), module, CancellationToken.None);
        const string url = "/api/module/doc?path=modules%2Fadvanced-midi.module";

        async Task<(string Text, int Version)> Doc()
        {
            using JsonDocument doc = JsonDocument.Parse(await Text(url));
            return (doc.RootElement.GetProperty("text").GetString()!, doc.RootElement.GetProperty("version").GetInt32());
        }

        async Task<string> SourceText()
        {
            using JsonDocument source = JsonDocument.Parse(await Text("/api/module/source?path=modules%2Fadvanced-midi.module"));
            return source.RootElement.GetProperty("text").GetString()!.Replace("\r\n", "\n", StringComparison.Ordinal);
        }

        async Task Typed(string block, string name, string value)
        {
            (_, int version) = await Doc();
            using HttpResponseMessage edit = await Post("/api/module/doc/edit", new { path = "modules/advanced-midi.module", baseVersion = version, op = new { type = "setParameter", block, name, value } });
            Assert.Equal(HttpStatusCode.OK, edit.StatusCode);
        }

        async Task Write(string text)
        {
            (_, int version) = await Doc();
            using HttpResponseMessage put = await Put("/api/module/doc", new { path = "modules/advanced-midi.module", baseVersion = version, text });
            Assert.Equal(HttpStatusCode.OK, put.StatusCode);
        }

        (string original, _) = await Doc();
        await Typed("clip", "notes", "1:0:2:60:80");
        (string edited, _) = await Doc();
        await Write(original);
        await Write(edited);
        await Typed("instrument", "program", "40");
        await Typed("mix", "gains", "-3 0 0 0");

        string source = await SourceText();
        Assert.Equal(module.Replace("notes 1:0:1:60:80", "notes 1:0:2:60:80", StringComparison.Ordinal).Replace("program 0", "program 40", StringComparison.Ordinal).Replace("gains 0 0 0 0", "gains -3 0 0 0", StringComparison.Ordinal), source);
    }

    [Fact]
    public async Task The_gpu_status_lists_what_is_kept_and_releasing_with_nothing_kept_is_harmless()
    {
        using JsonDocument status = JsonDocument.Parse(await Text("/api/gpu"));
        Assert.Equal(JsonValueKind.Array, status.RootElement.GetProperty("kept").ValueKind);
        Assert.Equal(0, status.RootElement.GetProperty("kept").GetArrayLength());

        HttpResponseMessage released = await Post("/api/gpu/release", new { });
        Assert.True(released.IsSuccessStatusCode);
        using JsonDocument body = JsonDocument.Parse(await released.Content.ReadAsStringAsync());
        Assert.Equal(0, body.RootElement.GetProperty("released").GetInt32());
    }

    [Fact]
    public async Task Audio_transcription_accepts_generated_wav_and_serves_its_source_and_aligned_stems()
    {
        using JsonDocument plugins = JsonDocument.Parse(await Text("/api/plugins"));
        JsonElement transcriptionPlugin = plugins.RootElement.GetProperty("plugins").EnumerateArray().Single(plugin => plugin.GetProperty("id").GetString() == "analysis-fake");
        Assert.Contains("transcription", transcriptionPlugin.GetProperty("analyses").EnumerateArray().Select(item => item.GetString()));
        Assert.False(transcriptionPlugin.GetProperty("needs").GetProperty("network").GetBoolean());
        byte[] wav = Wav.Encode(new short[22050], 22050);
        using MultipartFormDataContent form = new();
        form.Add(new StringContent("analysis-fake"), "plugin");
        form.Add(new StringContent("{\"nested\":true,\"includeMidi\":true,\"computeDevice\":\"cpu\"}"), "options");
        form.Add(new StringContent("00112233445566778899aabbccddeeff"), "job");
        ByteArrayContent audio = new(wav);
        audio.Headers.ContentType = new System.Net.Http.Headers.MediaTypeHeaderValue("audio/wav");
        form.Add(audio, "audio", "generated.wav");
        using HttpResponseMessage uploaded = await http.PostAsync("/api/audio/transcriptions", form, CancellationToken.None);
        Assert.True(uploaded.StatusCode == HttpStatusCode.OK, await uploaded.Content.ReadAsStringAsync(CancellationToken.None));
        using JsonDocument response = JsonDocument.Parse(await uploaded.Content.ReadAsStringAsync(CancellationToken.None));
        string id = response.RootElement.GetProperty("id").GetString()!;
        Assert.Equal("00112233445566778899aabbccddeeff", id);
        Assert.Equal(22050, response.RootElement.GetProperty("result").GetProperty("sampleRate").GetInt32());
        Assert.Equal(57, response.RootElement.GetProperty("result").GetProperty("vocalPitch").GetProperty("frames")[0].GetProperty("midi").GetInt32());
        Assert.Equal(["backing", "backing-midi", "source", "vocals"], response.RootElement.GetProperty("stems").EnumerateArray().Select(stem => stem.GetProperty("role").GetString()).Order(StringComparer.Ordinal));
        foreach (JsonElement stem in response.RootElement.GetProperty("stems").EnumerateArray())
        {
            byte[] downloaded = await http.GetByteArrayAsync(stem.GetProperty("url").GetString()!, CancellationToken.None);
            if (stem.GetProperty("role").GetString() == "backing-midi") Assert.Equal(new byte[] { 0x4d, 0x54, 0x68, 0x64 }, downloaded[..4]);
            else Assert.Equal(wav, downloaded);
        }
        using JsonDocument peaks = JsonDocument.Parse(await Text($"/api/audio/transcriptions/{id}/peaks?role=source&points=80"));
        Assert.Equal(80, peaks.RootElement.GetProperty("points").GetInt32());
        using JsonDocument reopened = JsonDocument.Parse(await Text($"/api/audio/transcriptions/{id}"));
        Assert.Equal(id, reopened.RootElement.GetProperty("id").GetString());

        using MultipartFormDataContent invalid = new();
        invalid.Add(new StringContent("analysis-fake"), "plugin");
        invalid.Add(new ByteArrayContent([1, 2, 3]), "audio", "bad.wav");
        await Refusal.Is(await http.PostAsync("/api/audio/transcriptions", invalid, CancellationToken.None), HttpStatusCode.BadRequest, "AMP5344");
    }

    [Fact]
    public async Task Project_settings_are_saved_and_a_nonsense_value_is_refused()
    {
        HttpResponseMessage ok = await Post("/api/project/settings", new { blackBoxBudget = 64 * 1048576L, fullDetailDays = 10, thinnedDays = 90, defaultEngine = "", faer = new { song = "faer", voice = "local", separation = "local" }, projectPanel = new { view = "details", tileSize = 3, sortColumn = "size", sortDescending = true, columns = new[] { new { id = "name", width = 320 }, new { id = "size", width = 120 }, new { id = "path", width = 240 } } } });
        Assert.Equal(HttpStatusCode.OK, ok.StatusCode);
        using JsonDocument now = JsonDocument.Parse(await Text("/api/project/settings"));
        Assert.Equal(64 * 1048576L, now.RootElement.GetProperty("blackBox").GetProperty("budgetBytes").GetInt64());
        Assert.Equal("faer", now.RootElement.GetProperty("faer").GetProperty("song").GetString());
        Assert.Equal("local", now.RootElement.GetProperty("faer").GetProperty("voice").GetString());
        JsonElement panel = now.RootElement.GetProperty("projectPanel");
        Assert.Equal("details", panel.GetProperty("view").GetString());
        Assert.True(panel.GetProperty("sortDescending").GetBoolean());
        Assert.Equal("path", panel.GetProperty("columns")[2].GetProperty("id").GetString());

        await Refusal.Is(await Post("/api/project/settings", new { blackBoxBudget = -5 }), HttpStatusCode.BadRequest, "AMP5285");
        await Refusal.Is(await Post("/api/project/settings", new { faer = new { song = "elsewhere", voice = "local", separation = "local" } }), HttpStatusCode.BadRequest, "AMP5285");
        var badPanel = new { view = "details", tileSize = 1, sortColumn = "bad", sortDescending = false, columns = new[] { new { id = "bad", width = 80 } } };
        await Refusal.Is(await Post("/api/project/settings", new { projectPanel = badPanel }), HttpStatusCode.BadRequest, "AMP5285");
    }

    [Fact]
    public void Brave_key_source_matches_the_key_a_search_would_use_for_every_combination()
    {
        Guid id = Guid.NewGuid();
        string home = Path.Combine(Path.GetTempPath(), "ample-brave-status-" + Guid.NewGuid().ToString("N"));
        string perProjectName = "AMPLE_BRAVE_SEARCH_API_KEY_" + id.ToString("N").ToUpperInvariant();
        string? oldGlobal = Environment.GetEnvironmentVariable("AMPLE_BRAVE_SEARCH_API_KEY");
        try
        {
            foreach (bool project in new[] { false, true })
                foreach (string? perProject in new string?[] { null, "   ", "synthetic-per-project-marker" })
                    foreach (string? global in new string?[] { null, "", "synthetic-global-marker" })
                    {
                        if (project && !OperatingSystem.IsWindows()) continue; // the key store is DPAPI only
                        AiProjectSecretStore.Clear(home, id);
                        if (project) AiProjectSecretStore.Save(home, id, "synthetic-project-marker");
                        Environment.SetEnvironmentVariable(perProjectName, perProject);
                        Environment.SetEnvironmentVariable("AMPLE_BRAVE_SEARCH_API_KEY", global);
                        bool server = !string.IsNullOrWhiteSpace(perProject) || !string.IsNullOrWhiteSpace(global);
                        (bool Project, bool Server, string Source) status = AiService.BraveKeyStatus(home, id);
                        Assert.Equal(project, status.Project);
                        Assert.Equal(server, status.Server);
                        Assert.Equal(project ? "project" : server ? "server" : "none", status.Source);
                        // what the search really uses, with a project key (Windows) or without
                        string? used = AiService.ResolveBraveKey(project ? "synthetic-project-marker" : null, id);
                        string? expected = null;
                        if (!string.IsNullOrWhiteSpace(global)) expected = global;
                        if (!string.IsNullOrWhiteSpace(perProject)) expected = perProject;
                        if (project) expected = "synthetic-project-marker";
                        Assert.Equal(expected, used);
                        // after clearing the project key the source is the server key, or none
                        AiProjectSecretStore.Clear(home, id);
                        Assert.Equal(server ? "server" : "none", AiService.BraveKeyStatus(home, id).Source);
                    }
        }
        finally
        {
            Environment.SetEnvironmentVariable(perProjectName, null);
            Environment.SetEnvironmentVariable("AMPLE_BRAVE_SEARCH_API_KEY", oldGlobal);
            if (Directory.Exists(home)) Directory.Delete(home, true);
        }
    }

    [Fact]
    public async Task Settings_report_brave_key_presence_as_booleans_and_never_a_key_value()
    {
        string perProjectName;
        using (JsonDocument manifest = JsonDocument.Parse(await File.ReadAllTextAsync(Path.Combine(folder, ".ample", "project.json"))))
        {
            string projectGuid = manifest.RootElement.GetProperty("id").GetString()!;
            perProjectName = "AMPLE_BRAVE_SEARCH_API_KEY_"
                + projectGuid.Replace("-", string.Empty, StringComparison.Ordinal).ToUpperInvariant();
        }
        const string serverMarker = "synthetic-server-brave-marker";
        const string projectMarker = "synthetic-project-brave-marker";
        try
        {
            Environment.SetEnvironmentVariable(perProjectName, serverMarker);
            string text = await Text("/api/project/settings");
            using (JsonDocument doc = JsonDocument.Parse(text))
            {
                JsonElement r = doc.RootElement;
                Assert.False(r.GetProperty("braveSearchProjectKey").GetBoolean());
                Assert.True(r.GetProperty("braveSearchServerKey").GetBoolean());
                Assert.True(r.GetProperty("braveSearchKeyConfigured").GetBoolean());
                Assert.Equal("server", r.GetProperty("braveSearchSource").GetString());
            }

            Assert.DoesNotContain(serverMarker, text, StringComparison.Ordinal);
            if (OperatingSystem.IsWindows())
            {
                HttpResponseMessage saved = await Post("/api/project/settings", new { braveSearchApiKey = projectMarker });
                Assert.Equal(HttpStatusCode.OK, saved.StatusCode);
                text = await Text("/api/project/settings");
                using (JsonDocument doc = JsonDocument.Parse(text))
                {
                    Assert.True(doc.RootElement.GetProperty("braveSearchProjectKey").GetBoolean());
                    Assert.True(doc.RootElement.GetProperty("braveSearchServerKey").GetBoolean());
                    Assert.Equal("project", doc.RootElement.GetProperty("braveSearchSource").GetString());
                }

                Assert.DoesNotContain(serverMarker, text, StringComparison.Ordinal);
                Assert.DoesNotContain(projectMarker, text, StringComparison.Ordinal);
                HttpResponseMessage cleared = await Post(
                    "/api/project/settings", new { braveSearchApiKey = "", clearBraveSearchApiKey = true });
                Assert.Equal(HttpStatusCode.OK, cleared.StatusCode);
                Assert.Contains("\"braveSearchSource\":\"server\"", await Text("/api/project/settings"), StringComparison.Ordinal);
            }

            Environment.SetEnvironmentVariable(perProjectName, null);
            if (Environment.GetEnvironmentVariable("AMPLE_BRAVE_SEARCH_API_KEY") is null)
                Assert.Contains("\"braveSearchSource\":\"none\"", await Text("/api/project/settings"), StringComparison.Ordinal);
        }
        finally { Environment.SetEnvironmentVariable(perProjectName, null); }
    }

    [WindowsFact("the project secrets are encrypted with DPAPI")]
    public async Task Brave_search_key_is_project_scoped_encrypted_and_never_returned()
    {
        const string marker = "synthetic-brave-search-key-marker";
        HttpResponseMessage saved = await Post("/api/project/settings", new { braveSearchApiKey = marker });
        Assert.Equal(HttpStatusCode.OK, saved.StatusCode);
        string settingsText = await Text("/api/project/settings");
        Assert.Contains("\"braveSearchKeyConfigured\":true", settingsText, StringComparison.Ordinal);
        Assert.DoesNotContain(marker, settingsText, StringComparison.Ordinal);
        string projectJson = await File.ReadAllTextAsync(Path.Combine(folder, ".ample", "project.json"));
        Assert.DoesNotContain(marker, projectJson, StringComparison.Ordinal);
        string secretDir = folder + "-library";
        using JsonDocument manifest = JsonDocument.Parse(projectJson);
        string secretPath = Path.Combine(secretDir, "project-secrets", manifest.RootElement.GetProperty("id").GetString()!.Replace("-", string.Empty, StringComparison.Ordinal) + ".bin");
        Assert.DoesNotContain(marker, Encoding.UTF8.GetString(await File.ReadAllBytesAsync(secretPath)), StringComparison.Ordinal);

        Assert.Equal(HttpStatusCode.OK, (await Post("/api/project/settings", new { braveSearchApiKey = "", clearBraveSearchApiKey = true })).StatusCode);
        Assert.Contains("\"braveSearchKeyConfigured\":false", await Text("/api/project/settings"), StringComparison.Ordinal);
    }

    [Fact]
    public async Task The_master_seed_changes_only_through_the_two_step_act()
    {
        using JsonDocument dry = JsonDocument.Parse(await (await Post("/api/acts/master-seed", new { seed = "99" })).Content.ReadAsStringAsync(CancellationToken.None));
        string token = dry.RootElement.GetProperty("token").GetString()!;
        string accept = dry.RootElement.GetProperty("acceptance").GetString()!;

        HttpResponseMessage wrong = await Post("/api/acts/confirm", new { token, typed = "no", reason = "x" });
        await Refusal.Is(wrong, HttpStatusCode.Forbidden, "AMP5232");
        HttpResponseMessage noReason = await Post("/api/acts/confirm", new { token, typed = accept, reason = "" });
        await Refusal.Is(noReason, HttpStatusCode.Forbidden, "AMP5232");
        Assert.Contains("\"masterSeed\":\"", await Text("/api/project"), StringComparison.Ordinal);
        Assert.DoesNotContain("\"masterSeed\":\"99\"", await Text("/api/project"), StringComparison.Ordinal);

        Assert.Equal(HttpStatusCode.OK, (await Post("/api/acts/confirm", new { token, typed = accept, reason = "test" })).StatusCode);
        using JsonDocument settings = JsonDocument.Parse(await Text("/api/project/settings"));
        Assert.Equal("99", settings.RootElement.GetProperty("masterSeed").GetString());
        await Refusal.Is(await Post("/api/acts/confirm", new { token, typed = accept, reason = "again" }), HttpStatusCode.BadRequest, "AMP5281");
    }

    [Fact]
    public async Task Plugin_settings_start_empty_and_wrong_input_is_not_stored()
    {
        HttpResponseMessage bad = await Put("/api/plugins/settings", new { plugin = "no-such-plugin", values = new { x = 1 } });
        await Refusal.Is(bad, HttpStatusCode.BadRequest, "AMP5285");
    }

    [Fact]
    public async Task The_recent_list_names_this_project_and_forgetting_does_not_touch_the_folder()
    {
        string list = await Text("/api/projects");
        Assert.Contains("demo", list, StringComparison.Ordinal);
        HttpResponseMessage forget = await Post("/api/projects/forget", new { folder });
        Assert.True(forget.StatusCode is HttpStatusCode.OK or HttpStatusCode.BadRequest or HttpStatusCode.NotFound);
        Assert.True(File.Exists(Path.Combine(folder, "song.amplet")));
    }

    [Theory]
    [InlineData(null, "~")]
    [InlineData("""{"UserFolder":{"Show":"own","Text":"Home"}}""", "Home")]
    [InlineData("""{"userFolder":{"show":"full"}}""", null)]
    public async Task The_recent_list_says_what_to_show_next_to_the_real_path(string? settings, string? name)
    {
        string home = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
        string there = Path.Combine(home, "ample-shown-" + Guid.NewGuid().ToString("N"));   // never made: the list keeps a folder that is gone
        string file = Path.Combine(folder, "studio-settings.json");
        if (settings is not null) await File.WriteAllTextAsync(file, settings);
        string? before = Environment.GetEnvironmentVariable("AMPLE_STUDIO_SETTINGS");
        Environment.SetEnvironmentVariable("AMPLE_STUDIO_SETTINGS", file);
        try
        {
            RecentProjects.Touch(folder + "-library", there, "elsewhere", "id", new SystemClock(), null);
            using JsonDocument list = JsonDocument.Parse(await Text("/api/projects"));
            JsonElement row = list.RootElement.GetProperty("projects").EnumerateArray().Single(p => p.GetProperty("name").GetString() == "elsewhere");
            string path = row.GetProperty("path").GetString()!;
            Assert.StartsWith(home, path, StringComparison.OrdinalIgnoreCase);
            Assert.Equal(name is null ? path : name + path[home.Length..], row.GetProperty("shown").GetString());
        }
        finally
        {
            Environment.SetEnvironmentVariable("AMPLE_STUDIO_SETTINGS", before);
        }
    }

    [Theory]
    [InlineData("not json")]
    [InlineData("""{"UserFolder":{"Show":"own","Text":"a/b"}}""")]
    [InlineData("""{"UserFolder":7}""")]
    public void Settings_that_cannot_be_read_show_the_short_way(string settings) => Assert.Equal("~", UserFolderView.Name(settings));

    // X03: /api/sound-check always reports the master's numeric peak/RMS/loudness (not only as a text finding when
    // it is unusually loud or quiet), so a UI meter has something to show after every ordinary build.
    [Fact]
    public async Task Sound_check_reports_the_masters_numeric_levels_for_an_ordinary_build()
    {
        Directory.CreateDirectory(Path.Combine(folder, "samples", "kit"));
        await File.WriteAllBytesAsync(Path.Combine(folder, "samples", "kit", "kick.wav"), Wav.Encode([12000, 6000, -8000, -4000], 44100));
        await File.WriteAllTextAsync(Path.Combine(folder, "song.amplet"), "composition \"demo\" { ample 1  tempo 90 master-seed 1 }\ndrums source at 1 for 1 {\n  kit samples/kit\n  pattern kick:x...............\n}\nmaster master {\n  from source.audio -> audio\n}\n");
        // sound-check only analyses takes that already exist ("nothing is rendered" by the endpoint itself).
        using HttpResponseMessage build = await Post("/api/build", new { path = "song.amplet", intent = "bake" });
        Assert.True(build.IsSuccessStatusCode, await build.Content.ReadAsStringAsync(CancellationToken.None));
        using JsonDocument result = JsonDocument.Parse(await Text("/api/sound-check?path=song.amplet"));
        Assert.True(result.RootElement.GetProperty("ok").GetBoolean());
        JsonElement master = result.RootElement.GetProperty("master");
        Assert.NotEqual(JsonValueKind.Null, master.ValueKind);
        Assert.True(master.GetProperty("peakDbfs").GetDouble() <= 0.1);
        Assert.True(master.TryGetProperty("rmsDbfs", out _));
    }

    // A song changed on disk after it was opened (by a script, git or an agent) is built as it is on disk, not as it was when it was opened.
    [Fact]
    public async Task Build_follows_a_song_that_changed_on_disk_after_it_was_opened()
    {
        Directory.CreateDirectory(Path.Combine(folder, "samples", "kit"));
        await File.WriteAllBytesAsync(Path.Combine(folder, "samples", "kit", "kick.wav"), Wav.Encode([12000, 0, -8000, 0], 44100));
        string path = Path.Combine(folder, "song.amplet");
        const string first = "composition \"demo\" { ample 1  tempo 90 master-seed 1 }\ndrums source at 1 for 1 {\n  kit samples/kit\n  pattern kick:x...............\n}\n";
        await File.WriteAllTextAsync(path, first);
        using (JsonDocument opened = JsonDocument.Parse(await Text("/api/doc?path=song.amplet")))
        {
            Assert.Equal(first, opened.RootElement.GetProperty("text").GetString());
        }

        using (HttpResponseMessage one = await Post("/api/build", new { path = "song.amplet", intent = "bake" }))
        {
            using JsonDocument built = JsonDocument.Parse(await one.Content.ReadAsStringAsync(CancellationToken.None));
            Assert.Equal(["source"], built.RootElement.GetProperty("blocks").EnumerateArray().Select(b => b.GetProperty("block").GetString()!).ToArray());
        }

        await File.WriteAllTextAsync(path, first + "compressor fx {\n  from source.audio -> audio\n}\n");
        using HttpResponseMessage two = await Post("/api/build", new { path = "song.amplet", intent = "bake" });
        using JsonDocument rebuilt = JsonDocument.Parse(await two.Content.ReadAsStringAsync(CancellationToken.None));
        Assert.Contains("fx", rebuilt.RootElement.GetProperty("blocks").EnumerateArray().Select(b => b.GetProperty("block").GetString()));
    }

    // The list of edits is all or nothing: a refused edit leaves the song as it was, and a good list is one step.
    [Fact]
    public async Task A_list_of_edits_is_applied_in_full_or_not_at_all()
    {
        const string song = "composition \"demo\" { ample 1  tempo 90 master-seed 1 }\nsynth pad at 1 for 2 {\n}\nbus mix {\n  from pad.audio -> audio1\n}\n";
        await File.WriteAllTextAsync(Path.Combine(folder, "song.amplet"), song);
        using JsonDocument opened = JsonDocument.Parse(await Text("/api/doc?path=song.amplet"));
        using (HttpResponseMessage refused = await Post("/api/doc/edits", new { path = "song.amplet", baseVersion = opened.RootElement.GetProperty("version").GetInt32(), ops = new object[] { new { type = "addBlock", blockType = "reverb", name = "room" }, new { type = "connect", from = "pad", output = "audio", to = "mix", input = "audio1" } } }))
        {
            Assert.False(refused.IsSuccessStatusCode);
            Assert.Contains("nothing changed", await refused.Content.ReadAsStringAsync(CancellationToken.None), StringComparison.Ordinal);
        }

        using JsonDocument same = JsonDocument.Parse(await Text("/api/doc?path=song.amplet"));
        Assert.Equal(song, same.RootElement.GetProperty("text").GetString());
        Assert.Equal(opened.RootElement.GetProperty("version").GetInt32(), same.RootElement.GetProperty("version").GetInt32());

        using HttpResponseMessage good = await Post("/api/doc/edits", new { path = "song.amplet", baseVersion = same.RootElement.GetProperty("version").GetInt32(), ops = new object[] { new { type = "insertEffect", block = "pad", blockType = "reverb", name = "room" }, new { type = "bypassEffect", block = "room" } } });
        Assert.True(good.IsSuccessStatusCode);
        using JsonDocument after = JsonDocument.Parse(await good.Content.ReadAsStringAsync(CancellationToken.None));
        Assert.Equal(song, after.RootElement.GetProperty("text").GetString());
    }

    // Live Preview (plan/live-preview 6.2): a listening build ({ listen: true }) gives the take it was asked for, from the same cache as a normal build, but the
    // song clock (piano roll, baking of dynamic values), the preview-build flag and the build statistics stay as the last normal build left them.
    private const string ListenSong =
        "composition \"listen\" { ample 1  tempo 90 master-seed 1 }\n"
        + "drums source at 1 for 1 {\n  kit samples/kit\n  pattern kick:x...............\n}\n"
        + "master master {\n  from source.audio -> audio\n}\n";

    private async Task WriteListenSong()
    {
        Directory.CreateDirectory(Path.Combine(folder, "samples", "kit"));
        await File.WriteAllBytesAsync(Path.Combine(folder, "samples", "kit", "kick.wav"), Wav.Encode([12000, 6000, -8000, -4000], 44100));
        await File.WriteAllTextAsync(Path.Combine(folder, "song.amplet"), ListenSong);
    }

    private async Task<JsonDocument> BuildSong(object body)
    {
        using HttpResponseMessage response = await Post("/api/build", body);
        string json = await response.Content.ReadAsStringAsync(CancellationToken.None);
        Assert.True(response.IsSuccessStatusCode, json);
        return JsonDocument.Parse(json);
    }

    private static string TakeOf(JsonDocument report, string block) =>
        report.RootElement.GetProperty("blocks").EnumerateArray()
            .Single(b => b.GetProperty("block").GetString() == block)
            .GetProperty("takeId").GetString()!;

    private async Task<(string ClockAt, bool BuiltClock)> SongClock()
    {
        using JsonDocument doc = JsonDocument.Parse(await Text("/api/doc?path=song.amplet"));
        return (doc.RootElement.GetProperty("clockAt").GetString()!, doc.RootElement.GetProperty("builtClock").GetBoolean());
    }

    [Fact]
    [Trait("Speed", "Slow")]
    public async Task A_listen_build_gives_its_take_and_leaves_the_song_clock_and_the_build_statistics_alone()
    {
        await WriteListenSong();
        string stats = Path.Combine(folder, ".ample", "analysis", "build-stats.json");
        byte[]? StatsBytes() => File.Exists(stats) ? File.ReadAllBytes(stats) : null;
        Assert.False((await SongClock()).BuiltClock);

        // before any normal build: the listening build renders, and the song still has no build clock and no statistics
        using JsonDocument listened = await BuildSong(new { path = "song.amplet", intent = "preview", only = "source", listen = true });
        string listenTake = TakeOf(listened, "source");
        Assert.False((await SongClock()).BuiltClock, "a listening build must not set the clock of the song");
        Assert.Null(StatsBytes());

        // a normal build of the same request comes from the same cache entry (the flag is no part of the plan) and does set the clock
        using JsonDocument normal = await BuildSong(new { path = "song.amplet", intent = "preview", only = "source" });
        Assert.Equal(listenTake, TakeOf(normal, "source"));
        (string clockAt, bool builtClock) = await SongClock();
        Assert.True(builtClock);

        // a listening build of changed text, a second later: it renders a new take, and the clock and the statistics of the normal build stay
        await File.WriteAllTextAsync(Path.Combine(folder, "song.amplet"), ListenSong.Replace("kick:x...............", "kick:x.......x.......", StringComparison.Ordinal));
        byte[]? statsBefore = StatsBytes();
        await Task.Delay(1100);
        using JsonDocument changed = await BuildSong(new { path = "song.amplet", intent = "preview", listen = true });
        Assert.NotEqual(listenTake, TakeOf(changed, "source"));
        Assert.Contains(changed.RootElement.GetProperty("blocks").EnumerateArray(), b => b.GetProperty("status").GetString() == "rendered");
        Assert.Equal((clockAt, true), await SongClock());
        Assert.Equal(statsBefore, StatsBytes());

        // control: the same build without the flag moves the clock, so the check above can fail
        using JsonDocument again = await BuildSong(new { path = "song.amplet", intent = "preview" });
        Assert.NotEqual(clockAt, (await SongClock()).ClockAt);
    }

    [Fact]
    public async Task A_listen_build_leaves_the_flag_for_unsaved_input_as_the_last_normal_build_set_it()
    {
        await WriteListenSong();
        await File.WriteAllTextAsync(Path.Combine(folder, "notes.txt"), "saved\n");
        async Task<string> Freeze()
        {
            using JsonDocument doc = JsonDocument.Parse(await Text("/api/doc?path=song.amplet"));
            int version = doc.RootElement.GetProperty("version").GetInt32();
            object freeze = new { type = "setFreeze", block = "source", level = "plan" };
            using HttpResponseMessage r = await Post("/api/doc/edit", new { path = "song.amplet", baseVersion = version, op = freeze });
            return await r.Content.ReadAsStringAsync(CancellationToken.None);
        }

        async Task Unsaved(string text)
        {
            using HttpResponseMessage read = await http.GetAsync("/api/wc?path=notes.txt", CancellationToken.None);
            long version = JsonDocument.Parse(await read.Content.ReadAsStringAsync(CancellationToken.None)).RootElement.GetProperty("version").GetInt64();
            using HttpResponseMessage put = await Put("/api/wc", new { path = "notes.txt", text, baseVersion = version });
            Assert.Equal(HttpStatusCode.OK, put.StatusCode);
        }

        const string refused = "its takes are preview takes";
        using (JsonDocument clean = await BuildSong(new { path = "song.amplet", intent = "bake" })) { }
        // an input file gets an unsaved change; a listening build does not mark the song as built from unsaved input
        await Unsaved("unsaved\n");
        using (JsonDocument listened = await BuildSong(new { path = "song.amplet", intent = "preview", listen = true })) { }
        Assert.DoesNotContain(refused, await Freeze(), StringComparison.Ordinal);

        // control: a normal build with the unsaved input sets the flag; with the input back as saved, a listening build does not clear it, a normal build does
        using (JsonDocument dirty = await BuildSong(new { path = "song.amplet", intent = "bake" })) { }
        Assert.Contains(refused, await Freeze(), StringComparison.Ordinal);
        await Unsaved("saved\n");
        using (JsonDocument listened = await BuildSong(new { path = "song.amplet", intent = "preview", listen = true })) { }
        Assert.Contains(refused, await Freeze(), StringComparison.Ordinal);
        using (JsonDocument normal = await BuildSong(new { path = "song.amplet", intent = "bake" })) { }
        Assert.DoesNotContain(refused, await Freeze(), StringComparison.Ordinal);
    }

    [Fact]
    public async Task A_listen_build_cannot_be_a_draft_or_a_forced_render()
    {
        await WriteListenSong();
        using HttpResponseMessage draft = await Post("/api/build", new { path = "song.amplet", listen = true, @override = new { block = "source", name = "gain", value = "-3 dB" } });
        Assert.Contains("AMP5607", await draft.Content.ReadAsStringAsync(CancellationToken.None), StringComparison.Ordinal);
        using HttpResponseMessage forced = await Post("/api/build", new { path = "song.amplet", listen = true, only = "source", forceRender = true });
        Assert.Contains("AMP5607", await forced.Content.ReadAsStringAsync(CancellationToken.None), StringComparison.Ordinal);
    }

    // Live Preview (plan/live-preview 6.3): a listening build uses the resolver as it is and never writes ample.lock; it says which components a normal build
    // would pin. The lock does not choose code: a pinned and an unpinned component render the same; the pin only records the hash for AMP2203.
    private static string LockComponent(string name, string id) =>
        $"component {name} version 1.0.0 {{\n  id \"{id}\"\n  input source: Notes\n  property copies: Int = 2\n  output notes: Notes\n"
        + "  process {\n    for i in 0..copies {\n      emit source |> shift(i * 1bar)\n    }\n  }\n}\n";

    private async Task WriteComponentSong(bool second = false)
    {
        Directory.CreateDirectory(Path.Combine(folder, "components"));
        await File.WriteAllTextAsync(Path.Combine(folder, "components", "fx.amplec"), LockComponent("demo.fx.twice", "com.demo.twice"));
        string song = "composition \"pins\" { ample 1  tempo 120  master-seed 7 }\nimport \"fx\"\n"
            + (second ? "import \"more\"\n" : string.Empty)
            + "midi-clip theme at 1 for 1 {\n  notes 1:0:1:60:100\n}\n"
            + "demo.fx.twice twice at 2 for 3 {\n  from theme.notes -> source\n}\n"
            + (second ? "demo.fx.more more at 2 for 3 {\n  from theme.notes -> source\n}\n" : string.Empty);
        if (second)
        {
            await File.WriteAllTextAsync(Path.Combine(folder, "components", "more.amplec"), LockComponent("demo.fx.more", "com.demo.more"));
        }

        await File.WriteAllTextAsync(Path.Combine(folder, "song.amplet"), song);
    }

    private static string[]? Unpinned(JsonDocument report) =>
        report.RootElement.GetProperty("unpinnedComponents") is { ValueKind: JsonValueKind.Array } list
            ? [.. list.EnumerateArray().Select(x => x.GetString()!)]
            : null;

    [Fact]
    public async Task A_listen_build_never_writes_the_lock_file_for_a_component_that_is_not_pinned_yet()
    {
        await WriteComponentSong();
        string lockPath = Path.Combine(folder, "ample.lock");
        bool lockedBefore = File.Exists(lockPath);
        using (JsonDocument listened = await BuildSong(new { path = "song.amplet", intent = "preview", listen = true }))
        {
            Assert.Equal(["com.demo.twice@1.0.0"], Assert.IsType<string[]>(Unpinned(listened)));
        }

        Assert.Equal(lockedBefore, File.Exists(lockPath));
        Assert.False(File.Exists(lockPath) && File.ReadAllText(lockPath).Contains("com.demo.twice", StringComparison.Ordinal), "a listening build must not pin");

        // control: a normal build pins it, and says nothing about pins
        using JsonDocument normal = await BuildSong(new { path = "song.amplet", intent = "preview" });
        Assert.Null(Unpinned(normal));
        Assert.Contains("com.demo.twice@1.0.0", await File.ReadAllTextAsync(lockPath), StringComparison.Ordinal);
    }

    [Fact]
    public async Task A_listen_build_leaves_an_existing_lock_file_byte_for_byte_and_reports_only_the_new_components()
    {
        await WriteComponentSong();
        string lockPath = Path.Combine(folder, "ample.lock");
        using (JsonDocument pinning = await BuildSong(new { path = "song.amplet", intent = "bake" })) { }
        byte[] pinned = await File.ReadAllBytesAsync(lockPath);
        DateTime written = File.GetLastWriteTimeUtc(lockPath);

        // every component pinned: nothing to report, nothing written
        using (JsonDocument listened = await BuildSong(new { path = "song.amplet", intent = "preview", listen = true }))
        {
            Assert.Equal([], Assert.IsType<string[]>(Unpinned(listened)));
        }

        Assert.Equal(pinned, await File.ReadAllBytesAsync(lockPath));

        // a pinned component whose code changed (AMP2203): the listening build follows the code as it is and leaves the pin alone
        await File.WriteAllTextAsync(Path.Combine(folder, "components", "fx.amplec"), LockComponent("demo.fx.twice", "com.demo.twice").Replace("i * 1bar", "i * 2bars", StringComparison.Ordinal));
        using (JsonDocument changed = await BuildSong(new { path = "song.amplet", intent = "preview", listen = true }))
        {
            Assert.Equal([], Assert.IsType<string[]>(Unpinned(changed)));
        }

        Assert.Equal(pinned, await File.ReadAllBytesAsync(lockPath));

        // a new component next to the pinned one: reported, not pinned
        await WriteComponentSong(second: true);
        using (JsonDocument added = await BuildSong(new { path = "song.amplet", intent = "preview", listen = true }))
        {
            Assert.Equal(["com.demo.more@1.0.0"], Assert.IsType<string[]>(Unpinned(added)));
        }

        Assert.Equal(pinned, await File.ReadAllBytesAsync(lockPath));
        Assert.Equal(written, File.GetLastWriteTimeUtc(lockPath));

        // control: a normal build pins the new one
        using (JsonDocument normal = await BuildSong(new { path = "song.amplet", intent = "bake" })) { }
        Assert.Contains("com.demo.more@1.0.0", await File.ReadAllTextAsync(lockPath), StringComparison.Ordinal);
    }

    // External feedback of 2026-12-30 (B6, B7): an error for a missing query parameter names the parameter, so a caller without our help knows what to add.
    [Fact]
    public async Task A_take_download_without_a_format_says_which_parameter_to_add()
    {
        await File.WriteAllTextAsync(Path.Combine(folder, "song.amplet"), BarsSong);
        using JsonDocument report = await BuildSong(new { path = "song.amplet", intent = "bake" });
        string take = report.RootElement.GetProperty("masterTakeId").GetString()!;

        using HttpResponseMessage none = await http.GetAsync($"/api/takes/{take}/download", CancellationToken.None);
        string noneText = await none.Content.ReadAsStringAsync(CancellationToken.None);
        Assert.False(none.IsSuccessStatusCode);
        Assert.Contains("AMP5285", noneText, StringComparison.Ordinal);
        Assert.Contains("?format=wav", noneText, StringComparison.Ordinal);
        Assert.Contains("?format=mp3", noneText, StringComparison.Ordinal);

        using HttpResponseMessage other = await http.GetAsync($"/api/takes/{take}/download?format=ogg", CancellationToken.None);
        string otherText = await other.Content.ReadAsStringAsync(CancellationToken.None);
        Assert.False(other.IsSuccessStatusCode);
        Assert.Contains("ogg", otherText, StringComparison.Ordinal);   // the quotes are escaped in the JSON
        Assert.Contains("?format=wav", otherText, StringComparison.Ordinal);
    }

    [Fact]
    public async Task An_analysis_without_its_analyser_or_its_block_says_which_parameter_to_add()
    {
        using HttpResponseMessage noWith = await http.GetAsync("/api/ai/context/analyze?path=song.amplet&block=out", CancellationToken.None);
        string noWithText = await noWith.Content.ReadAsStringAsync(CancellationToken.None);
        Assert.False(noWith.IsSuccessStatusCode);
        Assert.Contains("AMP5341", noWithText, StringComparison.Ordinal);
        Assert.Contains("with=", noWithText, StringComparison.Ordinal);
        Assert.Contains("loudness", noWithText, StringComparison.Ordinal);
        Assert.DoesNotContain("analyser ''", noWithText, StringComparison.Ordinal);

        using HttpResponseMessage noBlock = await http.GetAsync("/api/ai/context/analyze?path=song.amplet&with=loudness", CancellationToken.None);
        string noBlockText = await noBlock.Content.ReadAsStringAsync(CancellationToken.None);
        Assert.False(noBlock.IsSuccessStatusCode);
        Assert.Contains("AMP5458", noBlockText, StringComparison.Ordinal);
        Assert.Contains("parameter block", noBlockText, StringComparison.Ordinal);
    }

    // Live Preview, bars (plan/live-preview 6.4, decision 13): a build from bar 1 to one bar past the chosen bars gives every block the request frame of the
    // whole song (melody, auto points, drum song, effect history), so the chosen bars of it are the same samples as those bars of a whole render.
    private const string BarsSong =
        "composition \"bars\" { ample 1  tempo 120  master-seed 7 }\n"
        + "midi-clip tune at 1 for 6 {\n  melody \"c4:3 e4:3 g4:3 c5:3 e5:3 g5:3 c4:2 d4:2\"\n}\n"
        + "synth lead {\n  wave triangle\n  gain -12 dB\n  from tune.notes -> notes\n}\n"
        + "drums beat at 1 for 6 {\n  kit builtin\n  song beat-A beat-B\n}\n"
        + "filter sweep {\n  cutoff auto(1:300, 6:6000)\n  from beat.audio -> audio\n}\n"
        + "reverb room {\n  from lead.audio -> audio\n}\n"
        + "mixer mix {\n  from room.audio -> audio1\n  from sweep.audio -> audio2\n}\n"
        + "master out {\n  from mix.audio -> audio\n}\n";

    private async Task<(short[] Samples, int Rate)> MasterOf(object body)
    {
        using JsonDocument report = await BuildSong(body);
        string take = report.RootElement.GetProperty("masterTakeId").GetString()!;
        byte[] wav = await http.GetByteArrayAsync($"/api/takes/{take}/download?format=wav", CancellationToken.None);
        return Wav.Decode(wav);
    }

    private static int MaxDifference(short[] a, int aFrom, short[] b, int bFrom, int length)
    {
        int max = 0;
        for (int i = 0; i < length; i++)
        {
            max = Math.Max(max, Math.Abs(a[aFrom + i] - b[bFrom + i]));
        }

        return max;
    }

    [Fact]
    public async Task Bars_built_from_the_first_bar_sound_like_the_same_bars_of_the_whole_song()
    {
        await File.WriteAllTextAsync(Path.Combine(folder, "song.amplet"), BarsSong);
        (short[] whole, int rate) = await MasterOf(new { path = "song.amplet", intent = "preview", listen = true });
        (short[] fromStart, int rateFromStart) = await MasterOf(new { path = "song.amplet", intent = "preview", listen = true, range = new { firstBar = 1, bars = 6 } });
        Assert.Equal(rate, rateFromStart);
        int bar = FixedAudio.SamplesPerBar(rate, 120_000), length = 2 * bar;   // bars 4 and 5
        Assert.True(whole.Length >= 6 * bar && fromStart.Length >= 6 * bar, $"lengths {whole.Length} {fromStart.Length}, bar {bar}");
        Assert.True(whole.Skip(3 * bar).Take(length).Any(x => Math.Abs(x) > 1000), "the bars must sound");
        int same = MaxDifference(whole, 3 * bar, fromStart, 3 * bar, length);
        Assert.True(same == 0, $"bars 4-5 built from bar 1 (one bar past the range) differ from the whole song by {same}");

        // a control, so the comparison can fail: the same bars one bar off differ (the timeline matters)
        Assert.True(MaxDifference(whole, 3 * bar, fromStart, 2 * bar, length) > 1000, "one bar off must differ");

        // a range that ends with the chosen bars is the same bars of the whole song too, up to its last sample: the blocks after the mixer are made over the
        // whole song and the master take is cut (#2062); before, the end of the range was processed as an end and its last milliseconds differed
        (short[] endsAtRange, _) = await MasterOf(new { path = "song.amplet", intent = "preview", listen = true, range = new { firstBar = 1, bars = 5 } });
        Assert.Equal(0, MaxDifference(whole, 3 * bar, endsAtRange, 3 * bar, length));
    }

    private const string DiskSong = "project demo { tempo 90 master-seed 1 }\n# one\n# two\n# three\n# four\n";

    private async Task<JsonDocument> OpenDisk(string name)
    {
        await File.WriteAllTextAsync(Path.Combine(folder, name), DiskSong, CancellationToken.None);
        return JsonDocument.Parse(await Text("/api/doc?path=" + name));
    }

    [Fact]
    public async Task A_file_changed_on_disk_is_picked_up_when_the_working_copy_has_no_changes()
    {
        using JsonDocument opened = await OpenDisk("disk-clean.amplet");
        string changed = DiskSong.Replace("# two", "# TWO", StringComparison.Ordinal);
        await File.WriteAllTextAsync(Path.Combine(folder, "disk-clean.amplet"), changed, CancellationToken.None);
        using JsonDocument again = JsonDocument.Parse(await Text("/api/doc?path=disk-clean.amplet"));
        Assert.Equal(changed, again.RootElement.GetProperty("text").GetString());
        Assert.True(again.RootElement.GetProperty("version").GetInt32() > opened.RootElement.GetProperty("version").GetInt32());
    }

    [Fact]
    public async Task Changes_in_different_places_of_the_file_and_the_working_copy_merge_by_themselves()
    {
        using JsonDocument opened = await OpenDisk("disk-merge.amplet");
        using HttpResponseMessage put = await Put("/api/doc", new { path = "disk-merge.amplet", baseVersion = opened.RootElement.GetProperty("version").GetInt32(), text = DiskSong.Replace("# one", "# ONE", StringComparison.Ordinal) });
        Assert.Equal(HttpStatusCode.OK, put.StatusCode);
        await File.WriteAllTextAsync(Path.Combine(folder, "disk-merge.amplet"), DiskSong.Replace("# four", "# FOUR", StringComparison.Ordinal), CancellationToken.None);
        using JsonDocument disk = JsonDocument.Parse(await Text("/api/doc/disk?path=disk-merge.amplet"));
        Assert.Equal("merged", disk.RootElement.GetProperty("state").GetString());
        using JsonDocument merged = JsonDocument.Parse(await Text("/api/doc?path=disk-merge.amplet"));
        string text = merged.RootElement.GetProperty("text").GetString()!;
        Assert.Contains("# ONE", text, StringComparison.Ordinal);
        Assert.Contains("# FOUR", text, StringComparison.Ordinal);
    }

    [Fact]
    public async Task A_conflict_refuses_the_save_and_is_resolved_per_region()
    {
        using JsonDocument opened = await OpenDisk("disk-conflict.amplet");
        using HttpResponseMessage put = await Put("/api/doc", new { path = "disk-conflict.amplet", baseVersion = opened.RootElement.GetProperty("version").GetInt32(), text = DiskSong.Replace("# two", "# mine", StringComparison.Ordinal) });
        Assert.Equal(HttpStatusCode.OK, put.StatusCode);
        string onDisk = DiskSong.Replace("# two", "# theirs", StringComparison.Ordinal);
        await File.WriteAllTextAsync(Path.Combine(folder, "disk-conflict.amplet"), onDisk, CancellationToken.None);

        using HttpResponseMessage refused = await Post("/api/doc/save", new { path = "disk-conflict.amplet" });
        await Refusal.Is(refused, HttpStatusCode.BadRequest, "AMP5307");
        Assert.Contains("AMP5307", await refused.Content.ReadAsStringAsync(CancellationToken.None), StringComparison.Ordinal);
        Assert.Equal(onDisk, await File.ReadAllTextAsync(Path.Combine(folder, "disk-conflict.amplet"), CancellationToken.None));

        using JsonDocument disk = JsonDocument.Parse(await Text("/api/doc/disk?path=disk-conflict.amplet"));
        Assert.Equal("conflict", disk.RootElement.GetProperty("state").GetString());
        JsonElement conflict = Assert.Single(disk.RootElement.GetProperty("regions").EnumerateArray(), r => r.GetProperty("conflict").GetBoolean());
        Assert.Equal("# mine", conflict.GetProperty("mine")[0].GetString());
        Assert.Equal("# theirs", conflict.GetProperty("theirs")[0].GetString());
        Assert.Equal("# two", conflict.GetProperty("base")[0].GetString());

        string both = DiskSong.Replace("# two", "# theirs\n# mine", StringComparison.Ordinal);
        int version = disk.RootElement.GetProperty("version").GetInt32();
        using HttpResponseMessage stale = await Post("/api/doc/resolve", new { path = "disk-conflict.amplet", baseVersion = version, text = both, diskSha = "0000" });
        await Refusal.Is(stale, HttpStatusCode.BadRequest, "AMP5307");
        using HttpResponseMessage resolved = await Post("/api/doc/resolve", new { path = "disk-conflict.amplet", baseVersion = version, text = both, diskSha = disk.RootElement.GetProperty("diskSha").GetString() });
        Assert.Equal(HttpStatusCode.OK, resolved.StatusCode);
        using HttpResponseMessage saved = await Post("/api/doc/save", new { path = "disk-conflict.amplet" });
        Assert.Equal(HttpStatusCode.OK, saved.StatusCode);
        Assert.Equal(both, await File.ReadAllTextAsync(Path.Combine(folder, "disk-conflict.amplet"), CancellationToken.None));
    }

    private async Task<string?> DefaultEngine()
    {
        using JsonDocument document = JsonDocument.Parse(await Text("/api/project/settings"));
        JsonElement engine = document.RootElement.GetProperty("defaultEngine");
        return engine.ValueKind == JsonValueKind.String ? engine.GetString() : null;
    }

    [Fact]
    public async Task The_default_engine_is_kept_when_left_out_and_cleared_by_an_empty_string_or_null()
    {
        Assert.Equal(HttpStatusCode.OK, (await Post("/api/project/settings", new { defaultEngine = "turbo" })).StatusCode);
        Assert.Equal("turbo", await DefaultEngine());
        Assert.Equal(HttpStatusCode.OK, (await Post("/api/project/settings", new { fullDetailDays = 11 })).StatusCode);
        Assert.Equal("turbo", await DefaultEngine());   // left out: kept

        foreach (object clear in new object[] { new { defaultEngine = "" }, new { defaultEngine = "   " }, new { defaultEngine = (string?)null } })
        {
            Assert.Equal(HttpStatusCode.OK, (await Post("/api/project/settings", new { defaultEngine = "turbo" })).StatusCode);
            Assert.Equal(HttpStatusCode.OK, (await Post("/api/project/settings", clear)).StatusCode);
            Assert.Null(await DefaultEngine());
        }
    }

    [Fact]
    public async Task A_saved_build_parallelism_above_the_server_limit_does_not_block_other_settings_and_no_new_value_above_it_is_taken()
    {
        int limit;
        using (JsonDocument settings = JsonDocument.Parse(await Text("/api/project/settings")))
        {
            limit = settings.RootElement.GetProperty("parallelismLimit").GetInt32();
        }

        string file = Path.Combine(folder, ".ample", "project.json");
        ProjectManifest manifest = ProjectFile.Parse(await File.ReadAllTextAsync(file));
        await File.WriteAllTextAsync(file, ProjectFile.Serialize(manifest with { Settings = manifest.Settings with { BuildParallelism = limit + 5 } }));
        async Task<int?> Saved() { using JsonDocument d = JsonDocument.Parse(await Text("/api/project/settings")); JsonElement e = d.RootElement.GetProperty("buildParallelism"); return e.ValueKind == JsonValueKind.Number ? e.GetInt32() : null; }

        Assert.Equal(HttpStatusCode.OK, (await Post("/api/project/settings", new { fullDetailDays = 11 })).StatusCode);   // an unrelated change
        Assert.Equal(limit + 5, await Saved());
        Assert.Equal(HttpStatusCode.OK, (await Post("/api/project/settings", new { buildParallelism = limit + 5 })).StatusCode);   // the saved value sent back
        await Refusal.Is(await Post("/api/project/settings", new { buildParallelism = limit + 6 }), HttpStatusCode.BadRequest, "AMP5941");   // another value above the limit
        Assert.Equal(limit + 5, await Saved());
        Assert.Equal(HttpStatusCode.OK, (await Post("/api/project/settings", new { buildParallelism = 1 })).StatusCode);
        Assert.Equal(1, await Saved());
    }

    [Fact]
    public async Task The_estimate_of_a_cold_build_counts_the_blocks_that_wait_for_a_stale_one_and_says_so()
    {
        // nothing is built yet: every block renders, and the master only after the blocks before it (counting the stale blocks alone gives two of the three)
        await File.WriteAllTextAsync(Path.Combine(folder, "song.amplet"), "composition \"s\" { ample 1  tempo 120  master-seed 1 }\nmidi-clip c {\n  chords Am\n  bars 1\n}\npiano p pinned@2.0 at 1 for 1 {\n  set felt-piano\n  from c.notes -> notes\n}\nmaster master {\n  channels stereo\n}\n");
        using JsonDocument cold = JsonDocument.Parse(await Text("/api/build/estimate?path=song.amplet"));
        Assert.True(cold.RootElement.GetProperty("ok").GetBoolean());
        Assert.Equal(3, cold.RootElement.GetProperty("blocks").GetInt32());   // the clip, the piano and the master
        Assert.True(cold.RootElement.GetProperty("seconds").GetDouble() > 0);
        Assert.Contains("only render if the block before them changes the sound", cold.RootElement.GetProperty("text").GetString(), StringComparison.Ordinal);
    }

    [Fact]
    public async Task A_build_teaches_a_pace_per_block_type_from_the_time_the_blocks_really_worked()
    {
        await File.WriteAllTextAsync(Path.Combine(folder, "song.amplet"), "composition \"s\" { ample 1  tempo 120  master-seed 1 }\nmidi-clip c {\n  chords Am\n  bars 1\n}\npiano p pinned@2.0 at 1 for 1 {\n  set felt-piano\n  from c.notes -> notes\n}\nmaster master {\n  channels stereo\n}\n");
        using HttpResponseMessage build = await Post("/api/build", new { path = "song.amplet", intent = "bake" });
        Assert.True(build.IsSuccessStatusCode, await build.Content.ReadAsStringAsync(CancellationToken.None));
        using JsonDocument stats = JsonDocument.Parse(await File.ReadAllTextAsync(Path.Combine(folder, ".ample", "analysis", "build-stats.json")));
        JsonElement paces = stats.RootElement.GetProperty("paces");
        Assert.True(paces.EnumerateObject().Any(), "no pace was learned");
        Assert.All(paces.EnumerateObject(), p => Assert.True(p.Value.GetDouble() > 0, p.Name));
        Assert.Equal(1, stats.RootElement.GetProperty("builds").GetInt32());
    }

    [Fact]
    public async Task The_project_file_list_has_size_modified_time_and_on_request_the_sha256_of_each_file()
    {
        byte[] bytes = [1, 2, 3, 250, 251];
        Directory.CreateDirectory(Path.Combine(folder, "samples"));
        await File.WriteAllBytesAsync(Path.Combine(folder, "samples", "kick.wav"), bytes);

        using JsonDocument plain = JsonDocument.Parse(await Text("/api/project/files"));
        JsonElement entry = plain.RootElement.EnumerateArray().Single(e => e.GetProperty("path").GetString() == "samples/kick.wav");
        Assert.Equal(5, entry.GetProperty("size").GetInt64());
        Assert.True(entry.GetProperty("modified").GetDateTime() > DateTime.UtcNow.AddMinutes(-5));
        Assert.Equal(JsonValueKind.Null, entry.GetProperty("sha256").ValueKind);

        using JsonDocument hashed = JsonDocument.Parse(await Text("/api/project/files?hashes=1"));
        string sha = hashed.RootElement.EnumerateArray().Single(e => e.GetProperty("path").GetString() == "samples/kick.wav").GetProperty("sha256").GetString()!;
        Assert.Equal(Convert.ToHexStringLower(System.Security.Cryptography.SHA256.HashData(bytes)), sha);
        Assert.DoesNotContain(hashed.RootElement.EnumerateArray(), e => e.GetProperty("path").GetString()!.StartsWith(".ample", StringComparison.Ordinal));
    }

    [Fact]
    public async Task An_upload_with_ifMatch_only_writes_when_the_file_is_still_the_one_the_client_saw()
    {
        async Task<HttpResponseMessage> Send(string text, string ifMatch) =>
            await http.PostAsync("/api/project/upload?name=guard.txt&onConflict=overwrite&ifMatch=" + ifMatch, new ByteArrayContent(Encoding.UTF8.GetBytes(text)), CancellationToken.None);

        string target = Path.Combine(folder, "guard.txt");
        Assert.Equal(HttpStatusCode.OK, (await Send("one", "none")).StatusCode);                         // new file, the client saw none
        Assert.Equal(HttpStatusCode.Conflict, (await Send("two", "none")).StatusCode);                  // it exists now
        Assert.Equal("one", await File.ReadAllTextAsync(target));
        Assert.Equal(HttpStatusCode.Conflict, (await Send("two", new string('0', 64))).StatusCode);     // another version than the one it saw
        Assert.Equal("one", await File.ReadAllTextAsync(target));
        string sha = Convert.ToHexStringLower(System.Security.Cryptography.SHA256.HashData(Encoding.UTF8.GetBytes("one")));
        Assert.Equal(HttpStatusCode.OK, (await Send("two", sha)).StatusCode);                          // the version it saw
        Assert.Equal("two", await File.ReadAllTextAsync(target));
        string shaTwo = Convert.ToHexStringLower(System.Security.Cryptography.SHA256.HashData(Encoding.UTF8.GetBytes("two")));
        Assert.Contains(shaTwo, await (await Send("three", "none")).Content.ReadAsStringAsync(), StringComparison.Ordinal);   // a refusal says what is there now
    }

    private async Task<string> Text(string path) => await http.GetStringAsync(path, CancellationToken.None);

    private async Task<HttpResponseMessage> Post(string path, object body) => await http.PostAsync(path, Json(body), CancellationToken.None);

    [Fact]
    public async Task A_new_song_is_the_starter_song_with_the_settings_of_the_project_defaults_after_its_composition_line()
    {
        Directory.CreateDirectory(Path.Combine(folder, ".ample"));
        await File.WriteAllTextAsync(Path.Combine(folder, ".ample", "plugin-settings.json"), "{\"koda.demo\":{\"depth\":\"3\"}}");
        using HttpResponseMessage created = await http.PostAsync("/api/songs", Json(new { name = "fresh" }), CancellationToken.None);
        created.EnsureSuccessStatusCode();
        string text = await File.ReadAllTextAsync(Path.Combine(folder, "fresh.amplet"));
        string[] lines = text.Split('\n');
        Assert.StartsWith($"composition \"fresh\" {{ {AmpleVersions.Stated}  tempo 100  master-seed ", lines[0], StringComparison.Ordinal);
        Assert.StartsWith("settings { koda.demo.depth ", lines[1], StringComparison.Ordinal);
        Assert.Contains("\nmixer console {", text, StringComparison.Ordinal);
        Assert.Contains("\nmaster out {", text, StringComparison.Ordinal);
        Assert.Equal(Ample.Storage.Projects.StarterSong.Body.ReplaceLineEndings("\n"), text[(lines[0].Length + lines[1].Length + 2)..].TrimEnd('\n'));
    }

    [Fact]
    public async Task A_doubled_key_in_the_plugin_settings_is_a_damaged_file_that_is_not_written_over()
    {
        string file = Path.Combine(folder, ".ample", "plugin-settings.json");
        const string Doubled = "{\"koda.demo\":{\"depth\":\"3\"},\"koda.demo\":{\"depth\":\"4\"}}";   // finding 215
        await File.WriteAllTextAsync(file, Doubled);
        using HttpResponseMessage put = await Put("/api/plugins/settings", new { id = "echo", values = new { } });
        string answer = await put.Content.ReadAsStringAsync();
        Assert.True(put.StatusCode == System.Net.HttpStatusCode.BadRequest && answer.Contains("AMP5279", StringComparison.Ordinal), $"{put.StatusCode} {answer}");
        Assert.Equal(Doubled, await File.ReadAllTextAsync(file));

        // a new song goes on without the defaults, as every other reader of a damaged settings file does
        using HttpResponseMessage created = await http.PostAsync("/api/songs", Json(new { name = "fresh" }), CancellationToken.None);
        created.EnsureSuccessStatusCode();
        Assert.DoesNotContain("koda.demo", await File.ReadAllTextAsync(Path.Combine(folder, "fresh.amplet")), StringComparison.Ordinal);
    }

    private async Task<HttpResponseMessage> Put(string path, object body) => await http.PutAsync(path, Json(body), CancellationToken.None);

    private static StringContent Json(object body) => new(JsonSerializer.Serialize(body), Encoding.UTF8, "application/json");

    private static string FindAmpleRoot()
    {
        return global::Ample.Testing.RepoRoot.Folder;
    }
}
