using System.Globalization;
using Ample.Language;

namespace Ample.Serendipity;

/// <summary>What the Properties panel shows of the song itself while no block is selected (plan/native-studio-gaps.md F3): its project line and what it holds.</summary>
public static class SongSummary
{
    /// <summary>The rows of the summary, label and value; empty when there is no song.</summary>
    /// <param name="document">The parsed song, or null.</param>
    /// <param name="problems">The messages to count: the ones the Error List shows for the song (Z16: the panel and the list count the same thing).</param>
    public static IReadOnlyList<(string Label, string Value)> Rows(AmpleDocument? document, IReadOnlyList<Diagnostic> problems)
    {
        ArgumentNullException.ThrowIfNull(problems);
        if (document is null) return [];
        List<(string, string)> rows = [];
        if (document.Project is { } project)
        {
            rows.Add(("Song", project.Name));
            rows.Add(("Tempo", project.Tempo.ToString("0.##", CultureInfo.InvariantCulture) + " BPM"));
            rows.Add(("Meter", $"{project.MeterNumerator}/{project.MeterDenominator}"));
            rows.Add(("Master seed", project.MasterSeed.ToString(CultureInfo.InvariantCulture)));
            if (project.Ample is { } version) rows.Add(("Written for AMPLE", version.ToString(CultureInfo.InvariantCulture)));
        }
        else
        {
            rows.Add(("Song", "no composition line yet"));
        }

        IEnumerable<BlockNode> blocks = document.Blocks.Where(b => !b.Skipped);
        int count = blocks.Count();
        rows.Add(("Blocks", count.ToString(CultureInfo.InvariantCulture)));
        string kinds = string.Join(", ", blocks.GroupBy(b => b.Type).OrderByDescending(g => g.Count()).ThenBy(g => g.Key, StringComparer.Ordinal).Take(6).Select(g => $"{g.Count()} {g.Key}"));
        if (kinds.Length > 0) rows.Add(("Of which", kinds));
        rows.Add(("Problems", Problems(problems)));
        return rows;
    }

    /// <summary>The messages counted as the Error List's three buttons count them: "none", or "1 error, 2 warnings, 1 message" (only the kinds there are).</summary>
    /// <param name="problems">The messages.</param>
    public static string Problems(IReadOnlyList<Diagnostic> problems)
    {
        ArgumentNullException.ThrowIfNull(problems);
        int errors = problems.Count(d => d.Severity == Severity.Error), warnings = problems.Count(d => d.Severity == Severity.Warning);
        int messages = problems.Count - errors - warnings;
        List<string> parts = [];
        if (errors > 0) parts.Add(Count(errors, "error"));
        if (warnings > 0) parts.Add(Count(warnings, "warning"));
        if (messages > 0) parts.Add(Count(messages, "message"));
        return parts.Count == 0 ? "none" : string.Join(", ", parts);
    }

    private static string Count(int n, string word) => n.ToString(CultureInfo.InvariantCulture) + " " + word + (n == 1 ? string.Empty : "s");
}
