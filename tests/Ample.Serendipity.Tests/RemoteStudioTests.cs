using System.IO;
using System.Net;
using System.Net.Http;
using System.Security.Cryptography;
using System.Text;
using Ample.Language;
using Ample.Serendipity.Playback;
using Ample.Serendipity.Remote;
using Ample.Server;
using Ample.VisualStudio.Remote;

namespace Ample.Serendipity.Tests;

/// <summary>
/// W41 (Z95, Z96): the native Studio connected to a remote AMPLE. The server runs in this process (a free loopback port, its own project and library home,
/// no hub); nothing of the person's AMPLE, no tunnel and no ssh. Connecting, the ping that ends Stale, a song of the server opened, edited and saved
/// through its document API, a component of the server's project, the path rules of the mirror and the total limit of the take cache.
/// </summary>
public sealed class RemoteStudioTests : IAsyncLifetime, IDisposable
{
    private const string Song = "composition \"remote\" { ample 1  tempo 120  master-seed 7 }\n\n"
        + "midi-clip theme at 1 for 2 {\n  notes 1:0:1:48:110 1:1:1:55:100 1:2:1:60:100 1:3:1:64:90 2:0:2:41:120 2:2:1:67:100\n}\n\n"
        + "synth lead {\n  from theme.notes -> notes\n}\n\n"
        + "pitch back {\n  semitones auto(1:0, 2:30)\n  from lead.audio -> audio\n}\n\n"
        + "volume backlevel {\n  gain -3\n  from back.audio -> audio\n}\n\n";

    // a component of the server's project (the one of the web spec components-ui, shortened)
    private const string Component = "/** Copies. */\ncomponent koda.notes.copies version 1.0.0 current {\n  id \"demo.koda.notes.copies\"\n"
        + "  input source: Notes\n  #[MinValue(1), MaxValue(16)]\n  property copies: Int = 3\n  output notes: Notes\n"
        + "  process {\n    for i in 0..copies {\n      emit source |> shift(i * 1bar)\n    }\n  }\n}\n";

    private const string ComponentSong = "composition \"parts\" { ample 1  tempo 100  master-seed 1 }\nimport \"components/copies.amplec\"\n"
        + "midi-clip melody at 1 for 1 {\n  notes 1:0:1:60:100\n}\nkoda.notes.copies echo at 2 for 3 {\n  from melody.notes -> source\n}\n";

    private readonly string folder = Path.Combine(Path.GetTempPath(), "ample-remote-studio-" + Guid.NewGuid().ToString("N"));
    private readonly Recorder recorder = new() { InnerHandler = new HttpClientHandler { AllowAutoRedirect = false } };
    private string remoteRoot = string.Empty;
    private StudioSession? local;
    private RunningServer? server;
    private int port;
    private string token = string.Empty;

    public async Task InitializeAsync()
    {
        local = await StudioSession.OpenAsync(Path.Combine(folder, "local"), RepoRoot());
        remoteRoot = Path.Combine(folder, "server");
        Directory.CreateDirectory(remoteRoot);
        using (await Ample.Storage.Projects.ProjectStore.CreateAsync(
            new Ample.Audio.IO.PhysicalFileSystem(), new Ample.Audio.IO.SystemClock(), new Ample.Audio.IO.GuidV7Generator(), remoteRoot, "remote", null, CancellationToken.None))
        {
        }

        File.WriteAllText(Path.Combine(remoteRoot, "remote.amplet"), Song);
        Directory.CreateDirectory(Path.Combine(remoteRoot, "components"));
        File.WriteAllText(Path.Combine(remoteRoot, "components", "copies.amplec"), Component);
        File.WriteAllText(Path.Combine(remoteRoot, "parts.amplet"), ComponentSong);
        server = await StartAsync(0, null);
        port = new Uri(server.Url).Port;
        token = server.Token;
    }

    public async Task DisposeAsync()
    {
        local?.Dispose();
        if (server is not null) await server.DisposeAsync();
        try
        {
            Directory.Delete(folder, recursive: true);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            // a file the server still holds; the temp folder is cleaned later
        }
    }

    public void Dispose() => recorder.Dispose();

