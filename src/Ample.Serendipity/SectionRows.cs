using Ample.Language;

namespace Ample.Serendipity;

/// <summary>One option row of a section in the Properties panel.</summary>
/// <param name="Name">The option.</param>
/// <param name="Path">The full path the edit writes (<c>osc1.unison.voices</c>).</param>
/// <param name="Value">The written value, or empty.</param>
/// <param name="Written">Whether the song writes it.</param>
/// <param name="Choices">The words of a choice, or null.</param>
/// <param name="Doc">What it does.</param>
/// <param name="Unit">The unit of a number, or null.</param>
/// <param name="Min">The lowest value of a number, or null.</param>
/// <param name="Max">The highest value of a number, or null.</param>
/// <param name="Default">What the build uses when the song does not write it (empty or null when the template says nothing); shown greyed in an empty box.</param>
/// <param name="Enabled">False when the option has no effect with the other options as they are (greyed, still shown).</param>
public sealed record SectionRow(
    string Name, string Path, string Value, bool Written, IReadOnlyList<string>? Choices, string Doc,
    string? Unit = null, double? Min = null, double? Max = null, string? Default = null, bool Enabled = true)
{
    /// <summary>Gets the step of a number (a flat parameter of the main card), or null.</summary>
    public double? Step { get; init; }

    /// <summary>Gets a value indicating whether the number takes whole numbers only (a flat parameter of the main card).</summary>
    public bool Whole { get; init; }

    /// <summary>Gets the other units the option takes (<c>"units"</c> in the template), or null.</summary>
    public IReadOnlyList<string>? Units { get; init; }

    /// <summary>Gets the kind of the template (<c>choice</c>, <c>number</c>, <c>combo</c>, ...) when the row knows it, or null (then it follows from the choices and the range).</summary>
    public string? Kind { get; init; }

    /// <summary>Gets the limits the controls of the row keep to (<see cref="OptionValues"/>).</summary>
    public OptionLimits Limits
    {
        get
        {
            bool choice = Choices is { Count: > 0 } && Kind is null or "choice";
            string kind = Kind ?? (choice ? "choice" : Min is not null || Max is not null || Unit is not null ? "number" : "text");
            return new(kind, Min, Max, Step, Whole, Unit, choice ? Choices : null) { Units = Units };
        }
    }

    /// <summary>Gets whether the row gets a slider: a number with a range that is small enough to be useful on one.</summary>
    public bool HasSlider => Choices is null && Min is double lo && Max is double hi && hi - lo > 0 && hi - lo <= 20000;
}

/// <summary>One section in the Properties panel: its path, its depth and its rows.</summary>
/// <param name="Path">The path (<c>osc1</c>, <c>osc1.unison</c>).</param>
/// <param name="Depth">0 for a section of the block, 1 inside it, ...</param>
/// <param name="Rows">The rows.</param>
/// <param name="Absent">True when the song holds no such section (a peq band that is left flat): the group starts collapsed.</param>
public sealed record SectionGroup(string Path, int Depth, IReadOnlyList<SectionRow> Rows, IReadOnlyList<string>? Addable = null, bool Absent = false);

/// <summary>
/// What the Properties panel of the native Studio shows for the sections of a block (plan instrument-depth D1, the rest of ID01): a group per section, depth
/// first, with the options the template lists for it (written or not) and any other option the song writes. An edit writes the path through
/// <c>SongDocument.SetParameter</c>, which uses the one section edit function (<c>Edits.SetParameter</c> to <c>Sections.SetOption</c>).
/// </summary>
public static class SectionRows
{
    /// <summary>
    /// Whether a flat option of a block type does nothing (or is an error, AMP2106) once the block has sections: the rows and knobs for it are not shown. The
    /// words are the ones the version checks of the language know; the reverb size is not read by the 2.0 reverb.
    /// </summary>
    /// <param name="type">The block type.</param>
    /// <param name="option">The flat option.</param>
    /// <returns>True when sections replace it.</returns>
    public static bool IsFlatReplaced(string type, string option) => type switch
    {
        "synth" => SynthVersions.OneParameters.Contains(option),
        "sampler" => SamplerVersions.OneParameters.Contains(option),
        "reverb" => ReverbVersions.OneParameters.Contains(option) || option == "size",
        "width" => option == "width",
        _ => false,
    };

