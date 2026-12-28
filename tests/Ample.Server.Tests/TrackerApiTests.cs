using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Ample.Audio.IO;
using Ample.Storage.Projects;
using Ample.Testing;
using Ample.Tracker;

namespace Ample.Server.Tests;

/// <summary>
/// The tracker routes, one test per route with a valid request and what it refuses: an old version is a 409, a request without the token a 401, and nothing is written when
/// something is wrong.
/// </summary>
public sealed class TrackerApiTests : IAsyncLifetime, IDisposable
{
    private const string Master = "master m {\n  from t.audio -> audio\n}\n";
    private string folder = string.Empty;
    private RunningServer server = null!;
    private HttpClient http = null!;

    public async Task InitializeAsync()
    {
        folder = Path.Combine(Path.GetTempPath(), "ample-tracker-api-" + Guid.NewGuid().ToString("N"));
        using (OpenProject p = await ProjectStore.CreateAsync(new PhysicalFileSystem(), new SystemClock(), new GuidV7Generator(), folder, "demo", null, CancellationToken.None))
        {
        }

        TrackerSongs.CopyTo(folder, "tiny", "ext", "two");
        await File.WriteAllTextAsync(Path.Combine(folder, "song.amplet"), TrackerSongs.Song("tiny", more: Master));
        await File.WriteAllTextAsync(Path.Combine(folder, "inside.amplet"),
            "composition \"t\" { ample 4  tempo 125  master-seed 1 }\ntracker t {\n" + TrackerSongs.Inline("tiny") + "}\n" + Master);
        server = await AmpleServer.StartAsync(new ServerOptions(folder, RepoRoot.Folder, LibraryHome: folder + "-library"));
        http = new HttpClient { BaseAddress = new Uri(server.Url) };
        http.DefaultRequestHeaders.Add("X-Ample-Token", server.Token);
    }

    public void Dispose() => http?.Dispose();

    public async Task DisposeAsync()
    {
        Dispose();
        await server.DisposeAsync();
        foreach (string path in new[] { folder, folder + "-library" })
        {
            try { Directory.Delete(path, true); } catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
        }
    }

    [Fact]
    [Trait("Tracker", "R-01")]
    public async Task Info_says_what_is_in_a_file_and_in_a_block_of_a_song()
    {
        JsonElement file = await Get("info?path=trackers/tiny.ampletracker");
        Assert.Equal("trackers/tiny.ampletracker", file.GetProperty("path").GetString());
        Assert.Equal(64, file.GetProperty("version").GetString()!.Length);
        Assert.Equal(JsonValueKind.Null, file.GetProperty("block").ValueKind);
        JsonElement song = await Get("info?song=song.amplet&block=t");
        Assert.Equal("t", song.GetProperty("block").GetString());
        JsonElement inside = await Get("info?song=inside.amplet");
        Assert.Equal(1, inside.GetProperty("version").GetInt32());
        Assert.Equal(file.GetProperty("info").GetProperty("samples").GetRawText(), song.GetProperty("info").GetProperty("samples").GetRawText());
        await Refused(await http.GetAsync("/api/tracker/info"), HttpStatusCode.BadRequest, "AMP5458");
        await Refused(await http.GetAsync("/api/tracker/info?song=song.amplet&block=nobody"), HttpStatusCode.BadRequest, "AMP5458");
        await Refused(await http.GetAsync("/api/tracker/info?path=../outside.it"), HttpStatusCode.BadRequest, "AMP5201");
    }

    [Fact]
    [Trait("Tracker", "R-02")]
    public async Task Text_gives_the_text_of_a_file_and_the_text_a_module_would_become()
    {
        JsonElement text = await Get("text?path=trackers/tiny.ampletracker");
        Assert.Equal(TrackerSongs.Text("tiny"), text.GetProperty("text").GetString()!.ReplaceLineEndings("\n"));
        Assert.False(text.GetProperty("made").GetBoolean());
        await PutModule("trackers/tune.it", TrackerFormat.It);
        int before = Files().Length;
        JsonElement made = await Get("text?path=trackers/tune.it");
        Assert.True(made.GetProperty("made").GetBoolean());
        Assert.StartsWith("tracker 1", made.GetProperty("text").GetString(), StringComparison.Ordinal);
        Assert.Equal(before, Files().Length);
    }

