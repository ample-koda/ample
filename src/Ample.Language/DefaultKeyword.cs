namespace Ample.Language;

/// <summary>
/// The keyword <c>default</c> (ample 2): <c>name default</c> reads as the template's default for that setting, as if the line were left out, and it also undoes a value
/// that a preset would set. <c>"default"</c> in quotes is the plain word. It is a reserved word: no template lists it as a choice
/// (<c>DefaultKeywordTests</c>), and from ample 2 it names no block and no section (AMP1141).
/// </summary>
public static class DefaultKeyword
{
    /// <summary>The keyword.</summary>
    public const string Word = "default";

    /// <summary>The first version that reads the keyword.</summary>
    public const int From = 2;

    /// <summary>
    /// A block setting written as <c>default</c>: the setting with the template's default value (<see cref="Parameter.Written"/> keeps the word), or null when the template
    /// has no default for it (the setting is then left out).
    /// </summary>
    /// <param name="p">The setting as written.</param>
    /// <param name="template">The block's template (null: unknown, the setting is left out).</param>
    /// <returns>The setting, or null to leave it out.</returns>
    public static Parameter? Resolve(Parameter p, TemplateSpec? template)
    {
        ArgumentNullException.ThrowIfNull(p);
        if (template is not null && template.Parameters.TryGetValue(p.Name, out string? value) && value.Length > 0)
        {
            return p with { Value = value, Written = Word };
        }

        return null;
    }

    /// <summary>Whether a value as written is the keyword (not quoted).</summary>
    /// <param name="written">The value as written.</param>
    /// <returns>True for the keyword.</returns>
    public static bool Is(string written) => string.Equals(written, Word, StringComparison.Ordinal);

    /// <summary>Whether a name of a block or a section is the reserved word, quoted or not.</summary>
    /// <param name="name">The name as read (null: no name).</param>
    /// <returns>True when the name is <c>default</c>.</returns>
    public static bool IsName(string? name) => name is not null && string.Equals(name.Trim('"'), Word, StringComparison.Ordinal);

    /// <summary>Resolves every option written as <c>default</c> in a section and the sections inside it, against what the template says of them.</summary>
    /// <param name="section">The section.</param>
    /// <param name="specs">The sections the template takes at this level.</param>
    public static void Resolve(SectionNode section, IReadOnlyList<SectionSpec> specs)
    {
        ArgumentNullException.ThrowIfNull(section);
        ArgumentNullException.ThrowIfNull(specs);
        SectionSpec? spec = specs.FirstOrDefault(s => s.Kind == section.Kind);
        for (int k = section.Parameters.Count - 1; k >= 0; k--)
        {
            Parameter p = section.Parameters[k];
            if (!Is(p.Value)) continue;
            string? value = spec?.Options?.FirstOrDefault(o => o.Name == p.Name)?.Default;
            if (value is { Length: > 0 }) section.Parameters[k] = p with { Value = value, Written = Word };
            else section.Parameters.RemoveAt(k);
        }

        foreach (SectionNode child in section.Sections) Resolve(child, spec?.Sections ?? []);
    }
}
