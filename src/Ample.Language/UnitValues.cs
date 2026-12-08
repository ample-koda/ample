using System.Text.RegularExpressions;

namespace Ample.Language;

/// <summary>
/// One rule for a number written with its unit: where a template declares a unit, <c>-3</c> and <c>-3 dB</c> mean the same. A value with another unit, or
/// anything that is not a number followed by a unit, is left as it is, so the reader of the value still sees it and refuses or reports it.
/// </summary>
public static partial class UnitValues
{
    /// <summary>Gives the bare number of a value written with the declared unit, or the value unchanged.</summary>
    /// <param name="value">The value as written.</param>
    /// <param name="unit">The unit the template declares, or null.</param>
    /// <returns>The number without its unit, or <paramref name="value"/>.</returns>
    public static string Bare(string value, string? unit)
    {
        ArgumentNullException.ThrowIfNull(value);
        if (string.IsNullOrEmpty(unit)) return value;
        return NumberAndSuffix().Match(value.Trim().Trim('"').Trim()) is { Success: true } m && m.Groups[2].Value.Equals(unit, StringComparison.OrdinalIgnoreCase)
            ? m.Groups[1].Value
            : value;
    }

    /// <summary>
    /// Writes a number with a prefixed unit of the declared one in the declared unit: <c>1 kHz</c> for Hz is <c>1000 Hz</c>, <c>0.5 s</c> for ms is <c>500 ms</c>, <c>300 ms</c> for s is <c>0.3 s</c>.
    /// Any other value stays as it is. The browser reads these units the same way; the renderers read whole numbers and would take "1 kHz" for 1.
    /// </summary>
    /// <param name="value">The value as written.</param>
    /// <param name="unit">The unit the template declares, or null.</param>
    /// <returns>The value in the declared unit, or <paramref name="value"/>.</returns>
    public static string Normalize(string value, string? unit)
    {
        ArgumentNullException.ThrowIfNull(value);
        if (string.IsNullOrEmpty(unit)) return value;
        string trimmed = value.Trim().Trim('"').Trim();
        if (trimmed.StartsWith("auto(", StringComparison.Ordinal) && trimmed.EndsWith(')')) return NormalizeCurve(value, trimmed, unit);
        string? scalar = NormalizeScalar(trimmed, unit);
        return scalar is null ? value : scalar + " " + unit;
    }

    // the points of an auto(bar:value, ...) curve: a value with a prefixed unit becomes the bare number of the declared unit
    private static string NormalizeCurve(string value, string trimmed, string unit)
    {
        bool changed = false;
        List<string> points = [];
        foreach (string point in trimmed[5..^1].Split(','))
        {
            int colon = point.IndexOf(':', StringComparison.Ordinal);
            string? fixedValue = colon < 0 ? null : NormalizeScalar(point[(colon + 1)..].Trim(), unit, point: true);
            if (fixedValue is null) points.Add(point.Trim());
            else
            {
                changed = true;
                points.Add(point[..colon].Trim() + ":" + fixedValue);
            }
        }

        return changed ? "auto(" + string.Join(", ", points) + ")" : value;
    }

    // the bare number in the declared unit when the text is a number with a prefixed unit of it, else null
    private static string? NormalizeScalar(string text, string unit, bool point = false)
    {
        Match m = NumberAndSuffix().Match(text);
        if (!m.Success) return null;
        // a point of a curve is a bare number: the declared unit written after it (200 Hz for Hz, 500 ms) is dropped; dB points keep their unit as they are
        if (point && unit is "Hz" or "ms" or "s" && m.Groups[2].Value.Equals(unit, StringComparison.OrdinalIgnoreCase)) return m.Groups[1].Value;
        decimal? factor = (m.Groups[2].Value.ToLowerInvariant(), unit) switch
        {
            ("khz", "Hz") => 1000m,
            ("s", "ms") => 1000m,
            ("ms", "s") => 0.001m,
            _ => null,
        };
        if (factor is null || !decimal.TryParse(m.Groups[1].Value, System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out decimal number)) return null;
        try
        {
            return (number * factor.Value).ToString("0.#########", System.Globalization.CultureInfo.InvariantCulture);
        }
        catch (OverflowException)
        {
            return null;
        }
    }

    /// <summary>Gives a block whose parameters with a prefixed unit are written in the declared unit (<see cref="Normalize(string, string?)"/>), or the block itself when none is.</summary>
    /// <param name="block">The block.</param>
    /// <returns>The block to render.</returns>
    public static BlockNode Normalize(BlockNode block) => Normalize(block, null);

    /// <summary>Gives a block whose parameters and section options with a prefixed unit are written in their declared unit (one rule for both: the owner's), or the
    /// block itself when none is.</summary>
    /// <param name="block">The block.</param>
    /// <param name="sectionSpecs">What the template says about the sections (their options carry the units), or null.</param>
    /// <returns>The block to render.</returns>
    public static BlockNode Normalize(BlockNode block, IReadOnlyList<SectionSpec>? sectionSpecs)
    {
        ArgumentNullException.ThrowIfNull(block);
        IReadOnlyDictionary<string, string>? units = BlockUnits.All.GetValueOrDefault(block.Type);
        bool flat = units is not null && block.Parameters.Any(p => units.TryGetValue(p.Name, out string? u) && Normalize(p.Value, u) != p.Value);
        bool sections = sectionSpecs is { Count: > 0 } && block.Sections.Count > 0 && Changes(block.Sections, sectionSpecs);
        if (!flat && !sections) return block;
        BlockNode copy = sections ? block.CopyHeader(NormalizeSections(block.Sections, sectionSpecs!)) : block.CopyHeader();
        if (!flat)
        {
            copy.Parts.AddRange(block.Parts);
            copy.Flags.AddRange(block.Flags);
            copy.Froms.AddRange(block.Froms);
            copy.ControlRefs.AddRange(block.ControlRefs);
            copy.Parameters.AddRange(block.Parameters);
            return copy;
        }

        copy.Parts.AddRange(block.Parts);
        copy.Flags.AddRange(block.Flags);
        copy.Froms.AddRange(block.Froms);
        copy.ControlRefs.AddRange(block.ControlRefs);
        copy.Parameters.AddRange(block.Parameters.Select(p => units!.TryGetValue(p.Name, out string? u) ? p with { Value = Normalize(p.Value, u) } : p));
        return copy;
    }