    [Fact]
    [Trait("Tracker", "R-03")]
    public async Task Timeline_gives_the_rows_with_their_frames_and_refuses_a_page_that_is_not_there()
    {
        JsonElement timeline = (await Get("timeline?song=song.amplet&block=t")).GetProperty("timeline");
        Assert.Equal(16, timeline.GetProperty("total").GetInt32());
        Assert.Equal(1, timeline.GetProperty("pages").GetInt32());
        JsonElement rows = timeline.GetProperty("rows");
        Assert.Equal(0, rows[0][0].GetInt64());
        Assert.Equal(TrackerSongs.Row, rows[1][0].GetInt64());
        JsonElement slower = (await Get("timeline?song=song.amplet&block=t&rate=22050")).GetProperty("timeline");
        Assert.Equal(TrackerSongs.Row / 2, slower.GetProperty("rows")[1][0].GetInt64());
        await Refused(await http.GetAsync("/api/tracker/timeline?song=song.amplet&page=1"), HttpStatusCode.BadRequest, "AMP5458");
        await Refused(await http.GetAsync("/api/tracker/timeline?song=song.amplet&page=99999999999999999999"), HttpStatusCode.BadRequest, "AMP5458");
    }

    [Fact]
    [Trait("Tracker", "R-04")]
    public async Task Sample_gives_one_sample_as_a_wav()
    {
        using HttpResponseMessage got = await http.GetAsync("/api/tracker/sample?path=trackers/tiny.ampletracker&n=2");
        Assert.Equal(HttpStatusCode.OK, got.StatusCode);
        Assert.Equal("audio/wav", got.Content.Headers.ContentType!.MediaType);
        byte[] wav = await got.Content.ReadAsByteArrayAsync();
        Assert.Equal("RIFF"u8.ToArray(), wav[..4]);
        Assert.True(wav.AsSpan().IndexOf("smpl"u8) > 0, "the loop of the sample is in the file");
        await Refused(await http.GetAsync("/api/tracker/sample?path=trackers/tiny.ampletracker&n=4"), HttpStatusCode.BadRequest, "AMP5458");
        await Refused(await http.GetAsync("/api/tracker/sample?path=trackers/tiny.ampletracker&n=0"), HttpStatusCode.BadRequest, "AMP5458");
    }

    [Fact]
    [Trait("Tracker", "R-05")]
    public async Task Dependencies_names_the_sample_that_is_missing()
    {
        JsonElement d = (await Get("dependencies?path=trackers/ext.ampletracker")).GetProperty("dependencies");
        JsonElement sample = Assert.Single(d.GetProperty("samples").EnumerateArray());
        Assert.Equal("kick.wav", sample.GetProperty("file").GetString());
        Assert.True(sample.GetProperty("missing").GetBoolean());
        Assert.Empty(d.GetProperty("plugins").EnumerateArray());
    }

    [Fact]
    [Trait("Tracker", "R-06")]
    public async Task Upload_puts_a_module_under_a_free_name_and_the_same_file_only_once()
    {
        byte[] module = Module(TrackerFormat.It);
        JsonElement first = await Sent(module, "My Tune!.IT");
        Assert.Equal("trackers/My-Tune.it", first.GetProperty("path").GetString());
        Assert.True(first.GetProperty("created").GetBoolean());
        Assert.Equal(module, await File.ReadAllBytesAsync(Path.Combine(folder, "trackers", "My-Tune.it")));
        Assert.False((await Sent(module, "My Tune!.it")).GetProperty("created").GetBoolean());
        await File.WriteAllBytesAsync(Path.Combine(folder, "trackers", "My-Tune.it"), [1]);
        Assert.Equal("trackers/My-Tune-2.it", (await Sent(module, "My Tune!.it")).GetProperty("path").GetString());
        Assert.Equal([1], await File.ReadAllBytesAsync(Path.Combine(folder, "trackers", "My-Tune.it")));
    }

