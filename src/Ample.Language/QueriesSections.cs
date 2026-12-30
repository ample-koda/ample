namespace Ample.Language;

/// <summary>
/// The editor queries inside sections (plan instrument-depth D1, item 5): hover, completion and go-to know the section at the cursor. Completion offers only the
/// options and inner sections of that section; hover shows the path of a section or an option (<c>osc1.unison.voices</c>) and its doc; go-to jumps from a path
/// written as a value (<c>to filter1.cutoff</c>) to the section, or to the option inside it.
/// </summary>
public static partial class Queries
{
    // the innermost section around a 0-based line and column, with the specs of every level down to it
    private static (SectionNode Node, SectionSpec? Spec)? SectionAt(BlockNode block, TemplateSpec? template, int line, int column)
    {
        (SectionNode Node, SectionSpec? Spec)? found = null;
        IReadOnlyList<SectionNode> level = block.Sections;
        IReadOnlyList<SectionSpec> specs = template?.Sections ?? [];
        while (true)
        {
            SectionNode? inside = level.FirstOrDefault(s => (line > s.Line || (line == s.Line && column >= s.Column)) && (line < s.CloseLine || (line == s.CloseLine && column <= s.CloseColumn)));
            if (inside is null) return found;
            SectionSpec? spec = specs.FirstOrDefault(x => x.Kind == inside.Kind);
            found = (inside, spec);
            level = inside.Sections;
            specs = spec?.Sections ?? [];
        }
    }

    private static string SectionWordAt(string raw, int col)
    {
        int at = Math.Clamp(col - 1, 0, raw.Length);
        static bool Part(char c) => char.IsLetterOrDigit(c) || c is '_' or '-' or '.';
        int start = at, end = at;
        while (start > 0 && Part(raw[start - 1])) start--;
        while (end < raw.Length && Part(raw[end])) end++;
        return raw[start..end].Trim('.');
    }

    private static string Describe(SectionOption o) =>
        $"{o.Doc}{(o.Choices is { Count: > 0 } c ? " Takes " + string.Join(", ", c) + "." : string.Empty)}{(o.Unit is { } u ? " Unit: " + u + "." : string.Empty)}".Trim();

    private static string Describe(SectionSpec spec)
    {
        List<string> parts = [];
        if (spec.Sections.Count > 0) parts.Add("holds " + string.Join(", ", spec.Sections.Select(s => s.Kind)));
        if (spec.Options is { Count: > 0 } options) parts.Add("options " + string.Join(", ", options.Select(o => o.Name)));
        if (spec.Limit is { } limit) parts.Add("at most `limits." + limit + "` of them");
        return parts.Count == 0 ? string.Empty : string.Join("; ", parts) + ".";
    }

    /// <summary>Hover inside a section: the header of a section, or the name of one of its options; null elsewhere.</summary>
    private static string? SectionHover(AmpleDocument doc, SpecData spec, int line, int col)
    {
        BlockNode? owner = doc.Blocks.FirstOrDefault(b => b.Line < line - 1 && (b.CloseLine < 0 || b.CloseLine >= line - 1) && b.Sections.Count > 0);
        if (owner is null) return null;
        spec.Templates.TryGetValue(owner.Type, out TemplateSpec? template);
        if (SectionAt(owner, template, line - 1, col - 1) is not { } at) return null;
        string raw = Line(doc, line), word = SectionWordAt(raw, col);
        if (word.Length == 0) return null;
        if (at.Node.Line == line - 1 && (word == at.Node.Kind || word == at.Node.Label))
        {
            string about = at.Spec is null ? "A section the template does not take." : Describe(at.Spec);
            return $"`{at.Node.Path}`: a {at.Node.Kind} section of {owner.Type} {owner.Name}. {about}".TrimEnd();
        }

        Parameter? option = at.Node.Parameters.FirstOrDefault(p => p.Name == word && p.Line == line - 1);
        if (option is null) return null;
        SectionOption? known = at.Spec?.Options?.FirstOrDefault(o => o.Name == word);
        return $"`{at.Node.Path}.{word}`" + (known is null ? string.Empty : ": " + Describe(known));
    }

