using System.Globalization;
using System.IO;
using Ample.Storage.Backup;

namespace Ample.Serendipity;

/// <summary>M6 and M1: the rules of the Backups window (no window): which folder may hold backups and how old the last backup is.</summary>
public static partial class BackupRules
{
    /// <summary>Says why a folder cannot hold the backups of a project, or null when it can.</summary>
    /// <param name="projectRoot">The project folder.</param>
    /// <param name="target">The folder the person chose.</param>
    /// <returns>The reason, or null.</returns>
    public static string? TargetError(string projectRoot, string? target)
    {
        if (string.IsNullOrWhiteSpace(target)) return "Choose the folder that holds the backups.";
        if (!Path.IsPathFullyQualified(target)) return "Give the whole path of the folder.";
        string relative = Path.GetRelativePath(Path.GetFullPath(projectRoot), Path.GetFullPath(target));
        bool outside = Path.IsPathRooted(relative) || relative == ".." || relative.StartsWith(".." + Path.DirectorySeparatorChar, StringComparison.Ordinal);
        return outside ? null : "The backups cannot be inside the project they back up.";
    }

    /// <summary>The most backups a prune may keep by count or by day.</summary>
    public const int MaxKeep = 1000;

    /// <summary>
    /// The folder the automatic backup before a dangerous act goes to: only the folder the person chose in the window now, and only when the project's note says
    /// "auto" for that same folder. The note is a file inside the project (whoever made the project could write it), so it never names a folder by itself.
    /// </summary>
    /// <param name="status">What the project remembers, or null.</param>
    /// <param name="chosen">The folder the window uses.</param>
    /// <returns>The folder, or null for no automatic backup.</returns>
    public static string? AutoTarget(BackupStatus? status, string? chosen)
    {
        if (status is not { Auto: true } || string.IsNullOrWhiteSpace(chosen) || !Path.IsPathFullyQualified(chosen)) return null;
        if (string.IsNullOrWhiteSpace(status.Target) || !Path.IsPathFullyQualified(status.Target)) return null;
        string a = Path.TrimEndingDirectorySeparator(Path.GetFullPath(status.Target));
        string b = Path.TrimEndingDirectorySeparator(Path.GetFullPath(chosen));
        return string.Equals(a, b, StringComparison.OrdinalIgnoreCase) ? b : null;
    }

    /// <summary>Reads the keep numbers of a prune as the person typed them.</summary>
    /// <param name="keep">The newest N to keep (1 or more).</param>
    /// <param name="daily">The newest of each of the last D days to keep (empty or 0 for none).</param>
    /// <returns>The rules, or null and the reason when a number cannot be read.</returns>
    public static (PruneRules? Rules, string? Error) Prune(string? keep, string? daily)
    {
        if (!int.TryParse(keep, NumberStyles.None, CultureInfo.InvariantCulture, out int k) || k < 1 || k > MaxKeep)
        {
            return (null, $"Keep must be a whole number from 1 to {MaxKeep}.");
        }

        if (string.IsNullOrWhiteSpace(daily)) return (new PruneRules(k, 0), null);
        if (!int.TryParse(daily, NumberStyles.None, CultureInfo.InvariantCulture, out int d) || d > MaxKeep)
        {
            return (null, $"Days must be a whole number from 0 to {MaxKeep}.");
        }

        return (new PruneRules(k, d), null);
    }
}
