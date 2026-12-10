using System.IO;

namespace Ample.Serendipity;

/// <summary>
/// The quick file switcher (Ctrl+P, as in the web Studio, <c>web/lib/fuzzy.mjs</c> and <c>web/app/source.js</c>): the files of the project the Studio can open, and a few letters of a
/// path find them. Pure: the window only shows what this ranks.
/// </summary>
public static class FileSwitcher
{
    /// <summary>The most files the list collects (a huge project folder is not walked to its end).</summary>
    public const int MaxFiles = 5000;

    private const int MaxDepth = 12;
    private static readonly string[] SkippedFolders = ["bin", "obj", "node_modules"];

    /// <summary>How well a query matches a path: every letter of the query appears in order (case ignored); consecutive letters, the start of the file name or of a word and a short
    /// path score higher. -1 when it does not match. The same rule as <c>fuzzyScore</c> of the web.</summary>
    /// <param name="query">What was typed.</param>
    /// <param name="path">A project-relative path ('/').</param>
    /// <returns>The score, or -1.</returns>
    public static double Score(string query, string path)
    {
        string q = new([.. (query ?? string.Empty).ToLowerInvariant().Where(c => !char.IsWhiteSpace(c))]);
        if (q.Length == 0) return 0;
        string t = (path ?? string.Empty).ToLowerInvariant();
        int nameStart = t.LastIndexOf('/') + 1;
        int ti = 0, run = 0;
        double score = 0;
        for (int qi = 0; qi < q.Length; qi++)
        {
            int at = t.IndexOf(q[qi], ti);
            if (at < 0) return -1;
            run = at == ti && qi > 0 ? run + 1 : 0;
            score += 1 + (run * 2);
            if (at == nameStart || at == 0 || "/._ -".Contains(t[at - 1])) score += 3;
            if (at >= nameStart) score += 1;
            ti = at + 1;
        }

        return Math.Max(0, (score * 10) - (t.Length * 0.1));
    }

    /// <summary>The paths that match, best first; with an empty query the recent files come first (in the order given), then the rest alphabetically. As <c>rankFiles</c> of the web.</summary>
    /// <param name="paths">The candidates.</param>
    /// <param name="query">What was typed.</param>
    /// <param name="recent">The files opened last, newest first.</param>
    /// <param name="limit">The most results.</param>
    /// <returns>The ranked paths.</returns>
    public static IReadOnlyList<string> Rank(IReadOnlyList<string> paths, string? query, IReadOnlyList<string>? recent = null, int limit = 30)
    {
        ArgumentNullException.ThrowIfNull(paths);
        IReadOnlyList<string> known = recent ?? [];
        string q = (query ?? string.Empty).Trim();
        if (q.Length == 0)
        {
            HashSet<string> all = new(paths, StringComparer.Ordinal);
            List<string> head = [.. known.Where(all.Contains).Distinct(StringComparer.Ordinal)];
            IEnumerable<string> rest = paths.Where(p => !head.Contains(p, StringComparer.Ordinal)).OrderBy(p => p, StringComparer.OrdinalIgnoreCase);
            return [.. head.Concat(rest).Take(limit)];
        }

        return
        [
            .. paths.Select(p => (Path: p, Base: Score(q, p)))
                .Where(x => x.Base >= 0)   // only a path that matches stays; being recent only moves it up
                .Select(x => (x.Path, Score: x.Base + (known.Contains(x.Path, StringComparer.Ordinal) ? 5 : 0)))
                .OrderByDescending(x => x.Score)
                .ThenBy(x => x.Path, StringComparer.OrdinalIgnoreCase)
                .Take(limit)
                .Select(x => x.Path),
        ];
    }

    /// <summary>Whether the Studio can open a file: a song, a text file it edits, or the generated lock (read-only).</summary>
    /// <param name="relativePath">The project-relative path.</param>
    /// <returns>True when it opens.</returns>
    public static bool CanOpen(string relativePath)
    {
        string name = Path.GetFileName(relativePath ?? string.Empty);
        if (IsGeneratedLock(relativePath ?? string.Empty)) return true;
        string extension = Path.GetExtension(name);
        return string.Equals(extension, ".amplet", StringComparison.OrdinalIgnoreCase) || TextFileDocument.Extensions.Contains(extension);
    }

    /// <summary>Whether a path is the generated lock of the project (<c>ample.lock</c> at its root), which the Studio shows but never writes.</summary>
    /// <param name="relativePath">The project-relative path.</param>
    /// <returns>True for the lock.</returns>
    public static bool IsGeneratedLock(string relativePath) =>
        string.Equals((relativePath ?? string.Empty).Replace('\\', '/'), "ample.lock", StringComparison.OrdinalIgnoreCase);

    /// <summary>
    /// Collects the files of a project the Studio can open, as project-relative paths with '/', the way the Solution Explorer walks: no hidden names (a leading dot, so not the private
    /// .ample folder), no bin, obj or node_modules, no links (a junction can lead out of the project), at most <see cref="MaxFiles"/> files and twelve folders deep.
    /// </summary>
    /// <param name="root">The project folder.</param>
    /// <returns>The paths, alphabetical.</returns>
    public static IReadOnlyList<string> Collect(string root)
    {
        ArgumentNullException.ThrowIfNull(root);
        List<string> found = [];
        string full = Path.GetFullPath(root);
        Walk(full, full, 0, found);
        found.Sort(StringComparer.OrdinalIgnoreCase);
        return found;
    }

    private static void Walk(string root, string folder, int depth, List<string> found)
    {
        if (depth > MaxDepth || found.Count >= MaxFiles) return;
        EnumerationOptions options = new()
        {
            RecurseSubdirectories = false,
            IgnoreInaccessible = true,
            ReturnSpecialDirectories = false,
            AttributesToSkip = FileAttributes.ReparsePoint,
        };
        List<string> folders = [];
        try
        {
            foreach (FileSystemInfo entry in new DirectoryInfo(folder).EnumerateFileSystemInfos("*", options))
            {
                if ((entry.Attributes & FileAttributes.ReparsePoint) != 0 || entry.Name.Length == 0 || entry.Name[0] == '.') continue;
                bool isFolder = (entry.Attributes & FileAttributes.Directory) != 0;
                if (isFolder)
                {
                    if (!SkippedFolders.Any(s => string.Equals(s, entry.Name, StringComparison.OrdinalIgnoreCase))) folders.Add(entry.FullName);
                    continue;
                }

                string relative = Path.GetRelativePath(root, entry.FullName).Replace(Path.DirectorySeparatorChar, '/');
                if (CanOpen(relative)) found.Add(relative);
                if (found.Count >= MaxFiles) return;
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or System.Security.SecurityException)
        {
            return;   // an unreadable folder adds nothing
        }

        foreach (string child in folders) Walk(root, child, depth + 1, found);
    }
}
