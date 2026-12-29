using System.Runtime.InteropServices;
using Ample.Audio.IO;
using Ample.Core.Abstractions;
using Ample.Storage.Projects;
using Ample.VisualStudio.Remote;

namespace Ample.Server.Tests;

/// <summary>
/// A short (8.3) name opens the same file or folder as its long name, in a form a text check cannot know: Wine names .ample <c>_AMP~4GU</c>, and NTFS
/// gives <c>AM&lt;hex&gt;~1</c> once four names share <c>AMPLE~n</c>. Only the names a folder lists are project paths (security finding 3367).
/// </summary>
public sealed class ShortNameAliasTests
{
    [Theory]
    [InlineData("_AMP~4GU", false)]
    [InlineData("AM3F1A~1", false)]
    [InlineData(".ample", true)]
    [InlineData(".AMPLE", true)]
    [InlineData("take~1.wav", true)]
    public void Only_a_name_the_folder_lists_is_listed(string name, bool expected) =>
        Assert.Equal(expected, ProjectPath.IsListed(name, [".ample", "songs", "take~1.wav", null]));

    [Fact]
    public void A_listed_name_with_a_tilde_and_a_name_that_is_not_there_are_not_another_name()
    {
        string root = Directory.CreateTempSubdirectory("ample-alias-").FullName;
        try
        {
            File.WriteAllText(Path.Combine(root, "take~1.wav"), "x");
            Directory.CreateDirectory(Path.Combine(root, "old~2"));
            Assert.False(ProjectPath.IsAnotherName(Path.Combine(root, "take~1.wav")));
            Assert.False(ProjectPath.IsAnotherName(Path.Combine(root, "old~2")));
            Assert.False(ProjectPath.IsAnotherName(Path.Combine(root, "_AMP~4GU")));
            Assert.EndsWith("take~1.wav", ProjectPath.Resolve(new PhysicalFileSystem(), root, "take~1.wav"), StringComparison.Ordinal);
            Assert.EndsWith("x.wav", ProjectPath.Resolve(new PhysicalFileSystem(), root, "old~2/x.wav"), StringComparison.Ordinal);
        }
        finally
        {
            Directory.Delete(root, recursive: true);
        }
    }

    /// <summary>
    /// Four folders that NTFS also calls AMPLE~1 to AMPLE~4 come first, so .ample gets a hashed short name. Under Wine every long name has a hashed one.
    /// A volume without short names gives the long name back, and then there is no other name to refuse.
    /// </summary>
    [WindowsFact("short 8.3 names")]
    public void The_short_name_of_the_private_folder_is_refused_in_any_form()
    {
        string root = Directory.CreateTempSubdirectory("ample-alias-").FullName;
        try
        {
            foreach (string decoy in new[] { "a mple", "am ple", "amp le", "ampl e" }) Directory.CreateDirectory(Path.Combine(root, decoy));
            string ample = Directory.CreateDirectory(Path.Combine(root, ".ample")).FullName;
            File.WriteAllText(Path.Combine(ample, "project.json"), "{}");
            string alias = Path.GetFileName(ShortName(ample));
            Assert.False(string.IsNullOrEmpty(alias));
            if (!string.Equals(alias, ".ample", StringComparison.OrdinalIgnoreCase))
            {
                Assert.True(ProjectPath.IsAnotherName(Path.Combine(root, alias)), alias);
                AmpleException refused = Assert.Throws<AmpleException>(() => ProjectPath.Resolve(new PhysicalFileSystem(), root, alias + "/project.json"));
                Assert.Equal("AMP5202", refused.DiagnosticCode);
            }

            Assert.EndsWith("project.json", ProjectPath.Resolve(new PhysicalFileSystem(), root, "a mple/project.json"), StringComparison.Ordinal);
        }
        finally
        {
            Directory.Delete(root, recursive: true);
        }
    }

