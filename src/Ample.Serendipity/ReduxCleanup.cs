using System.Globalization;
using Ample.Storage.BlackBox;
using Ample.Storage.Projects;

namespace Ample.Serendipity;

/// <summary>
/// The words of the Redux cleanup (plan/native-studio-redux.md, R-08): what a cleanup would do, shown before anything goes, and when the size of the black box deserves a warning.
/// The cleanup itself is the journal's own compaction with the project's own rules (full detail for a number of days, then one summary line per hour and kind).
/// </summary>
public static class ReduxCleanup
{
    /// <summary>Tells whether the black box is big enough to warn about (the same share of the budget the server warns at).</summary>
    /// <param name="bytes">The bytes used.</param>
    /// <param name="budgetBytes">The budget.</param>
    /// <returns>True when it warns.</returns>
    public static bool Warns(long bytes, long budgetBytes) => budgetBytes > 0 && bytes >= JournalRetention.WarnAtBytes(budgetBytes);

    /// <summary>Gives the size line of the Redux tab ("1.2 MB of 10 GB").</summary>
    /// <param name="bytes">The bytes used.</param>
    /// <param name="budgetBytes">The budget.</param>
    /// <returns>The line.</returns>
    public static string SizeLine(long bytes, long budgetBytes) => Size(bytes) + " of " + Size(budgetBytes) + (Warns(bytes, budgetBytes) ? " (consider a cleanup)" : string.Empty);

    /// <summary>Tells whether a cleanup would change anything.</summary>
    /// <param name="preview">The preview.</param>
    /// <returns>True when something would go.</returns>
    public static bool HasWork(CompactionPreview preview) => preview is not null && (preview.SegmentsToThin > 0 || preview.SummariesToDelete > 0);

    /// <summary>Describes a cleanup before it runs, in plain words: what becomes a summary, what goes, what it means for finding and restoring, and the sizes.</summary>
    /// <param name="preview">The exact preview of the journal.</param>
    /// <param name="rules">The project's rules.</param>
    /// <returns>The text.</returns>
    public static string Describe(CompactionPreview preview, BlackBoxSettings rules)
    {
        ArgumentNullException.ThrowIfNull(preview);
        ArgumentNullException.ThrowIfNull(rules);
        List<string> lines = [];
        if (!HasWork(preview))
        {
            lines.Add($"Nothing to clean up: every record is younger than {rules.FullDetailDays} days, or already a summary.");
        }
        else
        {
            if (preview.SegmentsToThin > 0)
            {
                lines.Add($"{Count(preview.RecordsToThin, "record")} older than {rules.FullDetailDays} days become one summary line per hour and kind. "
                    + "Their text can no longer be found, compared or restored.");
            }

            if (preview.SummariesToDelete > 0) lines.Add($"{Count(preview.SummariesToDelete, "summary", "summaries")} older than {rules.ThinnedDays} days are removed.");
        }

        if (preview.ProtectedSegments > 0)
        {
            lines.Add($"{Count(preview.ProtectedSegments, "old part")} ({Size(preview.ProtectedBytes)}) stay, because they hold a command that never finished.");
        }

        lines.Add($"Size now {Size(preview.BytesBefore)}, after the cleanup {Size(preview.BytesAfter)}, budget {Size(preview.BudgetBytes)}.");
        if (Warns(preview.BytesAfter, preview.BudgetBytes)) lines.Add("Even after the cleanup the black box uses a fifth of its budget or more.");
        return string.Join(Environment.NewLine + Environment.NewLine, lines);
    }

    /// <summary>Formats a number of bytes for people (B, KB, MB, GB; 1024 based, as Windows shows them).</summary>
    /// <param name="bytes">The bytes.</param>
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

        return unit == 0 ? ((long)value).ToString(CultureInfo.InvariantCulture) + " B" : value.ToString(value < 10 ? "0.0" : "0", CultureInfo.InvariantCulture) + " " + units[unit];
    }

    private static string Count(int n, string one, string? many = null) => n.ToString(CultureInfo.InvariantCulture) + " " + (n == 1 ? one : many ?? one + "s");
}
