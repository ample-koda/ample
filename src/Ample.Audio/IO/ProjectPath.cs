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
        List<string> segments = Segments(relative);
        return anyDepth ? segments.Exists(IsPrivateName) : segments.Count > 0 && IsPrivateName(segments[0]);
    }

    /// <summary>The names a relative path is made of, without "." and with ".." worked out. A ".." above the project is dropped (<see cref="Resolve(string, string)"/> refuses it).</summary>
    internal static List<string> Segments(string relative)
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

        return segments;
    }

    // .ample in any spelling Windows opens it by: other case, trailing dots or spaces, a stream name behind it, the 8.3 alias
    private static bool IsPrivateName(string segment) =>
        AsOpened(segment).Equals(".ample", StringComparison.OrdinalIgnoreCase) || IsShortAliasOfPrivate(segment);

    /// <summary>
    /// The name a file system opens for a segment: without a stream (<c>.ample::$INDEX_ALLOCATION</c> is the folder itself), without the dots and spaces at the end
    /// (Windows) and without invisible characters (HFS+ of macOS leaves a zero-width joiner out).
    /// </summary>
    internal static string AsOpened(string segment)
    {
        int stream = segment.IndexOf(':', StringComparison.Ordinal);
        string name = stream < 0 ? segment : segment[..stream];
        if (name.Any(Invisible)) name = string.Concat(name.Where(c => !Invisible(c)));
        return name.TrimEnd(' ', '.');
    }

    private static bool Invisible(char c) => c > '\u007f' && char.GetUnicodeCategory(c) == System.Globalization.UnicodeCategory.Format;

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

    /// <summary>The longest relative project path that is resolved, in characters (security finding 249).</summary>
    public const int MaxPathLength = 4096;

    /// <summary>Resolves a relative path inside a root. No file is opened; on Windows a name with a tilde is looked up on the disk to see whether it is a short name.</summary>
    /// <exception cref="AmpleException">AMP5201 (escapes or absolute) or AMP5202 (invalid or reserved name, or a short Windows name).</exception>
    public static string Resolve(string root, string relative)
    {
        ArgumentNullException.ThrowIfNull(root);
        if (string.IsNullOrWhiteSpace(relative))
        {
            throw new AmpleException("AMP5202", "A project path must not be empty.");
        }

        // the disk is asked once per part below: a path of tens of thousands of parts made that quadratic (security finding 249)
        if (relative.Length > MaxPathLength)
        {
            throw new AmpleException("AMP5202", $"A project path is at most {MaxPathLength} characters long.");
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
        string written = Path.Combine([rootFull, .. segments]);
        string full = Path.GetFullPath(written);
        if (!IsInside(rootFull, full))
        {
            throw new AmpleException("AMP5201", $"The path '{Shown(relative)}' leaves the project.");
        }

        // GetFullPath turns an existing short (8.3) name into the long one (AM1F2B~1 into .ample), so whoever looks at the result sees no short name any more
        // (security finding 223). The segments are clean here, so any other difference than letter case is such a name.
        if (OperatingSystem.IsWindows() && !SameNames(written, full)) throw ShortNameRefused(relative);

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
            if (fs is PhysicalFileSystem && OperatingSystem.IsWindows() && IsAnotherName(current))
            {
                // a short (8.3) name opens the same entry as its long name, in a form a text check cannot know: Wine names .ample _AMP~4GU, NTFS
                // gives AM<hex>~1 after four names that share AMPLE~n (security finding 3367). Only the names the folder lists are project paths.
                throw ShortNameRefused(relative);
            }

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

    /// <summary>
    /// Whether an existing file or folder is reached by a name its folder does not list: a short (8.3) name such as <c>_AMP~4GU</c> or <c>AM3F1A~1</c>,
    /// which Windows and Wine open as the entry with the long name. Only a name with a <c>~</c> can be one; a name that does not exist is not.
    /// A folder that cannot be listed counts as another name (the check fails closed).
    /// </summary>
    /// <param name="full">The full path.</param>
    /// <returns>True when the last part names an existing entry that its folder lists under another name.</returns>
    public static bool IsAnotherName(string full)
    {
        ArgumentNullException.ThrowIfNull(full);
        string name = Path.GetFileName(full.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar));
        if (!name.Contains('~', StringComparison.Ordinal) || !(Directory.Exists(full) || File.Exists(full))) return false;
        string? folder = Path.GetDirectoryName(full.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar));
        if (folder is null) return false;
        try
        {
            return !IsListed(name, Directory.EnumerateFileSystemEntries(folder).Select(Path.GetFileName));
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return true;
        }
    }

    private static bool SameNames(string written, string full)
    {
        static string Clean(string path) => path.Replace(Path.AltDirectorySeparatorChar, Path.DirectorySeparatorChar).TrimEnd(Path.DirectorySeparatorChar);
        return string.Equals(Clean(written), Clean(full), StringComparison.OrdinalIgnoreCase);
    }

    private static AmpleException ShortNameRefused(string relative) =>
        new("AMP5202", $"'{Shown(relative)}' uses a short Windows name; write the full name of the file or folder.");

    /// <summary>Whether a name is one of the names a folder lists, in any case (as Windows opens it).</summary>
    /// <param name="name">The name of the path.</param>
    /// <param name="listed">The names the folder lists.</param>
    /// <returns>True when the folder lists the name.</returns>
    public static bool IsListed(string name, IEnumerable<string?> listed)
    {
        ArgumentNullException.ThrowIfNull(listed);
        return listed.Any(n => string.Equals(n, name, StringComparison.OrdinalIgnoreCase));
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
    public static string? ReadImportText(string full, long max = MaxTextBytes) => ReadImportText(full, max, out _);

    /// <summary>The same, and why there is no text: a file that is there and cannot be read is not a file that is missing.</summary>
    /// <param name="full">The full path, already resolved inside the project.</param>
    /// <param name="max">The most bytes that are read.</param>
    /// <param name="why">What to say of a file that is there and gave no text (no path in it), or null when it is read or is not there.</param>
    /// <returns>The text, or null.</returns>
    public static string? ReadImportText(string full, long max, out string? why)
    {
        why = null;
        string tooLarge = $"it holds more than {max / 1024 / 1024} MB";
        try
        {
            FileInfo info = new(full);
            if (!info.Exists) return null;
            // a pipe or a device has no end and its open can wait for ever: only a plain file is opened
            if (!PlainFile.Is(full)) why = "it is not a plain file (a pipe, a device or a folder)";
            else if (info.Length > max) why = tooLarge;
            if (why is not null) return null;
            using FileStream stream = AtomicFile.OpenShared(full);
            string? text = ReadBoundedText(stream, max);
            if (text is null) why = tooLarge;
            return text;
        }
        catch (UnauthorizedAccessException)
        {
            why = "AMPLE has no right to read it";
        }
        catch (IOException)
        {
            why = "the system does not give it now (another program holds it, or it is in online storage that cannot be reached)";
        }

        return null;
    }

    /// <summary>
    /// Whether two paths of one folder tree that differ in capitals only are two things on the disk. A folder that lists both names has two; on a disk that does not
    /// tell capitals apart (Windows, and a Mac as it comes) it lists one, and both paths open the same file.
    /// </summary>
    /// <param name="one">A full path.</param>
    /// <param name="other">Another full path that differs from it in capitals only.</param>
    /// <param name="names">The names of what is in a folder; null asks the disk.</param>
    /// <returns>True when they are two.</returns>
    public static bool AreTwoOnDisk(string one, string other, Func<string, IEnumerable<string?>>? names = null)
    {
        names ??= folder => Directory.EnumerateFileSystemEntries(folder).Select(Path.GetFileName);
        string[] a = Path.GetFullPath(one).Split(Path.DirectorySeparatorChar), b = Path.GetFullPath(other).Split(Path.DirectorySeparatorChar);
        if (a.Length != b.Length) return true;
        for (int i = 1; i < a.Length; i++)
        {
            if (string.Equals(a[i], b[i], StringComparison.Ordinal)) continue;
            HashSet<string?> listed = [.. names(string.Join(Path.DirectorySeparatorChar, a[..i]) + Path.DirectorySeparatorChar)];
            if (listed.Contains(a[i]) && listed.Contains(b[i])) return true;
        }

        return false;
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
