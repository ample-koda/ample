namespace Ample.Language;

/// <summary>
/// A sequence kept in the song itself (plan I1): a <c>sequence { ... }</c> part of the sequencer block holds the text of a sequence file. These are the edits of the song that change it,
/// move a file into the song and move it out to a file; the edits of its clips on the Playlist are in EmbeddedSequence.Clips.cs. Lines are 0-based.
/// </summary>
public static partial class EmbeddedSequence
{
    /// <summary>Gets the edits of this family by type.</summary>
    internal static IEnumerable<KeyValuePair<string, SongEditRule>> Rules { get; } =
    [
        new("kept.write", (text, op, c) => Write(text, c.Parse, op.Text("block"), op.Text("sequence"))),
        new("kept.embed", (text, op, c) => Embed(text, c.Parse, op.Text("block"), op.Text("sequence"))),
        new("kept.extract", (text, op, c) => Extract(text, c.Parse, op.Text("block"), op.Text("path"))),
        .. ClipRules,
        .. RackRules,
    ];

    /// <summary>Where the sequence part of the block that starts on a line is, and where the block ends.</summary>
    /// <param name="Header">The line the block starts on.</param>
    /// <param name="Open">The line of <c>sequence {</c>, or -1.</param>
    /// <param name="Close">The line of its closing brace, or -1.</param>
    /// <param name="BlockEnd">The line of the closing brace of the block.</param>
    /// <param name="Indent">The indent of the lines inside the block.</param>
    /// <param name="Lines">The lines of the song.</param>
    public sealed record Part(int Header, int Open, int Close, int BlockEnd, int Indent, IReadOnlyList<string> Lines);

