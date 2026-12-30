using System.Globalization;

namespace Ample.Language;

/// <summary>The hover of a value (<see cref="ValueHover"/>) with the block, the section, the clock, the instrument and the kit of the song at the place.</summary>
public static partial class Queries
{
    /// <summary>The hover of the value at a place (1-based line and column): the one-line text and the details, or null.</summary>
    /// <param name="doc">The song.</param>
    /// <param name="spec">The templates.</param>
    /// <param name="line">The 1-based line.</param>
    /// <param name="col">The 1-based column.</param>
    /// <returns>The hover, or null.</returns>
    public static ValueDetail? ValueDetailAt(AmpleDocument doc, SpecData spec, int line, int col)
    {
        ArgumentNullException.ThrowIfNull(doc);
        ArgumentNullException.ThrowIfNull(spec);
        if (InOneLine(doc, line, col) is { } there) return ValueDetailAt(there.Doc, spec, there.Line, there.Col);
        spec = doc.Spec ?? spec;
        string raw = Line(doc, line);
        BlockNode? owner = OwnerAt(doc, line);
        TemplateSpec? template = owner is not null && spec.Templates.TryGetValue(owner.Type, out TemplateSpec? t) ? BlockTemplates.Wider(t, owner) : null;
        IReadOnlyList<SectionOption>? options = owner is not null && SectionAt(owner, template, line - 1, col - 1) is { Spec.Options: { Count: > 0 } o } ? o : null;
        ValueUnit? UnitOf(string name)
        {
            if (options is not null) return options.FirstOrDefault(x => x.Name == name) is { } option ? ValueUnit.Of(option) : null;
            return template is not null && template.ParameterSpecs.TryGetValue(name, out TemplateParameterSpec? p) ? ValueUnit.Of(p) : null;
        }

        int version = owner is null ? AmpleVersions.Of(doc) : AmpleVersions.OfBlock(owner, AmpleVersions.Of(doc));
        ValueContext context = new(owner?.Type, owner is null ? null : UnitOf, version);
        if (owner is not null)
        {
            ProjectInfo? project = doc.Project;
            double beatsPerBar = SongPlaces.BeatsOf(project, owner);
            string? Param(string name) => owner.Parameters.LastOrDefault(p => p.Name == name)?.Value;
            int steps = int.TryParse(Param("steps"), NumberStyles.None, CultureInfo.InvariantCulture, out int s) && s is >= 1 and <= 64 ? s : (int)Math.Round(4 * beatsPerBar);
            bool drums = owner.Type is "drums" or "drum-voice";
            context = context with
            {
                BlockName = owner.Name,
                Tempo = project is null ? null : SongPlaces.TempoOf(project, owner),
                BeatsPerBar = beatsPerBar,
                StepsPerBar = steps,
                Instrument = ValueHover.InstrumentOf(doc, spec, owner),
                Kit = drums ? Param("kit") : null,
                Pattern = drums && Param("pattern") is { } pattern ? DrumHelpers.PatternOf(owner, pattern, steps, beatsPerBar, version) : null,
            };
        }

        return ValueHover.Details(raw, Math.Clamp(col - 1, 0, raw.Length), context);
    }

    /// <summary>The innermost block whose body holds a line (1-based), or null: the block a value on that line belongs to.</summary>
    /// <param name="doc">The song.</param>
    /// <param name="line">The 1-based line.</param>
    /// <returns>The block, or null.</returns>
    public static BlockNode? OwnerAt(AmpleDocument doc, int line)
    {
        ArgumentNullException.ThrowIfNull(doc);
        return doc.Blocks.LastOrDefault(b => (b.Line < line - 1 || (b.Line == line - 1 && b.CloseLine == b.Line)) && (b.CloseLine < 0 || b.CloseLine >= line - 1));
    }

    private static string? ValueHoverAt(AmpleDocument doc, SpecData spec, int line, int col) => ValueDetailAt(doc, spec, line, col)?.Text;
}
