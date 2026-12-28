using System.Net.Http.Json;
using System.Text.Json.Nodes;
using Ample.Audio.IO;
using Ample.Core.Abstractions;
using Ample.Plugins.Package;
using Ample.Storage.Package;
using Ample.Storage.Projects;

namespace Ample.Server.Tests;

/// <summary>What a received package can say with the names of its files: a reference is written as it is, and no file steers git, an assistant or an editor.</summary>
public sealed class TxImportHostileTests : IDisposable
{
    private readonly string folder = Directory.CreateTempSubdirectory("ample-txhostile-").FullName;

    public void Dispose() => Directory.Delete(folder, true);

    [Fact]
    public void A_dollar_in_the_new_place_of_a_file_is_a_dollar()
    {
        // $_ in a replacement pattern is the whole line: four of these made 32 MB of a short text (security finding 219)
        const string Line = "  file a.wav b.wav c.wav";
        string made = TxImport.Rewrite(Line, [("a.wav", "x/$_$_$_.wav"), ("b.wav", "x/$`$'$&.wav"), ("c.wav", "x/${1}$1$$.wav")]);
        Assert.Equal("  file x/$_$_$_.wav x/$`$'$&.wav x/${1}$1$$.wav", made);
    }

    [Fact]
    public void A_place_that_was_changed_is_not_changed_again_and_comments_stay()
    {
        string made = TxImport.Rewrite("file a.wav b.wav\n# file a.wav\nfile ba.wav a.wave\n", [("a.wav", "b.wav"), ("b.wav", "c.wav")]);
        Assert.Equal("file b.wav c.wav\n# file a.wav\nfile ba.wav a.wave\n", made);
    }

    [Fact]
    public void A_text_that_grows_past_the_limit_is_refused()
    {
        string text = string.Concat(Enumerable.Repeat("file a.wav\n", 100)), place = new('x', 105);   // 100 more characters in each of 100 lines
        Assert.Equal(text.Length + 10_000, TxImport.Rewrite(text, [("a.wav", place)], maxGrowth: 10_000).Length);
        Assert.Equal("AMP5421", Assert.Throws<AmpleException>(() => TxImport.Rewrite(text, [("a.wav", place)], maxGrowth: 9_999)).DiagnosticCode);
    }

    [Theory]
    [InlineData(".claude/settings.json")]
    [InlineData(".mcp.json")]
    [InlineData("CLAUDE.md")]
    [InlineData("sub/AGENTS.md")]
    [InlineData(".vscode/tasks.json")]
    [InlineData(".git/hooks/post-checkout")]
    [InlineData("sub/.Git/config")]
    public async Task A_package_that_places_a_steering_file_is_refused_whole(string place)
    {
        string root = Path.Combine(folder, "project"), package = Path.Combine(folder, "evil.ampletx");
        using (OpenProject made = await ProjectStore.CreateAsync(new PhysicalFileSystem(), new SystemClock(), new GuidV7Generator(), root, "tx", null, CancellationToken.None)) { }
        TxWriter.Write(package, "project", new JsonObject(),
        [
            new TxSource("song.amplet", AmpleTx.Roles.Song, "text/plain", "song.amplet", "song.amplet", Text: "composition \"x\" { ample 1  tempo 100 }\n"),
            new TxSource(place, AmpleTx.Roles.Source, "text/plain", "x", place, Text: "owned\n"),
        ]);
        string[] before = Directory.GetFiles(root, "*", SearchOption.TopDirectoryOnly);
        await using ProjectSession session = await ProjectSession.OpenAsync(
            new ServerOptions(root, global::Ample.Testing.RepoRoot.Folder, LibraryHome: Path.Combine(folder, "library")), new EventBus(), CancellationToken.None);
        TxImportRequest request = new(package, "anyway", root, null, null, null, false, null);
        AmpleException refused = await Assert.ThrowsAsync<AmpleException>(() => TxImport.ApplyAsync(session, TxImport.Open(session, package), request, CancellationToken.None));
        Assert.Equal("AMP5201", refused.DiagnosticCode);
        Assert.Equal(before, Directory.GetFiles(root, "*", SearchOption.TopDirectoryOnly));
        Assert.False(Path.Exists(Path.Combine(root, place)));
    }

    [Fact]
    public async Task The_hash_of_the_master_is_no_path_to_a_file_of_this_computer()
    {
        // the master is kept under its hash, so a hash that is a path named any .wav of this computer, or of a share (security finding 262)
        string root = Path.Combine(folder, "project"), package = Path.Combine(folder, "evil.ampletx"), mine = Path.Combine(folder, "mine");
        using (OpenProject made = await ProjectStore.CreateAsync(new PhysicalFileSystem(), new SystemClock(), new GuidV7Generator(), root, "tx", null, CancellationToken.None)) { }
        File.WriteAllText(mine + ".wav", "mine");
        string wav = Path.Combine(folder, "m.wav");
        File.WriteAllText(wav, "sound");
        TxWriter.Write(package, "project", new JsonObject(),
        [
            new TxSource("song.amplet", AmpleTx.Roles.Song, "text/plain", "song.amplet", "song.amplet", Text: "composition \"x\" { ample 1  tempo 100 }\n"),
            new TxSource("master/song.wav", AmpleTx.Roles.Master, "audio/wav", "song.wav", "master", File: wav),
        ]);
        await using ProjectSession session = await ProjectSession.OpenAsync(
            new ServerOptions(root, global::Ample.Testing.RepoRoot.Folder, LibraryHome: Path.Combine(folder, "library")), new EventBus(), CancellationToken.None);
        using (TxPackage good = TxImport.Open(session, package)) Assert.Equal("sound", File.ReadAllText(TxImport.MasterFile(session, good)));

        string hash = Convert.ToHexStringLower(System.Security.Cryptography.SHA256.HashData("sound"u8)), text = File.ReadAllText(package);
        Assert.Contains(hash, text, StringComparison.Ordinal);
        File.WriteAllText(package, text.Replace(hash, mine.Replace("\\", "\\\\", StringComparison.Ordinal), StringComparison.Ordinal));
        AmpleException refused = Assert.Throws<AmpleException>(() =>
        {
            using TxPackage evil = TxImport.Open(session, package);
            return TxImport.MasterFile(session, evil);
        });
        Assert.Equal("AMP5421", refused.DiagnosticCode);
    }

    [UnixFact]
    public async Task The_state_of_the_studio_replaces_a_link_and_leaves_what_it_led_to()
    {
        string root = Path.Combine(folder, "project"), mine = Path.Combine(folder, "mine");
        using (OpenProject made = await ProjectStore.CreateAsync(new PhysicalFileSystem(), new SystemClock(), new GuidV7Generator(), root, "ui", null, CancellationToken.None)) { }
        File.WriteAllText(mine, "mine\n");
        string state = Path.Combine(root, ".ample", "ui-state.json");
        File.CreateSymbolicLink(state, mine);
        await using RunningServer running = await AmpleServer.StartAsync(new ServerOptions(root, global::Ample.Testing.RepoRoot.Folder, LibraryHome: Path.Combine(folder, "library")));
        using HttpClient client = new();
        client.DefaultRequestHeaders.Add("X-Ample-Token", running.Token);
        using HttpResponseMessage answer = await client.PostAsJsonAsync(running.Url + "/api/project/ui-state", new { a = 1 });
        Assert.True(answer.IsSuccessStatusCode, await answer.Content.ReadAsStringAsync());
        Assert.Equal("mine\n", File.ReadAllText(mine));   // security finding 221
        Assert.Equal("{\"a\":1}", File.ReadAllText(state));
    }
}