    [Fact]
    [Trait("Tracker", "R-07")]
    public async Task Import_writes_the_files_and_the_song_together_or_nothing()
    {
        await PutModule("trackers/tune.it", TrackerFormat.It);
        int before = Files().Length;
        using (HttpResponseMessage old = await http.PostAsJsonAsync("/api/tracker/import", new { path = "trackers/tune.it", mode = "edit", song = "song.amplet", baseVersion = 7 }))
        {
            await Refused(old, HttpStatusCode.Conflict, "AMP5280");
        }

        Assert.Equal(before, Files().Length);
        JsonElement made = await Post("import", new { path = "trackers/tune.it", mode = "edit", song = "song.amplet", baseVersion = 1 });
        Assert.Equal(2, made.GetProperty("version").GetInt32());
        string block = made.GetProperty("blocks")[0].GetString()!;
        Assert.Contains("tracker " + block, made.GetProperty("text").GetString(), StringComparison.Ordinal);
        foreach (JsonElement file in made.GetProperty("files").EnumerateArray()) Assert.True(File.Exists(Path.Combine(folder, file.GetString()!)), file.GetString());
        Assert.NotEmpty(made.GetProperty("files").EnumerateArray());

        // without a song it makes one, and the module that is in the project already is not copied
        JsonElement alone = await Post("import", new { path = "trackers/tune.it" });
        Assert.Equal("tune.amplet", alone.GetProperty("song").GetString());
        Assert.Contains("trackers/tune.it", await File.ReadAllTextAsync(Path.Combine(folder, "tune.amplet")), StringComparison.Ordinal);
        using HttpResponseMessage wrong = await http.PostAsJsonAsync("/api/tracker/import", new { path = "trackers/tune.it", mode = "somehow" });
        await Refused(wrong, HttpStatusCode.BadRequest, "AMP5458");
    }

    [Fact]
    [Trait("Tracker", "R-08")]
    public async Task Edit_changes_a_block_or_a_file_in_one_step_and_not_over_a_newer_text()
    {
        object[] commands = [new { op = "set", pattern = 0, row = 1, channel = 1, note = "D-5", instrument = "01" }, new { op = "set", pattern = 0, row = 2, channel = 1, note = "E-5" }];
        JsonElement made = await Post("edit", new { song = "inside.amplet", block = "t", baseVersion = 1, commands });
        Assert.Equal(2, made.GetProperty("version").GetInt32());
        Assert.Contains("D-5 01", made.GetProperty("text").GetString(), StringComparison.Ordinal);
        Assert.Contains("E-5", made.GetProperty("text").GetString(), StringComparison.Ordinal);
        using (HttpResponseMessage old = await http.PostAsJsonAsync("/api/tracker/edit", new { song = "inside.amplet", block = "t", baseVersion = 1, commands }))
        {
            await Refused(old, HttpStatusCode.Conflict, "AMP5280");
        }

        const string path = "trackers/tiny.ampletracker";
        string full = Path.Combine(folder, path), before = await File.ReadAllTextAsync(full);
        string version = (await Get("info?path=" + path)).GetProperty("version").GetString()!;
        JsonElement file = await Post("edit", new { path, baseVersion = version, commands });
        Assert.Equal(file.GetProperty("text").GetString(), await File.ReadAllTextAsync(full));
        Assert.NotEqual(before, await File.ReadAllTextAsync(full));
        using (HttpResponseMessage old = await http.PostAsJsonAsync("/api/tracker/edit", new { path, baseVersion = version, commands }))
        {
            await Refused(old, HttpStatusCode.Conflict, "AMP5280");
        }

        // one wrong command: nothing of the others stays
        string now = await File.ReadAllTextAsync(full);
        object[] wrong = [new { op = "set", pattern = 0, row = 3, channel = 1, note = "F-5" }, new { op = "set", pattern = 99, row = 0, channel = 1, note = "F-5" }];
        using HttpResponseMessage refused = await http.PostAsJsonAsync("/api/tracker/edit", new { path, baseVersion = file.GetProperty("version").GetString(), commands = wrong });
        Assert.Contains("Command 2", await Refused(refused, HttpStatusCode.BadRequest, "AMP5458"), StringComparison.Ordinal);
        Assert.Equal(now, await File.ReadAllTextAsync(full));
    }