    [Fact]
    public async Task Connecting_opens_a_song_of_the_server_in_the_mirror_and_disconnecting_stops_the_ping()
    {
        RemoteFuseProject remote = Remote();
        Assert.True(await remote.PingAsync());
        Assert.Contains("components/copies.amplec", await remote.Documents.FetchComponentsAsync());
        IReadOnlyList<string> songs = await remote.Documents.SongsAsync();
        Assert.Contains("parts.amplet", songs);
        Assert.Contains("remote.amplet", songs);
        (string full, string text) = await remote.Documents.OpenAsync("remote.amplet");
        Assert.Equal(Song, text);
        Assert.Equal(Path.Combine(remote.ProjectRoot, "remote.amplet"), full);
        Assert.Equal(Song, File.ReadAllText(full));

        // the mirror opens as a project of the Studio; the live chain builds on the server
        using StudioSession mirror = await StudioSession.OpenAsync(remote.ProjectRoot, RepoRoot());
        Assert.Equal(remote.ProjectRoot, mirror.ProjectRoot);
        Assert.Contains(recorder.Calls, c => c.Uri.EndsWith("/api/ping", StringComparison.Ordinal));
        Assert.All(recorder.Calls, c => Assert.DoesNotContain(token, c.Uri, StringComparison.Ordinal));

        remote.StartWatch(TimeSpan.FromMilliseconds(30));
        Assert.True(SpinWait.SpinUntil(() => Pings() >= 3, 10000), "the background ping did not run");
        remote.Dispose();   // disconnect
        // the loop has ended once no ping can follow: wait for that, not for a time in which a hung timer would pass too
        await remote.WatchLoop.WaitAsync(TimeSpan.FromSeconds(10));   // a TimeoutException fails the test: the loop did not end on disconnect
        int after = Pings();
        Assert.True(remote.WatchLoop.IsCompleted);
        Assert.Equal(after, Pings());
    }

    [Fact]
    public async Task While_the_server_is_down_the_takes_are_stale_and_when_it_returns_the_ping_ends_it()
    {
        using RemoteFuseProject remote = Remote();
        int[] before = await PlayAsync(remote, "backlevel");
        List<bool> said = [];
        List<string> logged = [];
        remote.ReachableChanged += r =>
        {
            lock (said) said.Add(r);
        };
        remote.Logged += line =>
        {
            lock (logged) logged.Add(line);
        };
        remote.StartWatch(TimeSpan.FromMilliseconds(40));
        await server!.DisposeAsync();
        server = null;

        // the ping finds it gone: every block that was built is Stale, the board shows STALE, the chain plays the takes it had
        Assert.True(SpinWait.SpinUntil(() => !remote.Reachable, 15000), "the ping did not see the server go");
        Assert.Contains("back", remote.StaleBlocks);
        Dictionary<string, FuseKind> states = new(StringComparer.Ordinal) { ["back"] = FuseKind.Cached, ["backlevel"] = FuseKind.Realtime };
        Assert.Equal(FuseKind.Stale, FuseChainHost.OfflineStates(new(states), remote.StaleBlocks)["back"]);
        Assert.Equal(before, await PlayAsync(remote, "backlevel"));

        // the server comes back on the same address: the ping says so once, by itself, and the tree made again is LIVE (no block Stale)
        server = await StartAsync(port, token);
        Assert.True(SpinWait.SpinUntil(() => remote.Reachable, 15000), "the ping did not see the server return");
        lock (said) Assert.Equal([false, true], said);
        lock (logged)
        {
            Assert.Equal(2, logged.Count);
            Assert.Contains("answers again", logged[1], StringComparison.Ordinal);
        }

        Assert.Equal(before, await PlayAsync(remote, "backlevel"));   // what the host does on ServerReachable(true)
        Assert.Empty(remote.StaleBlocks);
        Assert.Equal(FuseKind.Cached, FuseChainHost.OfflineStates(new(states), remote.StaleBlocks)["back"]);
        // no more lines while it stays up: three more pings of the loop have answered (rounds, not a time)
        int rounds = remote.PingRounds;
        Assert.True(SpinWait.SpinUntil(() => remote.PingRounds >= rounds + 3, 15000), "the ping loop did not go on");
        lock (said) Assert.Equal(2, said.Count);
    }

