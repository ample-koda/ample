using System.Net;
using System.Security.Cryptography;
using System.Text;
using Ample.VisualStudio.Remote;

namespace Ample.Server.Tests;

/// <summary>
/// The remote client and the sync must not trust the server or a cache folder that someone else made: no file outside the cache, no replacing the
/// files that name the program to run or the SSH target, no argument for ssh in the target, no password over plain http.
/// </summary>
public sealed class RemoteHardeningTests
{
    private sealed class FakeServer(Dictionary<string, byte[]> files, Dictionary<string, byte[]>? lies = null) : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            string path = request.RequestUri!.AbsolutePath;
            if (path == "/api/login") return Task.FromResult(Text("{\"token\":\"t\"}"));
            if (path == "/api/project/files")
            {
                static string Entry(KeyValuePair<string, byte[]> f) =>
                    "{\"path\":" + System.Text.Json.JsonSerializer.Serialize(f.Key) + ",\"size\":" + f.Value.Length + ",\"sha256\":\"" + Hash(f.Value) + "\"}";
                string list = string.Join(",", files.Select(Entry));
                return Task.FromResult(Text("[" + list + "]"));
            }

            if (path == "/api/project/export")
            {
                string name = WebUtility.UrlDecode(request.RequestUri.Query.Split("path=")[1]);
                byte[]? sent = lies is not null && lies.TryGetValue(name, out byte[]? other) ? other : files.GetValueOrDefault(name);
                return Task.FromResult(sent is null ? new HttpResponseMessage(HttpStatusCode.NotFound) : new HttpResponseMessage(HttpStatusCode.OK) { Content = new ByteArrayContent(sent) });
            }

