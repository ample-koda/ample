using System.Globalization;
using System.IO;
using Ample.Audio.IO;
using Ample.Core.Abstractions;

namespace Ample.Serendipity;

/// <summary>
/// The path rules of the Solution Explorer's file actions (new folder, new file, rename, move, duplicate, delete): one place for them, so every action checks the
/// same way (CLAUDE.md security rules 1 and 2). A project path is relative with forward slashes; it is resolved with <see cref="ProjectPath.Resolve(IFileSystem,
/// string, string, IReadOnlyCollection{string})"/> (which refuses <c>..</c>, absolute paths, reserved names and links that lead out), the private folder is
/// tested with <see cref="ProjectPath.IsPrivate(string)"/>, and a part of the path that is a link (junction, symlink) is refused even when it stays inside, as the
/// server does: what a link points at is not the project's to change. A name typed by the person is one segment, never a path.
/// </summary>
public static class ProjectPathRules
{
    /// <summary>The longest name of a file or folder.</summary>
    public const int MaxName = 128;

    private static readonly PhysicalFileSystem Fs = new();

    /// <summary>The project path of a full path, or null when it is not a changeable path of the project (outside it, the folder itself, the private folder, a link on the way).</summary>
    /// <param name="root">The project folder.</param>
    /// <param name="fullPath">The full path.</param>
    /// <returns>The project path with forward slashes, or null.</returns>
    public static string? RelativeOf(string root, string fullPath)
    {
        string? relative = FileKinds.ProjectPath(root, fullPath);   // null outside the project, for the folder itself and with a link on the way
        return relative is null || ProjectPath.IsPrivate(relative) ? null : relative;
    }

    /// <summary>Resolves a project path for a change: inside the project, not private, no link on the way.</summary>
    /// <param name="root">The project folder.</param>
    /// <param name="relative">The project path.</param>
    /// <returns>The full path.</returns>
    /// <exception cref="AmpleException">AMP5201/AMP5202/AMP5203 from the resolver, or AMP5285 for the private folder or a link.</exception>
    public static string Resolve(string root, string relative)
    {
        ArgumentNullException.ThrowIfNull(relative);
        if (ProjectPath.IsPrivate(relative)) throw new AmpleException("AMP5285", "The private project folder cannot be changed from here.");
        string full = ProjectPath.Resolve(Fs, root, relative);
        string rootFull = Path.GetFullPath(root);
        string current = rootFull;
        foreach (string segment in Path.GetRelativePath(rootFull, full).Split(Path.DirectorySeparatorChar, StringSplitOptions.RemoveEmptyEntries))
        {
            // security-ok: the segments come from a path the resolver has just checked
            current = Path.Combine(current, segment);
            if (Fs.GetLinkTarget(current) is not null) throw new AmpleException("AMP5285", "A path inside a link cannot be changed.");
        }

        return full;
    }

    /// <summary>What is wrong with a name the person typed for a file or folder, or null when it is fine.</summary>
    /// <param name="name">The name (one segment: no folder in it).</param>
    /// <returns>A sentence, or null.</returns>
    public static string? NameProblem(string? name)
    {
        if (string.IsNullOrWhiteSpace(name)) return "A name must not be empty.";
        if (name != name.Trim()) return "A name does not start or end with a space.";
        if (name.Length > MaxName) return "A name has at most " + MaxName.ToString(CultureInfo.InvariantCulture) + " characters.";
        if (name is "." or ".." || name.IndexOfAny(['/', '\\']) >= 0) return "A name is one name, without a folder in it.";
        if (name.EndsWith('.')) return "A name does not end with a dot.";
        if (name.StartsWith('.')) return "A name that starts with a dot is hidden; choose another.";
        if (ProjectPath.IsPrivate(name)) return "That is the name of the private project folder.";
        try
        {
            // security-ok: only the name rules of the resolver (characters, reserved names); nothing is resolved for use or touched
            _ = ProjectPath.Resolve(Path.GetTempPath(), name);
        }
        catch (AmpleException ex)
        {
            return ex.Message;
        }
        catch (Exception ex) when (ex is ArgumentException or NotSupportedException or PathTooLongException)
        {
            return "The name has characters that are not allowed.";
        }

        return null;
    }

    /// <summary>The project path of a name inside a folder of the project (the root is the empty path).</summary>
    /// <param name="folder">The project path of the folder, or empty.</param>
    /// <param name="name">A checked name.</param>
    /// <returns>The project path.</returns>
    public static string Child(string folder, string name)
    {
        string parent = (folder ?? string.Empty).Replace('\\', '/').Trim('/');
        return parent.Length == 0 ? name : parent + "/" + name;
    }

    /// <summary>The folder part of a project path (empty for the root).</summary>
    /// <param name="relative">The project path.</param>
    /// <returns>The folder.</returns>
    public static string FolderOf(string relative)
    {
        string path = (relative ?? string.Empty).Replace('\\', '/').Trim('/');
        int slash = path.LastIndexOf('/');
        return slash < 0 ? string.Empty : path[..slash];
    }

    /// <summary>A free name for a copy next to the original: "beat copy.wav", then "beat copy 2.wav", and so on.</summary>
    /// <param name="name">The name of the original.</param>
    /// <param name="taken">Whether a name is used in that folder already (compared without case).</param>
    /// <returns>The name.</returns>
    public static string CopyName(string name, Func<string, bool> taken)
    {
        ArgumentNullException.ThrowIfNull(name);
        ArgumentNullException.ThrowIfNull(taken);
        string extension = Path.GetExtension(name);
        string stem = name[..^extension.Length];
        for (int n = 1; n < 10_000; n++)
        {
            string candidate = stem + (n == 1 ? " copy" : " copy " + n.ToString(CultureInfo.InvariantCulture)) + extension;
            if (!taken(candidate)) return candidate;
        }

        throw new AmpleException("AMP5243", "There is no free name for a copy.");
    }

    /// <summary>
    /// The paths of a selection that are not inside another selected folder (moving or deleting a folder takes what is in it), in a stable order.
    /// </summary>
    /// <param name="relatives">The project paths.</param>
    /// <returns>The outermost ones.</returns>
    public static IReadOnlyList<string> Outermost(IEnumerable<string> relatives)
    {
        List<string> all = [.. (relatives ?? []).Select(r => r.Replace('\\', '/').Trim('/')).Where(r => r.Length > 0).Distinct(StringComparer.OrdinalIgnoreCase)];
        return [.. all.Where(r => !all.Any(o => !string.Equals(o, r, StringComparison.OrdinalIgnoreCase) && r.StartsWith(o + "/", StringComparison.OrdinalIgnoreCase)))
            .Order(StringComparer.OrdinalIgnoreCase)];
    }

    /// <summary>Whether a move of a path into a folder makes sense: not into itself or below itself, not into the folder it is in already.</summary>
    /// <param name="source">The project path that moves.</param>
    /// <param name="folder">The project path of the target folder (empty for the root).</param>
    /// <returns>A sentence why not, or null.</returns>
    public static string? MoveProblem(string source, string folder)
    {
        string from = (source ?? string.Empty).Trim('/');
        string into = (folder ?? string.Empty).Trim('/');
        if (from.Length == 0) return "The project folder itself cannot be moved.";
        if (string.Equals(from, into, StringComparison.OrdinalIgnoreCase) || into.StartsWith(from + "/", StringComparison.OrdinalIgnoreCase)) return "A folder cannot be moved into itself.";
        if (string.Equals(FolderOf(from), into, StringComparison.OrdinalIgnoreCase)) return "It is in that folder already.";
        return null;
    }
}
