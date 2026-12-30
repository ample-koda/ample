namespace Ample.Language;

/// <summary>One setting that can go from a copied block to a block that is there: a parameter, or a section as a whole.</summary>
/// <param name="Name">The name of the parameter, or the path of the section.</param>
/// <param name="Value">What is written; null takes the setting away, so that its usual value holds as in the copy.</param>
/// <param name="Was">What the block has now, or null when it says nothing.</param>
/// <param name="On">Whether it goes along when nothing is chosen: not for notes, files, bytes and what reads another block.</param>
/// <param name="Section">Whether it is a section.</param>
public sealed record BlockSetting(string Name, string? Value, string? Was, bool On, bool Section = false);

/// <summary>Only the settings of a copied block, onto a block that is there (Paste special): its parts, cables, name and place stay.</summary>
public static class BlockSettings
{
    private static readonly HashSet<string> Music = new(StringComparer.Ordinal) { "notes", "melody", "melody-lengths", "chords", "pattern", "bars", "ppq", "state", "tail" };

    /// <summary>The settings that can go from one block to another: all of them for the same type, else the parameters with the same name, kind and unit. What is equal is left out.</summary>
    /// <param name="source">The song of the copy.</param>
    /// <param name="from">The copied block.</param>
    /// <param name="target">The song that gets them.</param>
    /// <param name="to">The block that gets them.</param>
    /// <param name="spec">The language data.</param>
    /// <returns>The settings, in the order of the copied block.</returns>
    public static IReadOnlyList<BlockSetting> List(AmpleDocument source, string from, AmpleDocument target, string to, SpecData spec)
    {
        if (Node(source, from) is not { } a || Node(target, to) is not { } b) return [];
        TemplateSpec? mine = BlockTemplates.Of(source, a, source.Spec ?? spec), other = BlockTemplates.Of(target, b, target.Spec ?? spec);
        if (mine is null || other is null) return [];
        bool same = a.Type == b.Type;
        bool Fits(string name) => same || (mine.ParameterSpecs.TryGetValue(name, out TemplateParameterSpec? x) && other.ParameterSpecs.TryGetValue(name, out TemplateParameterSpec? y)
            && x.Kind == y.Kind && x.Unit == y.Unit);
        Func<string, string, bool> known = BlockMentions.Reads(source, spec);
        HashSet<int> reads = [.. BlockMentions.Of(source, a, spec, known).Select(m => m.Line)];
        bool Usual(Parameter p) => !Music.Contains(p.Name) && !RawBodies.Is(a.Type, p.Name) && mine.ParameterSpecs.GetValueOrDefault(p.Name)?.Kind is not ("file" or "sampleset")
            && !Enumerable.Range(p.Line, p.EndLine - p.Line + 1).Any(reads.Contains);

        List<BlockSetting> found = [];
        foreach (Parameter p in a.Parameters.Where(p => Fits(p.Name) && p.MoreLines.Count == 0))
        {
            string? was = b.Parameters.LastOrDefault(x => x.Name == p.Name)?.Source;
            if (was?.Trim() != p.Source.Trim()) found.Add(new(p.Name, p.Source, was, Usual(p)));
        }

        if (!same) return found;
        string[] lines = Lines(source), there = Lines(target);
        foreach (SectionNode s in a.Sections.Where(s => Alone(lines, s)))
        {
            SectionNode? old = b.Sections.FirstOrDefault(x => x.Path == s.Path);
            if (old is not null && !Alone(there, old)) continue;
            string value = Text(lines, s);
            string? was = old is null ? null : Text(there, old);
            if (value != was) found.Add(new(s.Path, value, was, !Enumerable.Range(s.Line, s.CloseLine - s.Line + 1).Any(reads.Contains), Section: true));
        }

        // what only the other block says is taken away: the copied block has the usual value there
        found.AddRange(b.Parameters.Where(p => p.MoreLines.Count == 0 && a.Parameters.All(x => x.Name != p.Name) && !Music.Contains(p.Name) && !RawBodies.Is(b.Type, p.Name)
                && other.ParameterSpecs.GetValueOrDefault(p.Name)?.Kind is not ("file" or "sampleset"))
            .Select(p => new BlockSetting(p.Name, null, p.Source, true)));
        found.AddRange(b.Sections.Where(s => Alone(there, s) && a.Sections.All(x => x.Path != s.Path)).Select(s => new BlockSetting(s.Path, null, Text(there, s), true, Section: true)));
        return found;
    }

