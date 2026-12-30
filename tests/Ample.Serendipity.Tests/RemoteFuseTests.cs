using System.IO;
using System.Net.Http;
using System.Security.Cryptography;
using System.Text;
using Ample.Language;
using Ample.Serendipity.Playback;
using Ample.Serendipity.Remote;
using Ample.Server;
using Ample.Storage.Takes;
using Ample.VisualStudio.Remote;

namespace Ample.Serendipity.Tests;

/// <summary>
/// W41: a Fuse chain of the native Studio fed by a remote AMPLE. The server runs in this process (a test server on a free loopback port, its own
/// project and library home, so nothing of the person's AMPLE is touched); the chain made from its takes must give the same samples as the chain made
/// from the takes of a local project, and turn Stale when the server goes away.
/// </summary>
public sealed class RemoteFuseTests : IAsyncLifetime, IDisposable
{
    private const string Song = "composition \"remote\" { ample 1  tempo 120  master-seed 7 }\n\n"
        + "midi-clip theme at 1 for 2 {\n  notes 1:0:1:48:110 1:1:1:55:100 1:2:1:60:100 1:3:1:64:90 2:0:2:41:120 2:2:1:67:100\n}\n\n"
        + "synth lead {\n  from theme.notes -> notes\n}\n\n"
        + "eq tone {\n  low 4\n  from lead.audio -> audio\n}\n\n"
        + "volume level {\n  gain -2\n  from tone.audio -> audio\n}\n\n"
        + "pitch back {\n  semitones auto(1:0, 2:30)\n  from lead.audio -> audio\n}\n\n"
        + "volume backlevel {\n  gain -3\n  from back.audio -> audio\n}\n\n";

    private readonly string folder = Path.Combine(Path.GetTempPath(), "ample-remote-fuse-" + Guid.NewGuid().ToString("N"));
    private StudioSession? local;
    private RunningServer? server;
    private readonly Recorder recorder = new() { InnerHandler = new HttpClientHandler { AllowAutoRedirect = false } };

    public async Task InitializeAsync()
    {
        local = await StudioSession.OpenAsync(Path.Combine(folder, "local"), RepoRoot());
        string remoteRoot = Path.Combine(folder, "server");
        Directory.CreateDirectory(remoteRoot);
        using (await Ample.Storage.Projects.ProjectStore.CreateAsync(
            new Ample.Audio.IO.PhysicalFileSystem(), new Ample.Audio.IO.SystemClock(), new Ample.Audio.IO.GuidV7Generator(), remoteRoot, "remote", null, CancellationToken.None))
        {
        }

        server = await AmpleServer.StartAsync(new ServerOptions(remoteRoot, RepoRoot(), LibraryHome: Path.Combine(folder, "home")) { NoHub = true });
    }

    public async Task DisposeAsync()
    {
        local?.Dispose();
        if (server is not null) await server.DisposeAsync();
        try
        {
            Directory.Delete(folder, recursive: true);
        }
        catch (IOException)
        {
            // a file the server still holds; the temp folder is cleaned later
        }
    }

    public void Dispose() => recorder.Dispose();

    [Fact]
    public async Task A_chain_from_remote_takes_plays_the_same_samples_as_from_local_takes()
    {
        using RemoteFuseProject remote = Remote();
        foreach (string target in new[] { "level", "backlevel" })
        {
            int[] fromLocal = await PlayAsync(local!, target);
            int[] fromRemote = await PlayAsync(remote, target);
            Assert.Contains(fromLocal, s => s != 0);
            Assert.Equal(fromLocal, fromRemote);
        }

        // level: the synth plays live from the notes the server made (the notes data); backlevel: a pitch this far has no live form, so its take was downloaded
        Assert.Equal("lead", FusePlan.For(remote.Parse(Song), remote.Spec, "level")!.Source);
        Assert.Equal("back", FusePlan.For(remote.Parse(Song), remote.Spec, "backlevel")!.Source);
        Assert.True(remote.Reachable);
        Assert.Empty(remote.StaleBlocks);
    }

    [Fact]
    public async Task The_token_travels_in_a_header_never_in_an_address()
    {
        using RemoteFuseProject remote = Remote();
        _ = await PlayAsync(remote, "backlevel");
        Assert.NotEmpty(recorder.Calls);
        Assert.All(recorder.Calls, c => Assert.DoesNotContain(server!.Token, c.Uri, StringComparison.Ordinal));
        Assert.All(recorder.Calls, c => Assert.Equal(server!.Token, c.Token));
        Assert.Contains(recorder.Calls, c => c.Uri.Contains("/api/data/sha256%3A", StringComparison.Ordinal));
    }

