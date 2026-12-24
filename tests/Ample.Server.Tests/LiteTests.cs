using System.Net;
using System.Net.Http.Json;
using System.Text;
using System.Text.Json;
using Ample.Audio.IO;
using Ample.Language;
using Ample.Server.Lite;
using Ample.Storage.Projects;
using Ample.Testing;

namespace Ample.Server.Tests;

/// <summary>Lite: the limits and the capability boundary (unit), and the routes with a real build (integration). plan/lite/PLAN.md, section 5 and 9.</summary>
public sealed partial class LiteTests : IAsyncLifetime, IDisposable
{
    [Fact]
    public async Task Remix_build_refuses_a_speech_block_that_is_longer_than_the_limit()
    {
        const string song = "composition \"speech\" { ample 1 tempo 120 master-seed 1 }\n"
            + "speech voice at 1 for 1 {\n  text \"hello\"\n}\n"
            + "master out {\n  from voice.audio -> audio\n}\n";
        LiteRejectedException error = await Assert.ThrowsAsync<LiteRejectedException>(() => LiteBuilder.BuildAsync(spec, home, "speech.amplet",
            [Text("speech.amplet", song)], Limits with { MaxSpeechOutputSeconds = 1 },
            new LiteOutputs(), CancellationToken.None));

        Assert.Equal("AMPL924", error.Code);
        Assert.Equal(413, error.Status);
    }

    private LiteRejectedException SpeechRefused(string text)
    {
        AmpleDocument doc = Parser.Parse(text, spec);
        return Assert.Throws<LiteRejectedException>(() => LiteCheck.Song(new Dictionary<string, string> { ["song.amplet"] = text }, doc, spec, LiteLimits.Default));
    }

    private const string SpeechHeader = "composition \"t\" { ample 1 tempo 120 master-seed 1 }\n";

    [Fact]
    public async Task Slow_song_with_six_speech_blocks_builds_with_default_limits()
    {
        string[] engines = ["retro", "humanico", "flite", "retro", "humanico", "flite"];
        string song = "composition \"slow\" { ample 1 tempo 60 master-seed 1 }\n"
            + "midi-clip melody at 1 for 8 {\n notes \"1:0:1:60:100\"\n bars 8\n}\n"
            + string.Concat(engines.Select((engine, i) => $"speech s{i} at 1 for 8 {{\n engine {engine}\n mode words\n text \"hello\"\n from melody.notes -> notes\n}}\n"))
            + "mixer mix {\n" + string.Concat(engines.Select((_, i) => $" from s{i}.audio -> audio{i + 1}\n"))
            + "}\nmaster out {\n from mix.audio -> audio\n}\n";
        LiteBuildResult result = await LiteBuilder.BuildAsync(spec, home, "song.amplet", [Text("song.amplet", song)],
            Limits, new LiteOutputs(), CancellationToken.None);
        Assert.True(result.Ok, string.Join("; ", result.Diagnostics.Select(d => d.Message)));
    }