    [Fact]
    [Trait("Tracker", "R-09")]
    public async Task The_plan_of_an_export_lists_the_losses_with_an_id()
    {
        JsonElement plan = await Post("export/plan", new { path = "trackers/tiny.ampletracker", target = "it" });
        Assert.Equal("tiny.it", plan.GetProperty("fileName").GetString());
        Assert.True(plan.GetProperty("planId").GetString()!.Length > 0);
        Assert.Empty(plan.GetProperty("refusals").EnumerateArray());
        using HttpResponseMessage wrong = await http.PostAsJsonAsync("/api/tracker/export/plan", new { path = "trackers/tiny.ampletracker", target = "wav" });
        await Refused(wrong, HttpStatusCode.BadRequest, "AMP5458");
    }

    [Fact]
    [Trait("Tracker", "R-10")]
    public async Task Export_writes_a_new_file_and_wants_the_losses_accepted()
    {
        const string path = "trackers/tiny.ampletracker";
        JsonElement plan = await Post("export/plan", new { path, target = "mod" });
        int losses = plan.GetProperty("losses").GetArrayLength(), before = Files().Length;
        if (losses > 0)
        {
            using HttpResponseMessage unread = await http.PostAsJsonAsync("/api/tracker/export", new { path, target = "mod" });
            Assert.Contains("AMP7122", await Refused(unread, HttpStatusCode.BadRequest, "AMP5810"), StringComparison.Ordinal);
            Assert.Equal(before, Files().Length);
        }

        string id = plan.GetProperty("planId").GetString()!;
        JsonElement made = await Post("export", new { path, target = "mod", acceptedPlanId = id });
        Assert.Equal("trackers/tiny.mod", made.GetProperty("path").GetString());
        Assert.NotNull(TrackerFormats.Sniff(await File.ReadAllBytesAsync(Path.Combine(folder, "trackers", "tiny.mod"))));
        Assert.Equal("trackers/tiny-2.mod", (await Post("export", new { path, target = "mod", acceptedPlanId = id })).GetProperty("path").GetString());

        // the text with its samples gets a folder of the same free name, and reads back
        JsonElement text = await Post("export", new { path, target = "ampletracker" });
        Assert.Equal("trackers/tiny-2.ampletracker", text.GetProperty("path").GetString());
        JsonElement info = await Get("info?path=trackers/tiny-2.ampletracker");
        Assert.Empty(info.GetProperty("info").GetProperty("dependencies").GetProperty("missing").EnumerateArray());
        using HttpResponseMessage download = await http.PostAsJsonAsync("/api/tracker/export", new { path, target = "it", into = "download", acceptedPlanId = await Accept(path, "it") });
        Assert.Equal(HttpStatusCode.OK, download.StatusCode);
        Assert.NotNull(TrackerFormats.Sniff(await download.Content.ReadAsByteArrayAsync()));
        Assert.False(File.Exists(Path.Combine(folder, "trackers", "tiny.it")));
    }

