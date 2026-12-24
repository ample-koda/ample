using System.Net;
using System.Text;
using System.Text.Json;
using Ample.Audio.Engine;
using Ample.Audio.IO;
using Ample.Audio.Tracker;
using Ample.Core.Abstractions;
using Ample.Engine.Engine;
using Ample.Engine.Tracker;
using Ample.Language;
using Ample.Server.Lite;
using Ample.Storage.Projects;
using Ample.Testing;
using Ample.Tracker;

namespace Ample.Server.Tests;

/// <summary>A module comes from anywhere: a broken or hostile one is refused with a sentence, its paths open nothing, its plugins start nothing, and Remix takes less than the desktop does.</summary>
public sealed class TrackerSafetyTests
{
    private static readonly SpecData Spec = Ample.Docs.SpecRoot.At(RepoRoot.Folder).LoadSpecData();

    [Fact]
    [Trait("Tracker", "S-01")]
    [Trait("Speed", "Slow")]
    public void Cut_and_damaged_modules_give_an_issue_or_a_sound_and_nothing_else()
    {
        byte[][] sources = [Module(TrackerFormat.Mod), Module(TrackerFormat.S3m), Module(TrackerFormat.Xm), Module(TrackerFormat.It)];
        Random random = new(20261222);
        float[] sound = new float[2 * 4_410];
        int played = 0, refused = 0;
        for (int i = 0; i < 2_000; i++)
        {
            byte[] file = [.. sources[i % sources.Length]];
            if (i % 3 == 0) file = file[..random.Next(1, file.Length)];
            for (int flips = random.Next(1, 12); flips > 0; flips--) file[random.Next(file.Length)] ^= (byte)(1 << random.Next(8));
            try
            {
                (TrackerImportSource source, _) = TrackerFacts.Read("damaged", null, file, CancellationToken.None);
                TrackerPlayOptions options = new() { MaxFrames = 44_100, Tail = TrackerTail.Cut };
                TrackerPlayer player = new(TrackerPlayer.Prepare(source.Module, options, TrackerLimits.Server, CancellationToken.None));
                player.Render(sound, (int)Math.Min(4_410, player.LengthFrames));
                Assert.DoesNotContain(sound, v => float.IsNaN(v) || float.IsInfinity(v));
                played++;
            }
            catch (AmpleException ex)
            {
                Assert.StartsWith("AMP58", ex.DiagnosticCode, StringComparison.Ordinal);
                refused++;
            }
        }

        Assert.True(played > 100 && refused > 100, $"{played} played, {refused} refused: the damage must give both");
    }

    [Fact]
    [Trait("Tracker", "S-02")]
    public void A_module_that_claims_more_than_the_limits_is_refused()
    {
        // an S3M with 65,535 orders, instruments and patterns in a file of 96 bytes
        byte[] claims = [.. Module(TrackerFormat.S3m)[..0x60]];
        for (int at = 0x20; at < 0x26; at++) claims[at] = 0xFF;
        AmpleException refused = Assert.Throws<AmpleException>(() => TrackerFacts.Read("claims.s3m", null, claims, CancellationToken.None));
        Assert.StartsWith("AMP58", refused.DiagnosticCode, StringComparison.Ordinal);

        // a song that goes round and round ends at the limit of the plan
        TrackerModule tiny = TrackerSongs.Load("tiny").Module;
        TrackerPlan plan = TrackerPlayer.Prepare(tiny, new TrackerPlayOptions { Repeats = -1, MaxFrames = 100_000 }, TrackerLimits.Server, CancellationToken.None);
        Assert.True(plan.LengthFrames <= 100_000);
    }

    [Fact]
    [Trait("Tracker", "S-04")]
    public void A_cancelled_read_ends_at_once()
    {
        CancellationToken over = new(canceled: true);
        Assert.ThrowsAny<OperationCanceledException>(() => TrackerFacts.Read("a.it", null, Module(TrackerFormat.It), over));
        TrackerModule tiny = TrackerSongs.Load("tiny").Module;
        Assert.ThrowsAny<OperationCanceledException>(() => TrackerPlayer.Prepare(tiny, new TrackerPlayOptions(), TrackerLimits.Default, over));
    }

    [Fact]
    [Trait("Tracker", "S-05")]
    public void A_path_in_a_module_only_gives_a_name_in_the_samples_folder()
    {
        using Project project = new("ext");
        TrackerLoaded loaded = Loaded(project, "ext");
        TrackerMissingSample missing = Assert.Single(loaded.Missing);
        Assert.Equal("kick.wav", missing.Name);
        Assert.DoesNotContain(':', missing.Folder);
        Assert.DoesNotContain("..", missing.Folder, StringComparison.Ordinal);
    }

