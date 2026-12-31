using System.Text.RegularExpressions;

namespace Ample.Language;

/// <summary>How a line of a song names a block.</summary>
public enum BlockMentionKind
{
    /// <summary>A cable: <c>from lead.audio -> audio</c>.</summary>
    Link,

    /// <summary>A value that reads an output: <c>cutoff 600 + 3000 * sweep.level</c>, <c>notes riff.notes |> transpose(12)</c>.</summary>
    Value,

    /// <summary>A voice of a drum kit: <c>kit synth:snap</c>.</summary>
    Voice,
}

/// <summary>A place where a line names a block.</summary>
/// <param name="Kind">How it is named.</param>
/// <param name="Block">The block.</param>
/// <param name="Output">The output that is read; empty for a voice.</param>
/// <param name="Column">Where the name starts in the line, 0 first.</param>
/// <param name="Length">Its length as written, with its quotes.</param>
/// <param name="From">Of a cable: where its statement starts in the line; else the column.</param>
/// <param name="To">Of a cable: behind the last character of its statement; else behind the name.</param>
public sealed record BlockMention(BlockMentionKind Kind, string Block, string Output, int Column, int Length, int From, int To);

/// <summary>
/// The names of blocks in the lines of a song: cables, values that read an output, and the voices of a kit. The one reading for everything that copies or renames blocks,
/// so a kind of reader that is added here is followed everywhere. A comment, a file name and the raw body of a sequencer or tracker name no block (a fill line of a tracker does).
/// </summary>
public static partial class BlockMentions
{
    /// <summary>The blocks that a line names, from left to right.</summary>
    /// <param name="line">The line; not the header of a block.</param>
    /// <param name="reads">Whether a block has an output, by name; an empty output asks whether the block is there.</param>
    /// <returns>The places. A name that <paramref name="reads"/> does not know is no mention.</returns>
    public static IReadOnlyList<BlockMention> InLine(string line, Func<string, string, bool> reads)
    {
        ArgumentNullException.ThrowIfNull(line);
        ArgumentNullException.ThrowIfNull(reads);
        string said = Comments.WithoutTrailing(line);
        List<BlockMention> found = [];
        List<(int From, int To)> cables = [];
        foreach (Match m in Cable().Matches(said))
        {
            Group name = m.Groups[1], output = m.Groups[2];
            int end = said.IndexOf(';', output.Index + output.Length);
            if (end < 0) end = said.Length;
            cables.Add((m.Index, end));
            string block = Parser.Unquote(name.Value);
            // a cable names its block, also when the output is written wrong
            if (reads(block, string.Empty)) found.Add(new(BlockMentionKind.Link, block, Parser.Unquote(output.Value), name.Index, name.Length, m.Index, end));
        }

        bool InCable(int at) => cables.Any(c => at >= c.From && at < c.To);
        foreach (Match m in OutputOf().Matches(said))
        {
            Group name = m.Groups[1];
            string block = Parser.Unquote(name.Value);
            if (InCable(name.Index) || !reads(block, m.Groups[2].Value)) continue;
            found.Add(new(BlockMentionKind.Value, block, m.Groups[2].Value, name.Index, name.Length, name.Index, name.Index + name.Length));
        }

        foreach (Match m in VoiceOf().Matches(said))
        {
            Group name = m.Groups[1];
            if (!InCable(name.Index) && reads(name.Value, string.Empty))
            {
                found.Add(new(BlockMentionKind.Voice, name.Value, string.Empty, name.Index, name.Length, name.Index, name.Index + name.Length));
            }
        }

        return [.. found.OrderBy(m => m.Column)];
    }

    /// <summary>The lines inside a block that can name blocks: not its header, and of a raw body only the fill lines.</summary>
    /// <param name="lines">The song.</param>
    /// <param name="type">The type of the block.</param>
    /// <param name="start">The line of the header, 0 first.</param>
    /// <param name="end">The line of the closing brace.</param>
    /// <returns>The lines, 0 first.</returns>
    public static IEnumerable<int> Lines(IReadOnlyList<string> lines, string type, int start, int end)
    {
        ArgumentNullException.ThrowIfNull(lines);
        string? opener = null;
        for (int i = start + 1; i <= end && i < lines.Count; i++)
        {
            if (opener is not null)
            {
                if (RawBodies.Closes(lines[i], opener)) opener = null;
                else if (FillLine().IsMatch(lines[i])) yield return i;
                continue;
            }

            if (RawBodies.NameOf(type, lines[i].Trim()) is not null) opener = lines[i];
            else yield return i;
        }
    }

