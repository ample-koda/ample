using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Ample.Audio.IO;
using Ample.Storage.Projects;

namespace Ample.Server.Tests;

/// <summary>
/// Every route that takes a folder or file outside the project from a request goes through <see cref="ServerPaths"/> (security finding 124, issue #2537):
/// backup verify, prune and restore, projects/open and export took the text as it was, so a relative path ran against the working folder of the server and a
/// <c>.ample</c> folder or <c>..</c> passed. And an export no longer deletes a <c>&lt;file&gt;.part</c> it did not make (finding 123, issue #2536).
/// Each refusal asserts the exact status, the exact code and that nothing was made.
/// </summary>
public sealed class ServerPathRoutesTests : IAsyncLifetime, IDisposable
{
    private string folder = string.Empty;
    private string other = string.Empty;
    private RunningServer server = null!;
    private HttpClient http = null!;

    public async Task InitializeAsync()
    {
        folder = Path.Combine(Path.GetTempPath(), "ample-server-paths-" + Guid.NewGuid().ToString("N"));
        other = folder + "-other";
        foreach (string project in new[] { folder, other })
        {
            using OpenProject p = await ProjectStore.CreateAsync(new PhysicalFileSystem(), new SystemClock(), new GuidV7Generator(), project, "demo", null, CancellationToken.None);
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
        foreach (string path in new[] { folder, other, folder + "-library", folder + "-out" })
        {
            try { Directory.Delete(path, true); } catch (IOException) { }
        }
    }

    /// <summary>The folder spellings each route must refuse: relative, the private folder of a project, and a climb with <c>..</c>.</summary>
    private (string Text, string Where)[] BadFolders(string name) =>
    [
        (name, Path.Combine(Environment.CurrentDirectory, name)),
        (Path.Combine(folder, ".ample", name), Path.Combine(folder, ".ample", name)),
        (Path.Combine(other, ".AMPLE", name), Path.Combine(other, ".ample", name)),
        (Path.Combine(folder, "x", "..", ".ample", name), Path.Combine(folder, ".ample", name)),
        (Path.Combine(folder + "-out", "..", Path.GetFileName(other), name), Path.Combine(other, name)),
    ];

    [Fact]
    public async Task Backup_verify_refuses_a_target_that_is_not_a_folder_a_person_can_choose()
    {
        foreach ((string text, string where) in BadFolders("verify-" + Guid.NewGuid().ToString("N")[..6]))
        {
            using HttpResponseMessage r = await http.PostAsJsonAsync("/api/backup/verify", new { target = text });
            await Refused(r, text);
            Assert.False(Directory.Exists(where), where);
        }
    }

    [Fact]
    public async Task Pruning_backups_refuses_such_a_target_and_gives_no_token()
    {
        foreach ((string text, string where) in BadFolders("prune-" + Guid.NewGuid().ToString("N")[..6]))
        {
            using HttpResponseMessage r = await http.PostAsJsonAsync("/api/acts/prune-backups", new { target = text, keepLast = 1 });
            string body = await Refused(r, text);
            Assert.DoesNotContain("token", body, StringComparison.OrdinalIgnoreCase);
            Assert.False(Directory.Exists(where), where);
        }
    }

    [Fact]
    public async Task Restoring_in_place_refuses_such_a_target_and_gives_no_token()
    {
        foreach ((string text, string where) in BadFolders("restore-" + Guid.NewGuid().ToString("N")[..6]))
        {
            using HttpResponseMessage r = await http.PostAsJsonAsync("/api/acts/restore-in-place", new { target = text, id = "latest" });
            string body = await Refused(r, text);
            Assert.DoesNotContain("token", body, StringComparison.OrdinalIgnoreCase);
            Assert.False(Directory.Exists(where), where);
        }
    }

    [Fact]
    public async Task Opening_a_project_refuses_a_folder_that_is_not_a_full_ordinary_path()
    {
        string[] bad = ["demo-project", Path.Combine(folder, ".ample"), Path.Combine(other, ".ample", "ai"), Path.Combine(folder, "x", "..", Path.GetFileName(other))];
        foreach (string text in bad)
        {
            using HttpResponseMessage r = await http.PostAsJsonAsync("/api/projects/open", new { folder = text });
            await Refused(r, text);
        }
    }

    [Fact]
    public async Task An_export_refuses_a_file_that_is_relative_in_a_private_folder_or_climbs()
    {
        string name = "export-" + Guid.NewGuid().ToString("N")[..6] + ".zip";
        (string Text, string Where)[] bad =
        [
            (name, Path.Combine(Environment.CurrentDirectory, name)),
            (Path.Combine(other, ".ample", name), Path.Combine(other, ".ample", name)),
            (Path.Combine(folder, ".ample", "exports", name), Path.Combine(folder, ".ample", "exports", name)),
            (Path.Combine(folder + "-out", "..", Path.GetFileName(other), name), Path.Combine(other, name)),
            (Path.Combine(folder + "-out", ".ample"), Path.Combine(folder + "-out", ".ample")),
            (folder + "-out" + Path.DirectorySeparatorChar, folder + "-out"),
        ];
        foreach ((string text, string where) in bad)
        {
            using HttpResponseMessage r = await http.PostAsJsonAsync("/api/export", new { file = text, includeTakes = false });
            await Refused(r, text);
            Assert.False(File.Exists(where) || Directory.Exists(where), where);
        }
    }

    [Fact]
    public async Task An_export_leaves_a_part_file_it_did_not_make_alone_and_still_writes_the_archive()
    {
        Directory.CreateDirectory(folder + "-out");
        string archive = Path.Combine(folder + "-out", "keep.zip");
        await File.WriteAllTextAsync(archive + ".part", "not ours");
        using HttpResponseMessage r = await http.PostAsJsonAsync("/api/export", new { file = archive, includeTakes = false });
        Assert.Equal(HttpStatusCode.OK, r.StatusCode);
        Assert.Equal("not ours", await File.ReadAllTextAsync(archive + ".part"));
        Assert.Equal("demo", Ample.Storage.Backup.Archive.ReadManifest(archive).ProjectName);
        Assert.Equal(["keep.zip", "keep.zip.part"], Directory.GetFiles(folder + "-out").Select(f => Path.GetFileName(f)).Order(StringComparer.Ordinal));
    }

    [Fact]
    public async Task Moving_the_takes_refuses_such_a_folder_and_starts_nothing()
    {
        string settings = Path.Combine(folder, ".ample", "storage.json");
        foreach ((string text, string where) in BadFolders("takes-" + Guid.NewGuid().ToString("N")[..6]))
        {
            using HttpResponseMessage r = await http.PostAsJsonAsync("/api/storage/move", new { path = text });
            await Refused(r, text);
            Assert.False(Directory.Exists(where), where);
            Assert.False(File.Exists(settings), text);
        }

        string status = await http.GetStringAsync("/api/storage/status");
        Assert.Contains("\"idle\"", status, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("archivePath")]
    [InlineData("dataPath")]
    public async Task The_storage_settings_refuse_such_a_folder_and_keep_what_was_there(string field)
    {
        string good = folder + "-out";
        using (HttpResponseMessage r = await http.PostAsJsonAsync("/api/storage/settings", new Dictionary<string, object> { [field] = good }))
        {
            Assert.Equal(HttpStatusCode.OK, r.StatusCode);
        }

        string settings = Path.Combine(folder, ".ample", "storage.json"), before = await File.ReadAllTextAsync(settings);
        foreach ((string text, _) in BadFolders("settings"))
        {
            using HttpResponseMessage r = await http.PostAsJsonAsync("/api/storage/settings", new Dictionary<string, object> { [field] = text });
            await Refused(r, text);
            Assert.Equal(before, await File.ReadAllTextAsync(settings));
        }
    }

    [Fact]
    public async Task An_old_archive_folder_that_is_refused_now_does_not_block_another_setting()
    {
        string old = Path.Combine(folder, ".ample", "archive");
        await File.WriteAllTextAsync(Path.Combine(folder, ".ample", "storage.json"), JsonSerializer.Serialize(new { archivePath = old }));
        using HttpResponseMessage r = await http.PostAsJsonAsync("/api/storage/settings", new { softLimitGb = 7, archivePath = old });
        Assert.Equal(HttpStatusCode.OK, r.StatusCode);
    }

    [Fact]
    public async Task Pointing_a_linked_library_folder_elsewhere_refuses_such_a_folder()
    {
        string first = Directory.CreateDirectory(folder + "-out").FullName;
        using HttpResponseMessage linked = await http.PostAsJsonAsync("/api/library/mounts", new { path = first });
        string answer = await linked.Content.ReadAsStringAsync();
        Assert.True(linked.IsSuccessStatusCode, answer);
        using JsonDocument json = JsonDocument.Parse(answer);
        string mount = json.RootElement.GetProperty("mount").GetProperty("id").GetString()!;
        foreach ((string text, string where) in BadFolders("library-" + Guid.NewGuid().ToString("N")[..6]))
        {
            // a folder that is there: only the rule can refuse it, not "not found"
            Directory.CreateDirectory(where);
            using HttpResponseMessage r = await http.PostAsJsonAsync("/api/library/relocate", new { mount, path = text, force = true });
            await Refused(r, text);
            Directory.Delete(where);
        }

        Assert.Contains(JsonSerializer.Serialize(first).Trim('"'), await http.GetStringAsync("/api/library"), StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("new-project", "newFolder")]
    [InlineData("anyway", "targetFolder")]
    public async Task Importing_a_package_refuses_such_a_folder(string mode, string field)
    {
        const string package = "not-there.ampletx";   // the folder is looked at first: with the rule taken out the answer is about the package (AMP5441)
        foreach ((string text, string where) in BadFolders("import-" + Guid.NewGuid().ToString("N")[..6]))
        {
            foreach (string route in new[] { "/api/tx/import/plan", "/api/tx/import/apply" })
            {
                using HttpResponseMessage r = await http.PostAsJsonAsync(route, new Dictionary<string, object> { ["path"] = package, ["mode"] = mode, [field] = text });
                await Refused(r, text);
                Assert.False(Directory.Exists(where), where);
            }
        }
    }

    private static async Task<string> Refused(HttpResponseMessage r, string text)
    {
        string body = await r.Content.ReadAsStringAsync();
        Assert.True(r.StatusCode == HttpStatusCode.BadRequest, $"{text}: {(int)r.StatusCode} {body}");
        using JsonDocument json = JsonDocument.Parse(body);
        Assert.Equal("AMP5285", json.RootElement.GetProperty("code").GetString());
        return body;
    }

    private static string FindAmpleRoot()
    {
        string? dir = global::Ample.Testing.RepoRoot.Folder;
        return dir ?? throw new InvalidOperationException("global.json not found.");
    }
}