    /// <summary>Completion inside a section: its options that are not written yet and the sections it may hold; null outside a section.</summary>
    private static List<CompletionItem>? SectionCompletions(BlockNode owner, TemplateSpec template, int line, int column, string trimmed)
    {
        if (SectionAt(owner, template, line, column) is not { } at || at.Node.Line == line && column <= at.Node.Column + at.Node.Kind.Length) return null;

        // only the item at the cursor counts: the text after the last { or the last separator of two spaces (osc 1 { wave saw  level |)
        int brace = trimmed.LastIndexOf('{'), gap = trimmed.LastIndexOf("  ", StringComparison.Ordinal);
        string item = trimmed[(Math.Max(brace + 1, gap < 0 ? 0 : gap + 2))..].TrimStart();
        if (item.Contains(' ', StringComparison.Ordinal))
        {
            // the value of a choice option: "mode |"
            string name = item.Split(' ', StringSplitOptions.RemoveEmptyEntries)[0];
            SectionOption? choice = at.Spec?.Options?.FirstOrDefault(o => o.Name == name);
            return choice?.Choices is { Count: > 0 } words ? [.. words.Select(w => new CompletionItem(w, "value", choice.Doc))] : [];
        }

        return SectionItems(at.Spec?.Options ?? [], at.Spec?.Sections ?? [], at.Node.Parameters, at.Node.Sections);
    }

    /// <summary>The sections a block may hold at its own level (next to its parameters), when its template takes sections.</summary>
    private static List<CompletionItem> BlockSectionItems(BlockNode owner, TemplateSpec template) =>
        template.Sections.Count == 0 || !Sections.VersionTakes(owner.Version, template.SectionsSince) ? [] : SectionItems([], template.Sections, [], owner.Sections);

    private static List<CompletionItem> SectionItems(IReadOnlyList<SectionOption> options, IReadOnlyList<SectionSpec> kinds, IReadOnlyList<Parameter> written, IReadOnlyList<SectionNode> inner)
    {
        List<CompletionItem> items = [.. options.Where(o => written.All(p => p.Name != o.Name)).Select(o => new CompletionItem(o.Name, "parameter", Describe(o)))];
        foreach (SectionSpec kind in kinds)
        {
            string label = kind.Label switch
            {
                "none" => string.Empty,
                "number" => " " + NextNumber(inner, kind.Kind).ToString(System.Globalization.CultureInfo.InvariantCulture),
                _ => " name",
            };
            if (kind.Label == "none" && inner.Any(s => s.Kind == kind.Kind)) continue;
            items.Add(new CompletionItem(kind.Kind, "section", "A " + kind.Kind + " section. " + Describe(kind), kind.Kind + label + " {  }"));
        }

        return items;
    }

    // the next number of a numbered section is the highest written plus one (osc 1 and osc 3 are written: osc 4), so it never repeats a written one
    private static int NextNumber(IReadOnlyList<SectionNode> inner, string kind) =>
        inner.Where(s => s.Kind == kind).Select(s => int.TryParse(s.Label, System.Globalization.NumberStyles.None, System.Globalization.CultureInfo.InvariantCulture, out int n) ? n : 0)
            .DefaultIfEmpty(0).Max() + 1;

    /// <summary>Go-to from a section path written as a value (<c>filter1.cutoff</c>, <c>osc1.unison</c>) to the section, or to the option inside it; null when
    /// the word is no path of a section of the block.</summary>
    private static Location? SectionDefinition(AmpleDocument doc, int line, int col)
    {
        BlockNode? owner = doc.Blocks.FirstOrDefault(
            b => (b.Line < line - 1 || (b.Line == line - 1 && b.CloseLine == b.Line)) && (b.CloseLine < 0 || b.CloseLine >= line - 1) && b.Sections.Count > 0);
        if (owner is null) return null;
        string word = SectionWordAt(Line(doc, line), col);
        if (!word.Contains('.', StringComparison.Ordinal) && owner.Sections.SelectMany(s => s.All().Prepend(s)).All(s => s.Path != word)) return null;
        List<SectionNode> all = [.. owner.Sections.SelectMany(s => s.All().Prepend(s))];
        if (all.FirstOrDefault(s => s.Path == word) is { } section) return new Location(section.Line + 1, section.Column + 1, section.Column + 1 + section.Kind.Length);
        int dot = word.LastIndexOf('.');
        if (dot <= 0 || all.FirstOrDefault(s => s.Path == word[..dot]) is not { } parent) return null;
        string name = word[(dot + 1)..];
        if (parent.Parameters.FirstOrDefault(p => p.Name == name) is not { } option) return null;
        string text = doc.Lines[option.Line];
        // the name stands just before its value: look back from where the value starts (the first equal text can be inside another path, as osc1.level)
        int at = option.ValueColumn > 0 && option.ValueColumn <= text.Length ? text.LastIndexOf(name, option.ValueColumn - 1, StringComparison.Ordinal) : -1;
        if (at < 0) at = option.Line == parent.Line ? text.IndexOf(name, parent.Column, StringComparison.Ordinal) : text.IndexOf(name, StringComparison.Ordinal);
        return at < 0 ? null : new Location(option.Line + 1, at + 1, at + 1 + name.Length);
    }
}