    /// <summary>
    /// The same for one block: the measured reverb (<c>room { model nectar }</c>) and Freeverb (<c>room { model freeverb }</c>) read neither the flat size
    /// nor the flat mix.
    /// </summary>
    /// <param name="block">The parsed block, or null.</param>
    /// <param name="type">The block type.</param>
    /// <param name="option">The flat option.</param>
    /// <returns>True when sections replace it.</returns>
    public static bool IsFlatReplaced(BlockNode? block, string type, string option) =>
        IsFlatReplaced(type, option) || (block is not null && ReverbVersions.SectionModelOf(block) is not null && ReverbVersions.NectarParameters.Contains(option))
        || (block is not null && DistortionVersions.ModelOf(block) is not null && DistortionVersions.FlatParameters.Contains(option))
        || (block is not null && BitcrusherVersions.ModelOf(block) is not null && BitcrusherVersions.FlatParameters.Contains(option))
        || (block is not null && TakenOver(block, option));

    /// <summary>Whether a flat option does nothing in the block as it is: the block has sections, and they replace it.</summary>
    /// <param name="block">The block, or null.</param>
    /// <param name="option">The flat option.</param>
    /// <returns>True when nothing is heard of it.</returns>
    public static bool IsDead(BlockNode? block, string option) => block is { Sections.Count: > 0 } && IsFlatReplaced(block, block.Type, option);

    // an option that is read until a section writes the same value
    private static bool TakenOver(BlockNode block, string option)
    {
        bool Has(string section, string name) => Sections.Find(block.Sections, section)?.Parameters.LastOrDefault(p => p.Name == name)?.Value.Trim().Trim('"') is { Length: > 0 } and not "default";
        switch (block.Type)
        {
            case "chorus":
                return ChorusVersions.IsEnsemble(block) ? ChorusVersions.FlatParameters.Contains(option) : option == "period" && Has("lfo", "rate");
            case "delay":
                bool taps = Number(Sections.Find(block.Sections, "taps")?.Parameters.LastOrDefault(p => p.Name == "count")?.Value ?? string.Empty) > 0;
                if (option == "feedback") return taps;
                return option is "time" or "sync" && (taps ? Has("taps", "time") : Has("echo", "left") && Has("echo", "right"));
            case "eq":
                return option is "low" or "mid" or "high" ? Has(option, "gain") : option is "low_hz" or "high_hz" && Has(option[..^3], "hz");
            case "peq":
                return option.Length > 6 && option.StartsWith("band", StringComparison.Ordinal) && option[5] == '_' && Has(option[..5], option[6..]);
            default:
                return false;
        }
    }

    /// <summary>The written options of a block's sections as path to value (<c>room.time</c> to <c>2.8 s</c>), for the panels that draw from them.</summary>
    /// <param name="block">The block.</param>
    /// <returns>The values.</returns>
    public static IReadOnlyDictionary<string, string> Values(BlockNode block)
    {
        ArgumentNullException.ThrowIfNull(block);
        Dictionary<string, string> values = new(StringComparer.Ordinal);
        void Walk(IReadOnlyList<SectionNode> sections)
        {
            foreach (SectionNode s in sections)
            {
                foreach (Parameter p in s.Parameters) values[s.Path + "." + p.Name] = p.Value;
                Walk(s.Sections);
            }
        }

        Walk(block.Sections);
        return values;
    }

    /// <summary>The number in a written value (<c>-12 dB</c> gives -12), or null when it is not a plain number (a curve, a note value).</summary>
    /// <param name="text">The text.</param>
    /// <returns>The number or null.</returns>
    public static double? Number(string text)
    {
        string t = (text ?? string.Empty).Trim();
        int end = 0;
        while (end < t.Length && (char.IsAsciiDigit(t[end]) || t[end] is '.' or '-' or '+')) end++;
        if (end == 0 || (end < t.Length && t[end] is '(' or '/' or ':')) return null;
        return double.TryParse(t[..end], System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out double v) && double.IsFinite(v) ? v : null;
    }

