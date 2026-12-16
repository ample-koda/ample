using Ample.Language;

namespace Ample.Serendipity.Playback;

/// <summary>
/// The sections of a block with some options replaced, as the text would have them once written: a knob of an option inside a section (a dotted path,
/// <c>osc1.unison.voices</c>, <c>band2.gain</c>) is heard while it turns without touching the song (live knobs, section options).
/// </summary>
public static class SectionDrafts
{
    /// <summary>Whether a value names an option inside a section (its path has a dot) rather than a flat parameter.</summary>
    /// <param name="name">The name of the value.</param>
    /// <returns>True for an option inside a section.</returns>
    public static bool IsSection(string name) => name.Contains('.', StringComparison.Ordinal);

    /// <summary>
    /// A copy of the sections with the dotted values in place: the option after the last dot, in the section whose path is before it. A written option is replaced,
    /// one that is not written is added, <c>default</c> takes the line away; the last value of a path wins. The sections given are not changed.
    /// </summary>
    /// <param name="sections">The sections as the song has them.</param>
    /// <param name="values">The values; the names without a dot are left out.</param>
    /// <returns>The copy, or null when a path names a section the song does not write (it is heard once it is written).</returns>
    public static List<SectionNode>? With(IReadOnlyList<SectionNode> sections, IReadOnlyList<(string Name, string Value)> values)
    {
        ArgumentNullException.ThrowIfNull(sections);
        ArgumentNullException.ThrowIfNull(values);
        Dictionary<string, Dictionary<string, string>> wanted = new(StringComparer.Ordinal);   // section path: option: value
        foreach ((string name, string value) in values)
        {
            if (!IsSection(name)) continue;
            int dot = name.LastIndexOf('.');
            if (dot <= 0 || dot == name.Length - 1) return null;
            string path = name[..dot];
            if (!wanted.TryGetValue(path, out Dictionary<string, string>? options)) wanted[path] = options = new(StringComparer.Ordinal);
            options[name[(dot + 1)..]] = value;
        }

        if (wanted.Keys.Any(path => !sections.SelectMany(s => s.All().Prepend(s)).Any(s => s.Path == path))) return null;
        return [.. sections.Select(s => Copy(s, wanted))];
    }

    private static SectionNode Copy(SectionNode section, Dictionary<string, Dictionary<string, string>> wanted)
    {
        SectionNode copy = new()
        {
            Kind = section.Kind,
            Label = section.Label,
            Path = section.Path,
            Line = section.Line,
            Column = section.Column,
            CloseLine = section.CloseLine,
            CloseColumn = section.CloseColumn,
        };
        Dictionary<string, string>? options = wanted.GetValueOrDefault(section.Path);
        HashSet<string> placed = new(StringComparer.Ordinal);
        foreach (Parameter p in section.Parameters)
        {
            if (options is not null && options.TryGetValue(p.Name, out string? value))
            {
                if (placed.Add(p.Name) && !Default(value)) copy.Parameters.Add(p with { Value = value, Written = null });
            }
            else
            {
                copy.Parameters.Add(p);
            }
        }

        foreach ((string name, string value) in options ?? [])
        {
            if (!placed.Contains(name) && !Default(value)) copy.Parameters.Add(new Parameter(name, value, section.Line));
        }

        copy.Sections.AddRange(section.Sections.Select(s => Copy(s, wanted)));
        return copy;
    }

    private static bool Default(string value) => value.Trim().Trim('"') == "default";
}
