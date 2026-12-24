using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Ample.Audio.Engine;
using Ample.Audio.IO;
using Ample.Core.Abstractions;
using Ample.Plugins.Analysis;
using Ample.Storage.Projects;
using Ample.Storage.Takes;

namespace Ample.Server.Tests;

/// <summary>
/// The analysis of the master and the Doctor on the web: the whole way through the server, and what must be refused (a path that leads out, a link, a private
/// file, audio over the limits, a second job, a job over its time, a plugin nobody approved). No refusal and no result may name a folder of this machine.
/// </summary>
public sealed class MasterAnalysisRoutesTests : IAsyncLifetime, IDisposable
{
    private const string Song = "composition \"t\" { ample 3 tempo 120 master-seed 1 }\n\nmidi-clip clip at 1 for 1 {\n  chords Am\n}\n\nsynth lead at 1 for 1 {\n  from clip.notes -> notes\n}\n\n"
        + "import-audio gone {\n  file \"audio/gone.wav\"   # not there\n}\n\nmaster master {\n  from lead.audio -> audio\n}\n";

    private static readonly string[] Tempo = ["tempo"];
    private static readonly string[] Key = ["key"];
    private static readonly string[] Loudness = ["loudness"];
    private string folder = string.Empty;
    private string outside = string.Empty;
    private RunningServer server = null!;
    private ProjectSession session = null!;
    private HttpClient http = null!;

    public async Task InitializeAsync()
    {
        folder = Path.Combine(Path.GetTempPath(), "ample master analysis " + Guid.NewGuid().ToString("N"));
        outside = folder + "-outside";
        using (OpenProject p = await ProjectStore.CreateAsync(new PhysicalFileSystem(), new SystemClock(), new GuidV7Generator(), folder, "demo", null, CancellationToken.None))
        {
            _ = p;
        }

        Directory.CreateDirectory(outside);
        await File.WriteAllTextAsync(Path.Combine(folder, "song.amplet"), Song);
        await File.WriteAllTextAsync(Path.Combine(outside, "song.amplet"), Song);
        await File.WriteAllTextAsync(Path.Combine(folder, ".ample", "hidden.amplet"), Song);
        MakeLink(Path.Combine(folder, "out"), outside);
        MakeLink(Path.Combine(folder, "in"), Path.Combine(folder, ".ample"));
        server = await AmpleServer.StartAsync(new ServerOptions(folder, global::Ample.Testing.RepoRoot.Folder, LibraryHome: folder + "-library"));
        session = (ProjectSession)typeof(RunningServer).GetField("session", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance)!.GetValue(server)!;
        session.Analyses.Approvals = Path.Combine(outside, "approvals.json");
        http = new HttpClient { BaseAddress = new Uri(server.Url) };
        http.DefaultRequestHeaders.Add("X-Ample-Token", server.Token);
    }

    public void Dispose() => http?.Dispose();

    public async Task DisposeAsync()
    {
        Dispose();
        await server.DisposeAsync();
        Directory.Delete(Path.Combine(folder, "out"));   // the links themselves
        Directory.Delete(Path.Combine(folder, "in"));
        foreach (string dir in new[] { folder, outside, folder + "-library" })
        {
            try
            {
                if (Directory.Exists(dir)) Directory.Delete(dir, true);
            }
            catch (IOException)
            {
                // a file Windows still holds must not fail the run
            }
        }
    }

    public static TheoryData<string, string> BadPaths => new()
    {
        { "../song.amplet", "AMP5201" },
        { "..\\song.amplet", "AMP5201" },
        { "x/../../song.amplet", "AMP5201" },
        { "/etc/passwd", "AMP5201" },
        { "C:\\Windows\\win.ini", string.Empty },
        { "out/song.amplet", "AMP5203" },
        { "in/hidden.amplet", "AMP5202" },
        { ".ample/hidden.amplet", "AMP5202" },
        { "./.AMPLE/hidden.amplet", "AMP5202" },
        { "a/../.ample/hidden.amplet", "AMP5202" },
        { "project.ample.json", "AMP5243" },
        { "nothing.amplet", "AMP5243" },
        { "", string.Empty },
    };