    /// <summary>Writes chosen settings in a block, as one change.</summary>
    /// <param name="text">The song that gets them.</param>
    /// <param name="context">The language data and the parser of that song.</param>
    /// <param name="to">The block.</param>
    /// <param name="settings">The chosen settings.</param>
    /// <returns>The result; the block is chosen.</returns>
    public static SongEditResult Write(string text, SongEditContext context, string to, IReadOnlyList<BlockSetting> settings)
    {
        ArgumentNullException.ThrowIfNull(context);
        ArgumentNullException.ThrowIfNull(settings);
        // a section is written and removed by its lines: a block on one line is written over several lines for that
        return SongLineEnds.Keep(text, plain => SpreadText.Around(plain, context.Spec, song =>
        {
            AmpleDocument before = context.Parse(song);
            if (Node(before, to) is null) return SongEditResult.Refuse($"There is no block named \"{to}\".");
            if (settings.Count == 0) return SongEditResult.Refuse("No setting is chosen.");
            EditSteps steps = new(song, context);
            foreach (BlockSetting s in settings)
            {
                if (s.Section)
                {
                    steps.Take((t, _) => (WithSection(t, Node(steps.Doc, to)!, s), null));
                    continue;
                }

                // a value that reads another block is taken away first: the edit of a value never overwrites one
                if (s.Value is null || (s.Was is not null && NotePipeline.IsPropertyExpression(s.Was))) steps.Do(d => Edits.RemoveParameter(d, to, s.Name));
                if (s.Value is not null) steps.Do(d => Edits.SetParameter(d, to, s.Name, s.Value));
            }

            if (steps.Error is null && BlockPaste.NewError(before, steps.Doc, []) is { } broken) return SongEditResult.Refuse("Nothing was pasted: " + broken);
            return steps.Result(SongSelection.Block(to));
        }));
    }

    private static BlockNode? Node(AmpleDocument doc, string name) => doc.Blocks.FirstOrDefault(b => b.Name == name && b is { CloseLine: >= 0, Skipped: false });

    private static string[] Lines(AmpleDocument doc) => SongLineEnds.Plain(doc.Text).Split('\n');

    private static string Text(string[] lines, SectionNode s) => string.Join('\n', lines[s.Line..(s.CloseLine + 1)].Select(l => l.TrimEnd()));

    // a section on lines of its own; one that shares a line with something else is not taken apart
    private static bool Alone(string[] lines, SectionNode s) =>
        s.CloseLine >= s.Line && s.CloseLine < lines.Length && lines[s.Line][..Math.Min(s.Column, lines[s.Line].Length)].Trim().Length == 0
        && Comments.WithoutTrailing(lines[s.CloseLine]).TrimEnd().EndsWith('}') && lines[s.CloseLine].LastIndexOf('}') <= s.CloseColumn;

    private static string WithSection(string text, BlockNode block, BlockSetting s)
    {
        List<string> lines = [.. text.Split('\n')];
        int at = block.CloseLine;
        if (block.Sections.FirstOrDefault(x => x.Path == s.Name) is { } old)
        {
            lines.RemoveRange(old.Line, old.CloseLine - old.Line + 1);
            at = old.Line;
        }

        if (s.Value is not null) lines.InsertRange(at, s.Value.Split('\n'));
        return string.Join('\n', lines);
    }
}
