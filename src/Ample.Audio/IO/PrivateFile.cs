using Ample.Core.Abstractions;

namespace Ample.Audio.IO;

/// <summary>
/// Reads and writes the small files AMPLE keeps in the private folder of a project (<c>.ample</c>). A project folder can come from somebody else, and a link in it, at the file or at a
/// folder on the way, would lead the write to any file of the person (security finding 221). A link in the place of <c>.ample</c> itself is not judged here: a person may have made
/// it on purpose, so StorageFolders.EnsureOwn (Ample.Storage) asks about it before a project is opened (finding 185).
/// </summary>
public static class PrivateFile
{
    /// <summary>Replaces a file of the private folder with UTF-8 text; a link in its place is replaced, never followed. Its folder is made when it is not there.</summary>
    /// <param name="projectRoot">The project folder.</param>
    /// <param name="file">The full path of the file, in the private folder.</param>
    /// <param name="text">The text.</param>
    /// <exception cref="AmpleException">AMP5203 when a folder on the way is a link that leads out of the private folder.</exception>
    public static void ReplaceText(string projectRoot, string file, string text) => AtomicFile.ReplaceText(Place(projectRoot, file), text);

    /// <summary>
    /// Adds UTF-8 text to a file of the private folder. Adding to a file keeps what is in it, so a link in its place cannot be replaced without losing the file it leads to: it is refused.
    /// </summary>
    /// <param name="projectRoot">The project folder.</param>
    /// <param name="file">The full path of the file, in the private folder.</param>
    /// <param name="text">The text.</param>
    /// <exception cref="AmpleException">AMP5203 when the file is a link, or a folder on the way is one that leads out of the private folder.</exception>
    public static void AppendText(string projectRoot, string file, string text)
    {
        string full = Place(projectRoot, file);
        Refuse(projectRoot, full);
        // security-ok: neither the file nor a folder on the way is a link, checked above
        File.AppendAllText(full, text);
    }

    /// <summary>Refuses to read a file of the private folder through a link: what it leads to would be taken for a file of the project.</summary>
    /// <param name="projectRoot">The project folder.</param>
    /// <param name="file">The full path of the file, in the private folder.</param>
    /// <exception cref="AmpleException">AMP5203 when the file is a link, or a folder on the way is one that leads out of the private folder.</exception>
    public static void Refuse(string projectRoot, string file)
    {
        string full = Checked(projectRoot, file);
        if (new FileInfo(full).LinkTarget is not null) throw Linked(projectRoot, full);
    }

    // the full path, its folder made
    private static string Place(string projectRoot, string file)
    {
        string full = Checked(projectRoot, file);
        Directory.CreateDirectory(Path.GetDirectoryName(full)!);
        return full;
    }

    private static string Checked(string projectRoot, string file)
    {
        ArgumentNullException.ThrowIfNull(projectRoot);
        ArgumentNullException.ThrowIfNull(file);
        string own = Path.Combine(Path.GetFullPath(projectRoot), ".ample"), full = Path.GetFullPath(file);
        string relative = Path.GetRelativePath(own, full);
        if (full == own || !ProjectPath.IsInside(own, full)) throw new ArgumentException("The file is not in the private folder of the project.", nameof(file));
        string[] parts = relative.Split(Path.DirectorySeparatorChar);
        string folder = own;
        foreach (string part in parts[..^1])
        {
            folder = Path.Combine(folder, part);
            if (new DirectoryInfo(folder).LinkTarget is not null && !ProjectPath.IsPhysicallyInside(own, folder)) throw Linked(projectRoot, folder);
        }

        return full;
    }

    private static AmpleException Linked(string projectRoot, string place) => new(
        "AMP5203",
        $"'{Path.GetRelativePath(Path.GetFullPath(projectRoot), place).Replace('\\', '/')}' is a link to another place, so AMPLE does not use it for this project. Remove the link and try again.");
}
