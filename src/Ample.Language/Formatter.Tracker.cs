using Ample.Tracker;

namespace Ample.Language;

/// <content>The module that is kept in a song (<c>source { }</c>): the tracker lays its text out, this gives it the indent of the song.</content>
public static partial class Formatter
{
    // Lays out one body and gives the last line it took. A text with a mistake keeps its lines: a person is in the middle of writing it. A body that is not closed ends where the
    // parser ends it, and nothing in it moves.
    private static int SourceBody(List<string> work, int opener, string name, string comment, List<string> output)
    {
        static int Indent(string line) => line.Length - line.TrimStart().Length;
        int indent = Indent(work[opener]), closer = -1, after = work.Count;
        for (int i = opener + 1; i < work.Count; i++)
        {
            if (RawBodies.Closes(work[i], work[opener])) { closer = i; break; }
            if (RawBodies.IsOutside(work[i], indent)) { after = i; break; }
        }

        if (closer < 0)
        {
            output.AddRange(work.Skip(opener).Take(after - opener).Select(l => l.TrimEnd()));
            return after - 1;
        }

        string text = string.Join('\n', work.Skip(opener + 1).Take(closer - opener - 1).Select(l => l[Math.Min(indent + 2, Indent(l))..].TrimEnd()));
        string value = Reads(text) ? TrackerText.FormatText(text) : text;
        List<string> written = [.. RawBodies.Write(name, value, 2)];
        if (comment.Length > 0) written[0] += "  " + comment;
        output.AddRange(written);
        return closer;
    }

    /// <summary>Whether a tracker text can be laid out: it reads without an error. A sample file that is not there is no mistake of the text, and a fill line is the song's.</summary>
    /// <param name="text">The text.</param>
    /// <returns>True when it reads.</returns>
    public static bool Reads(string text)
    {
        ArgumentNullException.ThrowIfNull(text);
        string[] lines = text.Split('\n');
        foreach (TrackerFillStatement fill in TrackerFill.Statements(text)) lines[fill.Line] = string.Empty;
        TrackerParse parse = TrackerText.Parse(string.Join('\n', lines), _ => TrackerLanguage.Silent, TrackerLimits.Default, CancellationToken.None);
        return !parse.Issues.Any(i => i.Severity == TrackerSeverity.Error && i.Code != "AMP7021");
    }

    /// <summary>Lays out a tracker file; one that does not read stays as it is.</summary>
    /// <param name="text">The text.</param>
    /// <returns>The text, laid out.</returns>
    public static string FormatTracker(string text) => Reads(text) ? TrackerText.FormatText(text) : text;
}