    [Fact]
    [Trait("Tracker", "R-10")]
    public async Task An_accepted_plan_of_one_song_does_not_write_the_other()
    {
        const string path = "trackers/both.ampletracker";
        await File.WriteAllTextAsync(Path.Combine(folder, path), TrackerSongs.TwoThatLoseTheSame);
        string first = await Accept(path, "mod");
        int before = Files().Length;
        using HttpResponseMessage other = await http.PostAsJsonAsync("/api/tracker/export", new { path, target = "mod", subsong = 2, acceptedPlanId = first });
        Assert.Contains("AMP7122", await Refused(other, HttpStatusCode.BadRequest, "AMP5810"), StringComparison.Ordinal);
        Assert.Equal(before, Files().Length);
        string second = (await Post("export/plan", new { path, target = "mod", subsong = 2 })).GetProperty("planId").GetString()!;
        JsonElement made = await Post("export", new { path, target = "mod", subsong = 2, acceptedPlanId = second });
        TrackerReadResult read = TrackerFormats.Read(
            await File.ReadAllBytesAsync(Path.Combine(folder, made.GetProperty("path").GetString()!)), TrackerLimits.Default, CancellationToken.None);
        Assert.Equal(65, read.Module!.Patterns[read.Module.Sequences[0].Orders[0]].Cells[0].Note);
    }

    [Fact]
    [Trait("Tracker", "R-11")]
    public async Task Audition_and_a_file_for_a_missing_sample()
    {
        using HttpResponseMessage note = await http.PostAsJsonAsync("/api/tracker/audition", new { path = "trackers/tiny.ampletracker", instrument = 2, note = "C-5", seconds = 0.5 });
        Assert.Equal(HttpStatusCode.OK, note.StatusCode);
        byte[] wav = await note.Content.ReadAsByteArrayAsync();
        Assert.Contains(wav[44..], b => b != 0);
        using HttpResponseMessage pattern = await http.PostAsJsonAsync("/api/tracker/audition", new { path = "trackers/tiny.ampletracker", pattern = 0 });
        Assert.True((await pattern.Content.ReadAsByteArrayAsync()).Length >= 44 + (TrackerSongs.Bar * 4));
        using HttpResponseMessage wrong = await http.PostAsJsonAsync("/api/tracker/audition", new { path = "trackers/tiny.ampletracker", instrument = 2, note = "H-5" });
        await Refused(wrong, HttpStatusCode.BadRequest, "AMP5458");

        JsonElement placed = await Post("samples/resolve", new { path = "trackers/ext.ampletracker", sample = 3, file = "trackers/samples/tick.wav" });
        Assert.Empty(placed.GetProperty("missing").EnumerateArray());
        string to = placed.GetProperty("path").GetString()!;
        Assert.EndsWith("/kick.wav", to, StringComparison.Ordinal);
        Assert.Equal(await File.ReadAllBytesAsync(Path.Combine(folder, "trackers", "samples", "tick.wav")), await File.ReadAllBytesAsync(Path.Combine(folder, to)));
        using HttpResponseMessage again = await http.PostAsJsonAsync("/api/tracker/samples/resolve", new { path = "trackers/ext.ampletracker", sample = 3, file = "trackers/samples/tick.wav" });
        await Refused(again, HttpStatusCode.BadRequest, "AMP5458");
    }