            return Task.FromResult(new HttpResponseMessage(HttpStatusCode.NotFound));
        }

        private static HttpResponseMessage Text(string body) => new(HttpStatusCode.OK) { Content = new StringContent(body, Encoding.UTF8, "application/json") };
    }

    private static string Hash(byte[] bytes) => Convert.ToHexString(SHA256.HashData(bytes)).ToLowerInvariant();

    private static RemoteClient ClientFor(HttpMessageHandler handler) => new(
        new RemoteOptions { Url = "https://server.test", Mode = RemoteMode.Direct, User = "koda", PasswordProvider = () => "pw", Backoff = [TimeSpan.FromMilliseconds(5)] }, handler);

    private static string NewFolder() => Path.Combine(Path.GetTempPath(), "ample-harden-" + Guid.NewGuid().ToString("N"));

    [Fact]
    public async Task A_pull_never_writes_outside_the_cache_or_over_the_files_the_extension_keeps_for_itself()
    {
        string parent = NewFolder();
        string cache = Path.Combine(parent, "cache");
        Directory.CreateDirectory(cache);
        try
        {
            byte[] bad = Encoding.UTF8.GetBytes("evil");
            string[] refused =
            [
                "../evil.txt", "a/../../evil.txt", "..\\evil2.txt", "C:/Windows/evil3.txt", "/abs/evil4.txt", "d:evil5.txt", "file.txt:stream",
                ".amplerm/remote.txt", ".amplerm/manifest.txt", ".hidden/x.txt", "Ample.targets", "demo.ampleproj", "demo.ampleproj.user", "Demo.SLN",
                "_conflicts/x.txt", "dot./x.txt", "space /x.txt", "a//b.txt", "",
                "Directory.Build.targets", "directory.build.PROPS", "Directory.Build.rsp", "sub/Directory.Build.targets", "a.csproj", "a/b.vcxproj", "msbuild.rsp",
                "sub/.vs/tasks.vs.json", "tasks.vs.json", "global.json", "sub/CMakeLists.txt", "run.exe", "run.bat", "run.ps1", "lib.dll", "link.lnk", "nuget.config", "noending",
                "AMPLER~1/remote.txt", "DIRECT~1.TAR", "sub/SONG~2.TXT", "NUL.wav", "sub/con", "song.amplet.targets", "sub/.hidden.txt",
            ];
            Dictionary<string, byte[]> files = refused.Distinct().ToDictionary(p => p, _ => bad);
            files["ok/fine.txt"] = Encoding.UTF8.GetBytes("fine");
            using RemoteClient client = ClientFor(new FakeServer(files));
            SyncResult result = await new RemoteSync(client, cache).PullAsync();

            Assert.Equal(["ok/fine.txt"], result.Fetched);
            Assert.Equal(refused.Distinct().Order(StringComparer.Ordinal), result.Refused.Order(StringComparer.Ordinal));
            Assert.Equal("fine", await File.ReadAllTextAsync(Path.Combine(cache, "ok", "fine.txt")));
            Assert.Equal([".amplerm", "ok"], Directory.GetDirectories(cache).Order(StringComparer.Ordinal).Select(d => Path.GetFileName(d) ?? string.Empty).ToArray());
            Assert.Equal(["manifest.txt"], Directory.GetFiles(Path.Combine(cache, ".amplerm")).Select(d => Path.GetFileName(d) ?? string.Empty).ToArray());
            Assert.Equal(["cache"], Directory.GetFileSystemEntries(parent).Select(d => Path.GetFileName(d) ?? string.Empty).ToArray());
            Assert.Empty(Directory.GetFiles(cache));
        }
        finally
        {
            try { Directory.Delete(parent, true); }
            catch (IOException) { }
        }
    }

    [Fact]
    public async Task A_push_leaves_the_files_here_that_a_pull_would_not_take()
    {
        string cache = NewFolder();
        Directory.CreateDirectory(cache);
        try
        {
            await File.WriteAllTextAsync(Path.Combine(cache, "Directory.Build.targets"), "<Project/>");
            await File.WriteAllTextAsync(Path.Combine(cache, "Demo.ampleproj"), "<Project/>");
            using RemoteClient client = ClientFor(new FakeServer([]));
            SyncResult result = await new RemoteSync(client, cache).PushAsync();
            Assert.Equal(["Directory.Build.targets"], result.Refused);   // its own project file is not worth a word
            Assert.Empty(result.Pushed);
        }
        finally
        {
            Directory.Delete(cache, true);
        }
    }

    [Fact]
    public void Every_kind_of_file_AMPLE_makes_or_reads_goes_across()
    {
        IEnumerable<string> known = Ample.Engine.Doctor.SongHealth.FileExtensions
            .Concat(Ample.Storage.Projects.NewFileKinds.All.Select(k => k.Extension).Where(e => e.Length > 0))
            .Concat([".ampledrum", ".seq", ".amplelrc", ".chords", ".txt", ".json", ".csv", ".m4a"]);
        Assert.All(known, e => Assert.True(SyncedFiles.Takes("sub folder/a file" + e), e));
        Assert.True(SyncedFiles.Takes("samples/kick/LICENSE"));
        Assert.True(SyncedFiles.Takes("song~final.v2.amplet"));
    }

    [Fact]
    public void The_project_file_reads_no_build_files_that_came_with_the_songs()
    {
        string project = File.ReadAllText(Path.Combine(Ample.Testing.RepoRoot.Folder, "editors", "visualstudio", "Templates", "Projects", "Ample", "Ample.ampleproj"));
        int first = project.IndexOf("<Import ", StringComparison.Ordinal);
        foreach (string name in new[] { "ImportDirectoryBuildProps", "ImportDirectoryBuildTargets" })
        {
            Assert.InRange(project.IndexOf($"<{name}>false</{name}>", StringComparison.Ordinal), 0, first);   // after the import it would be too late
        }
    }

    [Fact]
    public async Task A_file_whose_bytes_do_not_match_the_listed_hash_is_refused_and_not_written()
    {
        string cache = NewFolder();
        Directory.CreateDirectory(cache);
        try
        {
            using RemoteClient client = ClientFor(new FakeServer(
                new Dictionary<string, byte[]> { ["a.txt"] = Encoding.UTF8.GetBytes("listed") },
                new Dictionary<string, byte[]> { ["a.txt"] = Encoding.UTF8.GetBytes("something else") }));
            SyncResult result = await new RemoteSync(client, cache).PullAsync();

            Assert.Equal(["a.txt"], result.Refused);
            Assert.Empty(result.Fetched);
            Assert.False(File.Exists(Path.Combine(cache, "a.txt")));
        }
        finally
        {
            try { Directory.Delete(cache, true); }
            catch (IOException) { }
        }
    }

    [Theory]
    [InlineData("root@devhost", true)]
    [InlineData("myalias", true)]
    [InlineData("user@192.168.1.5", true)]
    [InlineData("", false)]
    [InlineData("-oProxyCommand=calc", false)]
    [InlineData("-F/tmp/evil", false)]
    [InlineData("host -oProxyCommand=calc", false)]
    [InlineData("user@host;calc", false)]
    [InlineData("host\"x", false)]
    [InlineData("host\nx", false)]
    [InlineData("h\u00F6st", false)]
    public void An_ssh_target_that_ssh_could_read_as_an_option_is_not_accepted(string target, bool safe) =>
        Assert.Equal(safe, SshTunnel.IsSafeTarget(target));

    [Fact]
    public async Task A_tunnel_does_not_start_for_a_target_that_is_an_option()
    {
        await Assert.ThrowsAsync<ArgumentException>(() => SshTunnel.StartAsync("-oProxyCommand=calc", "http://127.0.0.1:55077", CancellationToken.None));
        await Assert.ThrowsAsync<ArgumentException>(() => SshTunnel.StartAsync("root@devhost", "file:///c:/x", CancellationToken.None));
    }

    [Theory]
    [InlineData("http://example.org")]
    [InlineData("http://192.168.1.5:8080")]
    [InlineData("ftp://example.org")]
    [InlineData("not a url")]
    public async Task A_direct_connection_never_sends_the_password_over_plain_http(string url)
    {
        int calls = 0;
        using RemoteClient client = new(
            new RemoteOptions { Url = url, Mode = RemoteMode.Direct, User = "koda", PasswordProvider = () => "pw", Backoff = [TimeSpan.FromMilliseconds(5)] },
            new CountingHandler(() => calls++));
        await Assert.ThrowsAsync<RemoteAuthException>(() => client.GetStringAsync("/api/ping"));
        Assert.Equal(0, calls);
    }

    private sealed class CountingHandler(Action onSend) : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            onSend();
            return Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK));
        }
    }

    private sealed class Handler(Func<HttpRequestMessage, Task<HttpResponseMessage>> answer) : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken) =>
            request.RequestUri!.AbsolutePath == "/api/login"
                ? Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent("{\"token\":\"t\"}", Encoding.UTF8, "application/json") })
                : answer(request);
    }

    /// <summary>Security finding 258: the server listed 10 bytes and sends far more; the client stops reading at the listed size and writes nothing.</summary>
    [Fact]
    public async Task A_pull_stops_reading_at_the_size_the_server_listed()
    {
        string cache = NewFolder();
        Directory.CreateDirectory(cache);
        long sent = 0;
        try
        {
            using RemoteClient client = ClientFor(new Handler(request =>
            {
                if (request.RequestUri!.AbsolutePath == "/api/project/files")
                {
                    string list = "[{\"path\":\"big.txt\",\"size\":10,\"sha256\":\"" + Hash(new byte[10]) + "\"}]";
                    return Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent(list, Encoding.UTF8, "application/json") });
                }

                // no Content-Length and no end: what the client takes is counted
                return Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK) { Content = new StreamContent(new EndlessStream(n => sent += n)) });
            }));

            SyncResult result = await new RemoteSync(client, cache).PullAsync();

            Assert.Equal(["big.txt"], result.Refused);
            Assert.False(File.Exists(Path.Combine(cache, "big.txt")));
            Assert.True(sent < 8L * 1024 * 1024, "the client read " + sent + " bytes of an answer that was listed as 10");
        }
        finally
        {
            if (Directory.Exists(cache)) Directory.Delete(cache, true);
        }
    }

    // a long answer that cannot seek, so it has no length and nothing reads it ahead: what it counts is what the client took
    private sealed class EndlessStream(Action<int> counted) : Stream
    {
        private long given;

        public override bool CanRead => true;

        public override bool CanSeek => false;

        public override bool CanWrite => false;

        public override long Length => throw new NotSupportedException();

        public override long Position { get => throw new NotSupportedException(); set => throw new NotSupportedException(); }

        public override int Read(byte[] buffer, int offset, int count)
        {
            // 64 MB, then the end: a client without a limit takes all of it
            int n = (int)Math.Min(count, (64L * 1024 * 1024) - given);
            Array.Clear(buffer, offset, n);
            given += n;
            counted(n);
            return n;
        }

        public override void Flush()
        {
        }

        public override long Seek(long offset, SeekOrigin origin) => throw new NotSupportedException();

        public override void SetLength(long value) => throw new NotSupportedException();

        public override void Write(byte[] buffer, int offset, int count) => throw new NotSupportedException();
    }

    /// <summary>Security finding 259: a file in the project folder that is a link to a file elsewhere is not sent to the server.</summary>
    [Fact]
    public async Task A_push_does_not_follow_a_link_file_out_of_the_project()
    {
        string parent = NewFolder();
        string cache = Path.Combine(parent, "cache");
        Directory.CreateDirectory(cache);
        string outside = Path.Combine(parent, "secret.txt");
        await File.WriteAllTextAsync(outside, "not part of the project");
        await File.WriteAllTextAsync(Path.Combine(cache, "own.txt"), "mine");
        try
        {
            try
            {
                File.CreateSymbolicLink(Path.Combine(cache, "notes.txt"), outside);
            }
            catch (Exception ex) when (OperatingSystem.IsWindows() && ex is UnauthorizedAccessException or IOException)
            {
                return;   // not tested here: Windows makes a file link only with the developer mode on or elevated
            }

            List<string> uploaded = [];
            using RemoteClient client = ClientFor(new Handler(request =>
            {
                string path = request.RequestUri!.AbsolutePath;
                if (path == "/api/project/upload") uploaded.Add(WebUtility.UrlDecode(request.RequestUri.Query.Split("name=")[1].Split('&')[0]));
                return Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent(path == "/api/project/files" ? "[]" : "{}", Encoding.UTF8, "application/json") });
            }));

            await new RemoteSync(client, cache).PushAsync();

            Assert.Contains("own.txt", uploaded);
            Assert.DoesNotContain("notes.txt", uploaded);
        }
        finally
        {
            Directory.Delete(parent, true);
        }
    }
}