    /// <summary>
    /// The number of a written value in the unit of the option: <c>3 kHz</c> is 3000 in Hz, <c>1.5 s</c> is 1500 in ms (and the other way round). Without a unit, or with the unit of
    /// the option, it is the plain number; a unit it does not know is left as it is.
    /// </summary>
    /// <param name="text">The text.</param>
    /// <param name="unit">The unit of the option, or null.</param>
    /// <returns>The number or null.</returns>
    public static double? NumberIn(string text, string? unit)
    {
        if (Number(text) is not double v) return null;
        string t = (text ?? string.Empty).Trim();
        int end = 0;
        while (end < t.Length && (char.IsAsciiDigit(t[end]) || t[end] is '.' or '-' or '+')) end++;
        string written = t[end..].Trim();
        if (written.Length == 0 || unit is null || written.Equals(unit, StringComparison.OrdinalIgnoreCase)) return v;
        return (written.ToLowerInvariant(), unit) switch
        {
            ("khz", "Hz") => v * 1000,
            ("hz", "kHz") => v / 1000,
            ("s", "ms") => v * 1000,
            ("ms", "s") => v / 1000,
            _ => v,
        };
    }

    /// <summary>The text written for a slider position: the number with the unit of the option.</summary>
    /// <param name="value">The value.</param>
    /// <param name="unit">The unit, or null.</param>
    /// <returns>For example <c>35 %</c> or <c>2.8 s</c>.</returns>
    public static string Written(double value, string? unit)
    {
        double rounded = Math.Abs(value) >= 100 ? Math.Round(value) : Math.Round(value, 2);
        string n = rounded.ToString("0.##", System.Globalization.CultureInfo.InvariantCulture);
        return string.IsNullOrEmpty(unit) ? n : n + " " + unit;
    }

    /// <summary>
    /// The groups that match a search of the Properties panel: a section whose path holds the text keeps all its rows; any other keeps the rows whose name, path
    /// or control name (<c>cutoff of filter1</c>) holds it. A section with no match is left out, unless a section inside it matches (it then keeps no rows of its own).
    /// </summary>
    /// <param name="groups">The groups, depth first (as <see cref="Of"/> gives them).</param>
    /// <param name="filter">The search text; empty keeps every group as it is.</param>
    /// <returns>The groups to show.</returns>
    public static IReadOnlyList<SectionGroup> Matching(IReadOnlyList<SectionGroup> groups, string filter)
    {
        ArgumentNullException.ThrowIfNull(groups);
        filter = (filter ?? string.Empty).Trim();
        if (filter.Length == 0) return groups;
        bool Has(string text) => text.Contains(filter, StringComparison.OrdinalIgnoreCase);
        SectionGroup?[] kept = new SectionGroup?[groups.Count];
        for (int i = groups.Count - 1; i >= 0; i--)
        {
            SectionGroup g = groups[i];
            IReadOnlyList<SectionRow> rows = Has(g.Path) ? g.Rows : [.. g.Rows.Where(r => Has(r.Name) || Has(r.Path) || Has(OptionCard.AutomationName(r)))];
            bool inner = false;
            for (int j = i + 1; j < groups.Count && groups[j].Depth > g.Depth; j++) inner |= kept[j] is not null;
            if (rows.Count > 0 || Has(g.Path) || inner) kept[i] = g with { Rows = rows };
        }

        return [.. kept.OfType<SectionGroup>()];
    }