    [Fact]
    public async Task A_song_of_the_server_is_edited_and_saved_through_its_document_api()
    {
        using RemoteFuseProject remote = Remote();
        (string full, _) = await remote.Documents.OpenAsync("remote.amplet");
        using StudioSession mirror = await StudioSession.OpenAsync(remote.ProjectRoot, RepoRoot());
        mirror.Upstream = async (path, text, ct) => _ = await remote.Documents.SaveAsync(path, text, ct);

        string edited = Song.Replace("gain -3", "gain -6", StringComparison.Ordinal);
        await mirror.SaveFileAsync(full, edited);
        Assert.Equal(edited, File.ReadAllText(full));
        Assert.Equal(edited, File.ReadAllText(Path.Combine(remoteRoot, "remote.amplet")));   // written on the server, through its command bus
        string twice = edited.Replace("gain -6", "gain -9", StringComparison.Ordinal);
        await mirror.SaveFileAsync(full, twice);   // the version it was saved at is the base of the next save
        Assert.Equal(twice, File.ReadAllText(Path.Combine(remoteRoot, "remote.amplet")));

        // another client changed the song on the server meanwhile: the server refuses the save at the old version, nothing is overwritten
        using RemoteFuseProject other = Remote();
        (string otherFull, _) = await other.Documents.OpenAsync("remote.amplet");
        Assert.True(await other.Documents.SaveAsync(otherFull, twice + "\n"));
        await Assert.ThrowsAsync<RemoteRequestException>(() => mirror.SaveFileAsync(full, twice + "// mine\n"));
        Assert.Equal(twice + "\n", File.ReadAllText(Path.Combine(remoteRoot, "remote.amplet")));

        // a file outside the mirror is not the server's: nothing is sent
        int calls = recorder.Calls.Count;
        Assert.False(await remote.Documents.SaveAsync(Path.Combine(folder, "elsewhere.amplet"), "x"));
        Assert.Equal(calls, recorder.Calls.Count);
    }

    [Fact]
    public async Task A_component_of_the_server_project_parses_here_after_it_was_fetched()
    {
        using RemoteFuseProject remote = Remote();
        Assert.Contains(remote.Parse(ComponentSong).Diagnostics, d => d.Severity == Severity.Error);   // unknown here before the fetch
        _ = await remote.Documents.FetchComponentsAsync();
        Assert.Equal(Component, File.ReadAllText(Path.Combine(remote.ProjectRoot, "components", "copies.amplec")));
        AmpleDocument parsed = remote.Parse(ComponentSong);
        Assert.DoesNotContain(parsed.Diagnostics, d => d.Severity == Severity.Error);
        Assert.Equal("koda.notes.copies", parsed.Blocks.Single(b => b.Name == "echo").Type);
    }

    [Fact]
    public async Task The_rules_of_the_server_project_hold_here_after_they_were_fetched()
    {
        static IEnumerable<(int, string, string)> Of(AmpleDocument d) => d.Diagnostics.Select(x => (x.Line, x.Code, x.Message));
        Ample.Testing.RuledProject.WriteSettings(remoteRoot, Ample.Testing.RuledProject.Rules);
        using RemoteFuseProject remote = Remote();
        Assert.NotEmpty(Ample.Testing.RuledProject.Missing(Of(remote.Parse(Ample.Testing.RuledProject.Song))));
        await remote.Documents.FetchSettingsAsync();
        Assert.Empty(Ample.Testing.RuledProject.Missing(Of(remote.Parse(Ample.Testing.RuledProject.Song))));

        Ample.Testing.RuledProject.WriteSettings(remoteRoot, string.Empty);   // the server lets go of a rule: so does the mirror at the next connection
        await remote.Documents.FetchSettingsAsync();
        Assert.Equal(Ample.Testing.RuledProject.Problems.Count, Ample.Testing.RuledProject.Missing(Of(remote.Parse(Ample.Testing.RuledProject.Song))).Count);
    }

