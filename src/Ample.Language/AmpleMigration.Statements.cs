using System.Globalization;
using System.Text;

namespace Ample.Language;

/// <summary>
/// The text changes of the move to ample 2 that are not block steps: what ample 2 reads differently in the text itself keeps the meaning it had in ample 1.
/// Text after a section's closing <c>}</c> (not read in ample 1) becomes a comment; a free-text value that ample 2 would split at a <c>;</c> or a <c>}</c> is quoted;
/// a quoted value of a block that hands its values on as written (mood-scene, the plugin blocks) is quoted once more, as ample 2 takes the quotes off.
/// No line is added or removed. The migration runs them in the same pass as the block steps (<see cref="WriteSteps"/>), so a value both change is written once.
/// </summary>
public static partial class AmpleMigration
{
    /// <summary>Applies the text changes to the lines of a song written for a version before ample 2.</summary>
    /// <param name="text">The song, with LF line ends.</param>
    /// <param name="blocks">The blocks of <paramref name="text"/> as the parser read them.</param>
    /// <param name="spec">The language data.</param>
    /// <param name="from">The version the song is written for.</param>
    /// <returns>The text; the same text when nothing changes.</returns>
    public static string WriteStatements(string text, IReadOnlyList<BlockNode> blocks, SpecData spec, int from)
    {
        ArgumentNullException.ThrowIfNull(text);
        ArgumentNullException.ThrowIfNull(blocks);
        ArgumentNullException.ThrowIfNull(spec);
        return Write(text, blocks, from, [], null, spec);
    }

    /// <summary>A value as one quoted text whose content is exactly the value (a backslash and a quote are escaped).</summary>
    /// <param name="value">The value.</param>
    /// <returns>The quoted text.</returns>
    public static string Quote(string value)
    {
        ArgumentNullException.ThrowIfNull(value);
        StringBuilder sb = new(value.Length + 2);
        sb.Append('"');
        foreach (char c in value)
        {
            if (c is '\\' or '"') sb.Append('\\');
            sb.Append(c);
        }

        return sb.Append('"').ToString();
    }

    /// <summary>
    /// Renames a block or a section named <c>default</c>, a reserved word from ample 2 (AMP1141), to the first free <c>default-N</c>. A block is renamed as the editor
    /// renames it (<see cref="Edits.RenameBlock"/>: its header, every from line that reads it, its layout and view lines); a section keeps its place, and a drum lane of
    /// the same name in the patterns of its block follows it. Lines are neither added nor removed.
    /// </summary>
    /// <param name="text">The song, with LF line ends.</param>
    /// <param name="spec">The language data.</param>
    /// <param name="from">The version the song is written for.</param>
    /// <returns>The text; the same text when nothing is named default.</returns>
    public static string RenameReserved(string text, SpecData spec, int from)
    {
        ArgumentNullException.ThrowIfNull(text);
        ArgumentNullException.ThrowIfNull(spec);
        return RenameReserved(text, spec, from, Context(null, null, null, null));
    }

    private static string RenameReserved(string text, SpecData spec, int from, ParseOptions context)
    {
        if (from >= DefaultKeyword.From || !text.Contains(DefaultKeyword.Word, StringComparison.Ordinal)) return text;
        using Inner inside = Inner.Enter();
        return QuoteDefaultWords(RenameReservedOnce(text, spec, context), spec, context);
    }

    private static string RenameReservedOnce(string text, SpecData spec, ParseOptions context)
    {
        for (int round = 0; round < 64; round++)
        {
            AmpleDocument doc = Parser.Parse(text, spec, context);
            HashSet<string> taken = [.. doc.Blocks.Select(b => b.Name), .. doc.Blocks.SelectMany(b => b.Sections.SelectMany(s => s.All().Prepend(s))).Select(s => s.Label ?? string.Empty)];
            string Free()
            {
                int n = 1;
                while (taken.Contains($"{DefaultKeyword.Word}-{n}")) n++;
                return $"{DefaultKeyword.Word}-{n}";
            }

            if (doc.Blocks.FirstOrDefault(b => DefaultKeyword.IsName(b.Name)) is { } block)
            {
                RefuseNewSeed(block, string.Empty, spec);
                EditResult renamed = Edits.RenameBlock(doc, block.Name, Free(), spec);
                if (!renamed.Ok) return text;
                text = Edits.Apply(text, renamed.Edits);
                continue;
            }

            foreach (BlockNode b in doc.Blocks)
            {
                if (b.Sections.SelectMany(s => s.All().Prepend(s)).FirstOrDefault(s => DefaultKeyword.IsName(s.Label)) is not { } section) continue;
                RefuseNewSeed(b, section.Kind + " of ", spec);
                string label = Free(), name = section.Label!;
                string[] lines = text.Split('\n');
                string line = lines[section.Line];
                int at = line.IndexOf(name, section.Column + section.Kind.Length, StringComparison.Ordinal);
                if (at < 0) return text;
                lines[section.Line] = string.Concat(line.AsSpan(0, at), label, line.AsSpan(at + name.Length));
                foreach (Parameter p in b.Parameters.Where(p => p.Name is "pattern" or "patterns" && p.Line >= 0 && p.Line < lines.Length))
                {
                    lines[p.Line] = System.Text.RegularExpressions.Regex.Replace(lines[p.Line], "(?<=^|[\\s\"|,;])default(?=:)", label,
                        System.Text.RegularExpressions.RegexOptions.None, TimeSpan.FromSeconds(1));
                }

                text = string.Join('\n', lines);
                goto next;
            }

            return text;
        next:;
        }

        return text;
    }

