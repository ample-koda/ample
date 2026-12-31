using System.Text.RegularExpressions;

namespace Ample.Language;

/// <summary>
/// The names of blocks in the formulas of a module (<c>notes riff.notes |> transpose(12)</c>, <c>cutoff 600 Hz + 3000 * sweep.level</c>, <c>kit synth:snap</c>), and of
/// the helpers and constants there. In a module file that says
/// <c>ample 4</c> such a name is a block, an input or an instance of that module, as in a cable, and a
/// helper is one that the module declares: each instance has its own copy. Up to ample 3 it was looked for in the song: an older module file sounds as it did, and
/// AMP2300 says which two blocks there are. The version of the file decides, so there is no word for it.
/// </summary>
public static class ModuleNames
{
    /// <summary>The version of a module file from which its formulas name its own blocks.</summary>
    public const int OwnFrom = 4;
}

/// <summary>Who wrote a piece of text: what a name in it stands for in the expanded song.</summary>
/// <param name="Find">The block and output (or property) in the song of a name and an output as written; an empty output asks for a voice of a kit. Null: the name stays.</param>
/// <param name="Word">The name in the song of a helper (true) or a constant (false) as written, or null: the name stays.</param>
internal sealed record NameScope(Func<string, string, (string Block, string Port)?> Find, Func<string, bool, string?> Word);

/// <summary>A text with who wrote each part of it: the value a song gives to a parameter names blocks of the song, the text around it blocks of the module.</summary>
/// <param name="Parts">The parts, in order.</param>
internal sealed record ScopedText(IReadOnlyList<(string Text, NameScope Scope)> Parts)
{
    /// <summary>Gets the text.</summary>
    public string Text => string.Concat(Parts.Select(p => p.Text));

    /// <summary>The text with each name as the song has it.</summary>
    /// <param name="block">The block the value is of.</param>
    /// <param name="parameter">The parameter; empty for a line of a section, which names voices only.</param>
    /// <param name="spec">The language data.</param>
    /// <returns>The text.</returns>
    public string Resolved(BlockNode block, string parameter, SpecData spec)
    {
        string text = Text;
        List<(int Start, int End, string Name)> made = [];
        foreach ((int start, int end, string name, string output) in FormulaNames.In(block, parameter, text, spec))
        {
            if (At(start).Find(name, output) is not { } to) continue;
            made.Add((start, end, output.Length == 0 ? to.Block : $"{ModuleExpander.Q(to.Block)}.{to.Port}"));
        }

        foreach ((int start, int end, string name, bool call) in FormulaNames.WordsIn(block, parameter, text, spec))
        {
            if (!made.Any(m => start < m.End && end > m.Start) && At(start).Word(name, call) is { } to) made.Add((start, end, to));
        }

        if (made.Count == 0) return text;
        foreach ((int start, int end, string name) in made.OrderByDescending(m => m.Start)) text = text[..start] + name + text[end..];
        return text;
    }

    private NameScope At(int offset)
    {
        foreach ((string text, NameScope scope) in Parts)
        {
            if (offset < text.Length) return scope;
            offset -= text.Length;
        }

        return Parts[^1].Scope;
    }
}

/// <summary>The places in the value of a parameter that name another block, as the reader of that value finds them.</summary>
internal static partial class FormulaNames
{
    /// <summary>The names in a value.</summary>
    /// <param name="block">The block.</param>
    /// <param name="parameter">The parameter; empty for a line of a section, which names voices only.</param>
    /// <param name="value">The value.</param>
    /// <param name="spec">The language data.</param>
    /// <returns>The place of the name with its output, the block and the output; for a voice the place of the name alone and an empty output.</returns>
    public static IEnumerable<(int Start, int End, string Block, string Output)> In(BlockNode block, string parameter, string value, SpecData spec)
    {
        foreach (Match m in Voice().Matches(Comments.WithoutTrailing(value)))
        {
            Group name = m.Groups[1];
            yield return (name.Index, name.Index + name.Length, name.Value, string.Empty);
        }

        if (parameter.Length == 0 || !IsFormula(block, parameter, spec)) yield break;
        // a formula that stands in quotes as a whole is read without them; it is found at its own place in the value
        string bare = ControlExpression.Bare(value);
        int at = value.IndexOf(bare, StringComparison.Ordinal);
        if (ControlExpression.LooksLike(bare) && ControlExpression.TryParse(bare, out _) is { } control)
        {
            foreach (ControlExpression.Reference r in control.References) yield return (at + r.Start, at + r.Start + r.Length, r.Block, r.Output);
            yield break;
        }

        foreach ((int start, int end, string name, string output) in NotePipeline.BlocksRead(value)) yield return (start, end, name, output);
    }

    /// <summary>The words in a value that can be a helper or a constant.</summary>
    /// <param name="block">The block.</param>
    /// <param name="parameter">The parameter.</param>
    /// <param name="value">The value.</param>
    /// <param name="spec">The language data.</param>
    /// <returns>The place, the name and whether it is called.</returns>
    public static IReadOnlyList<(int Start, int End, string Name, bool Call)> WordsIn(BlockNode block, string parameter, string value, SpecData spec)
    {
        if (parameter.Length == 0 || !IsFormula(block, parameter, spec)) return [];
        if (block.Type == "midi-clip" && !NotePipeline.IsExpression(value)) return [];
        return NotePipeline.WordsRead(value);
    }

    // the notes of a clip, a number, and what an instance of a component gives its process; not a text, a file or a choice
    private static bool IsFormula(BlockNode block, string parameter, SpecData spec)
    {
        if (!spec.Templates.TryGetValue(block.Type, out TemplateSpec? kind)) return true;
        if (block.Type == "midi-clip" && parameter == "notes") return true;
        return kind.ParameterSpecs.TryGetValue(parameter, out TemplateParameterSpec? of) && (of.Kind == "number" || of.Automatable || !string.IsNullOrEmpty(of.Follows));
    }

    [GeneratedRegex(@"(?<![\w-])synth:([A-Za-z_][\w-]*)(?![\w-]|[\w./-]*\.ampledrum)", RegexOptions.None, matchTimeoutMilliseconds: 1000)]
    private static partial Regex Voice();
}