    /// <summary>The blocks that a block of a song names, with the line of each.</summary>
    /// <param name="document">The song.</param>
    /// <param name="block">The block.</param>
    /// <param name="spec">The language data.</param>
    /// <param name="reads">See <see cref="InLine"/>; <see cref="Reads"/> makes it.</param>
    /// <returns>The line, 0 first, and the place in it.</returns>
    public static IEnumerable<(int Line, BlockMention Mention)> Of(AmpleDocument document, BlockNode block, SpecData spec, Func<string, string, bool> reads)
    {
        ArgumentNullException.ThrowIfNull(document);
        ArgumentNullException.ThrowIfNull(block);
        ArgumentNullException.ThrowIfNull(spec);
        TemplateSpec? kind = (document.Spec ?? spec).Templates.GetValueOrDefault(block.Type);
        if (block.CloseLine == block.Line) return OnOneLine(document.Lines[block.Line], reads, kind).Select(m => (block.Line, m));
        HashSet<int> files = [.. FileLines(block, kind)];
        return Lines(document.Lines, block.Type, block.Line, block.CloseLine).SelectMany(i =>
            InLine(document.Lines[i], reads).Where(m => m.Kind != BlockMentionKind.Value || !files.Contains(i)).Select(m => (i, m)));
    }

    /// <summary>The blocks that a block on one line names: each statement behind its brace is read as a line of a longer block is.</summary>
    /// <param name="line">The line with the whole block.</param>
    /// <param name="reads">See <see cref="InLine"/>.</param>
    /// <param name="kind">The template of the block, to know which setting holds the name of a file; null: none.</param>
    /// <returns>The places in the line, from left to right; none when the line is not a block on one line.</returns>
    public static IReadOnlyList<BlockMention> OnOneLine(string line, Func<string, string, bool> reads, TemplateSpec? kind)
    {
        ArgumentNullException.ThrowIfNull(line);
        ArgumentNullException.ThrowIfNull(reads);
        if (OneLineBlock.Read(line) is not { Problem: null } form) return [];
        List<BlockMention> found = [];
        foreach (Statement item in form.Items)
        {
            int word = item.Text.AsSpan().IndexOfAny(' ', '\t');
            bool file = word > 0 && kind is not null && kind.ParameterSpecs.TryGetValue(item.Text[..word], out TemplateParameterSpec? of) && of.Kind == "file";
            found.AddRange(InLine(item.Text, reads).Where(m => m.Kind != BlockMentionKind.Value || !file)
                .Select(m => m with { Column = m.Column + item.Column, From = m.From + item.Column, To = m.To + item.Column }));
        }

        return found;
    }

    /// <summary>The question "has this block this output" for the blocks and instances of a song.</summary>
    /// <param name="document">The song.</param>
    /// <param name="spec">The language data.</param>
    /// <returns>The answer by block and output; an empty output asks whether the block is there.</returns>
    public static Func<string, string, bool> Reads(AmpleDocument document, SpecData spec)
    {
        ArgumentNullException.ThrowIfNull(document);
        ArgumentNullException.ThrowIfNull(spec);
        Dictionary<string, TemplateSpec?> kinds = new(StringComparer.Ordinal);
        foreach (UseNode u in document.Uses) kinds.TryAdd(u.Instance, null);
        foreach (BlockNode b in document.Blocks) kinds.TryAdd(b.Name, BlockTemplates.Of(document, b, document.Spec ?? spec));
        return (block, output) => kinds.TryGetValue(block, out TemplateSpec? kind)
            && (output.Length == 0 || (kind is not null && PortNames.Find(kind.Outputs, output, true) is not null));
    }