    /// <summary>
    /// .NET turns a short name into the long one while it makes the full path, so a check of the result alone sees an ordinary name. Every form of the resolver
    /// refuses the short name of any file or folder, at any depth, and takes a name of that shape that is the real one or that does not exist yet.
    /// </summary>
    [WindowsFact("short 8.3 names")]
    public void A_short_name_is_refused_by_every_form_of_the_resolver_and_an_own_name_with_a_tilde_is_not()
    {
        string root = Directory.CreateTempSubdirectory("ample-alias-").FullName;
        try
        {
            string songs = Directory.CreateDirectory(Path.Combine(root, "songs of this year")).FullName;
            string take = Path.Combine(songs, "a long name of a take.wav");
            File.WriteAllText(take, "x");
            Directory.CreateDirectory(Path.Combine(root, "old~2"));
            File.WriteAllText(Path.Combine(root, "old~2", "x.wav"), "x");
            string folderAlias = Path.GetFileName(ShortName(songs)), fileAlias = Path.GetFileName(ShortName(take));
            Func<string, string>[] forms =
            [
                path => ProjectPath.Resolve(root, path),
                path => ProjectPath.Resolve(new PhysicalFileSystem(), root, path),
                path => Ample.Audio.Engine.EngineFiles.Resolve(root, path),
            ];
            foreach (Func<string, string> resolve in forms)
            {
                if (folderAlias != "songs of this year")
                {
                    string[] written =
                    [
                        folderAlias,
                        folderAlias + "/a long name of a take.wav",
                        "./" + folderAlias.ToLowerInvariant() + "/new.wav",
                        "old~2/../" + folderAlias + "\\new.wav",
                    ];
                    foreach (string path in written)
                    {
                        Assert.Equal("AMP5202", Assert.Throws<AmpleException>(() => resolve(path)).DiagnosticCode);
                    }
                }

                if (fileAlias != "a long name of a take.wav")
                {
                    Assert.Equal("AMP5202", Assert.Throws<AmpleException>(() => resolve("songs of this year/" + fileAlias)).DiagnosticCode);
                }

                foreach (string path in new[] { "old~2/x.wav", "OLD~2/X.wav", "old~2/new~1.wav", "new~1/new~1.wav", "Songs of this Year/new~1.wav" })
                {
                    Assert.Equal(Path.Combine(root, path.Replace('/', '\\')), resolve(path), ignoreCase: true);
                }
            }
        }
        finally
        {
            Directory.Delete(root, recursive: true);
        }
    }

    /// <summary>The text-file route of the server, on the disk of this machine: a private folder with a hashed short name is not read or written by it.</summary>
    [WindowsFact("short 8.3 names")]
    [Trait("Speed", "Slow")]
    public async Task The_file_route_does_not_reach_the_private_folder_by_its_short_name()
    {
        string server = Path.Combine(Path.GetTempPath(), "ample-alias-" + Guid.NewGuid().ToString("N")), home = server + "-home";
        using (OpenProject made = await ProjectStore.CreateAsync(new PhysicalFileSystem(), new SystemClock(), new GuidV7Generator(), server, "demo", null, CancellationToken.None))
        {
            _ = made;
        }

        // .ample gets its short name when it is made or renamed, so it steps aside until the four plain ones are taken
        string ample = Path.Combine(server, ".ample"), aside = Path.Combine(server, "aside");
        Directory.Move(ample, aside);
        foreach (string decoy in new[] { "a mple", "am ple", "amp le", "ampl e" }) Directory.CreateDirectory(Path.Combine(server, decoy));
        Directory.Move(aside, ample);
        string alias = Path.GetFileName(ShortName(ample));
        AuthService.SetPassword(home, "koda", "a-long-password");
        await using RunningServer running = await AmpleServer.StartAsync(new ServerOptions(server, global::Ample.Testing.RepoRoot.Folder, LibraryHome: home) { Login = true });
        try
        {
            using RemoteClient client = new(new RemoteOptions { Url = running.Url, User = "koda", PasswordProvider = () => "a-long-password" });
            using HttpResponseMessage read = await client.SendAsync(root => new HttpRequestMessage(HttpMethod.Get, root + "/api/file?path=" + Uri.EscapeDataString(alias + "/project.json")));
            Assert.False(read.IsSuccessStatusCode, alias + "/project.json was read");
            string json = "{\"path\":" + System.Text.Json.JsonSerializer.Serialize(alias + "/probe.txt") + ",\"text\":\"x\"}";
            using HttpResponseMessage write = await client.SendAsync(root => new HttpRequestMessage(HttpMethod.Put, root + "/api/file")
            {
                Content = new StringContent(json, System.Text.Encoding.UTF8, "application/json"),
            });
            Assert.False(File.Exists(Path.Combine(ample, "probe.txt")), alias + "/probe.txt was written");
            Assert.False(write.IsSuccessStatusCode);
        }
        finally
        {
            try { Directory.Delete(server, true); Directory.Delete(home, true); }
            catch (IOException) { }
        }
    }

    private static string ShortName(string path)
    {
        char[] buffer = new char[1024];
        int length = GetShortPathNameW(path, buffer, buffer.Length);
        return length is > 0 and < 1024 ? new string(buffer, 0, length) : path;
    }

    [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern int GetShortPathNameW(string longPath, [Out] char[] shortPath, int length);
}
