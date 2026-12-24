namespace Ample.Language;

/// <summary>
/// The bodies of a block that hold the text of another language, read as they are: the sequence of a sequencer (<c>sequence { }</c>) and the module of a tracker
/// (<c>source { }</c>). The body ends at the first <c>}</c> alone on a line at the indent of the opening line.
/// </summary>
public static class RawBodies
{
    private static readonly Dictionary<string, string> Names = new(StringComparer.Ordinal) { ["sequencer"] = "sequence", ["tracker"] = "source" };

    /// <summary>The name of the raw body a line opens, or null.</summary>
    /// <param name="type">The type of the block the line is in.</param>
    /// <param name="line">The line, without the space around it.</param>
    /// <returns>The parameter that takes the text.</returns>
    public static string? NameOf(string type, string line) => Names.TryGetValue(type, out string? name) && line == name + " {" ? name : null;

    /// <summary>Whether a parameter of a block type is a raw body.</summary>
    /// <param name="type">The type of the block.</param>
    /// <param name="parameter">The parameter.</param>
    /// <returns>True when it is.</returns>
    public static bool Is(string type, string parameter) => Names.TryGetValue(type, out string? name) && parameter == name;

    /// <summary>Whether a parameter was written as a body between braces (a value set by the server or a test has no lines of its own).</summary>
    /// <param name="type">The type of the block.</param>
    /// <param name="parameter">The parameter.</param>
    /// <returns>True when it was.</returns>
    public static bool IsWritten(string type, Parameter parameter)
    {
        ArgumentNullException.ThrowIfNull(parameter);
        return Is(type, parameter.Name) && parameter.BodyIndent > 0;
    }

    /// <summary>The place in the song of a place in a raw body.</summary>
    /// <param name="lines">The lines of the song.</param>
    /// <param name="body">The parameter that holds the body.</param>
    /// <param name="line">The line in the body, 0-based.</param>
    /// <param name="column">The column in the body, 0-based.</param>
    /// <returns>The line and the column in the song, both 0-based.</returns>
    public static (int Line, int Column) InSong(IReadOnlyList<string> lines, Parameter body, int line, int column)
    {
        ArgumentNullException.ThrowIfNull(lines);
        ArgumentNullException.ThrowIfNull(body);
        int at = Math.Clamp(body.Line + 1 + line, 0, Math.Max(0, lines.Count - 1));
        string text = at < lines.Count ? lines[at] : string.Empty;
        return (at, column + Math.Min(body.BodyIndent, text.Length - text.TrimStart().Length));
    }

    /// <summary>Whether a line closes the body that <paramref name="opener"/> opens: a } alone behind the same indent. As many tabs as the opener has spaces are another indent.</summary>
    /// <param name="line">The line.</param>
    /// <param name="opener">The opening line.</param>
    /// <returns>True for the closing line.</returns>
    public static bool Closes(string line, string opener)
    {
        ArgumentNullException.ThrowIfNull(line);
        ArgumentNullException.ThrowIfNull(opener);
        return line.Trim() == "}" && line.AsSpan(0, line.Length - line.TrimStart().Length).SequenceEqual(opener.AsSpan(0, opener.Length - opener.TrimStart().Length));
    }

    /// <summary>Whether a line stands outside a source: it has text further to the left than the word source. A line that begins with a tab stands inside.</summary>
    /// <param name="line">The line.</param>
    /// <param name="indent">The characters before the opening line.</param>
    /// <returns>True when the source ends before it.</returns>
    public static bool IsOutside(string line, int indent)
    {
        ArgumentNullException.ThrowIfNull(line);
        int own = line.Length - line.TrimStart().Length;
        return own < line.Length && own < indent && !line.AsSpan(0, own).Contains('\t');
    }

    /// <summary>The lines that write a raw body into a song.</summary>
    /// <param name="name">The parameter (<c>source</c>).</param>
    /// <param name="value">The text.</param>
    /// <param name="indent">The spaces before the opening line.</param>
    /// <returns>The lines, with the opening and the closing one.</returns>
    public static IReadOnlyList<string> Write(string name, string value, int indent)
    {
        ArgumentNullException.ThrowIfNull(value);
        string pad = new(' ', indent), inner = new(' ', indent + 2);
        IEnumerable<string> body = value.Replace("\r\n", "\n", StringComparison.Ordinal).TrimEnd().Split('\n').Select(l => l.Trim().Length == 0 ? string.Empty : inner + l);
        return [$"{pad}{name} {{", .. body, pad + "}"];
    }
}

/// <summary>The outputs that carry notes.</summary>
public static class NoteOutputs
{
    /// <summary>Whether an output carries notes: <c>notes</c>, the <c>sequence</c> of a midi block and <c>notes1</c> to <c>notes4</c> of a tracker.</summary>
    /// <param name="output">The name of the output.</param>
    /// <returns>True when it does.</returns>
    public static bool Is(string output) => output is "notes" or "sequence" or "notes1" or "notes2" or "notes3" or "notes4";
}