    /// <summary>The line with other names for the blocks it names, each place once: a new name that is also an old one is not changed again.</summary>
    /// <param name="line">The line.</param>
    /// <param name="mentions">Its places.</param>
    /// <param name="names">The new names.</param>
    /// <returns>The line.</returns>
    public static string Rename(string line, IEnumerable<BlockMention> mentions, IReadOnlyDictionary<string, string> names)
    {
        ArgumentNullException.ThrowIfNull(line);
        ArgumentNullException.ThrowIfNull(mentions);
        ArgumentNullException.ThrowIfNull(names);
        foreach (BlockMention m in mentions.OrderByDescending(m => m.Column))
        {
            if (names.TryGetValue(m.Block, out string? to)) line = line[..m.Column] + Edits.Quote(to) + line[(m.Column + m.Length)..];
        }

        return line;
    }

    /// <summary>A name that is free: the name itself, then name-2, name-3 ...; it counts as taken from then on.</summary>
    /// <param name="name">The name that is wanted.</param>
    /// <param name="taken">The names in use.</param>
    /// <returns>The name.</returns>
    public static string FreeName(string name, ISet<string> taken)
    {
        ArgumentNullException.ThrowIfNull(taken);
        string free = name;
        for (int i = 2; !taken.Add(free); i++) free = string.Create(System.Globalization.CultureInfo.InvariantCulture, $"{name}-{i}");
        return free;
    }

    // the lines of a block that hold the name of a file: snap.level can be a file there
    private static IEnumerable<int> FileLines(BlockNode block, TemplateSpec? kind) =>
        kind is null
            ? []
            : block.Parameters.Where(p => kind.ParameterSpecs.TryGetValue(p.Name, out TemplateParameterSpec? of) && of.Kind == "file").Select(p => p.Line);

    [GeneratedRegex(
        """(?:^|(?<=;))\s*from\s+("(?:[^"\\]|\\.)*"|[A-Za-z_][\w-]*)\.("(?:[^"\\]|\\.)*"|[A-Za-z_][\w-]*)\s*->""", RegexOptions.None, matchTimeoutMilliseconds: 1000)]
    private static partial Regex Cable();

    [GeneratedRegex(@"(?<![\w./\\:-])([A-Za-z_][\w-]*|""[^""]*"")\.([A-Za-z][\w-]*)(?![\w.-])", RegexOptions.None, matchTimeoutMilliseconds: 1000)]
    private static partial Regex OutputOf();

    /// <summary>The blocks whose sound a block plays by their name (<c>source synth:bell</c>, <c>kit synth:snap</c>), in its options and in those of its sections.</summary>
    /// <param name="block">The block.</param>
    /// <returns>The names.</returns>
    internal static IEnumerable<string> VoicesOf(BlockNode block) => block.Parameters.Concat(block.Sections.SelectMany(s => s.Parameters))
        .Where(p => p.Value.Contains("synth:", StringComparison.Ordinal))
        .SelectMany(p => VoiceOf().Matches(Comments.WithoutTrailing(p.Value)).Select(m => m.Groups[1].Value));

    /// <summary>The words in the options of a block and of its sections that can name another block: before a dot (<c>riff.notes</c>), or as a voice (<c>synth:bell</c>).</summary>
    /// <param name="block">The block.</param>
    /// <returns>The words; the caller asks which of them is a block.</returns>
    public static IEnumerable<string> Named(BlockNode block)
    {
        ArgumentNullException.ThrowIfNull(block);
        return block.Parameters.Concat(block.Sections.SelectMany(s => s.Parameters)).Select(p => Comments.WithoutTrailing(p.Value))
            .SelectMany(v => OutputOf().Matches(v).Concat(VoiceOf().Matches(v)).Select(m => Parser.Unquote(m.Groups[1].Value)));
    }

    [GeneratedRegex(@"(?<![\w-])synth:([A-Za-z_][\w-]*(?:/[\w-]+)*)(?!\.ampledrum)(?![\w/-])", RegexOptions.None, matchTimeoutMilliseconds: 1000)]
    private static partial Regex VoiceOf();

    [GeneratedRegex(@"^\s*fill\s", RegexOptions.None, matchTimeoutMilliseconds: 1000)]
    private static partial Regex FillLine();
}