    [Theory]
    [MemberData(nameof(BadPaths))]
    public async Task A_path_that_is_not_a_song_of_the_project_is_refused_by_both(string path, string code)
    {
        using HttpResponseMessage doctor = await http.GetAsync("/api/doctor/song?path=" + Uri.EscapeDataString(path));
        await RefusedAsync(doctor, null, code);
        using HttpResponseMessage analysis = await http.PostAsJsonAsync("/api/analysis/master", new { path });
        await RefusedAsync(analysis, null, code);
        Assert.False(session.Analyses.Status(string.Empty) is not null, "a job was started for a refused path");
    }

    [Theory]
    [InlineData("GET", "/api/doctor/song?path=song.amplet")]
    [InlineData("GET", "/api/analysis/analysers")]
    [InlineData("GET", "/api/analysis/master")]
    [InlineData("POST", "/api/analysis/master")]
    [InlineData("POST", "/api/analysis/cancel")]
    [InlineData("POST", "/api/analysis/approvals")]
    public async Task Every_route_asks_for_the_token(string method, string path)
    {
        using HttpClient stranger = new() { BaseAddress = new Uri(server.Url) };
        using HttpRequestMessage request = new(new HttpMethod(method), path);
        if (method == "POST") request.Content = JsonContent.Create(new { path = "song.amplet" });
        using HttpResponseMessage r = await stranger.SendAsync(request);
        Assert.Equal(HttpStatusCode.Unauthorized, r.StatusCode);
    }

    [Fact]
    [Trait("Speed", "Slow")]
    public async Task The_master_of_the_last_build_is_analysed_and_a_change_of_the_song_is_told()
    {
        using (HttpResponseMessage early = await http.PostAsJsonAsync("/api/analysis/master", new { path = "song.amplet" }))
        {
            await RefusedAsync(early, HttpStatusCode.BadRequest, "AMP5342");
        }

        string song = Song.Replace("import-audio gone {\n  file \"audio/gone.wav\"   # not there\n}\n\n", string.Empty, StringComparison.Ordinal);
        await SaveAsync(song);
        using (HttpResponseMessage build = await http.PostAsJsonAsync("/api/build", new { path = "song.amplet" }))
        {
            Assert.True(build.IsSuccessStatusCode, await build.Content.ReadAsStringAsync());
        }

        JsonElement done = await FinishedAsync(await PostAsync("/api/analysis/master", new { path = "song.amplet" }));
        Assert.True(done.GetProperty("state").GetString() == "done", done.GetRawText());
        Assert.False(done.GetProperty("stale").GetBoolean());
        Assert.Equal(["tempo", "key", "loudness", "spectrum"], done.GetProperty("results").EnumerateArray().Select(r => r.GetProperty("kind").GetString()));
        Assert.Contains(done.GetProperty("results").EnumerateArray(), r => r.GetProperty("kind").GetString() == "spectrum" && r.GetProperty("result").GetProperty("curve").GetArrayLength() > 32);
        JsonElement loudness = done.GetProperty("results").EnumerateArray().Single(r => r.GetProperty("kind").GetString() == "loudness").GetProperty("result");
        Assert.InRange(loudness.GetProperty("integratedLufs").GetDouble(), -60, 0);
        Assert.NotEmpty(Directory.GetFiles(Path.Combine(folder, ".ample", "analysis"), "*", SearchOption.AllDirectories));

        await SaveAsync(song.Replace("Am", "Em", StringComparison.Ordinal));
        JsonElement again = await FinishedAsync(await PostAsync("/api/analysis/master", new { path = "song.amplet", analysers = Key }));
        Assert.True(again.GetProperty("stale").GetBoolean());
        Assert.True(again.GetProperty("results")[0].GetProperty("stored").GetBoolean(), "the kept result was made again");
    }

