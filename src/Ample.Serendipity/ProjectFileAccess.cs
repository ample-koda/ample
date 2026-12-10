using System.IO;
using Ample.Audio.IO;
using Ample.Core.Abstractions;

namespace Ample.Serendipity;

/// <summary>
/// One rule for the editors that read and write a file a song names (lyrics, note types, speech marks; plan/native-studio-gaps.md I): the path is resolved inside the
/// project with <see cref="ProjectPath.Resolve(IFileSystem, string, string, IReadOnlyCollection{string}?)"/> (a link that leads out is refused), the private folder is
/// refused, and a text is read only up to a size.
/// </summary>
public static class ProjectFileAccess
{
    /// <summary>The largest text an editor reads.</summary>
    public const long MaxTextBytes = ProjectPath.MaxTextBytes;

    /// <summary>The full path of a project path, or null when it is empty, private, leaves the project or goes through a link out of it.</summary>
    /// <param name="projectRoot">The project folder.</param>
    /// <param name="relative">The path as the song writes it.</param>
    public static string? Resolve(string projectRoot, string? relative)
    {
        string path = (relative ?? string.Empty).Trim().Trim('"').Trim();
        if (path.Length == 0 || ProjectPath.IsPrivate(path)) return null;
        try
        {
            string full = ProjectPath.Resolve(new PhysicalFileSystem(), projectRoot, path);
            string back = Path.GetRelativePath(Path.GetFullPath(projectRoot), full).Replace(Path.DirectorySeparatorChar, '/');
            return ProjectPath.IsPrivate(back) ? null : full;   // a spelling that only looks public (./.ample, a/../.ample) is checked on the resolved path too
        }
        catch (Exception ex) when (ex is ArgumentException or UnauthorizedAccessException or IOException or NotSupportedException or AmpleException)
        {
            return null;
        }
    }

    /// <summary>The text of a project file: empty when it is not there yet, null when it cannot be read (outside, too big, unreadable).</summary>
    /// <param name="projectRoot">The project folder.</param>
    /// <param name="relative">The path.</param>
    public static string? ReadText(string projectRoot, string? relative)
    {
        if (Resolve(projectRoot, relative) is not { } full) return null;
        try
        {
            FileInfo info = new(full);
            if (!info.Exists) return string.Empty;
            return info.Length > MaxTextBytes ? null : File.ReadAllText(full);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return null;
        }
    }
}
