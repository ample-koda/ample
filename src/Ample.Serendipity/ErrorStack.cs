using System.Globalization;
using System.Text.RegularExpressions;
using Ample.Language;

namespace Ample.Serendipity;

/// <summary>One frame of the stack of an error: the helper and the place it was called from (origin 0 lines when the place is not known).</summary>
/// <param name="Name">The helper, or the expression it stands for.</param>
/// <param name="Origin"><c>song</c>, a project-relative file, or empty.</param>
/// <param name="Line">The 1-based line, or 0.</param>
/// <param name="Column">The 1-based column, or 0.</param>
public sealed record ErrorFrame(string Name, string Origin, int Line, int Column);

/// <summary>
/// The stack of an error of helper code, for the Debug panel (plan/native-studio-build-log.md BL6): the language puts it into the hint of the diagnostic as one
/// line, <c>Called from: gain (song:12:5) &lt;- main (song:8:3)</c>, innermost first (<c>Parser.StackText</c>). This reads that line back.
/// </summary>
public static partial class ErrorStack
{
    private const string Marker = "Called from: ";

    /// <summary>The frames of the first error of a list that carries a stack, or none.</summary>
    /// <param name="diagnostics">The problems of a check of the song.</param>
    /// <returns>The error and its frames, or null when no error has a stack.</returns>
    public static (Diagnostic Error, IReadOnlyList<ErrorFrame> Frames)? FirstOf(IEnumerable<Diagnostic> diagnostics)
    {
        foreach (Diagnostic d in diagnostics)
        {
            if (d.Severity != Severity.Error) continue;
            IReadOnlyList<ErrorFrame> frames = Parse(d.Hint);
            if (frames.Count > 0) return (d, frames);
        }

        return null;
    }

    /// <summary>Reads the frames out of a hint; an empty list when the hint has no stack.</summary>
    /// <param name="hint">The hint of a diagnostic.</param>
    /// <returns>The frames, innermost first.</returns>
    public static IReadOnlyList<ErrorFrame> Parse(string? hint)
    {
        if (string.IsNullOrEmpty(hint)) return [];
        int at = hint.IndexOf(Marker, StringComparison.Ordinal);
        if (at < 0) return [];
        string text = hint[(at + Marker.Length)..].Trim();
        List<ErrorFrame> frames = [];
        foreach (string part in text.Split(" <- ", StringSplitOptions.RemoveEmptyEntries))
        {
            Match m = FramePattern().Match(part.Trim());
            if (!m.Success) continue;
            string origin = m.Groups["origin"].Success ? m.Groups["origin"].Value : string.Empty;
            int line = m.Groups["line"].Success && int.TryParse(m.Groups["line"].Value, NumberStyles.None, CultureInfo.InvariantCulture, out int l) ? l : 0;
            int col = m.Groups["col"].Success && int.TryParse(m.Groups["col"].Value, NumberStyles.None, CultureInfo.InvariantCulture, out int c) ? c : 0;
            frames.Add(new ErrorFrame(BuildDebugger.FriendlyName(m.Groups["name"].Value), origin, line, col));
        }

        return frames;
    }

    // "name (origin:line:col)", optionally followed by " in instance" on the last frame; a frame without a place is just "name"
    [GeneratedRegex(@"\A(?<name>[^()]+?)(?: \((?<origin>.+):(?<line>[0-9]{1,9}):(?<col>[0-9]{1,9})\))?(?: in .*)?\z", RegexOptions.None, matchTimeoutMilliseconds: 1000)]
    private static partial Regex FramePattern();
}
