using Ample.Audio.IO;
using Ample.Core.Abstractions;

namespace Ample.Audio.Tests;

/// <summary>
/// Links that lead out only through another link, and links that send a walk round in a circle through two folders: the walk ends and nothing outside is reached.
/// A junction on Windows, a symbolic link elsewhere; a link that cannot be made fails the test instead of passing it.
/// </summary>
public sealed class LinkChainTests : IDisposable
{
    private readonly string folder = Directory.CreateTempSubdirectory("ample-linkchain-").FullName;

    public void Dispose()
    {
        foreach (string link in LinkWalk.FolderLinks(folder))
        {
            // a link goes first, so the delete never enters it; one that led through a link already removed points nowhere now (Linux) and goes with the recursive delete below
            TryDeleteLink(link);
        }

        if (Directory.Exists(folder)) Directory.Delete(folder, true);
    }

    // a missing path is not an error: on Linux deleting an outer link removes what an inner link saw
    private static void TryDeleteLink(string link)
    {
        try
        {
            if (Directory.Exists(link)) Directory.Delete(link);
        }
        catch (DirectoryNotFoundException)
        {
            // already gone with the link it went through
        }
    }

    [Fact]
    public async Task A_walk_through_two_folders_that_link_to_each_other_ends()
    {
        string root = Path.Combine(folder, "proj");
        Directory.CreateDirectory(Path.Combine(root, "a"));
        Directory.CreateDirectory(Path.Combine(root, "b"));
        File.WriteAllText(Path.Combine(root, "a", "one.txt"), "1");
        File.WriteAllText(Path.Combine(root, "b", "two.txt"), "2");
        Link(Path.Combine(root, "a", "to-b"), Path.Combine(root, "b"));
        Link(Path.Combine(root, "b", "to-a"), Path.Combine(root, "a"));

        Task<List<string>> walk = Task.Run(() => LinkWalk.Files(root).Select(f => Path.GetRelativePath(root, f).Replace('\\', '/')).Order(StringComparer.Ordinal).ToList());
        Assert.Same(walk, await Task.WhenAny(walk, Task.Delay(TimeSpan.FromSeconds(20))));

        // each folder is listed once directly and once through the link of the other; the way back into the branch is left out
        Assert.Equal(["a/one.txt", "a/to-b/two.txt", "b/to-a/one.txt", "b/two.txt"], await walk);
        Assert.Contains(LinkWalk.LeftOut(root), l => l.EndsWith("to-a", StringComparison.Ordinal) || l.EndsWith("to-b", StringComparison.Ordinal));
    }

    [Fact]
    public void A_link_that_leads_out_only_through_another_link_is_refused_and_not_walked()
    {
        string root = Path.Combine(folder, "proj"), outside = Path.Combine(folder, "outside");
        Directory.CreateDirectory(Path.Combine(root, "songs"));
        Directory.CreateDirectory(Path.Combine(outside, "inner"));
        File.WriteAllText(Path.Combine(outside, "inner", "secret.txt"), "secret");
        Link(Path.Combine(root, "hop"), outside);                                   // a link out, refused on its own
        Link(Path.Combine(root, "songs", "x"), Path.Combine(root, "hop", "inner"));  // its target is written inside the project, but passes the link above

        AmpleException refused = Assert.Throws<AmpleException>(() => ProjectPath.Resolve(new PhysicalFileSystem(), root, "songs/x/secret.txt"));
        Assert.Equal("AMP5203", refused.DiagnosticCode);
        Assert.DoesNotContain(LinkWalk.Files(root), f => f.EndsWith("secret.txt", StringComparison.Ordinal));
        Assert.Equal(Path.Combine(outside, "inner"), ProjectPath.Physical(Path.Combine(root, "songs", "x")), ignoreCase: OperatingSystem.IsWindows());
    }

    [Fact]
    public void A_link_inside_the_project_through_another_link_inside_stays_allowed()
    {
        string root = Path.Combine(folder, "proj");
        Directory.CreateDirectory(Path.Combine(root, "samples", "kit"));
        File.WriteAllText(Path.Combine(root, "samples", "kit", "kick.wav"), "k");
        Link(Path.Combine(root, "alias"), Path.Combine(root, "samples"));
        Link(Path.Combine(root, "kit"), Path.Combine(root, "alias", "kit"));

        Assert.EndsWith("kick.wav", ProjectPath.Resolve(new PhysicalFileSystem(), root, "kit/kick.wav"), StringComparison.Ordinal);
    }

    [UnixFact]
    public void A_sample_file_that_links_out_through_a_folder_link_is_left_out_of_the_folder()
    {
        string root = Path.Combine(folder, "proj"), outside = Path.Combine(folder, "outside");
        Directory.CreateDirectory(Path.Combine(root, "samples"));
        Directory.CreateDirectory(outside);
        File.WriteAllText(Path.Combine(outside, "secret.wav"), "secret");
        File.WriteAllText(Path.Combine(root, "samples", "kick.wav"), "k");
        Directory.CreateSymbolicLink(Path.Combine(root, "samples", "hop"), outside);
        File.CreateSymbolicLink(Path.Combine(root, "samples", "snare.wav"), Path.Combine("hop", "secret.wav"));   // its first target is written inside the folder

        Assert.Equal(["kick.wav"], Ample.Audio.Engine.EngineFiles.FilesIn(Path.Combine(root, "samples"), "*.wav").Select(Path.GetFileName));
    }

    private static void Link(string link, string target)
    {
        if (OperatingSystem.IsWindows())
        {
            Assert.True(Junction.TryCreate(link, target), $"could not make the junction {link}");
            return;
        }

        Directory.CreateSymbolicLink(link, target);   // needs no rights on Linux or macOS
    }
}