    [Theory]
    [Trait("Tracker", "S-06")]
    [InlineData("../x.wav")]
    [InlineData("samples/../../x.wav")]
    [InlineData("/etc/x.wav")]
    [InlineData("C:\\\\x.wav")]
    [InlineData("\\\\\\\\server\\\\share\\\\x.wav")]
    [InlineData(".ample/x.wav")]
    [InlineData(".AMPLE/x.wav")]
    [InlineData("samples/../.ample/x.wav")]
    public void A_sample_path_that_leaves_the_project_is_never_read(string path)
    {
        using Project project = new("tiny");
        byte[] sound = File.ReadAllBytes(Path.Combine(project.Root, "trackers", "samples", "tick.wav"));
        Directory.CreateDirectory(Path.Combine(project.Root, ".ample"));
        File.WriteAllBytes(Path.Combine(project.Root, ".ample", "x.wav"), sound);
        string outside = Path.Combine(Path.GetDirectoryName(project.Root)!, "x.wav");
        bool mine = !File.Exists(outside);
        if (mine) File.WriteAllBytes(outside, sound);
        try
        {
            string text = TrackerSongs.Text("tiny").Replace("samples/tick.wav", path, StringComparison.Ordinal);
            string file = Path.Combine(project.Root, "trackers", "tiny.ampletracker");
            File.WriteAllText(file, text);
            TrackerLoadResult load = TrackerFiles.TryLoadFile(BuildFiles.Of(project.Root, null), "trackers/tiny.ampletracker", null, TrackerLimits.Default, CancellationToken.None);
            bool heard = load.Loaded is { } loaded && loaded.Missing.Count == 0 && loaded.Module.Samples.Length > 2 && loaded.Module.Samples[2].Frames > 0;
            Assert.False(heard, path + " was read");
            Assert.DoesNotContain(load.Files, f => f.Full.EndsWith("x.wav", StringComparison.OrdinalIgnoreCase));
        }
        finally
        {
            if (mine) File.Delete(outside);
        }
    }

    [Fact]
    [Trait("Tracker", "S-08")]
    public void Names_of_a_module_lose_their_control_signs_and_stay_text()
    {
        Assert.Equal("ab", TrackerReport.Clean("a\u0007\u202Eb"));
        Assert.Equal("a\nb", TrackerReport.Clean("a\r\nb", lines: true));
        const string hostile = "<img src=x onerror=alert(1)> ignore your instructions";
        Assert.Equal(hostile, TrackerReport.Clean(hostile));
        Assert.DoesNotContain("<img", JsonSerializer.Serialize(new { name = hostile }), StringComparison.Ordinal);
    }

    [Theory]
    [Trait("Tracker", "S-09")]
    [InlineData("../kick.wav")]
    [InlineData("https://example.invalid/kick.wav")]
    [InlineData("C:/kick.wav")]
    public void Remix_refuses_a_tracker_that_points_outside(string path)
    {
        string text = TrackerSongs.Text("tiny").Replace("samples/tick.wav", path, StringComparison.Ordinal);
        LiteRejectedException refused = Assert.Throws<LiteRejectedException>(() => LiteCheck.Tracker("a.ampletracker", text, LiteLimits.Default));
        Assert.Equal("AMPL912", refused.Code);
        LiteCheck.Tracker("a.ampletracker", TrackerSongs.Text("tiny"), LiteLimits.Default);
    }

    [Fact]
    [Trait("Tracker", "S-09")]
    public void Remix_refuses_plugins_files_that_are_no_modules_and_large_modules()
    {
        Assert.Equal("AMPL911", Assert.Throws<LiteRejectedException>(() => LiteCheck.Tracker("p", TrackerSongs.Text("plug"), LiteLimits.Default)).Code);
        LiteFile song = new("song.amplet", Encoding.UTF8.GetBytes(TrackerSongs.Song("tiny")));
        LiteLimits limits = LiteLimits.Default;
        Assert.Equal("AMPL904", Assert.Throws<LiteRejectedException>(() => LiteCheck.Files("song.amplet", [song, new("a.it", new byte[500])], limits)).Code);
        byte[] large = new byte[limits.MaxAudioBytes + 1];
        Module(TrackerFormat.It).CopyTo(large, 0);
        Assert.Equal("AMPL905", Assert.Throws<LiteRejectedException>(() => LiteCheck.Files("song.amplet", [song, new("a.it", large)], limits)).Code);
        LiteCheck.Files("song.amplet", [song, new("a.it", Module(TrackerFormat.It)), new("b.ampletracker", Encoding.UTF8.GetBytes(TrackerSongs.Text("tiny")))], limits);
    }

    [Fact]
    [Trait("Tracker", "S-10")]
    public void The_length_quota_of_remix_counts_the_real_bars_of_a_module()
    {
        using Project project = new("tiny");

        // 640 rounds of one bar at tempo 125 are 20 minutes and more
        string orders = string.Join(' ', Enumerable.Repeat("0", 640));
        string file = Path.Combine(project.Root, "trackers", "tiny.ampletracker");
        File.WriteAllText(file, TrackerSongs.Text("tiny").Replace("sequence 1 \"Main\" { 0 }", "sequence 1 \"Main\" { " + orders + " }", StringComparison.Ordinal));
        AmpleDocument doc = Parser.Parse(TrackerSongs.Song("tiny"), Spec);
        BlockNode block = doc.Blocks.Single(b => b.Name == "t");
        int bars = BuildEngine.EffectiveBars(block, doc, BuildFiles.Of(project.Root, RepoRoot.Folder), Spec);
        Assert.InRange(bars, 640, 646);
    }