    [Fact]
    public async Task The_notes_of_a_remote_data_build_come_with_the_bars_of_the_song()
    {
        using RemoteFuseProject remote = Remote();
        (byte[]? data, int bars, string why) = await remote.BuildBlockDataAsync("remote.amplet", Song, "theme", "notes");
        Assert.True(data is not null, why);
        (byte[]? localData, int localBars, _) = await local!.BuildBlockDataAsync(local.FirstSong, Song, "theme", "notes");
        Assert.Equal(localData, data);
        Assert.True(localBars > 0);
        Assert.Equal(localBars, bars);

        await server!.DisposeAsync();
        server = null;
        (byte[]? old, int oldBars, _) = await remote.BuildBlockDataAsync("remote.amplet", Song, "theme", "notes");
        Assert.Equal(data, old);
        Assert.Equal(bars, oldBars);   // the bars it had, with the notes it had
    }

    [Theory]
    [InlineData("../x.amplec")]
    [InlineData("a/../../x.amplec")]
    [InlineData("a/../x.amplec")]
    [InlineData("./x.amplec")]
    [InlineData("/etc/x.amplec")]
    [InlineData("C:/x.amplec")]
    [InlineData("C:x.amplec")]
    [InlineData("\\\\host\\share\\x.amplec")]
    [InlineData("a\\..\\..\\x.amplec")]
    [InlineData(".ample/x.amplec")]
    [InlineData(".AMPLE/x.amplec")]
    [InlineData(".ample./x.amplec")]
    [InlineData("AMPLE~1/x.amplec")]
    [InlineData("%2e%2e/x.amplec")]
    [InlineData("a//x.amplec")]
    [InlineData("con.amplec")]
    [InlineData("a/nul/x.amplec")]
    [InlineData("")]
    [InlineData("x.amplec\n")]
    public void A_path_the_server_names_outside_the_mirror_is_refused(string relative)
    {
        string root = Path.Combine(folder, "mirror-rules");
        Assert.Throws<InvalidDataException>(() => RemoteDocuments.LocalPath(root, relative));
    }

    [Fact]
    public void A_path_inside_the_mirror_is_taken_and_a_link_that_leads_out_is_not()
    {
        string root = Path.Combine(folder, "mirror-links");
        Directory.CreateDirectory(root);
        Assert.Throws<InvalidDataException>(() => RemoteDocuments.LocalPath(root, ".ample/source-control.json"));   // a server never says whether it is on
        Assert.Equal(Path.Combine(root, "components", "a.amplec"), RemoteDocuments.LocalPath(root, "components/a.amplec"));
        string outside = Path.Combine(folder, "outside");
        Directory.CreateDirectory(outside);
        Assert.True(Ample.Audio.IO.Junction.TryCreate(Path.Combine(root, "linked"), outside));
        Assert.Throws<InvalidDataException>(() => RemoteDocuments.LocalPath(root, "linked/a.amplec"));
    }

    [Fact]
    public async Task A_server_that_names_a_path_out_of_the_mirror_gets_nothing_written()
    {
        string outside = Path.Combine(folder, "evil.amplec");
        Fake fake = new(path => path switch
        {
            "/api/ping" => "{\"ok\":true}",
            "/api/components/files" => "[{\"file\":\"../evil.amplec\"},{\"file\":\"..\\\\evil.amplec\"},{\"file\":\".ample/x.amplec\"},{\"file\":\"ok.amplec\"}]",
            "/api/docs" => "[\"../evil.amplet\",\"C:/evil.amplet\",\"good.amplet\"]",
            _ => "{\"path\":\"x\",\"text\":\"component text\"}",
        });
        RemoteStudioSettings settings = new() { Url = "http://127.0.0.1:9" };
        using RemoteFuseProject remote = new(new RemoteClient(settings.ToOptions(() => "a-token"), fake), local!.Spec, Path.Combine(folder, "cache-evil"));
        Assert.Equal(["ok.amplec"], await remote.Documents.FetchComponentsAsync());
        Assert.Equal(["good.amplet"], await remote.Documents.SongsAsync());
        Assert.False(File.Exists(outside));
        Assert.DoesNotContain(fake.Paths, p => p.Contains("evil", StringComparison.Ordinal));   // never even asked for
        await Assert.ThrowsAsync<InvalidDataException>(() => remote.Documents.OpenAsync("../evil.amplet"));
        fake.Dispose();
    }

