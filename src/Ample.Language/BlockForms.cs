namespace Ample.Language;

/// <summary>
/// The two forms of the notes of a midi-clip and of the pattern of a drums block: on one line (<c>notes 1:0:1:45:100 ...</c>, <c>pattern kick:x...</c>) or
/// expanded over several lines (<c>notes { note A2  at 1:0 ... }</c>, <c>pattern { kick x... }</c>, ample 2). An edit keeps the form a block is in
/// (<see cref="Edits.SetParameter"/>); this switches it when a person or the assistant asks for the other form. The rules of each form stay in
/// <see cref="NoteLines"/> and <see cref="DrumPatternBlock"/>.
/// </summary>
public static class BlockForms
{
    /// <summary>The form over several lines.</summary>
    public const string Expanded = "expanded";

    /// <summary>The form on one line.</summary>
    public const string Compact = "compact";

    /// <summary>Whether a parameter has the two forms.</summary>
    /// <param name="name">The parameter name.</param>
    /// <returns>True for notes and pattern.</returns>
    public static bool Takes(string name) => name is "notes" or "pattern";

    /// <summary>Whether a form word is known.</summary>
    /// <param name="form">The word.</param>
    /// <returns>True for expanded and compact.</returns>
    public static bool IsForm(string form) => form is Expanded or Compact;

    /// <summary>
    /// Writes the notes or the pattern of a block in a form. No edit when it is in that form already; a refusal with the reason when it cannot be written
    /// in that form (ample 1, a formula, a comment inside, a named pattern).
    /// </summary>
    /// <param name="doc">The parsed song.</param>
    /// <param name="block">The block name.</param>
    /// <param name="name">notes or pattern.</param>
    /// <param name="form">expanded or compact.</param>
    /// <returns>The edit.</returns>
    public static EditResult To(AmpleDocument doc, string block, string name, string form)
    {
        ArgumentNullException.ThrowIfNull(doc);
        if (!Takes(name)) return EditResult.Refuse($"Only notes and pattern have a form; {name} has not.");
        if (!IsForm(form)) return EditResult.Refuse($"The form is expanded or compact, not {form}.");
        BlockNode? b = doc.Blocks.FirstOrDefault(x => !x.Skipped && string.Equals(x.Name, block, StringComparison.Ordinal));
        if (b is null) return EditResult.Refuse($"There is no block named \"{block}\".");
        string type = name == "notes" ? "midi-clip" : "drums";
        if (b.Type != type) return EditResult.Refuse($"Only a {type} block has the {name} forms.");
        // a block on one line: its notes have no line of their own to rewrite. The change is made on the block over several lines, here and not at a caller,
        // so that every caller does the same; a form that is there already still changes nothing
        if (b.CloseLine == b.Line && Edits.OnLines(doc, block, several => To(several, block, name, form)) is { } spread) return spread;
        Parameter? p = b.Parameters.FirstOrDefault(x => x.Name == name);
        if (p is null) return EditResult.Refuse($"Block \"{block}\" has no {name}.");
        string head = doc.Lines[p.Line];
        string indent = head[..(head.Length - head.TrimStart().Length)];
        bool expanded = p.EndLine > p.Line && (name == "notes" ? head.Trim() == "notes {" : DrumPatternBlock.IsOpener(head));
        if (expanded == (form == Expanded)) return EditResult.Of([]);
        TextEdit Replace(IReadOnlyList<string> lines) => new(p.Line + 1, 1, p.EndLine + 1, doc.Lines[p.EndLine].Length + 1, string.Join('\n', lines));
        IReadOnlyList<string> block1 = [.. doc.Lines.Skip(p.Line).Take(p.EndLine - p.Line + 1)];
        if (form == Compact)
        {
            string? one = name == "notes" ? NoteLines.Collapse(block1) : DrumPatternBlock.CollapseBlock(block1) is { } c ? indent + "pattern " + c : null;
            return one is null
                ? EditResult.Refuse($"The {name} of \"{block}\" hold a line that has no place on one line (a comment, a note {{ }} block): edit them as text.")
                : EditResult.Of(Replace([one]));
        }

        if (AmpleVersions.Of(doc) < NoteLines.From) return EditResult.Refuse($"The {name} of \"{block}\" can be written over several lines from ample 2 on.");
        if (p.EndLine != p.Line) return EditResult.Refuse($"The {name} of \"{block}\" are not on one line of their own.");
        double beats = SongPlaces.BeatsOf(doc.Project, b);
        IReadOnlyList<string>? lines = name == "notes"
            ? NoteLines.Expand(head)
            : head.Trim() == "pattern " + p.Value.Trim() ? DrumPatternBlock.Expand(p.Value.Trim().Trim('"'), DrumPatternBlock.StepsPerBar(b, beats), beats, indent) : null;
        return lines is null
            ? EditResult.Refuse($"The {name} of \"{block}\" cannot be written over several lines (a formula, a named pattern, a comment after them or another statement on the line).")
            : EditResult.Of(Replace(lines));
    }
}
