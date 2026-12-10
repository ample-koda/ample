namespace Ample.Serendipity;

/// <summary>
/// A sequence kept in the song itself (plan I1): a <c>sequence { ... }</c> part of the sequencer block holds the text of a sequence file. These are the text edits that read it,
/// change it, move a file into the song and move it out to a file: the same as the web embedded-seq module. Pure; lines are 0-based.
/// </summary>
public static class EmbeddedSequence
{
    /// <summary>Where the sequence part of the block that starts on a line is, and where the block ends.</summary>
    /// <param name="Open">The line of <c>sequence {</c>, or -1.</param>
    /// <param name="Close">The line of its closing brace, or -1.</param>
    /// <param name="BlockEnd">The line of the closing brace of the block.</param>
    /// <param name="Indent">The indent of the lines inside the block.</param>
    /// <param name="Lines">The lines of the song.</param>
    public sealed record Part(int Open, int Close, int BlockEnd, int Indent, IReadOnlyList<string> Lines);

    /// <summary>Finds the sequence part of a block.</summary>
    /// <param name="text">The song.</param>
    /// <param name="headerLine">The 0-based line the block starts on.</param>
    /// <returns>The part.</returns>
    public static Part Find(string text, int headerLine)
    {
        List<string> lines = [.. (text ?? string.Empty).Split('\n').Select(l => l.TrimEnd('\r'))];
        int blockIndent = IndentOf(lines.ElementAtOrDefault(headerLine) ?? string.Empty);
        int blockEnd = lines.Count - 1, open = -1, close = -1;
        for (int i = headerLine + 1; i < lines.Count; i++)
        {
            string trimmed = lines[i].Trim();
            if (trimmed == "}" && IndentOf(lines[i]) == blockIndent)
            {
                blockEnd = i;
                break;
            }

            if (open >= 0 || trimmed != "sequence {") continue;
            open = i;
            int own = IndentOf(lines[i]);
            for (int k = i + 1; k < lines.Count; k++)
            {
                if (lines[k].Trim() == "}" && IndentOf(lines[k]) == own)
                {
                    close = k;
                    break;
                }
            }

            if (close < 0) close = lines.Count - 1;
            i = close;
        }

        return new Part(open, close, blockEnd, blockIndent + 2, lines);
    }

    /// <summary>The text of the sequence kept in the block, without the indent it has in the song; null when the block keeps none.</summary>
    /// <param name="text">The song.</param>
    /// <param name="headerLine">The block's first line.</param>
    /// <returns>The text, or null.</returns>
    public static string? Read(string text, int headerLine)
    {
        Part part = Find(text, headerLine);
        if (part.Open < 0) return null;
        int strip = IndentOf(part.Lines[part.Open]) + 2;
        return string.Join('\n', part.Lines.Skip(part.Open + 1).Take(part.Close - part.Open - 1).Select(l => l[Math.Min(strip, IndentOf(l))..]));
    }

    /// <summary>The song with the sequence kept in the block replaced (added at the end of the block when there was none).</summary>
    /// <param name="text">The song.</param>
    /// <param name="headerLine">The block's first line.</param>
    /// <param name="sequence">The sequence text.</param>
    /// <returns>The new song.</returns>
    public static string With(string text, int headerLine, string sequence)
    {
        Part part = Find(text, headerLine);
        List<string> block = AsPart(sequence, part.Indent);
        List<string> lines = [.. part.Lines];
        if (part.Open >= 0) return string.Join('\n', lines.Take(part.Open).Concat(block).Concat(lines.Skip(part.Close + 1)));
        return string.Join('\n', lines.Take(part.BlockEnd).Concat(block).Concat(lines.Skip(part.BlockEnd)));
    }

    /// <summary>Moves a sequence file into the song: the <c>file</c> parameter goes and the text is kept in a <c>sequence { }</c> part in its place. The file itself is not touched.</summary>
    /// <param name="text">The song.</param>
    /// <param name="headerLine">The block's first line.</param>
    /// <param name="sequence">The text of the file.</param>
    /// <returns>The new song.</returns>
    public static string Embed(string text, int headerLine, string sequence)
    {
        Part part = Find(text, headerLine);
        if (part.Open >= 0) return With(text, headerLine, sequence);
        List<string> lines = [.. part.Lines];
        List<string> block = AsPart(sequence, part.Indent);
        int fileLine = -1;
        for (int i = headerLine + 1; i < part.BlockEnd; i++)
        {
            if (lines[i].TrimStart().StartsWith("file ", StringComparison.Ordinal))
            {
                fileLine = i;
                break;
            }
        }

        if (fileLine < 0) return string.Join('\n', lines.Take(part.BlockEnd).Concat(block).Concat(lines.Skip(part.BlockEnd)));
        return string.Join('\n', lines.Take(fileLine).Concat(block).Concat(lines.Skip(fileLine + 1)));
    }