    /// <summary>The groups of a block.</summary>
    /// <param name="block">The block.</param>
    /// <param name="template">Its template.</param>
    /// <returns>The groups.</returns>
    public static IReadOnlyList<SectionGroup> Of(BlockNode block, TemplateSpec template)
    {
        ArgumentNullException.ThrowIfNull(block);
        ArgumentNullException.ThrowIfNull(template);
        List<SectionGroup> groups = [];
        void Walk(IReadOnlyList<SectionNode> sections, IReadOnlyList<SectionSpec> specs, int depth)
        {
            foreach (SectionNode s in sections)
            {
                SectionSpec? spec = specs.FirstOrDefault(x => x.Kind == s.Kind);
                List<SectionRow> rows = [];
                foreach (SectionOption o in spec?.Options ?? [])
                {
                    Parameter? p = s.Parameters.LastOrDefault(x => x.Name == o.Name);
                    if (p is null && (!Applies(block, s, o.Name) || NectarHides(block, s, o.Name))) continue;
                    IReadOnlyList<string>? choices = o.Choices is { Count: > 0 } ? o.Choices : s.Kind == "mod" && o.Name == "to" ? SynthEditing.ModDestinationList(block, template.Id) : null;
                    string path = s.Path + "." + o.Name;
                    string def = EffectiveDefault(block, template, s, o);
                    rows.Add(new SectionRow(o.Name, path, p?.Value ?? string.Empty, p is not null, choices, o.Doc, o.Unit, o.Min, o.Max, def, IsEnabled(block, s, o.Name))
                    {
                        Units = o.Units,
                    });
                }

                foreach (Parameter p in s.Parameters.Where(p => rows.All(r => r.Name != p.Name)))
                {
                    rows.Add(new SectionRow(p.Name, s.Path + "." + p.Name, p.Value, true, null, string.Empty));
                }

                List<string> addable = [.. (spec?.Sections ?? []).Select(x => x.Kind).Where(k => s.Sections.All(c => c.Kind != k))];
                groups.Add(new SectionGroup(s.Path, depth, rows, addable));
                Walk(s.Sections, spec?.Sections ?? [], depth + 1);
            }
        }

        Walk(block.Sections, template.Sections, 0);
        AddAbsentPeqBands(groups, block, template);
        AddAbsentModelSection(groups, block, template);
        return groups;
    }

    // the measured reverb and Freeverb read only room.model and their own section: the other room options are left out unless written (then they are errors
    // to remove)
    private static bool NectarHides(BlockNode block, SectionNode section, string option) =>
        section.Kind == "room" && option != "model" && ReverbVersions.SectionModelOf(block) is not null;

    // a nectar or freeverb reverb without its section still shows the knobs of that section, after the room: an edit of one writes the section (Edits adds it)
    private static void AddAbsentModelSection(List<SectionGroup> groups, BlockNode block, TemplateSpec template)
    {
        if (ReverbVersions.SectionModelOf(block) is not { } model || groups.Any(g => g.Path == model)) return;
        if (template.Sections.FirstOrDefault(s => s.Kind == model) is not { } spec) return;
        SectionNode virtualSection = new() { Kind = model, Path = model };
        List<SectionRow> rows =
        [
            .. (spec.Options ?? []).Select(o => new SectionRow(
                o.Name, model + "." + o.Name, string.Empty, false, o.Choices, o.Doc, o.Unit, o.Min, o.Max, EffectiveDefault(block, template, virtualSection, o))),
        ];
        int room = groups.FindIndex(g => g.Path == "room");
        groups.Insert(room + 1, new SectionGroup(model, 0, rows));
    }

    // a peq band the song holds no section for (bands 7 and 8, and flat-only bands) still has its rows: an edit of one writes the section (Edits adds it)
    private static void AddAbsentPeqBands(List<SectionGroup> groups, BlockNode block, TemplateSpec template)
    {
        if (block.Type != "peq" || template.Sections.FirstOrDefault(s => s.Kind == "band") is not { } spec) return;
        for (int n = 1; n <= 8; n++)
        {
            string path = "band" + n.ToString(System.Globalization.CultureInfo.InvariantCulture);
            if (groups.Any(g => g.Path == path)) continue;
            SectionNode virtualBand = new() { Kind = "band", Label = n.ToString(System.Globalization.CultureInfo.InvariantCulture), Path = path };
            List<SectionRow> rows =
            [
                .. (spec.Options ?? []).Where(o => Applies(block, virtualBand, o.Name)).Select(o => new SectionRow(
                    o.Name, path + "." + o.Name, string.Empty, false, o.Choices, o.Doc, o.Unit, o.Min, o.Max, EffectiveDefault(block, template, virtualBand, o), IsEnabled(block, virtualBand, o.Name))),
            ];
            int before = groups.FindLastIndex(g => g.Depth == 0 && g.Path.StartsWith("band", StringComparison.Ordinal) && int.TryParse(g.Path.AsSpan(4), out int number) && number < n);
            groups.Insert(before + 1, new SectionGroup(path, 0, rows, Absent: true));
        }
    }

