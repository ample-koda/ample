using Ample.Storage.Backup;

namespace Ample.Serendipity;

/// <content>How old the last backup is, for the Doctor and the Backups window.</content>
public static partial class BackupRules
{
    /// <summary>The age in days from which the last backup counts as old.</summary>
    public const double OldAfterDays = DoctorReport.OldBackupDays;

    /// <summary>Gives the line of the Doctor and the window about the last backup of the project.</summary>
    /// <param name="status">What the project remembers of its last backup, or null.</param>
    /// <returns>The check.</returns>
    public static DoctorCheck Age(BackupStatus? status) => DoctorReport.Backup(status);
}