    /// <summary>Takes the sequence out of the song: its part is replaced by a <c>file</c> parameter that names the file (the caller writes the text to that file).</summary>
    /// <param name="text">The song.</param>
    /// <param name="headerLine">The block's first line.</param>
    /// <param name="path">The project path of the file.</param>
    /// <returns>The new song.</returns>
    public static string Extract(string text, int headerLine, string path)
    {
        Part part = Find(text, headerLine);
        if (part.Open < 0) return text;
        bool plain = path.Length > 0 && path.All(c => char.IsAsciiLetterOrDigit(c) || c is '_' or '.' or '/' or ':' or '@' or '+' or '-');
        string value = plain ? path : "\"" + path.Replace("\\", "\\\\", StringComparison.Ordinal).Replace("\"", "\\\"", StringComparison.Ordinal) + "\"";
        List<string> lines = [.. part.Lines];
        return string.Join('\n', lines.Take(part.Open).Append(new string(' ', part.Indent) + "file " + value).Concat(lines.Skip(part.Close + 1)));
    }

    /// <summary>The file a sequence is extracted to when the person does not choose one: <c>sequences/</c> and the name of the block.</summary>
    /// <param name="block">The block name.</param>
    /// <returns>The project path.</returns>
    public static string DefaultPath(string block) => "sequences/" + block + ".ampleseq";

    /// <summary>
    /// Whether a path may be the file of an extracted sequence: relative, not private, ending in <c>.ampleseq</c> or <c>.seq</c>, as the web sequencer asks it
    /// (it trims leading slashes first). The project check itself (links, escaping) is <c>ProjectPath.Resolve</c> where the file is written.
    /// </summary>
    /// <param name="path">The path as typed or made.</param>
    /// <returns>True when it is acceptable.</returns>
    public static bool IsSequencePath(string path) =>
        !string.IsNullOrWhiteSpace(path) && !System.IO.Path.IsPathRooted(path)
        && (path.EndsWith(".ampleseq", StringComparison.OrdinalIgnoreCase) || path.EndsWith(".seq", StringComparison.OrdinalIgnoreCase));

    /// <summary>
    /// Gives a path that does not exist yet: the path itself, or the same with <c>-2</c>, <c>-3</c> ... before the extension.
    /// Never an existing file, so an extract never overwrites one.
    /// </summary>
    /// <param name="path">The wanted path.</param>
    /// <param name="exists">Tells whether a path is taken.</param>
    /// <returns>A free path, or null when the first 99 are taken.</returns>
    public static string? FreeName(string path, Func<string, bool> exists) => Ample.Audio.IO.NewProjectFile.FreeName(path, exists);

    /// <summary>
    /// Writes the text of an extracted sequence to a NEW file of the project: the wanted path, or the first free one (<see cref="FreeName"/>). The path is resolved with
    /// <c>ProjectPath.Resolve</c> before and after the folder is made (a link that leads out of the project is refused), the private folder is refused, the text goes to a temporary
    /// file first, and an existing file is never replaced.
    /// </summary>
    /// <param name="root">The folder of the project.</param>
    /// <param name="wanted">The wanted project path.</param>
    /// <param name="text">The text of the sequence.</param>
    /// <param name="error">Why nothing was written, or null.</param>
    /// <returns>The project path that was written, or null.</returns>
    public static string? WriteNewFile(string root, string wanted, string text, out string? error) =>
        Ample.Audio.IO.NewProjectFile.Write(root, wanted, text, IsSequencePath, out error);

    private static List<string> AsPart(string sequence, int indent)
    {
        string pad = new(' ', indent);
        List<string> lines = [pad + "sequence {"];
        lines.AddRange((sequence ?? string.Empty).TrimEnd().Split('\n').Select(l => l.TrimEnd('\r')).Select(l => l.Length > 0 ? pad + "  " + l : string.Empty));
        lines.Add(pad + "}");
        return lines;
    }

    private static int IndentOf(string line) => line.Length - line.TrimStart().Length;
}