    [Fact]
    public async Task One_job_runs_at_a_time_and_a_stopped_one_lets_the_next_in()
    {
        string take = await TakeAsync(1);
        using Waiting wait = new();
        session.Analyses.Analyzers = [wait];
        JsonElement first = await PostAsync("/api/analysis/master", Waited(take));
        string job = first.GetProperty("job").GetString()!;
        Assert.True(wait.Started.Wait(TimeSpan.FromSeconds(20)));
        using (HttpResponseMessage second = await http.PostAsJsonAsync("/api/analysis/master", Waited(take)))
        {
            await RefusedAsync(second, HttpStatusCode.Conflict, "AMP5345");
        }

        // asked to stop, but the work holds on a moment longer: still the only job
        wait.HoldAfterStop.Reset();
        Assert.Equal("stopping", (await PostAsync("/api/analysis/cancel", new { job })).GetProperty("state").GetString());
        using (HttpResponseMessage second = await http.PostAsJsonAsync("/api/analysis/master", Waited(take)))
        {
            await RefusedAsync(second, HttpStatusCode.Conflict, "AMP5345");
        }

        wait.HoldAfterStop.Set();
        Assert.Equal("cancelled", (await FinishedAsync(first)).GetProperty("state").GetString());
        session.Analyses.Analyzers = BuiltInAnalyzers.All;
        JsonElement next = await FinishedAsync(await PostAsync("/api/analysis/master", new { path = "song.amplet", take, analysers = Loudness }));
        Assert.Equal("done", next.GetProperty("state").GetString());
        // the old job keeps its end, and an id nobody has is not found
        Assert.Equal("cancelled", (await PostAsync("/api/analysis/cancel", new { job })).GetProperty("state").GetString());
        using HttpResponseMessage unknown = await http.GetAsync("/api/analysis/master?job=../x");
        await RefusedAsync(unknown, HttpStatusCode.NotFound, "AMP5349");
    }

