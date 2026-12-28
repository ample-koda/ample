using Ample.Audio.IO;

namespace Ample.Tests.Common;

/// <summary>
/// A folder link for a test of the link rules (#2523, CLAUDE.md security rule 12): a junction on Windows (no special right needed), a symbolic link
/// elsewhere. It always makes the link or fails the test, so a link test runs on every platform instead of returning early where no junction can be made.
/// </summary>
public static class TestLinks
{
    /// <summary>Makes a folder link at <paramref name="link"/> that leads to <paramref name="target"/>.</summary>
    /// <param name="link">The path of the link (must not exist).</param>
    /// <param name="target">The folder it leads to.</param>
    public static void Folder(string link, string target)
    {
        if (OperatingSystem.IsWindows())
        {
            Assert.True(Junction.TryCreate(link, target), $"a junction could not be made at {link}");
            return;
        }

        System.IO.Directory.CreateSymbolicLink(link, target);
        Assert.True(System.IO.Directory.Exists(link), $"the symbolic link {link} does not lead to a folder");
    }

    /// <summary>
    /// Deletes a test folder that may hold folder links: each link is taken away first, without going into it, then the rest. A recursive delete that meets a
    /// junction is refused on Windows ("access denied"), while the junction alone can be deleted.
    /// </summary>
    /// <param name="folder">The folder to delete.</param>
    public static void DeleteTree(string folder)
    {
        if (!System.IO.Directory.Exists(folder)) return;
        foreach (string dir in System.IO.Directory.EnumerateDirectories(folder))
        {
            if (new System.IO.DirectoryInfo(dir).Attributes.HasFlag(System.IO.FileAttributes.ReparsePoint)) System.IO.Directory.Delete(dir, recursive: false);
            else DeleteTree(dir);
        }

        System.IO.Directory.Delete(folder, recursive: true);
    }
}
