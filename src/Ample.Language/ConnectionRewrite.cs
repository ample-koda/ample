using System.Text.RegularExpressions;

namespace Ample.Language;

/// <summary>
/// Writes the connections of a song that read an instance (of a module or a component) so that they read what the instance became. A line can hold more than one
/// connection (statements with a <c>;</c>, a block on one line): each one is written where it stands and the rest of the line stays (security finding 214).
/// </summary>
internal static class ConnectionRewrite
{
    /// <summary>The line with its connections written again.</summary>
    /// <param name="line">The line of the song.</param>
    /// <param name="made">The connections of that line that change, each with its new text (<c>from a.b -> c</c>).</param>
    /// <returns>The line.</returns>
    internal static string Line(string line, IEnumerable<(FromLine From, string Text)> made)
    {
        List<(int At, int Length, string Text)> places = [];
        foreach ((FromLine from, string text) in made)
        {
            Match m = Find(from).Match(line);
            while (m.Success && places.Any(p => p.At == m.Index)) m = m.NextMatch();   // the same connection twice
            if (m.Success) places.Add((m.Index, m.Length, text));
        }

        if (places.Count == 0) return line;
        int indent = line.Length - line.TrimStart().Length;
        if (places.Count == 1 && places[0].At == indent && Alone().IsMatch(line[(indent + places[0].Length)..])) return line[..indent] + places[0].Text;
        foreach ((int at, int length, string text) in places.OrderByDescending(p => p.At)) line = line[..at] + text + line[(at + length)..];
        return line;
    }

    // the connection as the parser read it (Parser.FromPattern), with the raw names it found
    private static Regex Find(FromLine f) => new(
        @"(?<![\w.\-])from\s+" + Regex.Escape(f.RawBlock) + @"\." + Regex.Escape(f.RawOutput) + @"\s*->\s*" + Regex.Escape(f.RawInput) + @"(?![\w.\-])",
        RegexOptions.None,
        TimeSpan.FromSeconds(2));

    // nothing but a comment (or the word disabled) follows: the whole line is this one connection
    private static Regex Alone() => new(@"^\s*(disabled\s*)?(#.*)?$", RegexOptions.None, TimeSpan.FromSeconds(2));
}