    // the seed of a block comes from its name (and the chances of a drum lane from the name of the lane), so another name is another sound, unless the block writes its
    // seed as a number or its type draws nothing. The new name is then left to the author, who hears what it does
    private static void RefuseNewSeed(BlockNode block, string part, SpecData spec)
    {
        bool typed = part.Length == 0 && block.Parameters.Any(p => p.Name == "seed" && ulong.TryParse(p.Value, NumberStyles.None, CultureInfo.InvariantCulture, out _));
        if (typed || (NameIsNoSeed.Contains(block.Type) && spec.Templates.ContainsKey(block.Type))) return;
        throw new InvalidOperationException($"Not migrated: the {part}{block.Type} on line {block.Line + 1} is named default, a reserved word from ample {DefaultKeyword.From}, "
            + "and what it draws at random comes from that name: with another name it sounds different. Rename it, listen, then migrate.");
    }

    // the block types whose name is no part of their sound: Build gives them seed 0 (BuildEngine.IsSeedFree; a test of the engine compares the two). A type that is not
    // here counts as one that may draw
    internal static readonly IReadOnlySet<string> NameIsNoSeed = new HashSet<string>(StringComparer.Ordinal)
    {
        "bitcrusher", "bus", "chorus", "click", "compressor", "convolution", "crossfade", "cut", "deesser", "delay", "distortion", "duck", "eq", "fade", "filter", "flanger",
        "gate", "group", "import-amplet", "import-audio", "limiter", "lyrics", "master", "mda-dx10", "mda-epiano", "mda-piano", "midi", "midi-clip", "midi-render", "mixer",
        "mood-scene", "normalize", "opl", "pan", "peq", "phaser", "reverb", "sampler", "scratch", "send", "sequencer", "splitter", "synth", "tracker", "tremolo", "trim",
        "volume", "width",
    };

    // a value written as the plain word default: ample 1 reads the word (speech text default says "default"; a word a choice does not take is the error it was),
    // ample 2 reads the keyword, so the migration writes "default", the plain word in ample 2; a choice word 0.1.32 read as another word was written before this
    private static string QuoteDefaultWords(string text, SpecData spec, ParseOptions context)
    {
        AmpleDocument doc = Parser.Parse(text, spec, context);
        IEnumerable<Parameter> all = doc.Blocks.SelectMany(b => b.Parameters.Concat(b.Sections.SelectMany(s => s.All().Prepend(s)).SelectMany(s => s.Parameters)))
            .Concat(doc.Uses.SelectMany(u => u.Parameters));
        // by line, not by name: a setting written under another name (an alias) is stored under its own name
        HashSet<int> plain = [.. all.Where(p => p.EndLine == p.Line && DefaultKeyword.Is(p.Value.Trim())).Select(p => p.Line)];
        if (plain.Count == 0) return text;
        string[] lines = text.Split('\n');
        foreach (int line in plain)
        {
            if (line < 0 || line >= lines.Length) continue;
            lines[line] = System.Text.RegularExpressions.Regex.Replace(lines[line], "(?<=(?:^|[\\s{;])[A-Za-z][\\w.-]*\\s+)default(?=\\s|;|}|#|$)", "\"default\"",
                System.Text.RegularExpressions.RegexOptions.None, TimeSpan.FromSeconds(1));
        }

        return string.Join('\n', lines);
    }

    // the form ample 2 needs for a value that ample 1 read as written: a free text that ample 2 would split, or a quoted value a block hands on as written, is quoted
    private static string? Ample2Form(TemplateSpec? template, string name, string value) =>
        (Statements.IsProse(template, name) && SplitsInAmple2(name, value)) || (IsQuoted(value) && PassesValuesOn(template, name)) ? Quote(value) : null;

    private static bool IsQuoted(string value) => Statements.QuotedLength(value) == value.Length;

    // a block that hands a value on as written: the plugin blocks and the direction of a mood-scene
    private static bool PassesValuesOn(TemplateSpec? template, string name) =>
        template is not null && (template.Plugin is not null || (template.Id == "mood-scene" && name == "direction"));

    private static bool SplitsInAmple2(string name, string value)
    {
        string line = name + " " + value;
        IReadOnlyList<Statement> parts = Statements.Split(line, Statements.BraceEndsFrom);
        return parts.Count != 1 || parts[0].Text != line.TrimEnd();
    }

    // the text after the } of a top-level section, up to the end of its statement, becomes a comment at the end of the line
    private static bool CommentAfter(List<string> lines, SectionNode section, int from, Func<string, bool> prose)
    {
        if (section.CloseLine < 0 || section.CloseLine >= lines.Count) return false;
        string line = lines[section.CloseLine];
        if (section.CloseColumn >= line.Length || line[section.CloseColumn] != '}') return false;
        int limit = line.Length;
        foreach (Statement s in Statements.Split(line, from, prose))
        {
            if (s.Column <= section.CloseColumn && section.CloseColumn < s.Column + s.Text.Length) limit = s.Column + s.Text.Length;
        }

        int rest = Statements.TextAfter(line[..limit], section.CloseColumn + 1);
        if (rest < 0) return false;
        string dropped = line[rest..limit].TrimEnd();
        lines[section.CloseLine] = line[..rest].TrimEnd() + line[limit..].TrimEnd() + "  # " + dropped;
        return true;
    }
}