    [Fact]
    public async Task A_take_is_downloaded_once_and_kept_by_its_data_id()
    {
        using RemoteFuseProject remote = Remote();
        _ = await PlayAsync(remote, "backlevel");
        int downloads = recorder.Calls.Count(c => c.Uri.Contains("/api/data/", StringComparison.Ordinal));
        _ = await PlayAsync(remote, "backlevel");
        Assert.Equal(downloads, recorder.Calls.Count(c => c.Uri.Contains("/api/data/", StringComparison.Ordinal)));
        (WaveSource? sound, _) = await remote.BuildBlockAsync("song.amplet", Song, "back");
        Assert.True(remote.Cache.Has(sound!.DataId));
        using Stream kept = remote.OpenBlockSound(sound, CancellationToken.None);
        Assert.Equal(sound.DataId, "sha256:" + Convert.ToHexStringLower(SHA256.HashData(kept)));
    }

    [Fact]
    public async Task When_the_server_goes_away_the_chain_plays_the_takes_it_had_and_they_are_stale()
    {
        using RemoteFuseProject remote = Remote();
        int[] before = await PlayAsync(remote, "backlevel");
        int[] notesBefore = await PlayAsync(remote, "level");
        List<bool> said = [];
        remote.ReachableChanged += said.Add;
        await server!.DisposeAsync();
        server = null;

        int[] after = await PlayAsync(remote, "backlevel");
        Assert.Equal(before, after);
        Assert.False(remote.Reachable);
        Assert.False(Assert.Single(said));
        Assert.Contains("back", remote.StaleBlocks);
        Assert.Equal(notesBefore, await PlayAsync(remote, "level"));   // the notes the synth had last
        Assert.Contains("theme", remote.StaleBlocks);

        Dictionary<string, FuseKind> states = new(StringComparer.Ordinal) { ["back"] = FuseKind.Cached, ["backlevel"] = FuseKind.Realtime };
        Dictionary<string, FuseKind> marked = FuseChainHost.OfflineStates(states, remote.StaleBlocks);
        Assert.Equal(FuseKind.Stale, marked["back"]);
        Assert.Equal(FuseKind.Realtime, marked["backlevel"]);

        // a block that was never built here has nothing to play
        (WaveSource? none, string why) = await remote.BuildBlockAsync("song.amplet", Song, "tone");
        Assert.Null(none);
        Assert.Contains("cannot be reached", why, StringComparison.Ordinal);
    }

    [Fact]
    public async Task A_block_with_an_error_says_what_the_server_said_and_is_not_stale()
    {
        using RemoteFuseProject remote = Remote();
        (WaveSource? none, string why) = await remote.BuildBlockAsync("song.amplet", Song + "volume broken {\n  gain\n}\n", "level");
        Assert.Null(none);
        Assert.Contains("could not be built on the server", why, StringComparison.Ordinal);
        Assert.True(remote.Reachable);
        Assert.Empty(remote.StaleBlocks);
    }

    [Fact]
    public async Task Plain_http_to_another_machine_is_refused_before_anything_is_sent()
    {
        Recorder none = new() { InnerHandler = new HttpClientHandler() };
        RemoteStudioSettings settings = new() { Url = "http://ample.example.org" };
        using RemoteFuseProject remote = new(new RemoteClient(settings.ToOptions(() => "a-token"), none), local!.Spec, Path.Combine(folder, "cache-http"));
        (WaveSource? sound, string why) = await remote.BuildBlockAsync("song.amplet", Song, "back");
        Assert.Null(sound);
        Assert.Contains("https", why, StringComparison.Ordinal);
        Assert.Empty(none.Calls);
        none.Dispose();
    }

