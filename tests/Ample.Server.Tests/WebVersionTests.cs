using System.Net;
using System.Text.RegularExpressions;
using Ample.Audio.IO;
using Ample.Storage.Projects;

namespace Ample.Server.Tests;

/// <summary>After an update a plain load of the page is enough: every file of the page has the version of the page in its address.</summary>
public sealed partial class WebVersionTests : IDisposable
{
    private readonly string web = Directory.CreateTempSubdirectory("ample-web-").FullName;

    public WebVersionTests()
    {
        foreach (string folder in new[] { "app", "lib", "styles" }) Directory.CreateDirectory(Path.Combine(web, folder));
        File.WriteAllText(Path.Combine(web, "app", "main.js"), "one");
        File.WriteAllText(Path.Combine(web, "styles", "app.css"), "a{}");
        File.WriteAllText(Path.Combine(web, "index.html"),
            "<html><head><link rel=\"icon\" href=\"assets/icon.svg\"><link href=\"/styles/app.css\"><a href=\"/guide/\"></a><script src=\"/app/boot.js\"></script>"
            + "<script type=\"module\" src=\"/app/main.js\"></script></head></html>");
    }

    public void Dispose() => Directory.Delete(web, true);

    [Fact]
    public void Another_content_is_another_version_also_with_the_same_length_and_time()
    {
        string file = Path.Combine(web, "app", "main.js"), copy = Directory.CreateTempSubdirectory("ample-web-").FullName;
        try
        {
            string first = new WebVersion(web).Id;
            Assert.Equal(first, new WebVersion(web).Id);
            foreach (string part in Directory.EnumerateFiles(web, "*", SearchOption.AllDirectories))   // the next release in its own folder, with the times of the last one
            {
                string there = Path.Combine(copy, Path.GetRelativePath(web, part));
                Directory.CreateDirectory(Path.GetDirectoryName(there)!);
                File.Copy(part, there);
                File.SetLastWriteTimeUtc(there, File.GetLastWriteTimeUtc(part));
            }

            Assert.Equal(first, new WebVersion(copy).Id);   // the same content is the same version, wherever it stands
            string changed = Path.Combine(copy, "app", "main.js");
            File.WriteAllText(changed, "two");
            File.SetLastWriteTimeUtc(changed, File.GetLastWriteTimeUtc(file).AddSeconds(1));
            Assert.NotEqual(first, new WebVersion(copy).Id);
        }
        finally
        {
            Directory.Delete(copy, true);
        }
    }

    [Fact]
    public void The_page_names_its_files_with_the_version_and_maps_the_imports_before_the_first_script()
    {
        WebVersion version = new(web);
        string page = version.Page()!, v = version.Id;
        Assert.Contains($"href=\"/v/{v}/assets/icon.svg?v={v}\"", page, StringComparison.Ordinal);
        Assert.Contains($"href=\"/v/{v}/styles/app.css?v={v}\"", page, StringComparison.Ordinal);
        Assert.Contains($"src=\"/v/{v}/app/main.js?v={v}\"", page, StringComparison.Ordinal);
        Assert.Contains("href=\"/guide/\"", page, StringComparison.Ordinal);
        Assert.InRange(page.IndexOf("importmap", StringComparison.Ordinal), 1, page.IndexOf("/app/boot.js", StringComparison.Ordinal));
        Assert.Contains($"\"/app/\":\"/v/{v}/app/\"", page, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("/v/0123456789abcdef/app/main.js", "/app/main.js")]
    [InlineData("/v/0123456789abcdef/lib/a/b.mjs", "/lib/a/b.mjs")]
    [InlineData("/v/0123456789abcdef/api/about", null)]
    [InlineData("/v/0123456789abcdef/API/about", null)]
    [InlineData("/v/0123456789abcdef/app/../api/about", null)]
    [InlineData("/v/0123456789abcdef/index.html", null)]
    [InlineData("/v/0123456789abcdef//api/about", null)]
    [InlineData("/v/0123456789ABCDEF/app/main.js", null)]
    [InlineData("/v/0123456789abcdef/app/main.js\n", null)]
    [InlineData("/v/012/app/main.js", null)]
    [InlineData("/app/main.js", null)]
    public void Only_a_file_of_the_page_has_an_address_with_a_version(string path, string? plain) => Assert.Equal(plain, WebVersion.Plain(path, out _));

    [Fact]
    public async Task The_server_lets_a_browser_keep_the_files_of_now_and_nothing_else()
    {
        string folder = Path.Combine(Path.GetTempPath(), "ample-webversion-" + Guid.NewGuid().ToString("N"));
        using (OpenProject p = await ProjectStore.CreateAsync(new PhysicalFileSystem(), new SystemClock(), new GuidV7Generator(), folder, "none", null, CancellationToken.None))
        {
        }

        try
        {
            await using RunningServer server = await AmpleServer.StartAsync(new ServerOptions(folder, global::Ample.Testing.RepoRoot.Folder, LibraryHome: folder + "-library"));
            using HttpClient http = new() { BaseAddress = new Uri(server.Url) };
            using HttpResponseMessage front = await http.GetAsync("/");
            Assert.True(front.Headers.CacheControl!.NoStore);
            string page = await front.Content.ReadAsStringAsync();
            string[] files = [.. Address().Matches(page).Select(m => m.Groups[1].Value)];
            Assert.InRange(files.Length, 25, 200);
            foreach (string file in files)
            {
                using HttpResponseMessage answer = await http.GetAsync(file);
                Assert.True(answer.StatusCode == HttpStatusCode.OK, file);
                Assert.Contains("immutable", answer.Headers.CacheControl!.ToString(), StringComparison.Ordinal);
            }

            foreach (string file in new[] { "/v/0123456789abcdef/app/main.js", "/app/main.js" })   // of an older page, and the address without a version
            {
                using HttpResponseMessage answer = await http.GetAsync(file);
                Assert.Equal(HttpStatusCode.OK, answer.StatusCode);
                Assert.True(answer.Headers.CacheControl!.NoStore, file);
            }

            string now = files[0].Split('/')[2];
            using HttpResponseMessage missing = await http.GetAsync($"/v/{now}/app/not-there.js");
            Assert.Equal(HttpStatusCode.NotFound, missing.StatusCode);
            Assert.True(missing.Headers.CacheControl!.NoStore);
            foreach (string closed in new[] { "api/about", "API/about", "app/..%2f..%2fapi/about", "app/%2e%2e/%2e%2e/%2e%2e/api/about" })
            {
                using HttpResponseMessage answer = await http.GetAsync($"/v/{now}/{closed}");
                Assert.Contains(answer.StatusCode, new[] { HttpStatusCode.NotFound, HttpStatusCode.Unauthorized });   // the version opens no other route
            }
        }
        finally
        {
            foreach (string path in new[] { folder, folder + "-library" }) if (Directory.Exists(path)) Directory.Delete(path, true);
        }
    }

    [GeneratedRegex("(?:src|href)=\"(/v/[^\"]+)\"")]
    private static partial Regex Address();
}