    [Fact]
    public async Task The_cache_never_holds_more_than_its_total_limit_and_the_takes_used_longest_ago_go_first()
    {
        RemoteTakeCache cache = new(Path.Combine(folder, "cache-limit"), maxBytes: 100, maxTotalBytes: 250);
        string a = await StoreAsync(cache, 1), b = await StoreAsync(cache, 2);
        Assert.True(cache.Has(a));   // a is used, so b is the one used longest ago
        using (Stream played = cache.Open(a)) Assert.Equal(100, played.Length);
        string c = await StoreAsync(cache, 3);
        Assert.True(cache.Has(a));
        Assert.False(cache.Has(b));
        Assert.True(cache.Has(c));
        Assert.True(cache.UsedBytes <= 250);

        // a server that answers every build with new takes: the folder never holds more than the limit
        for (int i = 10; i < 60; i++)
        {
            _ = await StoreAsync(cache, i);
            Assert.True(OnDisk(cache) <= 250, "the cache went over its limit");
        }

        // a take that does not fit even in an empty cache is not kept
        RemoteTakeCache small = new(Path.Combine(folder, "cache-small"), maxBytes: 1000, maxTotalBytes: 50);
        await Assert.ThrowsAsync<InvalidDataException>(() => StoreAsync(small, 99));
        Assert.Equal(0, OnDisk(small));
        Assert.Empty(Directory.GetFiles(small.Folder, "*.part"));

        // a lower limit when the Studio connects again takes effect at once
        RemoteTakeCache again = new(cache.Folder, maxBytes: 100, maxTotalBytes: 120);
        Assert.True(OnDisk(again) <= 120);
        Assert.Equal(OnDisk(again), again.UsedBytes);
    }

    [Fact]
    public async Task Parallel_downloads_are_counted_before_they_are_written()
    {
        RemoteTakeCache cache = new(Path.Combine(folder, "cache-parallel"), maxBytes: 100, maxTotalBytes: 250);
        long most = 0;
        using CancellationTokenSource stop = new();
        Task watcher = Task.Run(() =>
        {
            while (!stop.IsCancellationRequested)
            {
                most = Math.Max(most, OnDisk(cache, withParts: true));
            }
        });
        await Task.WhenAll(Enumerable.Range(100, 16).Select(i => Task.Run(async () =>
        {
            try
            {
                _ = await StoreAsync(cache, i, slow: true);
            }
            catch (InvalidDataException)
            {
                // it did not fit while the others were on their way
            }
        })));
        await stop.CancelAsync();
        await watcher;
        Assert.True(most <= 250, $"the folder held {most} bytes at one moment");
        Assert.True(cache.UsedBytes <= 250);
    }

    private int Pings()
    {
        lock (recorder.Calls) return recorder.Calls.Count(c => c.Uri.EndsWith("/api/ping", StringComparison.Ordinal));
    }

    private static async Task<string> StoreAsync(RemoteTakeCache cache, int seed, bool slow = false)
    {
        byte[] bytes = new byte[seed == 99 ? 60 : 100];
        new Random(seed).NextBytes(bytes);
        string id = "sha256:" + Convert.ToHexStringLower(SHA256.HashData(bytes));
        await cache.StoreAsync(id, slow ? new Trickle(bytes) : new MemoryStream(bytes), CancellationToken.None);
        return id;
    }

    private static long OnDisk(RemoteTakeCache cache, bool withParts = false)
    {
        long total = 0;
        foreach (string file in Directory.GetFiles(cache.Folder, "*", SearchOption.AllDirectories))
        {
            if (!withParts && file.EndsWith(".part", StringComparison.Ordinal)) continue;
            try
            {
                total += new FileInfo(file).Length;
            }
            catch (IOException)
            {
                // removed while counted
            }
        }

        return total;
    }