    [Fact]
    public async Task The_cache_keeps_only_bytes_whose_hash_is_their_id_and_not_more_than_the_limit()
    {
        RemoteTakeCache cache = new(Path.Combine(folder, "cache-check"), maxBytes: 16);
        byte[] bytes = Encoding.UTF8.GetBytes("twelve bytes");
        string id = "sha256:" + Convert.ToHexStringLower(SHA256.HashData(bytes));
        await Assert.ThrowsAsync<InvalidDataException>(() => cache.StoreAsync(id, new MemoryStream(Encoding.UTF8.GetBytes("other bytes!")), CancellationToken.None));
        Assert.False(cache.Has(id));
        await Assert.ThrowsAsync<InvalidDataException>(() => cache.StoreAsync(Id(new byte[17]), new MemoryStream(new byte[17]), CancellationToken.None));
        foreach (string bad in new[] { id + "\n", id.ToUpperInvariant(), "sha256:../../x", @"..\..\x", "/etc/passwd", "C:\\x", id[..20], "sha256%3A" + id[7..] })
        {
            await Assert.ThrowsAsync<InvalidDataException>(() => cache.StoreAsync(bad, new MemoryStream(bytes), CancellationToken.None));
            Assert.False(cache.Has(bad));
        }

        await cache.StoreAsync(id, new MemoryStream(bytes), CancellationToken.None);
        Assert.True(cache.Has(id));
        Assert.Equal(bytes, cache.ReadAll(id));
        Assert.Empty(Directory.GetFiles(cache.Folder, "*.part"));
    }

    [Fact]
    public void An_id_with_a_line_break_after_it_is_not_an_id()
    {
        string id = "sha256:" + new string('a', 64);
        Assert.True(Takebank.IsId(id));
        Assert.False(Takebank.IsId(id + "\n"));
        Assert.False(Takebank.IsId(id + "\r\n"));
        Assert.False(Takebank.IsId(null));
    }

    [Fact]
    public void The_settings_hold_the_address_and_user_only_and_the_credential_comes_from_the_store()
    {
        string file = Path.Combine(folder, "remote-fuse.json");
        Directory.CreateDirectory(folder);
        File.WriteAllText(file, "{\"url\":\"https://ample.example.org\",\"user\":\"\",\"token\":\"planted\",\"password\":\"planted\"}");
        RemoteStudioSettings settings = RemoteStudioSettings.Load(file)!;
        Assert.Equal("https://ample.example.org", settings.Url);
        RemoteOptions options = settings.ToOptions(() => "from-the-store");
        Assert.Equal("from-the-store", options.TokenProvider!());
        Assert.Null(options.PasswordProvider());
        Assert.Equal(RemoteMode.Direct, options.Mode);
        Assert.DoesNotContain("planted", System.Text.Json.JsonSerializer.Serialize(settings), StringComparison.Ordinal);
        Assert.StartsWith(Path.GetDirectoryName(StudioSettings.DefaultPath)!, RemoteStudioSettings.DefaultPath, StringComparison.OrdinalIgnoreCase);
    }

    private static string Id(byte[] bytes) => "sha256:" + Convert.ToHexStringLower(SHA256.HashData(bytes));

    private RemoteFuseProject Remote()
    {
        RemoteStudioSettings settings = new() { Url = server!.Url };
        RemoteOptions options = settings.ToOptions(() => server.Token);
        options.Backoff = [TimeSpan.FromMilliseconds(5)];
        return new RemoteFuseProject(new RemoteClient(options, recorder), local!.Spec, Path.Combine(folder, "cache-" + Guid.NewGuid().ToString("N")));
    }

    // the chain of a block, built through the project, pulled for two seconds at the song's rate
    private static async Task<int[]> PlayAsync(IFuseProject project, string target)
    {
        AmpleDocument parsed = project.Parse(Song);
        FusePlan plan = FusePlan.For(parsed, project.Spec, target)!;
        List<Stream> opened = [];
        string songPath = project is StudioSession s ? s.FirstSong : "song.amplet";
        Dictionary<string, string> toTake = new(StringComparer.Ordinal);
        FuseChainVoice voice = (await FuseChainHost.SubVoiceAsync(project, songPath, Song, parsed, plan, 44100, 2, opened, toTake))!;
        Assert.NotNull(voice);
        Assert.Empty(toTake);   // the synth really played live from its notes, it did not fall back to its take
        try
        {
            int[] all = new int[44100 * 2 * 2];
            int at = 0;
            while (at < all.Length)
            {
                int ask = Math.Min(480, (all.Length - at) / 2);
                // Ready says that one frame is there; a pull of more than the rings hold is filled up with silence
                Assert.True(SpinWait.SpinUntil(() => ChainWait.Holds(voice, ask), 10000), "the takes of the tree did not read ahead");
                int n = voice.Pull(all.AsSpan(at), ask);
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
}
