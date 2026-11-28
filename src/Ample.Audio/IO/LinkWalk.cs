using System.IO.Enumeration;

namespace Ample.Audio.IO;

/// <summary>
/// The recursive walks of a folder whose content another person made (a project, a task copy). A link (junction, symlink) is followed only while it stays inside
/// that folder and does not lead to a folder it is in, so a walk never reaches outside files and always ends.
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

    private static IEnumerable<(string Path, bool IsFolder)> Entries(string root, List<string>? left)
    {
        EnumerationOptions every = new() { AttributesToSkip = 0, IgnoreInaccessible = false };
        Stack<(string Folder, string Real)> open = new([(root, root)]);
        while (open.Count > 0)
        {
            (string folder, string real) = open.Pop();
            foreach (FileSystemInfo entry in new DirectoryInfo(folder).EnumerateFileSystemInfos("*", every))
            {
                string target = Path.Combine(real, entry.Name);
                if (entry.LinkTarget is not null)
                {
                    target = Path.GetFullPath(entry.ResolveLinkTarget(true)?.FullName ?? entry.FullName);
                    bool loops = entry is DirectoryInfo && ProjectPath.IsInside(target, Path.Combine(real, entry.Name));
                    if (!ProjectPath.IsInside(root, target) || loops)
                    {
                        left?.Add(entry.FullName);
                        continue;
                    }
                }

                bool isFolder = entry is DirectoryInfo;
                if (isFolder) open.Push((entry.FullName, target));
                yield return (entry.FullName, isFolder);
            }
        }
    }
}
