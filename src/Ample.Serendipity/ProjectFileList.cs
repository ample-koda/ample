using System.IO;

namespace Ample.Serendipity;

/// <summary>The files of a project a "file" parameter can point to (plan/native-studio-gaps.md F1): relative paths with forward slashes, filtered by extension, capped.</summary>
public static class ProjectFileList
{
    /// <summary>The most files offered (a project can hold thousands of samples).</summary>
    public const int Cap = 300;

    private static readonly HashSet<string> SkippedFolders = new(StringComparer.OrdinalIgnoreCase) { ".ample", ".git", "bin", "obj", "node_modules" };

    /// <summary>Lists the files of a project folder.</summary>
    /// <param name="projectRoot">The project folder.</param>
    /// <param name="accept">The extensions the parameter takes (with or without the dot, any case), or null or empty for every file.</param>
    /// <returns>The relative paths, sorted, at most <see cref="Cap"/>; links and the private folder are left out.</returns>
    public static IReadOnlyList<string> For(string projectRoot, IReadOnlyList<string>? accept)
    {
        if (!Directory.Exists(projectRoot)) return [];
        HashSet<string> extensions = new(
            (accept ?? []).Where(a => !string.IsNullOrWhiteSpace(a)).Select(a => "." + a.Trim().TrimStart('.')),
            StringComparer.OrdinalIgnoreCase);
        List<string> found = [];
        Stack<string> folders = new();
        folders.Push(Path.GetFullPath(projectRoot));
        while (folders.Count > 0 && found.Count < Cap * 4)
        {
            string folder = folders.Pop();
            foreach (string directory in Directory.EnumerateDirectories(folder))
            {
                if (SkippedFolders.Contains(Path.GetFileName(directory)) || new DirectoryInfo(directory).Attributes.HasFlag(FileAttributes.ReparsePoint)) continue;
                folders.Push(directory);
            }

            foreach (string file in Directory.EnumerateFiles(folder))
            {
                if (extensions.Count > 0 && !extensions.Contains(Path.GetExtension(file))) continue;
                if (new FileInfo(file).Attributes.HasFlag(FileAttributes.ReparsePoint)) continue;
                found.Add(Path.GetRelativePath(projectRoot, file).Replace('\\', '/'));
            }
        }

        return [.. found.Order(StringComparer.OrdinalIgnoreCase).Take(Cap)];
    }

    /// <summary>
    /// True when a file value points at nothing the song can read: a path that leaves the project (also through a link) or a file that is not there. An empty value, a
    /// value with an expression (a parenthesis) and a URL are not flagged. The path is resolved with ProjectPath.Resolve (links that lead out count as outside).
    /// </summary>
    /// <param name="projectRoot">The project folder.</param>
    /// <param name="value">The value as written (bare or quoted).</param>
    /// <param name="folder">True for a sample-set parameter: the value names a folder.</param>
    public static bool IsMissing(string projectRoot, string? value, bool folder = false)
    {
        string bare = (value ?? string.Empty).Trim().Trim('"').Trim();
        if (bare.Length == 0 || bare.Contains('(', StringComparison.Ordinal) || bare.Contains("://", StringComparison.Ordinal)) return false;
        if (folder && Ample.Language.DrumKitCatalog.All.Any(k => k.Name == bare)) return false;   // a built-in kit is no folder
        try
        {
            string full = Ample.Audio.IO.ProjectPath.Resolve(new Ample.Audio.IO.PhysicalFileSystem(), projectRoot, bare);
            return folder ? !Directory.Exists(full) : !File.Exists(full);
        }
        catch (Exception ex) when (ex is Ample.Core.Abstractions.AmpleException or ArgumentException or IOException or NotSupportedException or UnauthorizedAccessException)
        {
            return true;
        }
    }

    /// <summary>The value as it is written in the song: bare, or in quotes when the path has a space.</summary>
    public static string Written(string relativePath) => relativePath.Contains(' ', StringComparison.Ordinal) ? "\"" + relativePath + "\"" : relativePath;
}