    /// <summary>Finds the sequence part of a block.</summary>
    /// <param name="text">The song.</param>
    /// <param name="headerLine">The 0-based line the block starts on.</param>
    /// <returns>The part.</returns>
    public static Part Find(string text, int headerLine)
    {
        List<string> lines = [.. (text ?? string.Empty).Split('\n').Select(l => l.TrimEnd('\r'))];
        int blockIndent = IndentOf(lines.ElementAtOrDefault(headerLine) ?? string.Empty);
        if (OneLineBlock.Read(lines.ElementAtOrDefault(headerLine) ?? string.Empty) is not null) return new Part(headerLine, -1, -1, headerLine, blockIndent + 2, lines);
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

        return new Part(headerLine, open, close, blockEnd, blockIndent + 2, lines);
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

    /// <summary>Replaces the sequence kept in a block (added at the end of the block when there was none).</summary>
    /// <param name="text">The song.</param>
    /// <param name="parse">The parser of the project.</param>
    /// <param name="block">The sequencer block.</param>
    /// <param name="sequence">The sequence text.</param>
    /// <returns>The result.</returns>
    public static SongEditResult Write(string text, Func<string, AmpleDocument> parse, string block, string sequence) =>
        OfBlock(text, parse, block, part => part.Open >= 0 ? Replaced(part, part.Open + 1, part.Close - 1, Body(part, sequence)) : AtEnd(part, sequence));

    /// <summary>Moves a sequence file into the song: the <c>file</c> parameter goes and the text is kept in a <c>sequence { }</c> part in its place. The file itself is not touched.</summary>
    /// <param name="text">The song.</param>
    /// <param name="parse">The parser of the project.</param>
    /// <param name="block">The sequencer block.</param>
    /// <param name="sequence">The text of the file.</param>
    /// <returns>The result.</returns>
    public static SongEditResult Embed(string text, Func<string, AmpleDocument> parse, string block, string sequence) => OfBlock(text, parse, block, part =>
    {
        if (part.Open >= 0) return Replaced(part, part.Open + 1, part.Close - 1, Body(part, sequence));
        for (int i = part.Header + 1; i < part.BlockEnd; i++)
        {
            string line = part.Lines[i].TrimStart();
            if (line.StartsWith("file", StringComparison.Ordinal) && line.Length > 4 && char.IsWhiteSpace(line[4])) return Replaced(part, i, i, AsPart(sequence, part.Indent));
        }

        return AtEnd(part, sequence);
    });

    /// <summary>Takes the sequence out of the song: its part is replaced by a <c>file</c> parameter that names the file (the caller writes the text to that file).</summary>
    /// <param name="text">The song.</param>
    /// <param name="parse">The parser of the project.</param>
    /// <param name="block">The sequencer block.</param>
    /// <param name="path">The project path of the file.</param>
    /// <returns>The result.</returns>
    public static SongEditResult Extract(string text, Func<string, AmpleDocument> parse, string block, string path)
    {
        if (path.Length == 0 || path.Any(char.IsControl)) return SongEditResult.Refuse("The sequence needs the path of its file.");
        bool plain = path.All(c => char.IsAsciiLetterOrDigit(c) || c is '_' or '.' or '/' or ':' or '@' or '+' or '-');
        string value = plain ? path : "\"" + path.Replace("\\", "\\\\", StringComparison.Ordinal).Replace("\"", "\\\"", StringComparison.Ordinal) + "\"";
        return OfBlock(text, parse, block, part => part.Open < 0 ? null : Replaced(part, part.Open, part.Close, [new string(' ', part.Indent) + "file " + value]));
    }

    // an edit of the block a person names: null when the block keeps no sequence in the song
    private static SongEditResult OfBlock(string text, Func<string, AmpleDocument> parse, string block, Func<Part, string?> edit)
    {
        ArgumentNullException.ThrowIfNull(text);
        // the part is written under the header and before the closing line: a block on one line is written over several lines for that
        return SongLineEnds.Keep(text, plain => SpreadText.Around(plain, null, song => OfBlockLines(song, parse, block, edit)));
    }

    private static SongEditResult OfBlockLines(string text, Func<string, AmpleDocument> parse, string block, Func<Part, string?> edit)
    {
        ArgumentNullException.ThrowIfNull(text);
        ArgumentNullException.ThrowIfNull(parse);
        if (parse(text).Blocks.FirstOrDefault(b => b.Name == block) is not { } node) return SongEditResult.Refuse($"{block} is not in the song any more.");
        return SongLineEnds.Keep(text, plain => edit(Find(plain, node.Line)) is { } next
            ? SongEditResult.Of(next)
            : SongEditResult.Refuse($"{block} keeps no sequence in the song: edit its file in the sequencer."));
    }

    private static string Replaced(Part part, int from, int to, List<string> lines) => string.Join('\n', part.Lines.Take(from).Concat(lines).Concat(part.Lines.Skip(to + 1)));

    private static string AtEnd(Part part, string sequence) =>
        string.Join('\n', part.Lines.Take(part.BlockEnd).Concat(AsPart(sequence, part.Indent)).Concat(part.Lines.Skip(part.BlockEnd)));

    // the lines of a sequence in the place of the one that is there: a line that says the same stays as it is written, spaces and blank lines too
    private static List<string> Body(Part part, string sequence)
    {
        List<string> had = [.. part.Lines.Skip(part.Open + 1).Take(part.Close - part.Open - 1)], lines = [];
        int strip = IndentOf(part.Lines[part.Open]) + 2, seen = 0, blank = had.AsEnumerable().Reverse().TakeWhile(l => l.Trim().Length == 0).Count();
        string pad = new(' ', strip);
        foreach (string line in (sequence ?? string.Empty).TrimEnd().Split('\n').Select(l => l.TrimEnd('\r')))
        {
            int same = had.FindIndex(seen, l => l[Math.Min(strip, IndentOf(l))..] == line);
            if (same >= 0) seen = same + 1;
            lines.Add(same >= 0 ? had[same] : line.Length > 0 ? pad + line : string.Empty);
        }

        return [.. lines, .. had.TakeLast(blank)];
    }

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