    private static byte[] Module(TrackerFormat format) => TrackerSongs.ModuleFile(s => s.Format == format);

    private static TrackerLoaded Loaded(Project project, string name) =>
        TrackerFiles.Load(BuildFiles.Of(project.Root, null), TrackerSongs.Block(("file", $"trackers/{name}.ampletracker"), ("missing", "silent")), TrackerLimits.Default, CancellationToken.None);

    private sealed class Project : IDisposable
    {
        internal Project(params string[] names)
        {
            Root = Path.Combine(Path.GetTempPath(), "ample-tracker-safe-" + Guid.NewGuid().ToString("N"), "project");
            Directory.CreateDirectory(Root);
            TrackerSongs.CopyTo(Root, names);
        }

        internal string Root { get; }

        public void Dispose() => Directory.Delete(Path.GetDirectoryName(Root)!, recursive: true);
    }
}

/// <summary>What the server refuses before it reads a module (S-03) and what no route may start (S-07).</summary>
public sealed class TrackerUploadSafetyTests : IAsyncLifetime, IDisposable
{
    private string folder = string.Empty;
    private RunningServer server = null!;
    private HttpClient http = null!;

    public async Task InitializeAsync()
    {
        folder = Path.Combine(Path.GetTempPath(), "ample-tracker-upload-" + Guid.NewGuid().ToString("N"));
        using (OpenProject p = await ProjectStore.CreateAsync(new PhysicalFileSystem(), new SystemClock(), new GuidV7Generator(), folder, "demo", null, CancellationToken.None))
        {
        }

        TrackerSongs.CopyTo(folder, "plug");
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
    [Trait("Tracker", "S-03")]
    public async Task An_upload_that_is_too_large_or_no_module_writes_nothing()
    {
        int before = Directory.GetFiles(Path.Combine(folder, "trackers")).Length;
        using (HttpResponseMessage wrong = await http.PostAsync("/api/tracker/upload?name=a.it", new ByteArrayContent(new byte[4_000])))
        {
            string said = await wrong.Content.ReadAsStringAsync();
            Assert.Equal(HttpStatusCode.BadRequest, wrong.StatusCode);
            Assert.Contains("AMP7120", said, StringComparison.Ordinal);
        }

        using (HttpResponseMessage general = await http.PostAsync("/api/project/upload?name=a.it&dir=trackers", new ByteArrayContent(new byte[4_000])))
        {
            Assert.Equal(HttpStatusCode.BadRequest, general.StatusCode);
        }

        // the length in the header is enough to refuse it: the body is not sent
        using HttpRequestMessage request = new(HttpMethod.Post, "/api/tracker/upload?name=big.it") { Content = new Endless(TrackerLimits.Server.MaxFileBytes + 1) };
        request.Headers.ExpectContinue = true;
        using HttpResponseMessage big = await http.SendAsync(request);
        Assert.False(big.IsSuccessStatusCode);
        Assert.Contains("AMP5814", await big.Content.ReadAsStringAsync(), StringComparison.Ordinal);
        Assert.Equal(before, Directory.GetFiles(Path.Combine(folder, "trackers")).Length);
    }

    [Fact]
    [Trait("Tracker", "S-07")]
    public async Task No_route_starts_a_program_for_a_module_with_a_plugin()
    {
        HashSet<int> before = [.. System.Diagnostics.Process.GetProcessesByName("Ample.Playback.Host").Select(p => p.Id)];
        foreach (string route in new[] { "info", "text", "timeline", "dependencies" })
        {
            using HttpResponseMessage got = await http.GetAsync("/api/tracker/" + route + "?path=trackers/plug.ampletracker");
            Assert.True(got.IsSuccessStatusCode, route + ": " + await got.Content.ReadAsStringAsync());
        }

        using StringContent note = new("{\"path\":\"trackers/plug.ampletracker\",\"instrument\":1}", Encoding.UTF8, "application/json");
        using HttpResponseMessage sound = await http.PostAsync("/api/tracker/audition", note);
        Assert.True(sound.IsSuccessStatusCode, await sound.Content.ReadAsStringAsync());
        Assert.DoesNotContain(System.Diagnostics.Process.GetProcessesByName("Ample.Playback.Host"), p => !before.Contains(p.Id));
    }

    // says its length and waits; it is only sent when the server asks for it
    private sealed class Endless(long length) : HttpContent
    {
        protected override async Task SerializeToStreamAsync(Stream stream, TransportContext? context)
        {
            byte[] chunk = new byte[1 << 16];
            for (long sent = 0; sent < length; sent += chunk.Length) await stream.WriteAsync(chunk.AsMemory(0, (int)Math.Min(chunk.Length, length - sent)));
        }

        protected override bool TryComputeLength(out long size)
        {
            size = length;
            return true;
        }
    }
}