    [Fact]
    public void Remix_speech_spans_are_counted_in_seconds_per_block_and_per_build()
    {
        // tempo 120, 4/4: one bar is two seconds
        LiteRejectedException block = SpeechRefused(SpeechHeader + "speech a at 1 for 31 {\n text \"hello\"\n}\n");
        Assert.Equal("AMPL924", block.Code);
        Assert.Contains("62 seconds", block.Message, StringComparison.Ordinal);

        string three = SpeechHeader + string.Concat(Enumerable.Range(0, 10).Select(i => $"speech s{i} at {1 + i * 25} for 25 {{\n text \"hello\"\n}}\n"));
        LiteRejectedException build = SpeechRefused(three);
        Assert.Equal("AMPL924", build.Code);
        Assert.Contains("500 seconds", build.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void An_unplaced_speech_block_counts_as_long_as_the_build_makes_it()
    {
        // tempo 120, 4/4: bar = 2 s. A words-mode block without a placement is given 8 bars by the build (the Notes decide, not the text),
        // so 32 blocks are 512 s, over the 480 s of a build
        string eight = SpeechHeader + string.Concat(Enumerable.Range(0, 32).Select(i => $"speech s{i} {{\n mode \"words\"\n text \"hello\"\n}}\n"));
        Assert.Contains("512 seconds", SpeechRefused(eight).Message, StringComparison.Ordinal);

        // a bars parameter sets the length of an unplaced block (40 bars = 80 s, over the 60 s of one block)
        Assert.Contains("80 seconds", SpeechRefused(SpeechHeader + "speech a {\n bars 40\n text \"hello\"\n}\n").Message, StringComparison.Ordinal);

        // an unplaced block follows the length of the clip that feeds it
        string fed = SpeechHeader + "midi-clip m at 1 for 40 {\n notes \"1:0:1:60:100\"\n}\n"
            + "speech a {\n mode \"words\"\n text \"hello\"\n from m.notes -> notes\n}\n";
        Assert.Contains("80 seconds", SpeechRefused(fed).Message, StringComparison.Ordinal);
    }

    [Fact]
    public void An_unplaced_text_block_counts_as_long_as_its_speech_not_as_eight_bars()
    {
        // 8 short sentences without a placement: the build gives each one bar (about 1.2 s of speech in a 2 s bar), 16 s together
        string text = SpeechHeader + string.Concat(Enumerable.Range(0, 8).Select(i => $"speech s{i} {{\n text \"I am a robot.\"\n}}\n"));
        LiteCheck.Song(new Dictionary<string, string> { ["song.amplet"] = text }, Parser.Parse(text, spec), spec, LiteLimits.Default);

        // a long text has a long block: 240 words (about 90 seconds) are over the 60 seconds of one block
        string many = SpeechHeader + "speech a {\n text \"" + string.Join(' ', Enumerable.Repeat("the quick brown fox jumps over", 40)) + "\"\n}\n";
        LiteRejectedException error = SpeechRefused(many);
        Assert.Equal("AMPL924", error.Code);
        Assert.Contains("seconds long", error.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void A_flite_speech_block_counts_like_any_speech_block_in_remix()
    {
        // a short sentence is accepted; a long text without a placement is longer than the 60 seconds of one block; a tight memory limit refuses a long text in a short placement
        string one = SpeechHeader + "speech a {\n engine \"flite\"\n text \"I am a robot.\"\n}\n";
        LiteCheck.Song(new Dictionary<string, string> { ["song.amplet"] = one }, Parser.Parse(one, spec), spec, LiteLimits.Default);

        string many = SpeechHeader + "speech a {\n engine \"flite\"\n text \"" + string.Join(' ', Enumerable.Repeat("the quick brown fox jumps over", 40)) + "\"\n}\n";
        LiteRejectedException long_ = SpeechRefused(many);
        Assert.Equal("AMPL924", long_.Code);

        string words = string.Join(' ', Enumerable.Repeat("the quick brown fox jumps over", 12));
        string shortSpan = SpeechHeader + $"speech a at 1 for 1 {{\n engine \"flite\"\n text \"{words}\"\n}}\n";
        LiteLimits tight = LiteLimits.Default with { MaxSpeechPeakBytes = 6L * 1024 * 1024 };
        Assert.Throws<LiteRejectedException>(() => LiteCheck.Song(new Dictionary<string, string> { ["song.amplet"] = shortSpan }, Parser.Parse(shortSpan, spec), spec, tight));
    }

    [Fact]
    public void Speech_blocks_that_run_together_are_refused_when_their_memory_estimate_is_over_the_limit()
    {
        // two blocks of 30 s (15 bars at 120 bpm), both placed: the 30 s words are spoken in one block each
        string two = SpeechHeader + "speech a at 1 for 15 {\n text \"hello\"\n}\nspeech b at 16 for 15 {\n text \"hello\"\n}\n";
        LiteCheck.Song(new Dictionary<string, string> { ["song.amplet"] = two }, Parser.Parse(two, spec), spec, LiteLimits.Default);

        LiteLimits tight = LiteLimits.Default with { MaxSpeechPeakBytes = 20L * 1024 * 1024 };
        LiteRejectedException error = Assert.Throws<LiteRejectedException>(() => LiteCheck.Song(new Dictionary<string, string> { ["song.amplet"] = two }, Parser.Parse(two, spec), spec, tight));
        Assert.Equal("AMPL924", error.Code);
        Assert.Equal(413, error.Status);
        Assert.Contains("MiB", error.Message, StringComparison.Ordinal);
        Assert.Contains("at most 20 MiB", error.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void A_long_text_in_a_short_placement_costs_the_text_and_a_words_block_costs_more_than_a_text_block()
    {
        string words = string.Join(' ', Enumerable.Repeat("the quick brown fox jumps over", 12));
        LiteLimits tight = LiteLimits.Default with { MaxSpeechPeakBytes = 6L * 1024 * 1024 };
        string shortSpan = SpeechHeader + $"speech a at 1 for 1 {{\n text \"{words}\"\n}}\n";   // a 2 s placement, 26 s of text
        LiteRejectedException refused = Assert.Throws<LiteRejectedException>(() => LiteCheck.Song(
            new Dictionary<string, string> { ["song.amplet"] = shortSpan }, Parser.Parse(shortSpan, spec), spec, tight));
        Assert.Contains("MiB", refused.Message, StringComparison.Ordinal);

        // the same text and span: about 32 MiB as text (under 40) and about 64 MiB as words (over 40) (words also keep the audio of every word)
        LiteLimits between = LiteLimits.Default with { MaxSpeechPeakBytes = 40L * 1024 * 1024 };
        LiteCheck.Song(new Dictionary<string, string> { ["song.amplet"] = shortSpan }, Parser.Parse(shortSpan, spec), spec, between);
        string asWords = SpeechHeader + $"speech a at 1 for 1 {{\n mode \"words\"\n text \"{words}\"\n}}\n";
        Assert.Throws<LiteRejectedException>(() => LiteCheck.Song(new Dictionary<string, string> { ["song.amplet"] = asWords }, Parser.Parse(asWords, spec), spec, between));
    }

    [Fact]
    public void Placements_far_apart_count_as_the_span_the_build_allocates()
    {
        // two one-bar placements 40 bars apart: the sum of the lengths is 2 bars, the span the build allocates is 40 bars = 80 s
        LiteRejectedException gap = SpeechRefused(SpeechHeader + "speech a at 1 for 1, 40 for 1 {\n text \"hello\"\n}\n");
        Assert.Equal(413, gap.Status);
        Assert.Contains("80 seconds", gap.Message, StringComparison.Ordinal);

        // exactly 60 s (30 bars) is allowed
        string text = SpeechHeader + "speech a at 1 for 1, 30 for 1 {\n text \"hello\"\n}\n";
        LiteCheck.Song(new Dictionary<string, string> { ["song.amplet"] = text }, Parser.Parse(text, spec), spec, LiteLimits.Default);
    }

    [Fact]
    public async Task The_real_remix_build_route_refuses_an_unplaced_speech_overrun()
    {
        string song = SpeechHeader + string.Concat(Enumerable.Range(0, 32).Select(i => $"speech s{i} {{\n mode \"words\"\n text \"hello\"\n}}\n"))
            + "master out {\n  from s0.audio -> audio\n}\n";
        LiteRejectedException error = await Assert.ThrowsAsync<LiteRejectedException>(() => LiteBuilder.BuildAsync(spec, home, "song.amplet",
            [Text("song.amplet", song)], Limits, new LiteOutputs(), CancellationToken.None));

        Assert.Equal("AMPL924", error.Code);
        Assert.Contains("512 seconds", error.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void Remix_speech_text_is_counted_per_block_and_per_build()
    {
        string longText = new('a', 4097);
        Assert.Contains("4097 characters", SpeechRefused(SpeechHeader + $"speech a at 1 for 1 {{\n text \"{longText}\"\n}}\n").Message, StringComparison.Ordinal);

        string eachFits = new('a', 4000);
        string five = SpeechHeader + string.Concat(Enumerable.Range(0, 5).Select(i => $"speech s{i} at {1 + i} for 1 {{\n text \"{eachFits}\"\n}}\n"));
        Assert.Contains("20000 characters", SpeechRefused(five).Message, StringComparison.Ordinal);
    }

    [Fact]
    public void Remix_accepts_the_funk_demo_with_the_default_speech_limits()
    {
        string? folder = AppContext.BaseDirectory;
        while (folder is not null && !Directory.Exists(Path.Combine(folder, "docs", "examples"))) folder = Path.GetDirectoryName(folder);
        string text = File.ReadAllText(Path.Combine(folder!, "docs", "examples", "26-funky-speech", "funky-speech.amplet"));
        AmpleDocument doc = Parser.Parse(text, spec);

        LiteCheck.Song(new Dictionary<string, string> { ["funky-speech.amplet"] = text }, doc, spec, LiteLimits.Default);
    }

    private const string Song = "composition \"t\" { ample 1  tempo 120  master-seed 1 }\n\nmidi-clip m at 1 for 1 {\n  notes 1:0:1:60:100 1:1:1:64:100\n}\n\nsynth s at 1 for 1 {\n  from m.notes -> notes\n}\n\nmaster out {\n  from s.audio -> audio\n}\n";

    [Fact]
    public void Remix_policy_counts_expanded_speech_blocks()
    {
        const string text = "composition \"t\" { ample 1 tempo 120 master-seed 1 }\n"
            + "speech a at 1 for 1 {\n text \"hello\"\n}\n"
            + "speech b at 1 for 1 {\n text \"hello\"\n}\n";
        AmpleDocument doc = Parser.Parse(text, spec);
        LiteRejectedException error = Assert.Throws<LiteRejectedException>(() => LiteCheck.Song(
            new Dictionary<string, string> { ["song.amplet"] = text }, doc, spec, Limits with { MaxSpeechBlocks = 1 }));

        Assert.Equal("AMPL924", error.Code);
        Assert.Equal(413, error.Status);
    }

    [Fact]
    public void Remix_default_accepts_128_speech_blocks_and_rejects_129()
    {
        string SongWith(int count) => SpeechHeader + string.Concat(Enumerable.Range(0, count)
            .Select(i => $"speech s{i} at 1 for 1 {{\n text \"hello\"\n}}\n"));
        string sixteen = SongWith(128);
        LiteCheck.Song(new Dictionary<string, string> { ["song.amplet"] = sixteen },
            Parser.Parse(sixteen, spec), spec, LiteLimits.Default);
        string seventeen = SongWith(129);
        LiteRejectedException error = Assert.Throws<LiteRejectedException>(() => LiteCheck.Song(
            new Dictionary<string, string> { ["song.amplet"] = seventeen }, Parser.Parse(seventeen, spec), spec, LiteLimits.Default));
        Assert.Equal("AMPL924", error.Code);
        Assert.Contains("128 speech blocks", error.Message, StringComparison.Ordinal);
    }

    private static readonly LiteLimits Limits = LiteLimits.Default;

    private string folder = string.Empty;
    private string home = string.Empty;
    private RunningServer server = null!;
    private HttpClient http = null!;
    private SpecData spec = null!;

    public async Task InitializeAsync()
    {
        folder = Path.Combine(Path.GetTempPath(), "ample-lite-" + Guid.NewGuid().ToString("N"));
        home = folder + "-library";
        using (OpenProject p = await ProjectStore.CreateAsync(new PhysicalFileSystem(), new SystemClock(), new GuidV7Generator(), folder, "demo", null, CancellationToken.None))
        {
        }

        string root = FindAmpleRoot();
        spec = Ample.Docs.SpecRoot.At(root).LoadSpecData();
        server = await AmpleServer.StartAsync(new ServerOptions(folder, root, LibraryHome: home));
        http = new HttpClient { BaseAddress = new Uri(server.Url) };
        http.DefaultRequestHeaders.Add("X-Ample-Token", server.Token);
    }

    public void Dispose() => http?.Dispose();

    public async Task DisposeAsync()
    {
        Dispose();
        await server.DisposeAsync();
        foreach (string path in new[] { folder, home })
        {
            try
            {
                Directory.Delete(path, true);
            }
            catch (IOException)
            {
            }
            catch (UnauthorizedAccessException)
            {
            }
        }
    }

    private static string FindAmpleRoot()
    {
        return global::Ample.Testing.RepoRoot.Folder;
    }

    private static LiteFile Text(string path, string text) => new(path, Encoding.UTF8.GetBytes(text));

    private int Workspaces => Directory.Exists(LiteWorkspace.WorkRoot(home)) ? Directory.GetDirectories(LiteWorkspace.WorkRoot(home)).Length : 0;

    // a build answers first and deletes its workspace right after (with the copy of its blocks into the cache): the workspace must be gone within a moment
    private async Task WorkspacesGone()
    {
        DateTime until = DateTime.UtcNow.AddSeconds(30);
        while (Workspaces > 0 && DateTime.UtcNow < until) await Task.Delay(50);
        Assert.Equal(0, Workspaces);
    }

    private static MultipartFormDataContent Form(string entry, params LiteFile[] files)
    {
        MultipartFormDataContent form = new() { { new StringContent(JsonSerializer.Serialize(new { entry, files = files.Select(f => f.Path) })), "manifest" } };
        for (int i = 0; i < files.Length; i++) form.Add(new ByteArrayContent(files[i].Data), $"f{i}", "file");
        return form;
    }

    // ---- the boundary (unit)

    [Theory]
    [InlineData("../evil.amplet")]
    [InlineData("a/../../evil.amplet")]
    [InlineData("/etc/passwd.txt")]
    [InlineData("C:/Windows/x.wav")]
    [InlineData("a\\b.amplet")]
    [InlineData("a//b.amplet")]
    [InlineData(".ample/project.json")]
    [InlineData("samples/.hidden.wav")]
    [InlineData("CON.txt")]
    [InlineData("a:b.txt")]
    [InlineData("name .txt ")]
    [InlineData("a/b/c/d/e/f/g/h.txt")]
    [InlineData("")]
    public void A_hostile_path_is_refused(string path) => Assert.Throws<LiteRejectedException>(() => LitePolicy.CleanPath(path, Limits));

    [Fact]
    public void Plain_paths_are_accepted() => Assert.Equal("samples/kit/kick.wav", LitePolicy.CleanPath("samples/kit/kick.wav", Limits));

    [Fact]
    public void Every_module_extension_goes_into_a_project_and_none_past_the_module_limit()
    {
        byte[] module = TrackerSongs.ModuleFile(s => s.Format == Ample.Tracker.TrackerFormat.Mod);
        foreach (string extension in Parser.TrackerExtensions.Where(e => e != ".ampletracker"))
        {
            string path = "modules/song" + extension;
            LiteCheck.Files("a.amplet", [Text("a.amplet", Song), new LiteFile(path, module)], Limits);
            LiteLimits small = Limits with { MaxModuleBytes = module.Length - 1 };
            Assert.Equal("AMPL905", Assert.Throws<LiteRejectedException>(
                () => LiteCheck.Files("a.amplet", [Text("a.amplet", Song), new LiteFile(path, module)], small)).Code);
            Assert.Equal("AMPL904", Assert.Throws<LiteRejectedException>(
                () => LiteCheck.Files("a.amplet", [Text("a.amplet", Song), new LiteFile(path, new byte[100])], Limits)).Code);
        }

        // the page keeps to the same number before it sends anything (web/remix/lite-paths.mjs)
        Assert.Equal(8L * 1024 * 1024, LiteLimits.Default.MaxModuleBytes);
        Assert.Equal(8L * 1024 * 1024, LiteLimits.Public.MaxModuleBytes);
    }

    [Fact]
    public void Types_sizes_counts_and_the_song_are_checked_before_anything_is_written()
    {
        Assert.Equal("AMPL904", Assert.Throws<LiteRejectedException>(() => LiteCheck.Files("a.amplet", [Text("a.amplet", Song), new LiteFile("run.exe", [1])], Limits)).Code);
        Assert.Equal("AMPL904", Assert.Throws<LiteRejectedException>(() => LiteCheck.Files("a.amplet", [Text("a.amplet", Song), new LiteFile("clip.mp3", [1])], Limits)).Code);
        Assert.Equal("AMPL905", Assert.Throws<LiteRejectedException>(() => LiteCheck.Files("a.amplet", [Text("a.amplet", new string('x', 600 * 1024))], Limits)).Code);
        LiteFile[] five = [Text("a.amplet", Song), .. "bcde".Select(name => new LiteFile($"{name}.wav", new byte[20 * 1024 * 1024]))];
        Assert.Equal("AMPL906", Assert.Throws<LiteRejectedException>(() => LiteCheck.Files("a.amplet", five, Limits)).Code);
        Assert.Equal("AMPL902", Assert.Throws<LiteRejectedException>(() => LiteCheck.Files("f0.amplet", [.. Enumerable.Range(0, 201).Select(i => Text($"f{i}.amplet", Song))], Limits)).Code);
        Assert.Equal("AMPL903", Assert.Throws<LiteRejectedException>(() => LiteCheck.Files("a.amplet", [Text("a.amplet", Song), Text("A.amplet", Song)], Limits)).Code);
        Assert.Equal("AMPL908", Assert.Throws<LiteRejectedException>(() => LiteCheck.Files("b.amplet", [Text("a.amplet", Song)], Limits)).Code);
        Assert.Equal("AMPL907", Assert.Throws<LiteRejectedException>(() => LiteCheck.Files("a.txt", [Text("a.txt", Song)], Limits)).Code);
        LiteCheck.Files("a.amplet", [Text("a.amplet", Song), new LiteFile("samples/k.wav", new byte[100])], Limits);
    }

    [Theory]
    [InlineData("ai-voice v {\n}\n", "AMPL911")]
    [InlineData("ace-music m {\n}\n", "AMPL911")]
    [InlineData("voice-clone c {\n}\n", "AMPL911")]
    [InlineData("drums d at 1 for 1 {\n  kit ../../secret\n  pattern kick:x...\n}\n", "AMPL912")]
    [InlineData("drums d at 1 for 1 {\n  kit C:/Windows\n  pattern kick:x...\n}\n", "AMPL912")]
    [InlineData("import-audio i {\n  file /etc/passwd\n}\n", "AMPL912")]
    [InlineData("settings { capabilities.environment on }\n", "AMPL910")]
    public void A_song_that_asks_for_more_than_Lite_gives_is_refused(string blocks, string code)
    {
        string text = "composition \"t\" { ample 1  tempo 120  master-seed 1 }\n" + blocks;
        AmpleDocument doc = Parser.Parse(text, spec);
        Assert.Equal(code, Assert.Throws<LiteRejectedException>(() => LiteCheck.Song(new Dictionary<string, string> { ["a.amplet"] = text }, doc, spec, Limits)).Code);
    }

    [Theory]
    [InlineData("channel v gm file=pack:musescore-general program=40 bank=0 vol=-5 pan=0", true)]
    [InlineData("channel k drum sample=samples/kit/kick.wav vol=-2", true)]
    [InlineData("channel v gm file=pack:other-pack program=40", false)]
    [InlineData("channel v gm file=/etc/passwd program=40", false)]
    [InlineData("channel v gm file=C:/Windows/x.sf2 program=40", false)]
    [InlineData("channel k drum sample=../secret/kick.wav", false)]
    [InlineData("channel p notes set=https://example.test/x", false)]
    public void A_sequence_may_name_only_files_of_the_project_and_the_shared_bank(string channel, bool allowed)
    {
        string song = "composition \"t\" { ample 1  tempo 120  master-seed 1 }\n";
        AmpleDocument doc = Parser.Parse(song, spec);
        Dictionary<string, string> texts = new() { ["a.amplet"] = song, ["score.ampleseq"] = "sequencer 1\n" + channel + "\npattern p bars=1\nplaylist\n  clip p track=1 at=1 for=1\n" };
        if (allowed) LiteCheck.Song(texts, doc, spec, Limits);
        else Assert.Equal("AMPL912", Assert.Throws<LiteRejectedException>(() => LiteCheck.Song(texts, doc, spec, Limits)).Code);
    }

    [Fact]
    public void Messages_lose_the_paths_of_this_machine()
    {
        string root = Path.Combine(Path.GetTempPath(), "lite-work", "abc");
        string cleaned = LiteBuilder.Clean($"cannot read {root}{Path.DirectorySeparatorChar}samples{Path.DirectorySeparatorChar}k.wav and {"C:\\"}{"Users"}\\alex\\secret.txt and {"/"}{"home"}/alex/x", root);
        Assert.DoesNotContain(Path.GetTempPath(), cleaned, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("alex", cleaned, StringComparison.Ordinal);
        Assert.Contains("samples", cleaned, StringComparison.Ordinal);
    }

    // ---- the routes (integration)

    [Fact]
    public async Task Lite_without_a_slash_goes_to_the_page_and_the_login_page_returns_to_lite_only_for_lite()
    {
        using HttpClient plain = new(new HttpClientHandler { AllowAutoRedirect = false }) { BaseAddress = new Uri(server.Url) };
        using HttpResponseMessage redirect = await plain.GetAsync("/remix");
        Assert.True((int)redirect.StatusCode is 301 or 302 or 307 or 308);
        Assert.EndsWith("/remix/", redirect.Headers.Location?.OriginalString, StringComparison.Ordinal);
        string login = Ample.Server.AuthService.LoginPage;
        Assert.Contains("get('next')==='/remix/'?'/remix/':'/'", login, StringComparison.Ordinal);   // only that one address is honoured: no open redirect
    }

    [Fact]
    public async Task The_routes_need_the_token_like_every_api_route()
    {
        using HttpClient anonymous = new() { BaseAddress = new Uri(server.Url) };
        Assert.Equal(HttpStatusCode.Unauthorized, (await anonymous.GetAsync("/api/remix/limits")).StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, (await anonymous.PostAsync("/api/remix/build", Form("a.amplet", Text("a.amplet", Song)))).StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, (await anonymous.GetAsync("/api/remix/output/abc")).StatusCode);
        JsonElement limits = await http.GetFromJsonAsync<JsonElement>("/api/remix/limits");
        Assert.Equal(200, limits.GetProperty("maxFiles").GetInt32());
    }

    [Fact]
    public async Task A_streaming_build_tells_its_steps_one_line_at_a_time_and_ends_with_the_result()
    {
        using HttpResponseMessage response = await http.PostAsync("/api/remix/build?stream=1", Form("song.amplet", Text("song.amplet", Song)));
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Equal("application/x-ndjson", response.Content.Headers.ContentType?.MediaType);
        string[] lines = (await response.Content.ReadAsStringAsync()).Split((char)10, StringSplitOptions.RemoveEmptyEntries);
        List<JsonElement> messages = [.. lines.Select(l => JsonDocument.Parse(l).RootElement.Clone())];
        Assert.True(messages.Count(m => m.GetProperty("t").GetString() == "log") >= 4, "the steps of the build");
        double last = -1;
        foreach (JsonElement m in messages.Where(m => m.GetProperty("t").GetString() == "log"))
        {
            Assert.InRange(m.GetProperty("fraction").GetDouble(), last, 1);
            last = m.GetProperty("fraction").GetDouble();
            Assert.DoesNotMatch("[A-Za-z]:[/]|/tmp/|/home/", m.GetProperty("text").GetString()!);
        }

        JsonElement end = messages[^1];
        Assert.Equal("result", end.GetProperty("t").GetString());
        Assert.True(end.GetProperty("result").GetProperty("ok").GetBoolean());
        await WorkspacesGone();
    }

    [Fact]
    public async Task A_song_builds_and_its_audio_can_be_fetched_and_dropped_and_the_workspace_is_gone()
    {
        using HttpResponseMessage response = await http.PostAsync("/api/remix/build", Form("song.amplet", Text("song.amplet", Song)));
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        JsonElement result = await response.Content.ReadFromJsonAsync<JsonElement>();
        Assert.True(result.GetProperty("ok").GetBoolean(), result.ToString());
        string id = result.GetProperty("outputId").GetString()!;
        Assert.InRange(result.GetProperty("audioSeconds").GetDouble(), 1.5, 8);
        byte[] wav = await http.GetByteArrayAsync($"/api/remix/output/{id}");
        Assert.Equal("RIFF", Encoding.ASCII.GetString(wav, 0, 4));
        Assert.Equal(wav.Length, result.GetProperty("bytes").GetInt64());
        await WorkspacesGone();
        Assert.Equal(HttpStatusCode.NoContent, (await http.DeleteAsync($"/api/remix/output/{id}")).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await http.GetAsync($"/api/remix/output/{id}")).StatusCode);
    }

    [Fact]
    public async Task A_block_that_fails_to_build_says_the_line_of_its_header_so_the_list_of_problems_can_go_there()
    {
        const string Missing = """
            composition "t" { ample 1  tempo 120  master-seed 1 }

            import-audio clip at 1 for 1 {
              file "missing/Kick.wav"
            }
            """;
        using HttpResponseMessage response = await http.PostAsync("/api/remix/build", Form("song.amplet", Text("song.amplet", Missing)));
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        JsonElement result = await response.Content.ReadFromJsonAsync<JsonElement>();
        Assert.False(result.GetProperty("ok").GetBoolean());
        JsonElement failed = result.GetProperty("diagnostics").EnumerateArray().First(d => d.GetProperty("code").GetString() == "AMPL920");
        Assert.Equal(3, failed.GetProperty("line").GetInt32());   // the line of "import-audio clip", counted from 1
        Assert.Equal(1, failed.GetProperty("col").GetInt32());
        Assert.Contains("\"clip\"", failed.GetProperty("message").GetString(), StringComparison.Ordinal);
    }

    [Fact]
    public async Task A_song_with_an_error_gives_diagnostics_without_paths_and_leaves_no_workspace()
    {
        using HttpResponseMessage response = await http.PostAsync("/api/remix/build", Form("song.amplet", Text("song.amplet", Song.Replace("synth s", "synthh s", StringComparison.Ordinal))));
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        JsonElement result = await response.Content.ReadFromJsonAsync<JsonElement>();
        Assert.False(result.GetProperty("ok").GetBoolean());
        Assert.Contains(result.GetProperty("diagnostics").EnumerateArray(), d => d.GetProperty("severity").GetString() == "error");
        Assert.DoesNotContain(Path.GetTempPath(), result.ToString(), StringComparison.OrdinalIgnoreCase);
        await WorkspacesGone();
    }

    [Fact]
    public async Task Hostile_input_is_refused_with_a_status_and_nothing_is_left()
    {
        using HttpResponseMessage escape = await http.PostAsync("/api/remix/build", Form("../song.amplet", Text("../song.amplet", Song)));
        Assert.Equal(HttpStatusCode.BadRequest, escape.StatusCode);
        using HttpResponseMessage plugin = await http.PostAsync("/api/remix/build", Form("song.amplet", Text("song.amplet", Song + "ai-voice v {\n}\n")));
        Assert.Equal(HttpStatusCode.BadRequest, plugin.StatusCode);
        Assert.Contains("AMPL911", await plugin.Content.ReadAsStringAsync(), StringComparison.Ordinal);
        using HttpResponseMessage kit = await http.PostAsync("/api/remix/build", Form("song.amplet", Text("song.amplet", Song + "drums d at 1 for 1 {\n  kit ../../x\n  pattern kick:x...\n}\n")));
        Assert.Equal(HttpStatusCode.BadRequest, kit.StatusCode);
        using HttpResponseMessage noManifest = await http.PostAsync("/api/remix/build", new MultipartFormDataContent { { new StringContent("x"), "other" } });
        Assert.Equal(HttpStatusCode.BadRequest, noManifest.StatusCode);
        await WorkspacesGone();
    }

    [Fact]
    public async Task A_build_that_takes_too_long_is_stopped_and_cleaned_up()
    {
        LiteOutputs outputs = new();
        LiteBuildResult result = await LiteBuilder.BuildAsync(spec, home, "song.amplet", [Text("song.amplet", Song)], Limits with { BuildSeconds = 0 }, outputs, CancellationToken.None);
        Assert.False(result.Ok);
        Assert.Contains(result.Diagnostics, d => d.Code == "AMPL923");
        await WorkspacesGone();
        Assert.Equal(0, outputs.Count);
    }

    [Fact]
    public async Task A_cancelled_build_is_cleaned_up()
    {
        using CancellationTokenSource cancel = new();
        await cancel.CancelAsync();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => LiteBuilder.BuildAsync(spec, home, "song.amplet", [Text("song.amplet", Song)], Limits, new LiteOutputs(), cancel.Token));
        await WorkspacesGone();
    }

    [Fact]
    public async Task A_song_longer_than_the_limit_is_refused_and_a_second_build_works_after_a_failure()
    {
        LiteOutputs outputs = new();
        LiteBuildResult tooLong = await LiteBuilder.BuildAsync(spec, home, "song.amplet", [Text("song.amplet", Song)], Limits with { MaxOutputSeconds = 1 }, outputs, CancellationToken.None);
        Assert.False(tooLong.Ok);
        Assert.Contains(tooLong.Diagnostics, d => d.Code == "AMPL922");
        LiteBuildResult fine = await LiteBuilder.BuildAsync(spec, home, "song.amplet", [Text("song.amplet", Song)], Limits, outputs, CancellationToken.None);
        Assert.True(fine.Ok);
        await WorkspacesGone();
    }

    [Fact]
    public void Leftover_workspaces_are_swept()
    {
        string leftover = Path.Combine(LiteWorkspace.WorkRoot(home), "old");
        Directory.CreateDirectory(leftover);
        Directory.SetLastWriteTimeUtc(leftover, DateTime.UtcNow.AddHours(-3));
        string fresh = Path.Combine(LiteWorkspace.WorkRoot(home), "fresh");
        Directory.CreateDirectory(fresh);
        Assert.Equal(1, LiteWorkspace.Sweep(home, TimeSpan.FromHours(1)));
        Assert.False(Directory.Exists(leftover));
        Assert.True(Directory.Exists(fresh));
    }

    [Fact]
    public void A_workspace_holds_only_the_files_that_were_sent_and_never_escapes()
    {
        using LiteWorkspace workspace = LiteWorkspace.Create(home, [Text("song.amplet", Song), new LiteFile("samples/k.wav", [1, 2, 3])]);
        string[] all = [.. Directory.EnumerateFiles(workspace.Root, "*", SearchOption.AllDirectories).Select(f => Path.GetRelativePath(workspace.Root, f).Replace('\\', '/'))];
        Assert.Equal(["samples/k.wav", "song.amplet"], all.Order(StringComparer.Ordinal));
        Assert.StartsWith(Path.GetFullPath(LiteWorkspace.WorkRoot(home)), workspace.Root, StringComparison.OrdinalIgnoreCase);
        Assert.False(workspace.Root.StartsWith(Path.GetFullPath(folder) + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase), "a workspace is never inside a project");
    }
}
