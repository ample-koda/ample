namespace Ample.Playback.Host.Files;

/// <summary>The one rule for where a package entry may be written (a path from a package is text, not a place).</summary>
public static partial class PackagePaths
{
    // a short (8.3) name as Windows makes it: up to six characters, a tilde and a number, an extension of up to three
    [System.Text.RegularExpressions.GeneratedRegex(@"\A[^~]{0,6}~[0-9]{1,6}(\.[^.]{0,3})?\z")]
    private static partial System.Text.RegularExpressions.Regex ShortName();

    private static readonly HashSet<string> Reserved = new(StringComparer.OrdinalIgnoreCase)
    {
        "CON", "PRN", "AUX", "NUL", "COM1", "COM2", "COM3", "COM4", "COM5", "COM6", "COM7", "COM8", "COM9", "LPT1", "LPT2", "LPT3", "LPT4", "LPT5", "LPT6", "LPT7", "LPT8", "LPT9",
    };

    /// <summary>Works out the file for an entry inside <paramref name="root"/>, or says why not.</summary>
    /// <param name="root">The private folder (already made, with no links in it).</param>
    /// <param name="entryPath">The path the package gives, with forward slashes.</param>
    /// <param name="full">Gets the full path.</param>
    /// <param name="reason">Gets why it was refused.</param>
    /// <returns>True when the path is allowed.</returns>
    public static bool TryResolve(string root, string entryPath, out string full, out string reason)
    {
        full = string.Empty;
        reason = string.Empty;
        if (string.IsNullOrEmpty(entryPath) || entryPath.Length > 240) return Refuse("empty or too long", out reason);
        if (entryPath.Contains('\0', StringComparison.Ordinal) || entryPath.Contains('\\', StringComparison.Ordinal) || entryPath.Contains(':', StringComparison.Ordinal))
        {
            return Refuse("a backslash, a colon or a null character", out reason);
        }

        if (entryPath[0] == '/') return Refuse("an absolute path", out reason);
        string[] parts = entryPath.Split('/');
        foreach (string part in parts)
        {
            if (part.Length == 0 || part is "." or "..") return Refuse("an empty, '.' or '..' part", out reason);
            if (part.EndsWith(' ') || part.EndsWith('.') && part != ".ample") return Refuse("a part that ends in a space or a dot", out reason);
            if (part.Equals(".ample", StringComparison.OrdinalIgnoreCase)) return Refuse("the private folder", out reason);
            // Windows opens a folder by its short name too (".ample" is AMPLE~1): a part shaped like a short name is refused, whatever folder it names
            if (ShortName().IsMatch(part)) return Refuse("a short (8.3) file name", out reason);
            if (Reserved.Contains(part.Split('.')[0])) return Refuse("a reserved device name", out reason);
            if (part.IndexOfAny(Path.GetInvalidFileNameChars()) >= 0) return Refuse("an invalid character", out reason);
        }

        if (parts.Length == 1 && parts[0].Equals("project.json", StringComparison.OrdinalIgnoreCase)) return Refuse("the project file", out reason);
        string rootFull = Path.GetFullPath(root);
        string candidate = Path.GetFullPath(Path.Combine(rootFull, string.Join(Path.DirectorySeparatorChar, parts)));
        string relative = Path.GetRelativePath(rootFull, candidate);
        if (Path.IsPathRooted(relative) || relative == ".." || relative.StartsWith(".." + Path.DirectorySeparatorChar, StringComparison.Ordinal))
        {
            return Refuse("it leaves the folder", out reason);
        }

        full = candidate;
        return true;
    }

    private static bool Refuse(string why, out string reason)
    {
        reason = why;
        return false;
    }
}
