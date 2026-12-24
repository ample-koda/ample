using Ample.Core.Abstractions;

namespace Ample.Audio.IO;

/// <summary>Turns user-supplied relative paths into safe absolute paths inside a project (or inside a registered link). Rejects <c>..</c> escapes, absolute paths, reserved Windows names, invalid characters and symbolic links that lead outside.</summary>
public static class ProjectPath
{
    private static readonly string[] Reserved = ["CON", "PRN", "AUX", "NUL", "COM0", "COM1", "COM2", "COM3", "COM4", "COM5", "COM6", "COM7", "COM8", "COM9", "LPT0", "LPT1", "LPT2", "LPT3", "LPT4", "LPT5", "LPT6", "LPT7", "LPT8", "LPT9"];
    private static readonly char[] Invalid = ['<', '>', ':', '"', '|', '?', '*'];

    /// <summary>
    /// Whether a relative path lies in the private folder (.ample) of a project, however it is written: with "./", with "a/../", in other letter
    /// case (the file system of Windows and macOS ignores it), or with backslashes. Check this, never a prefix of the raw text.
    /// </summary>
    public static bool IsPrivate(string relative) => IsPrivate(relative, anyDepth: false);

    /// <summary>
    /// <see cref="IsPrivate(string)"/>; with <paramref name="anyDepth"/> also a private folder deeper in the path (the .ample of a project inside the
    /// project), as an export wants.
    /// </summary>
    /// <param name="relative">The path relative to the project.</param>
    /// <param name="anyDepth">Whether a private folder at any depth counts, not only the one of the project itself.</param>
    /// <returns>True when the path lies in a private folder.</returns>
    public static bool IsPrivate(string relative, bool anyDepth)
    {
        ArgumentNullException.ThrowIfNull(relative);
        List<string> segments = [];
        foreach (string part in relative.Replace('\\', '/').Split('/'))
        {
            if (part.Length == 0 || part == ".") continue;
            if (part == "..")
            {
                if (segments.Count > 0) segments.RemoveAt(segments.Count - 1);
                continue;
            }

            segments.Add(part);
        }

        return anyDepth ? segments.Exists(IsPrivateName) : segments.Count > 0 && IsPrivateName(segments[0]);
    }

    // .ample in any spelling Windows opens it by: other case, trailing dots or spaces, a stream name behind it, the 8.3 alias
    private static bool IsPrivateName(string segment) =>
        AsOpened(segment).Equals(".ample", StringComparison.OrdinalIgnoreCase) || IsShortAliasOfPrivate(segment);

    // the name Windows opens for a segment: without a stream (".ample::$INDEX_ALLOCATION" is the folder itself) and without the dots and spaces at the end
    private static string AsOpened(string segment)
    {
        int stream = segment.IndexOf(':', StringComparison.Ordinal);
        return (stream < 0 ? segment : segment[..stream]).TrimEnd(' ', '.');
    }

    /// <summary>
    /// Whether a path inside a project, where it really is on the disk (<see cref="Physical"/>), lies in the private folder of that project: a link
    /// (a junction or a symbolic link) inside the project that leads into .ample. The text of the path does not show it, <see cref="IsPrivate(string)"/>
    /// decides on the real place.
    /// </summary>
    /// <param name="root">The project folder.</param>
    /// <param name="full">The full path, inside the project.</param>
    /// <returns>True when the real place is in the private folder of the project.</returns>
    public static bool LeadsIntoPrivate(string root, string full)
    {
        string rootReal = Physical(root), real = Physical(full);
        return IsInside(rootReal, real) && IsPrivate(Path.GetRelativePath(rootReal, real));
    }

    /// <summary>
    /// True for <c>AMPLE~1</c>, <c>ample~2</c> and so on: the 8.3 short name Windows gives to <c>.ample</c> (the dot is dropped), which opens the same folder.
    /// A check of the name <c>.ample</c> alone misses it. Dots and spaces at the end are dropped first, as Windows does (<c>AMPLE~1.</c> opens it too).
    /// </summary>
    public static bool IsShortAliasOfPrivate(string segment)
    {
        ArgumentNullException.ThrowIfNull(segment);
        string name = AsOpened(segment);
        return name.StartsWith("AMPLE~", StringComparison.OrdinalIgnoreCase) && name.Length > 6 && name.AsSpan(6).IndexOfAnyExceptInRange('0', '9') < 0;
    }

