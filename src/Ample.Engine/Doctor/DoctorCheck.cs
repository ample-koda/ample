using System.Globalization;
using System.Text;
using Ample.Storage.Backup;

namespace Ample.Engine.Doctor;

/// <summary>How a check of the Doctor ended.</summary>
public enum DoctorState
{
    /// <summary>Fine.</summary>
    Ok,

    /// <summary>Works, but something is worth knowing.</summary>
    Warn,

    /// <summary>Missing or broken.</summary>
    Missing,
}

/// <summary>One finding in the text of the song: a line to go to.</summary>
/// <param name="Line">The line in the song (1-based).</param>
/// <param name="State">How bad it is.</param>
/// <param name="Code">The diagnostic code, or empty.</param>
/// <param name="Text">What was found there.</param>
public sealed record DoctorItem(int Line, DoctorState State, string Code, string Text);

/// <summary>One line of the Doctor: what was looked at, how it is, and what to do about it.</summary>
/// <param name="Name">What was checked.</param>
/// <param name="State">The state.</param>
/// <param name="Detail">What was found.</param>
/// <param name="Hint">What to do when it is not fine (empty when fine).</param>
public sealed record DoctorCheck(string Name, DoctorState State, string Detail, string Hint)
{
    /// <summary>Gets the places in the song this check is about (empty when it is not about the text of the song).</summary>
    public IReadOnlyList<DoctorItem> Items { get; init; } = [];
}

/// <summary>The parts of the Doctor that every front shares: the findings of the project as checks, the checks as text, and a size as people read it.</summary>
public static class DoctorReport
{
    /// <summary>Turns the findings of the project doctor into checks.</summary>
    /// <param name="findings">Code, severity, message and repair of each finding.</param>
    /// <returns>The checks (one "Project" line that is fine when there are none).</returns>
    public static IReadOnlyList<DoctorCheck> Project(IReadOnlyList<(string Code, string Severity, string Message, string? Repair)> findings)
    {
        ArgumentNullException.ThrowIfNull(findings);
        if (findings.Count == 0) return [new DoctorCheck("Project", DoctorState.Ok, "no problems found", string.Empty)];
        return [.. findings.Select(f => new DoctorCheck(
            "Project " + f.Code,
            f.Severity.Equals("error", StringComparison.OrdinalIgnoreCase) ? DoctorState.Missing : DoctorState.Warn,
            f.Message,
            f.Repair ?? string.Empty))];
    }

    /// <summary>The age in days from which the last backup counts as old.</summary>
    public const double OldBackupDays = 7;

    /// <summary>Gives the line about the last backup of the project.</summary>
    /// <param name="status">What the project remembers of its last backup, or null.</param>
    /// <param name="places">The menus of the front, or null for the native Studio.</param>
    /// <param name="showTarget">Whether the folder of the backups may be named (a server does not).</param>
    /// <returns>The check.</returns>
    public static DoctorCheck Backup(BackupStatus? status, DoctorPlaces? places = null, bool showTarget = true)
    {
        string hint = (places ?? DoctorPlaces.Studio).Backup;
        if (status is null || status.Id.Length == 0) return new DoctorCheck("Backup", DoctorState.Warn, "this project has no backup yet", hint);
        string when = status.AgeDays < 1 ? "today" : Math.Floor(status.AgeDays).ToString(CultureInfo.InvariantCulture) + " day(s) ago";
        string detail = $"last backup {when} ({status.Id})" + (showTarget ? $", in {status.Target}" : string.Empty);
        return status.AgeDays < OldBackupDays
            ? new DoctorCheck("Backup", DoctorState.Ok, detail, string.Empty)
            : new DoctorCheck("Backup", DoctorState.Warn, detail, hint);
    }

    /// <summary>Writes the checks as text for the clipboard.</summary>
    /// <param name="checks">The checks.</param>
    /// <returns>The report.</returns>
    public static string Text(IEnumerable<DoctorCheck> checks)
    {
        ArgumentNullException.ThrowIfNull(checks);
        StringBuilder text = new();
        foreach (DoctorCheck c in checks)
        {
            text.AppendLine(CultureInfo.InvariantCulture, $"{c.State,-7} {c.Name}: {c.Detail}");
            if (c.Hint.Length > 0) text.AppendLine("        -> " + c.Hint);
        }

        return text.ToString();
    }

    /// <summary>Writes a size as Windows shows it (950 B, 1.5 KB, 23 MB, 4.0 GB).</summary>
    /// <param name="bytes">The size.</param>
    /// <returns>The text.</returns>
    public static string Size(long bytes)
    {
        string[] units = ["B", "KB", "MB", "GB", "TB"];
        double value = Math.Max(0, bytes);
        int unit = 0;
        while (value >= 1024 && unit < units.Length - 1)
        {
            value /= 1024;
            unit++;
        }

        return unit == 0
            ? ((long)value).ToString(CultureInfo.InvariantCulture) + " B"
            : value.ToString(value < 10 ? "0.0" : "0", CultureInfo.InvariantCulture) + " " + units[unit];
    }
}