    private Task<RunningServer> StartAsync(int at, string? with) =>
        AmpleServer.StartAsync(new ServerOptions(remoteRoot, RepoRoot(), Port: at, Token: with, LibraryHome: Path.Combine(folder, "home")) { NoHub = true });

    private RemoteFuseProject Remote()
    {
        RemoteStudioSettings settings = new() { Url = "http://127.0.0.1:" + port };
        RemoteOptions options = settings.ToOptions(() => token);
        options.Backoff = [TimeSpan.FromMilliseconds(5)];
        return new RemoteFuseProject(new RemoteClient(options, recorder), local!.Spec, Path.Combine(folder, "cache-" + Guid.NewGuid().ToString("N")));
    }

    // the chain of a block, built through the project, pulled for a second at the song's rate
    private static async Task<int[]> PlayAsync(RemoteFuseProject project, string target)
    {
        AmpleDocument parsed = project.Parse(Song);
        FusePlan plan = FusePlan.For(parsed, project.Spec, target)!;
        List<Stream> opened = [];
        Dictionary<string, string> toTake = new(StringComparer.Ordinal);
        FuseChainVoice voice = (await FuseChainHost.SubVoiceAsync(project, "remote.amplet", Song, parsed, plan, 44100, 2, opened, toTake))!;
        Assert.NotNull(voice);
        try
        {
            int[] all = new int[44100 * 2];
            int at = 0;
            while (at < all.Length)
            {
                Assert.True(SpinWait.SpinUntil(voice.Ready, 10000), "the takes of the tree did not read ahead");
                // no more than there is: this reads faster than a sound card, and what is not read ahead yet would be silence
                int n = voice.Pull(all.AsSpan(at), Math.Min(Math.Min(480, voice.Input.Contiguous()), (all.Length - at) / 2));
                Assert.True(n > 0);
                at += n * 2;
            }

            return all;
        }
        finally
        {
            voice.RetireAll();
            foreach (Stream stream in opened) stream.Dispose();
        }
    }

    private static string RepoRoot()
    {
        return global::Ample.Testing.RepoRoot.Folder;
    }

    private sealed record Call(string Uri, string? Token);

    // every request the client sends: where to and the token header
    private sealed class Recorder : DelegatingHandler
    {
        public List<Call> Calls { get; } = [];

        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            lock (Calls)
            {
                Calls.Add(new Call(request.RequestUri!.ToString(), request.Headers.TryGetValues("X-Ample-Token", out IEnumerable<string>? t) ? t.First() : null));
            }

            return base.SendAsync(request, cancellationToken);
        }
    }

    // a server that answers what the test says, by path
    private sealed class Fake(Func<string, string> answer) : HttpMessageHandler
    {
        public List<string> Paths { get; } = [];

        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            string path = request.RequestUri!.PathAndQuery;
            lock (Paths) Paths.Add(Uri.UnescapeDataString(path));
            return Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent(answer(request.RequestUri.AbsolutePath), Encoding.UTF8, "application/json") });
        }
    }

    // bytes that come slowly, so parallel downloads are on their way at the same time
    private sealed class Trickle(byte[] bytes) : Stream
    {
        private int at;

        public override bool CanRead => true;

        public override bool CanSeek => false;

        public override bool CanWrite => false;

        public override long Length => bytes.Length;

        public override long Position
        {
            get => at;
            set => throw new NotSupportedException();
        }

        public override void Flush()
        {
        }

        public override int Read(byte[] buffer, int offset, int count) => ReadAsync(buffer.AsMemory(offset, count)).AsTask().GetAwaiter().GetResult();

        public override async ValueTask<int> ReadAsync(Memory<byte> buffer, CancellationToken cancellationToken = default)
        {
            await Task.Delay(5, cancellationToken);
            int n = Math.Min(Math.Min(10, buffer.Length), bytes.Length - at);
            bytes.AsMemory(at, n).CopyTo(buffer);
            at += n;
            return n;
        }

        public override long Seek(long offset, SeekOrigin origin) => throw new NotSupportedException();

        public override void SetLength(long value) => throw new NotSupportedException();

        public override void Write(byte[] buffer, int offset, int count) => throw new NotSupportedException();
    }
}
