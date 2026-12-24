using Ample.Audio.Tracker;
using Ample.Language;
using Ample.Tracker;

namespace Ample.Serendipity.Tracker;

/// <summary>The problems of a tracker text as the text editor shows them: the same codes and words as in a song, at the place in the file.</summary>
public static class TrackerDiagnostics
{
    /// <summary>One problem.</summary>
    /// <param name="issue">The problem.</param>
    /// <param name="line">Its line in the text a person wrote, from 0; below 0 when it belongs to no line.</param>
    /// <param name="fill">What the fill lines gave, for the columns; null when there are none.</param>
    /// <returns>The diagnostic.</returns>
    public static Diagnostic Of(TrackerIssue issue, int line, TrackerFillResult? fill = null)
    {
        ArgumentNullException.ThrowIfNull(issue);
        (_, int column, int end) = TrackerPreflight.InText(issue, fill);
        Severity severity = issue.Severity switch { TrackerSeverity.Error => Severity.Error, TrackerSeverity.Warning => Severity.Warning, _ => Severity.Info };
        return new Diagnostic(issue.Code, severity, Math.Max(0, line) + 1, column + 1, end + 1, issue.Message, issue.Fix ?? string.Empty, null, null);
    }

    /// <summary>A text that cannot be read at all.</summary>
    /// <param name="message">Why.</param>
    /// <returns>The diagnostic, at the first line.</returns>
    public static Diagnostic Unreadable(string message) => new("AMP5810", Severity.Error, 1, 1, 2, message, string.Empty, null, null);
}
