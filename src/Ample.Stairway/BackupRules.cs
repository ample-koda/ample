using System.Globalization;
using System.IO;
using Ample.Storage.Backup;

namespace Ample.Stairway;

/// <summary>M6 and M1: the rules of the Backups window (no window): which folder may hold backups and how old the last backup is.</summary>
public static class BackupRules
{
    /// <summary>The age in days from which the last backup counts as old.</summary>
    public const double OldAfterDays = 7;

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

    /// <summary>Gives the line of the Doctor and the window about the last backup of the project.</summary>
    /// <param name="status">What the project remembers of its last backup, or null.</param>
    /// <returns>The check.</returns>
    public static DoctorCheck Age(BackupStatus? status)
    {
        const string hint = "Make one in Tools > Backups.";
        if (status is null || status.Id.Length == 0) return new DoctorCheck("Backup", DoctorState.Warn, "this project has no backup yet", hint);
        string when = status.AgeDays < 1 ? "today" : Math.Floor(status.AgeDays).ToString(CultureInfo.InvariantCulture) + " day(s) ago";
        string detail = $"last backup {when} ({status.Id}), in {status.Target}";
        return status.AgeDays < OldAfterDays
            ? new DoctorCheck("Backup", DoctorState.Ok, detail, string.Empty)
            : new DoctorCheck("Backup", DoctorState.Warn, detail, hint);
    }
}