    /// <summary>Resolves a relative path inside a root. Never touches the disk.</summary>
    /// <exception cref="AmpleException">AMP5201 (escapes or absolute) or AMP5202 (invalid or reserved name).</exception>
    public static string Resolve(string root, string relative)
    {
        ArgumentNullException.ThrowIfNull(root);
        if (string.IsNullOrWhiteSpace(relative))
        {
            throw new AmpleException("AMP5202", "A project path must not be empty.");
        }

        if (relative.Any(c => c < ' ' || Invalid.Contains(c)))
        {
            throw new AmpleException("AMP5202", $"The path '{Shown(relative)}' contains characters that are not allowed.");
        }

        string normalized = relative.Replace('\\', '/');
        if (normalized.StartsWith('/'))
        {
            throw new AmpleException("AMP5201", $"The path '{Shown(relative)}' is absolute; project paths are relative.");
        }

        List<string> segments = [];
        foreach (string segment in normalized.Split('/'))
        {
            if (segment.Length == 0 || segment == ".")
            {
                continue;
            }

            if (segment == "..")
            {
                if (segments.Count == 0)
                {
                    throw new AmpleException("AMP5201", $"The path '{Shown(relative)}' leaves the project.");
                }

                segments.RemoveAt(segments.Count - 1);
                continue;
            }

            if (segment.EndsWith('.') || segment.EndsWith(' '))
            {
                throw new AmpleException("AMP5202", $"The path '{Shown(relative)}' has a name that ends with a dot or a space.");
            }

            if (IsShortAliasOfPrivate(segment))
            {
                throw new AmpleException("AMP5202", $"The path '{Shown(relative)}' uses a short Windows name (AMPLE~1) of the private folder.");
            }

            string stem = segment.Split('.')[0].ToUpperInvariant();
            if (Reserved.Contains(stem))
            {
                throw new AmpleException("AMP5202", $"'{segment}' is a reserved name on Windows.");
            }

            segments.Add(segment);
        }

        string rootFull = Path.GetFullPath(root);
        string full = Path.GetFullPath(Path.Combine([rootFull, .. segments]));
        if (!IsInside(rootFull, full))
        {
            throw new AmpleException("AMP5201", $"The path '{Shown(relative)}' leaves the project.");
        }

        return full;
    }

    /// <summary>
    /// Resolves a relative path and also checks every existing part for symbolic links or junctions that lead outside the root (unless the target lies inside one of
    /// the allowed link roots), and for links that lead into a private folder (.ample) while the text of the path does not name one (security finding 122): the
    /// text check of a caller (<see cref="IsPrivate(string, bool)"/>) cannot see where a link really ends.
    /// </summary>
    /// <exception cref="AmpleException">AMP5203 when a link leads outside; AMP5202 when a link leads into a private folder.</exception>
    public static string Resolve(IFileSystem fs, string root, string relative, IReadOnlyCollection<string>? allowedLinkRoots = null)
    {
        ArgumentNullException.ThrowIfNull(fs);
        string full = Resolve(root, relative);
        string rootFull = Path.GetFullPath(root);
        string rootReal = fs is PhysicalFileSystem ? Physical(rootFull) : rootFull;   // the project folder may itself lie behind a link
        string current = rootFull;
        bool links = false, privateLink = false;
        foreach (string segment in Path.GetRelativePath(rootFull, full).Split(Path.DirectorySeparatorChar, StringSplitOptions.RemoveEmptyEntries))
        {
            current = Path.Combine(current, segment);
            string? target = fs.GetLinkTarget(current);
            if (target is null)
            {
                continue;
            }

            string targetFull = Path.GetFullPath(target);
            bool inside = IsInside(rootFull, targetFull) || IsInside(rootReal, targetFull);
            bool allowed = (allowedLinkRoots ?? []).Any(r => IsInside(Path.GetFullPath(r), targetFull) || (fs is PhysicalFileSystem && IsInside(Physical(r), targetFull)));
            if (!inside && !allowed)
            {
                throw new AmpleException("AMP5203", $"'{Path.GetRelativePath(rootFull, current)}' is a link that leads outside the project.");
            }

            links = true;
            if (fs is not PhysicalFileSystem && inside && IsPrivate(Path.GetRelativePath(rootFull, targetFull), anyDepth: true))
            {
                privateLink = true;
            }
        }

        if (links && !IsPrivate(relative, anyDepth: true) && (privateLink || (fs is PhysicalFileSystem && IsInPrivateFolder(rootReal, full))))
        {
            throw new AmpleException("AMP5202", $"'{Shown(relative)}' leads through a link into the private folder of the project (.ample).");
        }

        return full;
    }

    // where the path really ends (every link followed), it lies in a private folder below the real project folder
    private static bool IsInPrivateFolder(string rootReal, string full)
    {
        string real = Physical(full);
        return IsInside(rootReal, real) && IsPrivate(Path.GetRelativePath(rootReal, real), anyDepth: true);
    }