    /// <summary>
    /// The value the build uses for an option the section does not write: the default of the template, except where it depends on another option. A chorus without a
    /// written <c>dry</c> plays the sound itself at 100 % minus the block's <c>mix</c>, so the box shows that number.
    /// </summary>
    internal static string EffectiveDefault(BlockNode block, TemplateSpec template, SectionNode section, SectionOption option)
    {
        string sectionKind = section.Kind;
        if (block.Type == "peq" && sectionKind == "band" && int.TryParse(section.Label, out int band) && band is >= 1 and <= 8)
        {
            string flat = PeqFlat(block, template, band, option.Name);
            if (flat.Length > 0) return flat;
        }

        if (block.Type == "chorus" && sectionKind == "voices" && option.Name == "dry")
        {
            string text = block.Parameters.LastOrDefault(p => p.Name == "mix")?.Value ?? template.Parameters.GetValueOrDefault("mix") ?? "50";
            string digits = text.Replace("%", string.Empty, StringComparison.Ordinal).Trim().Trim('"');
            if (double.TryParse(digits, System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out double mix))
            {
                return string.Create(System.Globalization.CultureInfo.InvariantCulture, $"{Math.Clamp(100 - mix, 0, 100):0.##} %");
            }

            return string.Empty;
        }

        return option.Default ?? string.Empty;
    }

    // what a peq band uses for an option its section leaves out: the flat option bandN_<name> (bands 1 to 6), else what the band has without one
    private static string PeqFlat(BlockNode block, TemplateSpec template, int band, string name)
    {
        if (name is not ("type" or "hz" or "gain" or "q" or "enabled")) return string.Empty;
        if (band > 6) return name switch { "type" => "peak", "hz" => band == 7 ? "4000 Hz" : "16000 Hz", "gain" => "0 dB", "q" => "1", _ => "on" };
        string key = $"band{band}_{name}";
        string text = block.Parameters.LastOrDefault(p => p.Name == key)?.Value ?? template.Parameters.GetValueOrDefault(key) ?? string.Empty;
        return text.Trim().Trim('"');
    }

    // a peq band shows what it can use: the detector only with dynamic above or below, the slope on a cut or a band-pass, a gain where the type has one
    private static bool Applies(BlockNode block, SectionNode section, string option)
    {
        if (block.Type != "peq" || section.Kind != "band") return true;
        if (!IsEnabled(block, section, option)) return false;
        if (option != "gain") return true;
        return PeqType(block, section) is not ("notch" or "lowcut" or "highcut" or "bandpass");
    }

    // the type a peq band has: its own, else the flat option of bands 1 to 6, else the default of the band
    private static string PeqType(BlockNode block, SectionNode section)
    {
        string written = section.Parameters.LastOrDefault(p => p.Name == "type")?.Value.Trim().Trim('"') ?? string.Empty;
        if (written.Length > 0 && written is not ("auto" or "default")) return written;
        int.TryParse(section.Label, out int band);
        string key = $"band{band}_type";
        string flat = block.Parameters.LastOrDefault(p => p.Name == key)?.Value.Trim().Trim('"') ?? string.Empty;
        return flat.Length > 0 && band is >= 1 and <= 6 ? flat : band == 1 ? "lowshelf" : band == 6 ? "highshelf" : "peak";
    }

    // a dynamic band's detector options work only with dynamic above or below; slope only on a cut or a band-pass
    private static bool IsEnabled(BlockNode block, SectionNode section, string option)
    {
        if (block.Type != "peq" || section.Kind != "band") return true;
        string Written(string name) => section.Parameters.LastOrDefault(p => p.Name == name)?.Value.Trim().Trim('"') ?? string.Empty;
        if (option is "threshold" or "ratio" or "attack" or "release") return Written("dynamic") is "above" or "below";
        if (option != "slope") return true;
        string type = Written("type");
        if (type.Length == 0 || type is "auto" or "default")
        {
            int.TryParse(section.Label, out int band);
            string key = $"band{band}_type";
            type = band is >= 1 and <= 6 ? block.Parameters.LastOrDefault(p => p.Name == key)?.Value.Trim().Trim('"') ?? (band == 1 ? "lowshelf" : band == 6 ? "highshelf" : "peak") : "peak";
        }

        return type is "lowcut" or "highcut" or "bandpass";
    }
}
