using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;
using Ample.Language;

namespace Ample.Serendipity;

/// <summary>
/// What the source editor does with a problem besides fixing it, twin of web/lib/source-ignore.mjs: write "# ample-ignore CODE" so the song says it knows
/// (Suppress here), hide a warning or a note for this session only (Ignore this session, the song is not changed), and print the problems the way <c>ample check</c> does.
/// An error is never suppressed or hidden. Pure: no WPF.
/// </summary>
public static partial class SourceDiagnostics
{
    /// <summary>
    /// Writes "# ample-ignore CODE, CODE" for the problems of a line: at the end of the line (before a comment that is there, or added to an ample-ignore comment that is there), or on
    /// the line above for a block header, because a header cannot end with a comment.
    /// </summary>
    /// <param name="text">The text.</param>
    /// <param name="line">The 1-based line of the problems.</param>
    /// <param name="codes">The codes to ignore there.</param>
    /// <returns>The new text, or null when there is nothing to write.</returns>
    public static string? SuppressHere(string text, int line, IEnumerable<string> codes)
    {
        ArgumentNullException.ThrowIfNull(text);
        List<string> wanted = [.. (codes ?? []).Where(c => !string.IsNullOrWhiteSpace(c)).Distinct(StringComparer.Ordinal)];
        string newline = text.Contains("\r\n", StringComparison.Ordinal) ? "\r\n" : "\n";
        List<string> lines = [.. LineDiff.Lines(text)];
        if (wanted.Count == 0 || line < 1 || line > lines.Count) return null;
        string joined = string.Join(", ", wanted);
        string here = lines[line - 1];
        if (SafeRegex.IsMatch(HeaderLine(), here))
        {
            string above = line > 1 ? lines[line - 2] : string.Empty;
            if (line > 1 && SafeRegex.IsMatch(IgnoreComment(), above)) lines[line - 2] = above.TrimEnd() + ", " + joined;
            else lines.Insert(line - 1, Indent(here) + "# ample-ignore " + joined);
        }
        else
        {
            int hash = CommentStart(here);
            if (hash >= 0 && SafeRegex.IsMatch(IgnoreComment(), here[hash..])) lines[line - 1] = here.TrimEnd() + ", " + joined;
            else if (hash >= 0) lines[line - 1] = here[..hash] + "# ample-ignore " + joined + "  " + here[hash..];   // before the comment that is there
            else lines[line - 1] = here.TrimEnd() + "  # ample-ignore " + joined;
        }

        return string.Join(newline, lines);
    }

    /// <summary>Gives the problems as <c>ample check</c> prints them for a file: "file:line:col: severity CODE message", one per line, or "file: no problems".</summary>
    /// <param name="fileName">The name of the file.</param>
    /// <param name="diagnostics">The problems.</param>
    /// <returns>The text.</returns>
    public static string CheckOutput(string fileName, IReadOnlyList<Diagnostic> diagnostics)
    {
        ArgumentNullException.ThrowIfNull(diagnostics);
        if (diagnostics.Count == 0) return fileName + ": no problems";
        StringBuilder sb = new();
        foreach (Diagnostic d in diagnostics.OrderBy(d => d.Line).ThenBy(d => d.Col))
        {
            string first = d.Message.Split('\n')[0].TrimEnd('\r');
            sb.Append(fileName).Append(':').Append(d.Line.ToString(CultureInfo.InvariantCulture)).Append(':').Append(Math.Max(1, d.Col).ToString(CultureInfo.InvariantCulture))
                .Append(": ").Append(SeverityName(d.Severity)).Append(' ').Append(d.Code).Append(' ').Append(first).Append('\n');
        }

        return sb.ToString().TrimEnd('\n');
    }

    /// <summary>The word of a severity as the check prints it (error, warning, info).</summary>
    /// <param name="severity">The severity.</param>
    /// <returns>The word.</returns>
    public static string SeverityName(Severity severity) => severity switch
    {
        Severity.Error => "error",
        Severity.Warning => "warning",
        _ => "info",
    };

    /// <summary>The key a problem is ignored by for this session: its code and the text of its line, so it stays ignored when lines above it come or go.</summary>
    /// <param name="d">The problem.</param>
    /// <param name="text">The text it is about.</param>
    /// <returns>The key.</returns>
    public static string IgnoreKey(Diagnostic d, string text)
    {
        ArgumentNullException.ThrowIfNull(d);
        string[] lines = LineDiff.Lines(text ?? string.Empty);
        string line = d.Line >= 1 && d.Line <= lines.Length ? lines[d.Line - 1].Trim() : string.Empty;
        return d.Code + "\n" + line;
    }

    /// <summary>The problems without the ones ignored for this session (an error is never hidden).</summary>
    /// <param name="diagnostics">The problems.</param>
    /// <param name="text">The text they are about.</param>
    /// <param name="ignored">The keys of the ignored problems.</param>
    /// <returns>The problems that show.</returns>
    public static IReadOnlyList<Diagnostic> WithoutIgnored(IReadOnlyList<Diagnostic> diagnostics, string text, IReadOnlySet<string> ignored)
    {
        ArgumentNullException.ThrowIfNull(diagnostics);
        if (ignored is null || ignored.Count == 0) return diagnostics;
        return [.. diagnostics.Where(d => d.Severity == Severity.Error || !ignored.Contains(IgnoreKey(d, text)))];
    }

    private static string Indent(string line) => line[..(line.Length - line.TrimStart().Length)];

    // where a comment starts on a line ("#" outside a string and not inside a word), or -1
    private static int CommentStart(string line)
    {
        bool inString = false;
        for (int k = 0; k < line.Length; k++)
        {
            if (Quotes.EscapeFrom4(line, ref k, inString)) continue;
            if (line[k] == '"') inString = !inString;
            else if (!inString && line[k] == '#' && !(k > 0 && char.IsLetterOrDigit(line[k - 1]))) return k;
        }

        return -1;
    }

    [GeneratedRegex(@"^\S.*\{\s*$", RegexOptions.None, matchTimeoutMilliseconds: 1000)]
    private static partial Regex HeaderLine();

    [GeneratedRegex(@"^\s*#\s*ample-ignore\s+", RegexOptions.None, matchTimeoutMilliseconds: 1000)]
    private static partial Regex IgnoreComment();
}
