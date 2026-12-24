using System.Text;
using Ample.Audio.IO;
using Ample.Storage.Projects;
using Ample.VisualStudio.Remote;

namespace Ample.Server.Tests;

/// <summary>The private folder (.ample) of a project is not readable or writable through the text-file API, whatever way the path is spelled.</summary>
public sealed class PrivateFolderTests
{
    private static string FindAmpleRoot()
    {
        return global::Ample.Testing.RepoRoot.Folder;
    }

    [Theory]
    [InlineData(".ample/project.json")]
    [InlineData("./.ample/project.json")]
    [InlineData("sub/../.ample/project.json")]
    [InlineData("sub\\..\\.ample\\project.json")]
    [InlineData(".AMPLE/project.json")]
    [InlineData(".ample//project.json")]
    [Trait("Speed", "Slow")]
    public async Task The_text_file_api_never_reads_or_writes_the_private_folder(string path)
    {
        string server = Path.Combine(Path.GetTempPath(), "ample-priv-" + Guid.NewGuid().ToString("N"));
        string home = server + "-home";
        using (OpenProject p = await ProjectStore.CreateAsync(new PhysicalFileSystem(), new SystemClock(), new GuidV7Generator(), server, "demo", null, CancellationToken.None))
        {
            _ = p;
        }

        AuthService.SetPassword(home, "koda", "a-long-password");
        await using RunningServer running = await AmpleServer.StartAsync(new ServerOptions(server, FindAmpleRoot(), LibraryHome: home) { Login = true });
        try
        {
            using RemoteClient client = new(new RemoteOptions { Url = running.Url, User = "koda", PasswordProvider = () => "a-long-password" });
            string read = await Try(() => client.GetStringAsync("/api/file?path=" + Uri.EscapeDataString(path)));
            Assert.StartsWith("refused", read, StringComparison.Ordinal);

            string poc = path.Replace("project.json", "poc-" + Guid.NewGuid().ToString("N")[..6] + ".txt", StringComparison.Ordinal);
            string json = "{\"path\":" + System.Text.Json.JsonSerializer.Serialize(poc) + ",\"text\":\"x\"}";
            HttpRequestMessage Put(string root) => new(HttpMethod.Put, root + "/api/file") { Content = new StringContent(json, Encoding.UTF8, "application/json") };
            using HttpResponseMessage put = await client.SendAsync(Put);
            string write = ((int)put.StatusCode).ToString(System.Globalization.CultureInfo.InvariantCulture);
            string created = string.Join(",", Directory.GetFiles(Path.Combine(server, ".ample"), "poc-*", SearchOption.AllDirectories));
            Assert.True(created.Length == 0, "written into the private folder via '" + poc + "' (" + write + "): " + created);
        }
        finally
        {
            try { Directory.Delete(server, true); Directory.Delete(home, true); }
            catch (IOException) { }
        }
    }

    [Theory]
    [InlineData(".ample", true)]
    [InlineData(".ample/x.json", true)]
    [InlineData("./.ample/x.json", true)]
    [InlineData("a/../.ample/x.json", true)]
    [InlineData("a\\..\\.AMPLE\\x.json", true)]
    [InlineData(".Ample//x.json", true)]
    [InlineData("AMPLE~1/x.json", true)]
    [InlineData("a/../ample~12/x.json", true)]
    [InlineData(".ample./x.json", true)]
    [InlineData(".ample /x.json", true)]
    [InlineData(".ample::$INDEX_ALLOCATION/x.json", true)]
    [InlineData("AMPLE~1./x.json", true)]
    [InlineData("AMPLE~1 /x.json", true)]
    [InlineData("ample~2. ./x.json", true)]
    [InlineData("AMPLE~1::$INDEX_ALLOCATION/x.json", true)]
    [InlineData("AMPLE~.", false)]
    [InlineData("AMPLE~1a.", false)]
    [InlineData("AMPLE~", false)]
    [InlineData("AMPLE~x", false)]
    [InlineData("AMPLE~1a", false)]
    [InlineData("songs/AMPLE~1", false)]
    [InlineData("a/.ample/x.json", false)]
    [InlineData(".amplet", false)]
    [InlineData("samples/.ample", false)]
    [InlineData("song.amplet", false)]
    [InlineData("", false)]
    public void IsPrivate_looks_at_the_resolved_path_not_at_the_text(string path, bool expected) =>
        Assert.Equal(expected, ProjectPath.IsPrivate(path));

    [Theory]
    [InlineData("AMPLE~1/auth.json")]
    [InlineData("songs/ample~2/x")]
    [InlineData("AMPLE~1./auth.json")]
    [InlineData("AMPLE~1 /auth.json")]
    [InlineData("songs/ample~2. ./x")]
    public void The_short_windows_name_of_the_private_folder_is_not_a_project_path(string path) =>
        Assert.Equal("AMP5202", Assert.Throws<Ample.Core.Abstractions.AmpleException>(() => ProjectPath.Resolve(Path.GetTempPath(), path)).DiagnosticCode);

    /// <summary>
    /// Every spelling Windows opens the private folder by, for the name itself and for its short alias: the two checks give the same answer (finding 171).
    /// </summary>
    [Theory]
    [InlineData("")]
    [InlineData(".")]
    [InlineData("..")]
    [InlineData(" ")]
    [InlineData(". .")]
    [InlineData("::$INDEX_ALLOCATION")]
    public void The_name_and_the_short_name_are_known_with_every_ending(string ending)
    {
        foreach (string name in new[] { ".ample", ".AMPLE", "AMPLE~1", "ample~12" })
        {
            Assert.True(ProjectPath.IsPrivate(name + ending + "/x.json"), name + ending);
            Assert.True(ProjectPath.IsPrivate("songs/" + name + ending + "/x.json", anyDepth: true), name + ending);
        }

        Assert.True(ProjectPath.IsShortAliasOfPrivate("AMPLE~1" + ending));
        Assert.False(ProjectPath.IsShortAliasOfPrivate("AMPLE~1a" + ending));
    }

    private static async Task<string> Try(Func<Task<string>> call)
    {
        try { return "ok:" + (await call()).Length; }
        catch (RemoteRequestException ex) { return "refused:" + ex.Status; }
    }
}