    [Fact]
    [Trait("Tracker", "R-12")]
    public async Task Clip_notes_gives_the_notes_that_a_tracker_plays()
    {
        using HttpResponseMessage all = await http.PostAsJsonAsync("/api/midi/clip-notes", new { path = "song.amplet", block = "t" });
        JsonElement notes = await all.Content.ReadFromJsonAsync<JsonElement>();
        Assert.Equal(6, notes.GetProperty("count").GetInt32());
        Assert.StartsWith("1:0:", notes.GetProperty("text").GetString(), StringComparison.Ordinal);
        using HttpResponseMessage lead = await http.PostAsJsonAsync("/api/midi/clip-notes", new { path = "song.amplet", block = "t", channel = "Lead" });
        Assert.Equal(4, (await lead.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("count").GetInt32());
    }

    [Fact]
    [Trait("Tracker", "R-01")]
    public async Task Every_tracker_route_is_in_the_catalogue_and_wants_the_token()
    {
        string[] routes =
        [
            "GET info", "GET text", "GET timeline", "GET sample", "GET dependencies", "POST upload", "POST import", "POST edit", "POST export/plan", "POST export", "POST audition",
            "POST samples/resolve",
        ];
        using HttpClient stranger = new() { BaseAddress = new Uri(server.Url) };
        foreach (string route in routes)
        {
            string[] parts = route.Split(' ');
            string path = "/api/tracker/" + parts[1];
            Assert.Contains(Routes.Catalog, o => o.Method == parts[0] && o.Path == path);
            using HttpRequestMessage request = new(new HttpMethod(parts[0]), path);
            using HttpResponseMessage answer = await stranger.SendAsync(request);
            Assert.True(answer.StatusCode is HttpStatusCode.Unauthorized or HttpStatusCode.Forbidden, route + " " + answer.StatusCode);
        }
    }

    [Fact]
    public async Task A_text_file_is_not_written_over_a_newer_one()
    {
        const string path = "trackers/tiny.ampletracker";
        JsonElement file = await http.GetFromJsonAsync<JsonElement>("/api/file?path=" + path);
        string text = file.GetProperty("text").GetString()!, version = file.GetProperty("version").GetString()!;
        using HttpResponseMessage first = await http.PutAsJsonAsync("/api/file", new { path, text = text + "# one\n", baseVersion = version });
        Assert.Equal(HttpStatusCode.OK, first.StatusCode);
        using HttpResponseMessage second = await http.PutAsJsonAsync("/api/file", new { path, text = text + "# two\n", baseVersion = version });
        await Refused(second, HttpStatusCode.Conflict, "AMP5280");
        Assert.EndsWith("# one\n", await File.ReadAllTextAsync(Path.Combine(folder, path)), StringComparison.Ordinal);
    }

    [Fact]
    public async Task The_document_gives_the_settings_of_a_section_that_the_page_reads()
    {
        const string song = "composition \"t\" { ample 4  tempo 125  master-seed 1 }\nsynth t {\n  osc 1 {\n    wave saw\n  }\n}\n";
        await File.WriteAllTextAsync(Path.Combine(folder, "sections.amplet"), song);
        JsonElement doc = await http.GetFromJsonAsync<JsonElement>("/api/doc?path=sections.amplet");
        JsonElement section = Find(doc, "sections")!.Value[0];
        Assert.Equal("wave", section.GetProperty("parameters")[0].GetProperty("name").GetString());
        Assert.Equal("saw", section.GetProperty("parameters")[0].GetProperty("value").GetString());
    }

    [Fact]
    [Trait("Tracker", "R-13")]
    public async Task Song_makes_blocks_notes_and_sound_and_writes_nothing()
    {
        string song = await File.ReadAllTextAsync(Path.Combine(folder, "song.amplet"));
        int before = Files().Length;
        JsonElement synth = await Post("song", new { action = "play-with", song = "song.amplet", block = "t", instrument = 1, type = "synth", baseVersion = 1 });
        Assert.Contains("synth ", synth.GetProperty("text").GetString(), StringComparison.Ordinal);
        JsonElement sampler = await Post("song", new { action = "sampler", song = "song.amplet", block = "t", instrument = 1, baseVersion = 1 });
        JsonElement file = sampler.GetProperty("files")[0];
        Assert.Equal("RIFF"u8.ToArray(), Convert.FromBase64String(file.GetProperty("data").GetString()!)[..4]);
        Assert.Contains("sampler ", sampler.GetProperty("text").GetString(), StringComparison.Ordinal);
        JsonElement inside = await Post("song", new { action = "embed", song = "song.amplet", block = "t", baseVersion = 1 });
        Assert.Contains("source {", inside.GetProperty("text").GetString(), StringComparison.Ordinal);
        Assert.Contains("trackers/samples/pluck.wav", inside.GetProperty("text").GetString(), StringComparison.Ordinal);   // named from the project now
        await Refused(await http.PostAsJsonAsync("/api/tracker/song", new { action = "extract", song = "song.amplet", block = "t", baseVersion = 1 }),
            HttpStatusCode.BadRequest, "AMP5458");
        await Refused(await http.PostAsJsonAsync("/api/tracker/song", new { action = "editable", song = "song.amplet", block = "t", baseVersion = 1 }),
            HttpStatusCode.BadRequest, "AMP5458");
        Assert.Contains("t", (await Post("song", new { action = "blocks", song = "song.amplet" })).GetProperty("blocks").EnumerateArray().Select(b => b.GetString()));
        Assert.True((await Post("song", new { action = "channels", song = "song.amplet", from = "t" })).GetProperty("channels").GetArrayLength() > 0);
        JsonElement notes = await Post("song", new
        {
            action = "notes",
            song = "song.amplet",
            from = "t",
            channel = "1",
            to = new { path = "trackers/two.ampletracker" },
            pattern = 0,
            toChannel = 1,
            row = 0,
            instrument = 1,
        });
        Assert.StartsWith("fill pattern 0 channel 1", notes.GetProperty("lines")[0].GetString()!.Trim(), StringComparison.Ordinal);
        using (HttpResponseMessage bars = await http.PostAsJsonAsync("/api/tracker/song", new { action = "bars", song = "song.amplet", from = "t", first = 1, bars = 1 }))
        {
            Assert.Equal("audio/wav", bars.Content.Headers.ContentType!.MediaType);
            Assert.True((await bars.Content.ReadAsByteArrayAsync()).Length > TrackerSongs.Bar);
        }

        Assert.Equal(before, Files().Length);
        Assert.Equal(song, await File.ReadAllTextAsync(Path.Combine(folder, "song.amplet")));
        await Refused(await http.PostAsJsonAsync("/api/tracker/song", new { action = "dance", song = "song.amplet" }), HttpStatusCode.BadRequest, "AMP5458");
        await Refused(await http.PostAsJsonAsync("/api/tracker/song", new { action = "use", song = "song.amplet", block = "t", instrument = 1, baseVersion = 9 }),
            HttpStatusCode.Conflict, "AMP5280");
        await Refused(await http.PostAsJsonAsync("/api/tracker/song", new { action = "sampler", song = "song.amplet", block = "t", instrument = 1, folder = "../x", baseVersion = 1 }),
            HttpStatusCode.BadRequest, "AMP5201");
    }

    private static JsonElement? Find(JsonElement from, string name)
    {
        if (from.ValueKind == JsonValueKind.Object)
        {
            foreach (JsonProperty p in from.EnumerateObject())
            {
                if (p.Name == name && p.Value.ValueKind == JsonValueKind.Array && p.Value.GetArrayLength() > 0) return p.Value;
                if (Find(p.Value, name) is { } found) return found;
            }
        }
        else if (from.ValueKind == JsonValueKind.Array)
        {
            foreach (JsonElement one in from.EnumerateArray())
            {
                if (Find(one, name) is { } found) return found;
            }
        }

        return null;
    }

    private static byte[] Module(TrackerFormat format) => TrackerSongs.ModuleFile(s => s.Format == format);

    private Task PutModule(string path, TrackerFormat format) => File.WriteAllBytesAsync(Path.Combine(folder, path), Module(format));

    private string[] Files() => [.. Directory.EnumerateFiles(folder, "*", SearchOption.AllDirectories).Where(f => !f.Contains(".ample" + Path.DirectorySeparatorChar, StringComparison.Ordinal))];

    private async Task<string> Accept(string path, string target) => (await Post("export/plan", new { path, target })).GetProperty("planId").GetString()!;

    [Fact]
    [Trait("Tracker", "R-07")]
    public async Task Import_for_a_page_writes_the_files_and_leaves_the_song_to_it()
    {
        await PutModule("trackers/tune.it", TrackerFormat.It);
        string before = await File.ReadAllTextAsync(Path.Combine(folder, "song.amplet"));
        JsonElement made = await Post("import", new { path = "trackers/tune.it", mode = "edit", song = "song.amplet", baseVersion = 1, keepSong = true });
        Assert.Contains("tracker tune ", made.GetProperty("text").GetString(), StringComparison.Ordinal);
        Assert.Equal(1, made.GetProperty("version").GetInt32());
        Assert.True(File.Exists(Path.Combine(folder, "trackers", "tune.ampletracker")));
        Assert.Equal(before, await File.ReadAllTextAsync(Path.Combine(folder, "song.amplet")));
        await Refused(await http.PostAsJsonAsync("/api/tracker/import", new { path = "trackers/tune.it", song = "song.amplet", baseVersion = 9, keepSong = true }),
            HttpStatusCode.Conflict, "AMP5280");
    }

    [Fact]
    [Trait("Tracker", "R-14")]
    public async Task Export_sound_gives_the_exact_length_or_the_parts_as_a_zip_and_writes_nothing()
    {
        int before = Files().Length;
        using (HttpResponseMessage mix = await http.PostAsJsonAsync("/api/tracker/export/sound", new { path = "trackers/tiny.ampletracker" }))
        {
            byte[] wav = await mix.Content.ReadAsByteArrayAsync();
            Assert.True(mix.IsSuccessStatusCode, System.Text.Encoding.UTF8.GetString(wav));
            Assert.Equal("audio/wav", mix.Content.Headers.ContentType!.MediaType);
            Assert.Equal(44 + (8L * TrackerSongs.Bar), wav.Length);   // 32-bit float, two channels
        }

        using (HttpResponseMessage small = await http.PostAsJsonAsync("/api/tracker/export/sound", new { song = "song.amplet", block = "t", bits16 = true }))
        {
            Assert.Equal(44 + (4L * TrackerSongs.Bar), (await small.Content.ReadAsByteArrayAsync()).Length);
        }

        using (HttpResponseMessage parts = await http.PostAsJsonAsync("/api/tracker/export/sound", new { path = "trackers/two.ampletracker", stems = "channels", bits16 = true }))
        {
            Assert.Equal("application/zip", parts.Content.Headers.ContentType!.MediaType);
            using System.IO.Compression.ZipArchive zip = new(await parts.Content.ReadAsStreamAsync());
            Assert.NotEmpty(zip.Entries);
            Assert.All(zip.Entries, e => Assert.EndsWith(".wav", e.FullName, StringComparison.Ordinal));
            Assert.Single(zip.Entries.Select(e => e.Length).Distinct());
        }

        Assert.Equal(before, Files().Length);
        await Refused(await http.PostAsJsonAsync("/api/tracker/export/sound", new { path = "trackers/tiny.ampletracker", format = "ogg" }), HttpStatusCode.BadRequest, "AMP5458");
        await Refused(await http.PostAsJsonAsync("/api/tracker/export/sound", new { path = "trackers/tiny.ampletracker", stems = "drums" }), HttpStatusCode.BadRequest, "AMP5458");
    }

    private async Task<JsonElement> Get(string route)
    {
        using HttpResponseMessage got = await http.GetAsync("/api/tracker/" + route);
        Assert.True(got.IsSuccessStatusCode, route + ": " + await got.Content.ReadAsStringAsync());
        return await got.Content.ReadFromJsonAsync<JsonElement>();
    }

    private async Task<JsonElement> Post(string route, object body)
    {
        using HttpResponseMessage got = await http.PostAsJsonAsync("/api/tracker/" + route, body);
        Assert.True(got.IsSuccessStatusCode, route + ": " + await got.Content.ReadAsStringAsync());
        return await got.Content.ReadFromJsonAsync<JsonElement>();
    }

    private async Task<JsonElement> Sent(byte[] bytes, string name)
    {
        using ByteArrayContent content = new(bytes);
        using HttpResponseMessage got = await http.PostAsync("/api/tracker/upload?name=" + Uri.EscapeDataString(name), content);
        Assert.True(got.IsSuccessStatusCode, await got.Content.ReadAsStringAsync());
        return await got.Content.ReadFromJsonAsync<JsonElement>();
    }

    private static async Task<string> Refused(HttpResponseMessage answer, HttpStatusCode status, string code)
    {
        using HttpResponseMessage one = answer;
        string text = await one.Content.ReadAsStringAsync();
        Assert.True(one.StatusCode == status, one.StatusCode + " " + text);
        Assert.Equal(code, JsonDocument.Parse(text).RootElement.GetProperty("code").GetString());
        return text;
    }
}
