using System.IO.Enumeration;

namespace Ample.Audio.IO;

/// <summary>
/// The recursive walks of a folder whose content another person made (a project, a task copy). A link (junction, symlink) is followed only while it stays inside
/// that folder, does not lead to a folder it is in and does not lead into a private folder (.ample), so a walk never reaches outside or private files under
/// another name and always ends (security findings 80 and 122).
/// </summary>
public static class LinkWalk
{
    /// <summary>The files below a folder.</summary>
    /// <param name="root">The folder.</param>
    /// <param name="pattern">A file name pattern with <c>*</c> and <c>?</c>.</param>
    public static IEnumerable<string> Files(string root, string pattern = "*") =>
        Entries(Path.GetFullPath(root), null)
            .Where(e => !e.IsFolder && FileSystemName.MatchesSimpleExpression(pattern, Path.GetFileName(e.Path)))
            .Select(e => e.Path);

    /// <summary>The folders below a folder.</summary>
    /// <param name="root">The folder.</param>
    public static IEnumerable<string> Folders(string root) => Entries(Path.GetFullPath(root), null).Where(e => e.IsFolder).Select(e => e.Path);

    /// <summary>The links a walk leaves out, as full paths.</summary>
    /// <param name="root">The folder.</param>
    public static IReadOnlyList<string> LeftOut(string root)
    {
        List<string> left = [];
        _ = Entries(Path.GetFullPath(root), left).Count();
        return left;
    }

    /// <summary>The folder links below a folder, deepest first, without entering any of them (for removing them before a tree is deleted).</summary>
    /// <param name="root">The folder.</param>
    public static IReadOnlyList<string> FolderLinks(string root)
    {
        EnumerationOptions every = new() { AttributesToSkip = 0, IgnoreInaccessible = false };
        List<string> links = [];
        Stack<string> open = new([Path.GetFullPath(root)]);
        while (open.Count > 0)
        {
            foreach (DirectoryInfo folder in new DirectoryInfo(open.Pop()).EnumerateDirectories("*", every))
            {
                if (folder.Attributes.HasFlag(FileAttributes.ReparsePoint)) links.Add(folder.FullName);
                else open.Push(folder.FullName);
            }
        }

        return [.. links.OrderByDescending(l => l.Length)];
    }

    /// <summary>
    /// Deletes a folder that may hold folder links, and never what they lead to: each link goes first, then the rest. On Windows a recursive delete that meets
    /// a junction takes the link away, says that it failed all the same, and leaves the folder of the link.
    /// </summary>
    /// <param name="root">The folder.</param>
    public static void DeleteTree(string root)
    {
        foreach (string link in FolderLinks(root))
        {
            if (Directory.Exists(link)) Directory.Delete(link, false);
        }

        Directory.Delete(root, true);
    }

    private static IEnumerable<(string Path, bool IsFolder)> Entries(string root, List<string>? left)
    {
        EnumerationOptions every = new() { AttributesToSkip = 0, IgnoreInaccessible = false };
        string rootReal = ProjectPath.Physical(root);
        // each folder carries where it really is and the real folders of its branch of the walk: a link back into one of them would never end
        Stack<(string Folder, string Real, string[] Branch)> open = new([(root, rootReal, [rootReal])]);
        while (open.Count > 0)
        {
            (string folder, string real, string[] branch) = open.Pop();
            foreach (FileSystemInfo entry in new DirectoryInfo(folder).EnumerateFileSystemInfos("*", every))
            {
                string target = Path.Combine(real, entry.Name);
                if (entry.LinkTarget is not null)
                {
                    target = ProjectPath.Physical(entry.FullName);   // where it really ends, a link on the way included
                    bool loops = entry is DirectoryInfo && branch.Any(above => ProjectPath.IsInside(target, above));
                    // a link into a private folder (.ample) is left out too: a walk of a project must not carry its private files under another name (finding 122)
                    bool intoPrivate = ProjectPath.IsInside(rootReal, target) && ProjectPath.IsPrivate(Path.GetRelativePath(rootReal, target), anyDepth: true);
                    if (!ProjectPath.IsInside(rootReal, target) || loops || intoPrivate)
                    {
                        left?.Add(entry.FullName);
                        continue;
                    }
                }

                bool isFolder = entry is DirectoryInfo;
                if (isFolder) open.Push((entry.FullName, target, [.. branch, target]));
                yield return (entry.FullName, isFolder);
            }
        }
    }
}