    [Fact]
    public async Task A_job_over_its_time_ends_by_itself()
    {
        string take = await TakeAsync(1);
        using Waiting wait = new();
        session.Analyses.Analyzers = [wait];
        session.Analyses.TimeLimit = TimeSpan.FromMilliseconds(50);
        JsonElement end = await FinishedAsync(await PostAsync("/api/analysis/master", Waited(take)));
        Assert.Equal("failed", end.GetProperty("state").GetString());
        Assert.Equal("AMP5347", end.GetProperty("code").GetString());
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task Audio_over_the_limit_is_not_read(bool seconds)
    {
        string take = await TakeAsync(2);
        session.Analyses.Limits = seconds ? new AnalysisLimits(1L << 30, 1) : new AnalysisLimits(1000, 600);
        JsonElement end = await FinishedAsync(await PostAsync("/api/analysis/master", new { path = "song.amplet", take, analysers = Tempo }));
        Assert.Equal("failed", end.GetProperty("state").GetString());
        Assert.Equal("AMP5346", end.GetProperty("code").GetString());
        Assert.Empty(end.GetProperty("results").EnumerateArray());
    }

    [Fact]
    public async Task A_result_kept_without_limits_does_not_open_audio_over_them()
    {
        string take = await TakeAsync(2);
        new AnalysisService(session.Bank, folder).Analyze(take, "tempo");   // as the CLI does
        session.Analyses.Limits = new AnalysisLimits(1L << 30, 1);
        JsonElement end = await FinishedAsync(await PostAsync("/api/analysis/master", new { path = "song.amplet", take, analysers = Tempo }));
        Assert.Equal("AMP5346", end.GetProperty("code").GetString());
        Assert.Empty(end.GetProperty("results").EnumerateArray());
        session.Analyses.Limits = new AnalysisLimits(1L << 30, 600);
        end = await FinishedAsync(await PostAsync("/api/analysis/master", new { path = "song.amplet", take, analysers = Tempo }));
        Assert.True(end.GetProperty("results")[0].GetProperty("stored").GetBoolean());
    }

    // the contract: the project is the boundary of a chosen take, the path only says which song is open
    [Fact]
    public async Task A_chosen_take_may_come_from_another_song_of_the_project_but_not_from_another_project()
    {
        string take = await TakeAsync(1);   // no song of this project made it
        await File.WriteAllTextAsync(Path.Combine(folder, "other.amplet"), Song);
        foreach (string path in new[] { "song.amplet", "other.amplet" })
        {
            JsonElement end = await FinishedAsync(await PostAsync("/api/analysis/master", new { path, take, analysers = Tempo }));
            Assert.Equal("done", end.GetProperty("state").GetString());
            Assert.Equal(take, end.GetProperty("take").GetString());
            Assert.False(end.GetProperty("stale").GetBoolean());
        }

        using HttpResponseMessage r = await http.PostAsJsonAsync("/api/analysis/master", new { path = "song.amplet", take = "sha256:" + new string('0', 64), analysers = Tempo });
        await RefusedAsync(r, HttpStatusCode.NotFound, "AMP5223");
    }

    [Fact]
    public async Task An_unexpected_error_tells_no_folder()
    {
        string take = await TakeAsync(1);
        session.Analyses.Analyzers =
        [
            new Throwing(new IOException("Could not find " + folder + "/x and /srv/private/y")),
            new Throwing(new AmpleException("AMP5342", "No audio in " + folder + "/x or /srv/private/y or C:\\Users\\name\\z."), "key"),
        ];
        foreach (string kind in new[] { "tempo", "key" })
        {
            JsonElement end = await FinishedAsync(await PostAsync("/api/analysis/master", new { path = "song.amplet", take, analysers = new[] { kind } }));
            Assert.Equal("failed", end.GetProperty("state").GetString());
            NoFolder(end.GetRawText());
            Assert.DoesNotContain("private", end.GetRawText(), StringComparison.Ordinal);
            Assert.DoesNotContain("Users", end.GetRawText(), StringComparison.Ordinal);
        }
    }

    public static TheoryData<string, string> BadRequests => new()
    {
        { "{\"path\":\"song.amplet\",\"take\":\"../../etc/passwd\"}", "AMP5223" },
        { "{\"path\":\"song.amplet\",\"take\":\"" + "sha256:0000000000000000000000000000000000000000000000000000000000000000\\n\"}", "AMP5223" },
        { "{\"path\":\"song.amplet\",\"analysers\":[\"../tempo\"]}", "AMP5341" },
        { "{\"path\":\"song.amplet\",\"analysers\":\"tempo\"}", "AMP5285" },
        { "{\"path\":\"song.amplet\",\"analysers\":[]}", "AMP5285" },
        { "{\"path\":\"song.amplet\",\"tempo\":\"120\"}", "AMP5285" },
        { "{\"path\":\"song.amplet\",\"tempo\":1e9}", "AMP5285" },
        { "{\"path\":\"song.amplet\",\"plugin\":\"../../evil\"}", "AMP5344" },
        { "{\"path\":7}", "AMP5285" },
        { "[1]", "AMP5285" },
        { "{\"path\":", string.Empty },
    };

    [Theory]
    [MemberData(nameof(BadRequests))]
    public async Task A_request_that_does_not_fit_is_refused(string body, string code)
    {
        using StringContent content = new(body, System.Text.Encoding.UTF8, "application/json");
        using HttpResponseMessage r = await http.PostAsync("/api/analysis/master", content);
        await RefusedAsync(r, code == "AMP5223" ? HttpStatusCode.NotFound : HttpStatusCode.BadRequest, code);
        Assert.Null(session.Analyses.Status(string.Empty));
    }

    [Theory]
    [InlineData("/api/analysis/master")]
    [InlineData("/api/analysis/cancel")]
    [InlineData("/api/analysis/approvals")]
    public async Task A_body_over_its_limit_is_refused(string route)
    {
        foreach (bool chunked in new[] { false, true })
        {
            using HttpRequestMessage request = new(HttpMethod.Post, route) { Content = JsonContent.Create(new { path = new string('a', 20_000) }) };
            request.Headers.TransferEncodingChunked = chunked;
            using HttpResponseMessage r = await http.SendAsync(request);
            await RefusedAsync(r, HttpStatusCode.RequestEntityTooLarge, "AMP5346");
        }
    }

    [Fact]
    public async Task A_song_over_the_size_limit_is_not_opened()
    {
        await using (FileStream big = File.Create(Path.Combine(folder, "big.amplet")))
        {
            big.SetLength(DoctorApi.MaxSongBytes + 1);
        }

        using HttpResponseMessage r = await http.GetAsync("/api/doctor/song?path=big.amplet");
        await RefusedAsync(r, HttpStatusCode.RequestEntityTooLarge, "AMP5346");
    }

    [Fact]
    public async Task An_installed_plugin_runs_only_after_it_was_approved_for_this_project()
    {
        string take = await TakeAsync(1);
        object run = new { path = "song.amplet", take, plugin = "analysis-fake", analysers = Tempo };
        using (HttpResponseMessage refused = await http.PostAsJsonAsync("/api/analysis/master", run))
        {
            await RefusedAsync(refused, HttpStatusCode.Forbidden, "AMP5348");
        }

        JsonElement listed = await PluginAsync();
        Assert.False(listed.GetProperty("approved").GetBoolean());
        using (HttpResponseMessage wrong = await http.PostAsJsonAsync("/api/analysis/approvals", new { plugin = "analysis-fake", hash = new string('0', 64) }))
        {
            await RefusedAsync(wrong, null, "AMP5373");
        }

        Assert.False((await PluginAsync()).GetProperty("approved").GetBoolean());
        await PostAsync("/api/analysis/approvals", new { plugin = "analysis-fake", hash = listed.GetProperty("hash").GetString() });
        Assert.True((await PluginAsync()).GetProperty("approved").GetBoolean());
        JsonElement end = await FinishedAsync(await PostAsync("/api/analysis/master", run));
        Assert.True(end.GetProperty("state").GetString() == "done", end.GetRawText());
        Assert.Equal(120, end.GetProperty("results")[0].GetProperty("result").GetProperty("bpm").GetDouble());

        // the list does not read the files again, a start does
        string plugin = Path.Combine(global::Ample.Testing.RepoRoot.Folder!, "plugins", "analysis-fake");
        int read = AnalysisPlugins.TimesRead(plugin);
        for (int i = 0; i < 3; i++) await PluginAsync();
        Assert.Equal(read, AnalysisPlugins.TimesRead(plugin));
        await FinishedAsync(await PostAsync("/api/analysis/master", run));
        Assert.True(AnalysisPlugins.TimesRead(plugin) > read);
    }

    [Fact]
    public async Task The_doctor_gives_the_missing_file_with_its_line_and_no_folder_of_the_machine()
    {
        using HttpResponseMessage r = await http.GetAsync("/api/doctor/song?path=song.amplet");
        string body = await r.Content.ReadAsStringAsync();
        Assert.True(r.IsSuccessStatusCode, body);
        NoFolder(body);
        using JsonDocument json = JsonDocument.Parse(body);
        JsonElement[] checks = [.. json.RootElement.GetProperty("checks").EnumerateArray()];
        JsonElement missing = checks.SelectMany(c => c.GetProperty("items").EnumerateArray()).Single(i => i.GetProperty("text").GetString()!.Contains("audio/gone.wav", StringComparison.Ordinal));
        Assert.Equal(12, missing.GetProperty("line").GetInt32());
        foreach (string name in new[] { "Storage", "Backup" }) Assert.Contains(checks, c => c.GetProperty("name").GetString() == name);
        Assert.Equal(Song, await File.ReadAllTextAsync(Path.Combine(folder, "song.amplet")));
    }

    [Fact]
    public async Task The_doctor_does_not_say_whether_a_file_outside_the_project_is_there()
    {
        string there = Path.Combine(outside, "there.wav").Replace((char)92, (char)47);
        await File.WriteAllTextAsync(there, "x");
        await File.WriteAllTextAsync(Path.Combine(folder, ".ample", "there.wav"), "x");
        List<string> told = [];
        foreach (string file in new[] { there, there.Replace("there", "gone", StringComparison.Ordinal), "out/there.wav", "out/gone.wav", ".ample/there.wav", ".ample/gone.wav" })
        {
            await SaveAsync(Song.Replace("audio/gone.wav", file, StringComparison.Ordinal));
            JsonElement answer = await GetAsync("/api/doctor/song?path=song.amplet");
            told.Add(string.Join('|', answer.GetProperty("checks").EnumerateArray().SelectMany(c => c.GetProperty("items").EnumerateArray())
                .Select(i => i.GetProperty("state") + ":" + i.GetProperty("code") + ":" + i.GetProperty("line"))));
        }

        Assert.All(told, t => Assert.Contains("missing::12", t, StringComparison.Ordinal));
        Assert.Equal(told[0], told[1]);
        Assert.Equal(told[2], told[3]);
        Assert.Equal(told[4], told[5]);
    }

    [Theory]
    [InlineData("see /srv/ample/data/x.wav now", "see [path] now")]
    [InlineData("in 'C:\\Users\\name\\x.wav'.", "in '[path]'.")]
    [InlineData("on \\\\nas\\share\\x", "on [path]")]
    [InlineData("a length of 1/8 at 44.1 kHz, audio/x.wav", "a length of 1/8 at 44.1 kHz, audio/x.wav")]
    [InlineData("https://example.org/a/b", "https://example.org/a/b")]
    public void A_text_loses_every_whole_path(string text, string expected) => Assert.Equal(expected, PathText.Clean(session, text));

    // the folder of these tests has spaces: the pattern for any path stops at one, so only the folders the server knows take the whole name out
    [Fact]
    public void A_text_loses_the_folder_of_the_project_with_its_spaces()
    {
        Assert.Equal("see the project/audio/x.wav now", PathText.Clean(session, $"see {folder}/audio/x.wav now"));
        Assert.Equal("see the project/audio/x.wav now", PathText.Named(session, $"see {folder}/audio/x.wav now"));
    }

    [Fact]
    public async Task The_doctor_stops_at_its_limit_in_the_parse_too_and_a_second_try_never_runs_beside_the_first()
    {
        using ManualResetEventSlim hold = new(false);
        int parses = 0;
        session.DoctorLimit = TimeSpan.FromMilliseconds(100);
        session.DoctorParse = d =>
        {
            Interlocked.Increment(ref parses);
            hold.Wait(TimeSpan.FromSeconds(60));
            return session.Parse(d);
        };
        for (int i = 0; i < 2; i++)
        {
            using HttpResponseMessage late = await http.GetAsync("/api/doctor/song?path=song.amplet");
            await RefusedAsync(late, null, "AMP5347");
        }

        Assert.Equal(1, parses);   // the second waited for the first and gave up
        session.DoctorLimit = DoctorApi.TimeLimit;
        Task<JsonElement> third = GetAsync("/api/doctor/song?path=song.amplet");
        hold.Set();
        Assert.True((await third).GetProperty("checks").GetArrayLength() > 3);
        Assert.Equal(2, parses);
    }

    [Fact]
    public async Task The_doctor_of_a_large_song_stops_at_its_limit_and_answers_on_the_next_try()
    {
        string blocks = string.Concat(Enumerable.Range(0, 3000).Select(i => $"import-audio b{i} {{\n  file \"audio/gone{i}.wav\"\n}}\n\n"));
        await File.WriteAllTextAsync(Path.Combine(folder, "large.amplet"), Song + "\n" + blocks);
        session.DoctorLimit = TimeSpan.FromMilliseconds(1);
        using (HttpResponseMessage late = await http.GetAsync("/api/doctor/song?path=large.amplet"))
        {
            await RefusedAsync(late, null, "AMP5347");
        }

        session.DoctorLimit = TimeSpan.FromSeconds(120);   // what is tested is the second try, not the speed of this machine
        JsonElement answer = await GetAsync("/api/doctor/song?path=large.amplet");
        Assert.Contains("3001 of 3001 missing", answer.GetRawText(), StringComparison.Ordinal);
    }

    [Fact]
    public async Task A_closing_server_ends_the_job_first()
    {
        string take = await TakeAsync(1);
        using Waiting wait = new();
        session.Analyses.Analyzers = [wait];
        await PostAsync("/api/analysis/master", Waited(take));
        Assert.True(wait.Started.Wait(TimeSpan.FromSeconds(20)));
        await session.Analyses.DisposeAsync();
        Assert.True(wait.Ended);
        using HttpResponseMessage r = await http.PostAsJsonAsync("/api/analysis/master", Waited(take));
        Assert.False(r.IsSuccessStatusCode);
    }

    private static object Waited(string take) => new { path = "song.amplet", take, analysers = Tempo };

    private async Task<string> TakeAsync(int seconds)
    {
        short[] tone = [.. Enumerable.Range(0, 44100 * seconds).Select(i => (short)(8000 * Math.Sin(i * 0.0627)))];
        PlanRecord plan = new(Guid.NewGuid(), "u-lead", "lead", "h" + Guid.NewGuid().ToString("N"), [], [], 1, "test", "1", "{}", "{}", "bake", null);
        TakeRecord take = await (await session.Bank.BeginAsync(plan)).CommitAsync([("audio", new MemoryStream(Wav.Encode(tone, 44100)))]);
        return take.TakeId;
    }

    private async Task SaveAsync(string text)
    {
        JsonElement now = await GetAsync("/api/doc?path=song.amplet");
        using HttpResponseMessage r = await http.PutAsJsonAsync("/api/doc", new { path = "song.amplet", text, baseVersion = now.GetProperty("version").GetInt64() });
        Assert.True(r.IsSuccessStatusCode, await r.Content.ReadAsStringAsync());
    }

    private async Task<JsonElement> PluginAsync() => (await GetAsync("/api/analysis/analysers")).GetProperty("plugins").EnumerateArray()
        .Single(p => p.GetProperty("id").GetString() == "analysis-fake");

    private async Task<JsonElement> GetAsync(string path)
    {
        using HttpResponseMessage r = await http.GetAsync(path);
        return await ReadAsync(r);
    }

    private async Task<JsonElement> PostAsync(string path, object body)
    {
        using HttpResponseMessage r = await http.PostAsJsonAsync(path, body);
        return await ReadAsync(r);
    }

    private async Task<JsonElement> ReadAsync(HttpResponseMessage r)
    {
        string text = await r.Content.ReadAsStringAsync();
        Assert.True(r.IsSuccessStatusCode, text);
        if (!r.RequestMessage!.RequestUri!.AbsolutePath.EndsWith("/doc", StringComparison.Ordinal)) NoFolder(text);
        using JsonDocument json = JsonDocument.Parse(text);
        return json.RootElement.Clone();
    }

    private async Task<JsonElement> FinishedAsync(JsonElement job)
    {
        using CancellationTokenSource patience = new(TimeSpan.FromSeconds(60));
        while (true)
        {
            JsonElement now = await GetAsync("/api/analysis/master?job=" + job.GetProperty("job").GetString());
            if (!now.GetProperty("running").GetBoolean()) return now;
            await Task.Delay(20, patience.Token);   // the page asks again the same way
        }
    }

    private async Task RefusedAsync(HttpResponseMessage r, HttpStatusCode? status, string code)
    {
        string body = await r.Content.ReadAsStringAsync();
        Assert.False(r.IsSuccessStatusCode, body);
        Assert.True((int)r.StatusCode < 500, body);
        if (status is { } s) Assert.Equal(s, r.StatusCode);
        using JsonDocument json = JsonDocument.Parse(body);
        if (code.Length > 0) Assert.Equal(code, json.RootElement.GetProperty("code").GetString());
        NoFolder(body);
    }

    private void NoFolder(string text)
    {
        foreach (string place in new[] { folder, outside, global::Ample.Testing.RepoRoot.Folder!, Path.GetTempPath().TrimEnd('/', '\\') + Path.DirectorySeparatorChar })
        {
            Assert.DoesNotContain(place, text, StringComparison.OrdinalIgnoreCase);
            Assert.DoesNotContain(place.Replace("\\", "\\\\", StringComparison.Ordinal), text, StringComparison.OrdinalIgnoreCase);
        }
    }

    private static void MakeLink(string link, string target)
    {
        if (OperatingSystem.IsWindows()) Assert.True(Junction.TryCreate(link, target));
        else Directory.CreateSymbolicLink(link, target);
    }

    private sealed class Throwing(Exception what, string id = "tempo") : IAnalyzer
    {
        public string Id => id;

        public string Version => "0";

        public string Description => "fails";

        public string Analyze(AnalysisInput input) => throw what;
    }

    private sealed class Waiting : IAnalyzer, IDisposable
    {
        public ManualResetEventSlim Started { get; } = new(false);

        public ManualResetEventSlim HoldAfterStop { get; } = new(true);

        public bool Ended { get; private set; }

        public string Id => "tempo";

        public string Version => "0";

        public string Description => "waits until it is stopped";

        public string Analyze(AnalysisInput input)
        {
            Started.Set();
            input.Cancel.WaitHandle.WaitOne(TimeSpan.FromSeconds(30));
            HoldAfterStop.Wait(TimeSpan.FromSeconds(30));
            Ended = true;
            input.Cancel.ThrowIfCancellationRequested();
            throw new InvalidOperationException("nobody stopped it");
        }

        public void Dispose()
        {
            Started.Dispose();
            HoldAfterStop.Dispose();
        }
    }
}