    private static string? UnitOf(SectionSpec? spec, string name) => spec?.Options?.FirstOrDefault(o => o.Name == name)?.Unit;

    // whether an option of a section (or of a section in it) is written with a prefixed unit
    private static bool Changes(IReadOnlyList<SectionNode> sections, IReadOnlyList<SectionSpec> specs) => sections.Any(s =>
    {
        SectionSpec? spec = specs.FirstOrDefault(x => x.Kind == s.Kind);
        return s.Parameters.Any(p => Normalize(p.Value, UnitOf(spec, p.Name)) != p.Value) || Changes(s.Sections, spec?.Sections ?? []);
    });

    // a copy of the sections with every option in its declared unit (the parse tree itself is not changed)
    private static List<SectionNode> NormalizeSections(IReadOnlyList<SectionNode> sections, IReadOnlyList<SectionSpec> specs)
    {
        List<SectionNode> copies = [];
        foreach (SectionNode s in sections)
        {
            SectionSpec? spec = specs.FirstOrDefault(x => x.Kind == s.Kind);
            SectionNode copy = new() { Kind = s.Kind, Label = s.Label, Path = s.Path, Line = s.Line, Column = s.Column, CloseLine = s.CloseLine, CloseColumn = s.CloseColumn };
            copy.Parameters.AddRange(s.Parameters.Select(p => p with { Value = Normalize(p.Value, UnitOf(spec, p.Name)) }));
            copy.Sections.AddRange(NormalizeSections(s.Sections, spec?.Sections ?? []));
            copies.Add(copy);
        }

        return copies;
    }

    /// <summary>
    /// The options of the sections of a block as the identity of a take reads them (the owner's rule: a section option follows the unit rule of a flat parameter):
    /// <c>path.option=value</c> in the order of the paths and the names, the value with a prefixed unit in the declared unit and the declared unit left out, so
    /// <c>2.5 kHz</c>, <c>2500 Hz</c> and <c>2500</c> are one take, as for a flat parameter. The unit comes from the template's option of that section.
    /// </summary>
    /// <param name="sections">The sections of the block.</param>
    /// <param name="specs">What the template says about them.</param>
    /// <returns>The values.</returns>
    public static IReadOnlyList<string> SectionValues(IReadOnlyList<SectionNode> sections, IReadOnlyList<SectionSpec> specs)
    {
        ArgumentNullException.ThrowIfNull(sections);
        List<string> values = [];
        void Walk(IReadOnlyList<SectionNode> level, IReadOnlyList<SectionSpec> levelSpecs)
        {
            foreach (SectionNode s in level)
            {
                SectionSpec? spec = levelSpecs.FirstOrDefault(x => x.Kind == s.Kind);
                foreach (Parameter p in s.Parameters)
                {
                    string? unit = spec?.Options?.FirstOrDefault(o => o.Name == p.Name)?.Unit;
                    values.Add(s.Path + "." + p.Name + "=" + Bare(Normalize(p.Value, unit), unit));
                }

                Walk(s.Sections, spec?.Sections ?? []);
            }
        }

        Walk(sections, specs ?? []);
        return [.. values.Order(StringComparer.Ordinal)];
    }

    /// <summary>A number written alone gets the unit it stands for; any other text stays as it is.</summary>
    /// <param name="value">The value as written.</param>
    /// <param name="unit">The declared unit.</param>
    public static string With(string value, string unit)
    {
        ArgumentNullException.ThrowIfNull(value);
        Match m = NumberAndSuffix().Match(value.Trim().Trim('"').Trim());
        return m.Success && m.Groups[2].Value.Length == 0 ? m.Groups[1].Value + " " + unit : value;
    }

    /// <summary>Gives the unit written after a number when it is not the declared one, or null.</summary>
    /// <param name="value">The value as written.</param>
    /// <param name="unit">The unit the template declares.</param>
    /// <returns>The other unit, or null (the declared one, none, or not a number with a unit).</returns>
    public static string? WrongUnit(string value, string? unit)
    {
        ArgumentNullException.ThrowIfNull(value);
        if (string.IsNullOrEmpty(unit) || Normalize(value, unit) != value) return null;   // kHz for Hz, s for ms: read as the declared unit
        Match m = NumberAndSuffix().Match(value.Trim().Trim('"').Trim());
        string written = m.Success ? m.Groups[2].Value : string.Empty;
        return written.Length > 0 && !written.Equals(unit, StringComparison.OrdinalIgnoreCase) ? written : null;
    }

    [GeneratedRegex(@"^([+-]?(?:\d+(?:\.\d+)?|\.\d+))\s*([A-Za-z%/]*)\z", RegexOptions.CultureInvariant, 1000)]
    private static partial Regex NumberAndSuffix();
}
