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
            // 4:0.5 s of a time is half a second; in 5:25 % exp 40 the words after the value are the way to the next point
            string whole = point[(colon + 1)..].Trim(), shape = string.Empty;
            string? fixedValue = colon < 0 ? null : NormalizeScalar(whole, unit, point: true);
            if (colon >= 0 && fixedValue is null)
            {
                AutomationShapeHelp.Split(whole, out string written, out shape);
                fixedValue = NormalizeScalar(written, unit, point: true);
            }

            if (fixedValue is null) points.Add(point.Trim());
            else
            {
                changed = true;
                points.Add(point[..colon].Trim() + ":" + fixedValue + (shape.Length > 0 ? " " + shape : string.Empty));
            }
        }

        return changed ? "auto(" + string.Join(", ", points) + ")" : value;
    }

    // the bare number in the declared unit when the text is a number with a prefixed unit of it, else null
    private static string? NormalizeScalar(string text, string unit, bool point = false)
    {
        Match m = NumberAndSuffix().Match(text);
        if (!m.Success) return null;
        // a point of a curve is a bare number: the declared unit written after it (200 Hz for Hz, 500 ms, 25 %) is dropped; dB points keep their unit as they are
        if (point && unit is "Hz" or "ms" or "s" or "%" && m.Groups[2].Value.Equals(unit, StringComparison.OrdinalIgnoreCase)) return m.Groups[1].Value;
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
        bool flat = BlockUnits.All.ContainsKey(block.Type) && block.Parameters.Any(p => BlockUnits.UnitOf(block.Type, p.Name) is { } u && Normalize(p.Value, u) != p.Value);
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
        copy.Parameters.AddRange(block.Parameters.Select(p => BlockUnits.UnitOf(block.Type, p.Name) is { } u ? p with { Value = Normalize(p.Value, u) } : p));
        return copy;
    }

    private static string? UnitOf(SectionSpec? spec, string name) => spec?.Options?.FirstOrDefault(o => o.Name == name)?.Unit;

    // whether an option of a section (or of a section in it) is written with a prefixed unit
    private static bool Changes(IReadOnlyList<SectionNode> sections, IReadOnlyList<SectionSpec> specs) => sections.Any(s =>
    {
        SectionSpec? spec = specs.FirstOrDefault(x => x.Kind == s.Kind);
        return s.Parameters.Any(p => Normalize(p.Value, UnitOf(spec, p.Name)) != p.Value) || Changes(s.Sections, spec?.Sections ?? []);
    });

    /// <summary>The sections with every option that has a prefixed unit written in its declared unit, or the same list when none has.</summary>
    /// <param name="sections">The sections.</param>
    /// <param name="specs">What the template says about them.</param>
    /// <returns>The sections to read.</returns>
    public static IReadOnlyList<SectionNode> Normalize(IReadOnlyList<SectionNode> sections, IReadOnlyList<SectionSpec> specs)
    {
        ArgumentNullException.ThrowIfNull(sections);
        ArgumentNullException.ThrowIfNull(specs);
        return Changes(sections, specs) ? NormalizeSections(sections, specs) : sections;
    }

    /// <summary>A flat parameter in the unit its block type declares, or the value itself: what a renderer of the build gets.</summary>
    /// <param name="blockType">The block type.</param>
    /// <param name="name">The parameter.</param>
    /// <param name="value">The value as written.</param>
    /// <returns>The value to read.</returns>
    public static string Of(string blockType, string name, string value) => BlockUnits.UnitOf(blockType, name) is { } unit ? Normalize(value, unit) : value;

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
    /// <param name="ofTake">True for the identity of a take: a value that a step wrote out for an older song is said as the song wrote it (<see cref="Parameter.Identity"/>).</param>
    /// <returns>The values.</returns>
    public static IReadOnlyList<string> SectionValues(IReadOnlyList<SectionNode> sections, IReadOnlyList<SectionSpec> specs, bool ofTake = false)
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
                    values.Add(s.Path + "." + p.Name + "=" + Bare(Normalize(ofTake ? p.Identity : p.Value, unit), unit));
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

    /// <summary>
    /// The unit written after a plain number that the parameter does not take: any unit on a number parameter without one (<c>pan 60 %</c>), or another unit
    /// than the declared one that is not a prefixed form of it (<c>threshold -20 Hz</c>). Null for anything else (no unit, the declared unit, a curve, an expression).
    /// The renderers read the number and drop such a unit. An ample 1 song gets the warning AMP2099, an ample 2 song the error AMP2113.
    /// </summary>
    /// <param name="value">The value as written.</param>
    /// <param name="spec">The template's parameter.</param>
    /// <returns>The unit that is not taken, or null.</returns>
    public static string? NotTaken(string value, TemplateParameterSpec spec)
    {
        ArgumentNullException.ThrowIfNull(spec);
        ArgumentNullException.ThrowIfNull(value);
        if (spec.Kind == "number" && spec.Name == "bars" && Bare(value, "bars") != value) return null;   // "4 bars" is the length 4 of a clip (Parameter.Number)
        return NotTaken(value, spec.Kind, spec.Unit, spec.Units);
    }

    /// <summary>The same rule for an option of a section (<see cref="SectionOption"/>): kind and unit as the template lists them.</summary>
    /// <param name="value">The value as written.</param>
    /// <param name="kind">The kind (only number is looked at).</param>
    /// <param name="unit">The declared unit, or null.</param>
    /// <param name="units">The units the parameter takes (<c>"units"</c> in the template), or null.</param>
    /// <returns>The unit that is not taken, or null.</returns>
    public static string? NotTaken(string value, string kind, string? unit, IReadOnlyList<string>? units = null)
    {
        ArgumentNullException.ThrowIfNull(value);
        if (kind != "number") return null;
        string? other;
        if (!string.IsNullOrEmpty(unit)) other = WrongUnit(value, unit);
        else
        {
            Match m = NumberAndSuffix().Match(value.Trim().Trim('"').Trim());
            other = m.Success && m.Groups[2].Value.Length > 0 ? m.Groups[2].Value : null;
        }

        return other is not null && Takes(units, other) ? null : other;
    }

    /// <summary>
    /// Whether a unit is one of the units a parameter takes (<c>"units"</c> in the template: the unit a plain number means first, then the others the
    /// reader takes). Bars and beats are taken in the singular too (<c>1 bar</c>); case does not count, as the readers read them.
    /// </summary>
    /// <param name="units">The units, or null.</param>
    /// <param name="unit">The unit as written.</param>
    /// <returns>True when it is taken.</returns>
    public static bool Takes(IReadOnlyList<string>? units, string unit)
    {
        ArgumentNullException.ThrowIfNull(unit);
        if (units is null) return false;
        foreach (string u in units)
        {
            if (u.Equals(unit, StringComparison.OrdinalIgnoreCase)) return true;
            if (u is "bars" or "beats" && u[..^1].Equals(unit, StringComparison.OrdinalIgnoreCase)) return true;
        }

        return false;
    }

    /// <summary>
    /// The unit a plain number means on a parameter that takes more than one kind of unit (<c>fade start 5</c> is bars, <c>start 12s</c> seconds): the
    /// first of its <c>"units"</c>. Null for a value with a unit, a note value, an expression, and for a parameter with one unit or none. Such a number
    /// keeps its meaning and gets the warning AMP2116, whose fix writes the unit (<see cref="WithUnit"/>).
    /// </summary>
    /// <param name="value">The value as written.</param>
    /// <param name="units">The units the parameter takes, or null.</param>
    /// <returns>The unit the number is read in, or null.</returns>
    public static string? Unstated(string value, IReadOnlyList<string>? units)
    {
        ArgumentNullException.ThrowIfNull(value);
        if (units is not { Count: > 1 }) return null;
        Match m = NumberAndSuffix().Match(value.Trim().Trim('"').Trim());
        return m.Success && m.Groups[2].Value.Length == 0 ? units[0] : null;
    }

    /// <summary>A plain number with its unit, as a fix writes it: <c>5 bars</c>, <c>1 bar</c>, <c>1.5 s</c>, <c>375 ms</c>.</summary>
    /// <param name="number">The number as written.</param>
    /// <param name="unit">The unit (bars and beats are written in the singular after 1).</param>
    /// <returns>The text.</returns>
    public static string WithUnit(string number, string unit)
    {
        ArgumentNullException.ThrowIfNull(number);
        ArgumentNullException.ThrowIfNull(unit);
        string n = number.Trim();
        bool one = double.TryParse(n, System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out double v) && v == 1;
        return n + " " + (one && unit is "bars" or "beats" ? unit[..^1] : unit);
    }

    /// <summary>The units of a position in a fade (<c>fadein(5, 2)</c>, the <c>start</c> and <c>length</c> of the fade blocks): bars, or seconds with an s.</summary>
    public static IReadOnlyList<string> FadeUnits { get; } = ["bars", "s"];

    /// <summary>
    /// A fade expression (<c>fadein(5, 2)</c>, <c>fadeout(12s, 2, exp)</c>) with a plain number as start or length, written with the unit it is read in
    /// (<c>fadein(5 bars, 2 bars)</c>); null when every position has its unit or the text is no fade. The fades read such a number as bars (AMP2116).
    /// </summary>
    /// <param name="value">The value as written.</param>
    /// <returns>The fade with its units, or null.</returns>
    public static string? FadeUnstated(string value)
    {
        ArgumentNullException.ThrowIfNull(value);
        Match m = FadeCall().Match(value.Trim());
        if (!m.Success) return null;
        string[] parts = m.Groups["args"].Value.Split(',');
        if (parts.Length is < 2 or > 3) return null;
        bool changed = false;
        for (int i = 0; i < 2; i++)
        {
            if (Unstated(parts[i], FadeUnits) is { } unit)
            {
                parts[i] = WithUnit(parts[i], unit);
                changed = true;
            }
            else
            {
                parts[i] = parts[i].Trim();
            }
        }

        if (parts.Length == 3) parts[2] = parts[2].Trim();
        return changed ? m.Groups["name"].Value + "(" + string.Join(", ", parts) + ")" : null;
    }

    /// <summary>
    /// The events of a rewind block (<c>at 15.5 scratch 500ms back 1.9s</c>) with every time that has no unit written with the unit it is read in
    /// (<c>at 15.5bars</c>: the rewind reads a plain time as bars and takes its units written onto the number); null when every time has its unit (AMP2116).
    /// </summary>
    /// <param name="value">The events as written.</param>
    /// <returns>The events with their units, or null.</returns>
    public static string? EventsUnstated(string value)
    {
        ArgumentNullException.ThrowIfNull(value);
        bool changed = false;
        string result = EventTime().Replace(value, m =>
        {
            changed = true;
            return m.Groups["word"].Value + m.Groups["gap"].Value + WithUnit(m.Groups["n"].Value, "bars").Replace(" ", string.Empty, StringComparison.Ordinal);
        });
        return changed ? result : null;
    }

    [GeneratedRegex(@"(?<word>\b(?:at|scratch|back))(?<gap>\s+)(?<n>-?\d+(?:\.\d+)?)(?=\s|;|\z)", RegexOptions.CultureInvariant | RegexOptions.IgnoreCase, 1000)]
    private static partial Regex EventTime();

    [GeneratedRegex(@"^(?<name>fadein|fadeout)\((?<args>[^()]*)\)\z", RegexOptions.CultureInvariant, 1000)]
    private static partial Regex FadeCall();

    /// <summary>
    /// The text after the number (and its unit) that nothing reads: <c>pan 20 30</c>, <c>pan 20abc!</c>, <c>pan 12.5.3</c>, <c>threshold -20 dB extra</c>,
    /// <c>cutoff 1 kHz 3</c>. The renderers read the number at the start and drop the rest. Null for a plain number with or without a unit, a note value
    /// (<c>3/16</c>), a curve and a control expression. An ample 1 song gets the warning AMP2115, an ample 2 song the error AMP2114.
    /// </summary>
    /// <param name="value">The value as written.</param>
    /// <param name="kind">The kind (only number is looked at).</param>
    /// <returns>The text that is not read, or null.</returns>
    public static string? Trailing(string value, string kind)
    {
        ArgumentNullException.ThrowIfNull(value);
        if (kind != "number") return null;
        string t = value.Trim().Trim('"').Trim();
        if (t.StartsWith("auto(", StringComparison.Ordinal) || ControlExpression.LooksLike(t)) return null;
        Match m = NumberThenRest().Match(t);
        if (!m.Success) return null;
        string rest = m.Groups["rest"].Value.Trim();
        return rest.Length == 0 || rest.StartsWith('/') ? null : rest;
    }

    /// <summary>
    /// The start and the end of a value written as a range (<c>2200Hz..190Hz</c>), for an option that takes one (<see cref="SectionOption.Range"/>). Null when the
    /// value is not two parts that each start with a number: the renderer refuses those, and the rules of one number then report them.
    /// </summary>
    /// <param name="value">The value as written.</param>
    /// <returns>The two parts, or null.</returns>
    public static (string Start, string End)? RangeParts(string value)
    {
        ArgumentNullException.ThrowIfNull(value);
        string[] parts = value.Trim().Trim('"').Split("..", StringSplitOptions.TrimEntries);
        return parts.Length == 2 && parts.All(p => NumberThenRest().IsMatch(p)) ? (parts[0], parts[1]) : null;
    }

    /// <summary>The unit written right after the number of a value that <see cref="Trailing"/> finds text after (empty when none).</summary>
    /// <param name="value">The value as written.</param>
    /// <returns>The unit, or empty.</returns>
    public static string LeadingUnit(string value)
    {
        ArgumentNullException.ThrowIfNull(value);
        Match m = NumberThenRest().Match(value.Trim().Trim('"').Trim());
        return m.Success ? m.Groups["unit"].Value : string.Empty;
    }

    /// <summary>
    /// The value an ample 1 song played for a plain number with a unit the parameter does not take (<see cref="NotTaken(string, TemplateParameterSpec)"/>): the number alone, cut to the
    /// parameter's range as the build cuts it (<c>pan 60 %</c> plays <c>32</c>). Null when <see cref="NotTaken(string, TemplateParameterSpec)"/> is null. The migration to ample 2 writes it.
    /// </summary>
    /// <param name="value">The value as written.</param>
    /// <param name="spec">The template's parameter.</param>
    /// <returns>The value to write, or null.</returns>
    public static string? Played(string value, TemplateParameterSpec spec)
    {
        ArgumentNullException.ThrowIfNull(spec);
        ArgumentNullException.ThrowIfNull(value);
        if (NotTaken(value, spec) is null && Trailing(value, spec.Kind) is null) return null;
        return Played(value, spec.Kind, spec.Unit, spec.Min, spec.Max);
    }

    /// <summary>
    /// The value an ample 1 song played for a number with a unit it does not take (<see cref="NotTaken(string, string, string?, IReadOnlyList{string}?)"/>) or with text after it
    /// (<see cref="Trailing"/>): the number at the start alone, cut to the range (the renderers read it as <see cref="Decibels.Hundredths"/> does). Null when
    /// neither applies. The migration to ample 2 writes it.
    /// </summary>
    /// <param name="value">The value as written.</param>
    /// <param name="kind">The kind (only number is looked at).</param>
    /// <param name="unit">The declared unit, or null.</param>
    /// <param name="min">The lowest value, or null.</param>
    /// <param name="max">The highest value, or null.</param>
    /// <returns>The value to write, or null.</returns>
    public static string? Played(string value, string kind, string? unit, double? min, double? max)
    {
        ArgumentNullException.ThrowIfNull(value);
        if (NotTaken(value, kind, unit) is null && Trailing(value, kind) is null) return null;
        string number = NumberThenRest().Match(value.Trim().Trim('"').Trim()).Groups["number"].Value;
        if (!double.TryParse(number, System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out double v)) return number;
        if (max is double high && v > high) return high.ToString(System.Globalization.CultureInfo.InvariantCulture);
        if (min is double low && v < low) return low.ToString(System.Globalization.CultureInfo.InvariantCulture);
        return number;
    }

    [GeneratedRegex(@"^(?<number>[+-]?(?:\d+(?:\.\d+)?|\.\d+))\s*(?<unit>[A-Za-z%]*)(?<rest>.*)\z", RegexOptions.CultureInvariant | RegexOptions.Singleline, 1000)]
    private static partial Regex NumberThenRest();

    [GeneratedRegex(@"^([+-]?(?:\d+(?:\.\d+)?|\.\d+))\s*([A-Za-z%/]*)\z", RegexOptions.CultureInvariant, 1000)]
    private static partial Regex NumberAndSuffix();
}