    /// <summary>Determines whether a full path lies inside a root folder (the root itself counts as inside).</summary>
    public static bool IsInside(string rootFull, string fullPath)
    {
        StringComparison comparison = OperatingSystem.IsWindows() ? StringComparison.OrdinalIgnoreCase : StringComparison.Ordinal;
        string root = rootFull.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
        string path = fullPath.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
        return path.Equals(root, comparison) || path.StartsWith(root + Path.DirectorySeparatorChar, comparison);
    }

    /// <summary>
    /// Where a path really is on the disk: every part of it that is a link (a junction or a symbolic link) is followed, also a link in a folder on the way to
    /// the target of another link, so a chain of links cannot hide where it ends. A part that does not exist is kept as written.
    /// </summary>
    /// <param name="path">The path.</param>
    /// <returns>The full physical path.</returns>
    /// <exception cref="IOException">More than 40 links had to be followed (a loop).</exception>
    public static string Physical(string path)
    {
        ArgumentNullException.ThrowIfNull(path);
        char[] separators = [Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar];
        string full = Path.GetFullPath(path);
        string current = Path.GetPathRoot(full) ?? string.Empty;
        List<string> parts = [.. full[current.Length..].Split(separators, StringSplitOptions.RemoveEmptyEntries)];
        int links = 0;
        while (parts.Count > 0)
        {
            string next = Path.Combine(current, Path.GetFileName(parts[0]));   // one name at a time: a part is a single file name, never a path
            parts.RemoveAt(0);
            FileSystemInfo info = Directory.Exists(next) ? new DirectoryInfo(next) : new FileInfo(next);
            string? target = info.Exists ? info.LinkTarget : null;
            if (target is null)
            {
                current = next;
                continue;
            }

            if (++links > 40) throw new IOException($"'{full}' passes more than 40 links.");
            string resolved = Path.GetFullPath(target, current);   // a relative target is relative to the folder that holds the link
            string root = Path.GetPathRoot(resolved) ?? string.Empty;
            parts.InsertRange(0, resolved[root.Length..].Split(separators, StringSplitOptions.RemoveEmptyEntries));
            current = root;
        }

        return current;
    }

    /// <summary>Determines whether a path lies inside a root folder where both really are on the disk (<see cref="Physical"/>), so no link leads out.</summary>
    /// <param name="rootFull">The root folder.</param>
    /// <param name="path">The path.</param>
    /// <returns>True when it is inside.</returns>
    public static bool IsPhysicallyInside(string rootFull, string path) => IsInside(Physical(rootFull), Physical(path));

    /// <summary>The largest text file of a project that is read whole (an import, an editor): 4 MB. The one limit of the Studio and the server.</summary>
    public const long MaxTextBytes = 4L * 1024 * 1024;

    /// <summary>
    /// Reads an imported project file as text: null when it is missing, unreadable, or larger than <paramref name="max"/> bytes. The length is checked before the file is read,
    /// and the bytes that really arrive are counted again (a file can grow in between).
    /// </summary>
    /// <param name="full">The full path, already resolved inside the project.</param>
    /// <param name="max">The most bytes that are read.</param>
    /// <returns>The text, or null.</returns>
    public static string? ReadImportText(string full, long max = MaxTextBytes)
    {
        try
        {
            FileInfo info = new(full);
            if (!info.Exists || info.Length > max) return null;
            using FileStream stream = AtomicFile.OpenShared(full);
            return ReadBoundedText(stream, max);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return null;
        }
    }

    /// <summary>Reads a stream as text (UTF-8, a byte-order mark is honoured), at most <paramref name="max"/> bytes: more than that gives null.</summary>
    /// <param name="stream">The stream.</param>
    /// <param name="max">The most bytes.</param>
    /// <returns>The text, or null when the stream holds more than the limit.</returns>
    public static string? ReadBoundedText(Stream stream, long max)
    {
        ArgumentNullException.ThrowIfNull(stream);
        using MemoryStream bytes = new();
        byte[] buffer = new byte[81920];
        long total = 0;
        int read;
        while ((read = stream.Read(buffer, 0, buffer.Length)) > 0)
        {
            total += read;
            if (total > max) return null;
            bytes.Write(buffer, 0, read);
        }

        bytes.Position = 0;
        using StreamReader reader = new(bytes, System.Text.Encoding.UTF8, true);
        return reader.ReadToEnd();
    }

    private static string Shown(string relative) => relative.Length > 80 ? relative[..80] + "..." : relative.Replace('\0', '?');
}
