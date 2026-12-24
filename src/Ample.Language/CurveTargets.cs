using System.Globalization;
using System.Text.RegularExpressions;

namespace Ample.Language;

/// <summary>A parameter of a block that an editor can draw a curve for.</summary>
/// <param name="Name">The parameter.</param>
/// <param name="Min">The lowest value.</param>
/// <param name="Max">The highest value.</param>
/// <param name="Unit">The unit (dB, Hz, %), or empty.</param>
/// <param name="Log">Whether its axis is logarithmic.</param>
/// <param name="Reads">How often the block reads the curve: <c>sample</c>, <c>block</c>, <c>note</c> or <c>phrase</c>.</param>
public sealed record CurveTarget(string Name, double Min, double Max, string Unit, bool Log, string Reads);

/// <summary>
/// Which parameters can follow a curve, for the editors of both Studios. The templates say it (<c>follows</c>, or <c>automatable</c>) and give the range; what a template cannot
/// say (the range of a text, a unit, an axis) is named here. The web Studio has the same rule in <c>web/lib/automation-model.mjs</c>; spec-tests/nectar/curve-targets.json holds what both must say.
/// </summary>
public static partial class CurveTargets
{
    /// <summary>The decimals a value of a curve can have: the build reads every one of these curves in hundredths.</summary>
    public const int Decimals = 2;

    // the template of these cannot say the range (the parameter is a text)
    private static readonly Dictionary<string, CurveTarget> Extra = new(StringComparer.Ordinal)
    {
        ["midi-clip.bend"] = new CurveTarget("bend", -100, 100, "%", false, "sample"),
    };

    // the unit an editor shows where the template names none
    private static readonly Dictionary<string, string> Units = new(StringComparer.Ordinal)
    {
        ["pitch.semitones"] = "st",
        ["synth.detune"] = "cents",
        ["delay-llama.vowel"] = "%",
        ["delay-llama.voice"] = "%",
        ["delay-llama.mouth"] = "%",
    };

    // the options inside a section that the engine reads as a curve, by kind (filter 1 and filter 2 are both filter). The templates mark some of them ("curve") and give few of them a range;
    // spec-tests/nectar/section-curves.json holds both sides to the list
    private static readonly Dictionary<string, CurveTarget> InSections = new(StringComparer.Ordinal)
    {
        ["peq.band.hz"] = new CurveTarget("band.hz", 20, 20000, "Hz", true, "sample"),
        ["peq.band.gain"] = new CurveTarget("band.gain", -24, 24, "dB", false, "sample"),
        ["peq.band.q"] = new CurveTarget("band.q", 0.1, 18, "", true, "sample"),
        ["eq.low.gain"] = new CurveTarget("low.gain", -12, 12, "dB", false, "sample"),
        ["eq.low.hz"] = new CurveTarget("low.hz", 40, 2000, "Hz", true, "sample"),
        ["eq.low.q"] = new CurveTarget("low.q", 0.1, 18, "", true, "sample"),
        ["eq.mid.gain"] = new CurveTarget("mid.gain", -12, 12, "dB", false, "sample"),
        ["eq.mid.hz"] = new CurveTarget("mid.hz", 20, 20000, "Hz", true, "sample"),
        ["eq.mid.q"] = new CurveTarget("mid.q", 0.1, 18, "", true, "sample"),
        ["eq.high.gain"] = new CurveTarget("high.gain", -12, 12, "dB", false, "sample"),
        ["eq.high.hz"] = new CurveTarget("high.hz", 1000, 12000, "Hz", true, "sample"),
        ["eq.high.q"] = new CurveTarget("high.q", 0.1, 18, "", true, "sample"),
        ["compressor.output.mix"] = new CurveTarget("output.mix", 0, 100, "%", false, "sample"),
        ["gate.output.mix"] = new CurveTarget("output.mix", 0, 100, "%", false, "sample"),
        ["limiter.output.mix"] = new CurveTarget("output.mix", 0, 100, "%", false, "sample"),
        ["limiter.input.gain"] = new CurveTarget("input.gain", -12, 36, "dB", false, "sample"),
        ["width.image.width"] = new CurveTarget("image.width", 0, 1000, "%", false, "sample"),
        ["synth.filter.cutoff"] = new CurveTarget("filter.cutoff", 20, 20000, "Hz", true, "sample"),
        ["synth.filter.resonance"] = new CurveTarget("filter.resonance", 0, 100, "%", false, "sample"),
        ["sampler.filter.cutoff"] = new CurveTarget("filter.cutoff", 20, 20000, "Hz", true, "sample"),
        ["sampler.filter.resonance"] = new CurveTarget("filter.resonance", 0, 100, "%", false, "sample"),
    };

    // a ratio has no unit and is still heard by its octaves
    private static readonly HashSet<string> LogWithoutUnit = new(StringComparer.Ordinal) { "ringmod.ratio" };

    /// <summary>The parameters of a block type that can get a curve, those that move within a note first, each group in the order of the template.</summary>
    /// <param name="template">The template.</param>
    /// <returns>The parameters.</returns>
    public static IReadOnlyList<CurveTarget> Of(TemplateSpec? template)
    {
        if (template is null) return [];
        IEnumerable<CurveTarget> named = template.ParameterSpecs.Values.Select(p => Made(template.Id, p)).OfType<CurveTarget>();
        IEnumerable<CurveTarget> extra = template.ParameterSpecs.Keys.Select(name => Extra.GetValueOrDefault(template.Id + "." + name)).OfType<CurveTarget>();
        return [.. named.Concat(extra).OrderBy(t => t.Reads is "note" or "phrase" ? 1 : 0)];
    }

    /// <summary>One parameter as a target, or null when it can get no curve.</summary>
    /// <param name="template">The template.</param>
    /// <param name="name">The parameter.</param>
    /// <returns>The target.</returns>
    public static CurveTarget? Find(TemplateSpec? template, string name) =>
        !IsOption(name) ? Of(template).FirstOrDefault(t => t.Name == name) : template is not null && InSections.GetValueOrDefault(template.Id + "."
            + KindOf(name)) is { } option ? option with { Name = name } : null;

    /// <summary>Whether a name is that of an option inside a section (<c>filter1.cutoff</c>).</summary>
    /// <param name="name">The name.</param>
    /// <returns>True when it is.</returns>
    public static bool IsOption(string? name) => name?.Contains('.', StringComparison.Ordinal) == true;

    /// <summary>The value of a parameter, or of an option inside a section, as the block writes it; null when it does not.</summary>
    /// <param name="block">The block.</param>
    /// <param name="name">The parameter, or the path of the option.</param>
    /// <returns>The text.</returns>
    public static string? Written(BlockNode? block, string name)
    {
        if (!IsOption(name)) return block?.Parameters.LastOrDefault(p => p.Name == name)?.Value;
        int dot = name.LastIndexOf('.');
        return block is null ? null : Sections.Find(block.Sections, name[..dot])?.Parameters.LastOrDefault(p => p.Name == name[(dot + 1)..])?.Value;
    }

    // filter1.cutoff is filter.cutoff; a path that goes deeper has no curve
    private static string KindOf(string name)
    {
        int dot = name.IndexOf('.', StringComparison.Ordinal);
        return name[..dot].TrimEnd('0', '1', '2', '3', '4', '5', '6', '7', '8', '9') + name[dot..];
    }

    // what holds when a section does not write an option: its default, else the flat value of the same band
    private static double? OptionNow(TemplateSpec? template, BlockNode? block, string name)
    {
        string unit = Find(template, name)?.Unit ?? string.Empty;
        string? written = Written(block, name);
        if (!string.IsNullOrWhiteSpace(written)) return PlainNumber(written, unit);
        string section = name[..name.IndexOf('.', StringComparison.Ordinal)], option = name[(section.Length + 1)..], kind = KindOf(name)[..^(option.Length + 1)];
        if (template?.Sections.FirstOrDefault(s => s.Kind == kind)?.Options?.FirstOrDefault(o => o.Name == option)?.Default is { Length: > 0 } standard) return PlainNumber(standard, unit);
        string flat = template?.Id == "eq" && option == "gain" ? section : section + "_" + option;
        return template?.ParameterSpecs.ContainsKey(flat) == true ? ValueNow(template, block, flat) : null;
    }

    /// <summary>Why a parameter can get no curve, in a sentence for the person; null when it can.</summary>
    /// <param name="template">The template.</param>
    /// <param name="name">The parameter.</param>
    /// <returns>The reason.</returns>
    public static string? WhyNot(TemplateSpec? template, string name)
    {
        if (Find(template, name) is not null) return null;
        return IsOption(name) && template?.Sections.Any(s => s.Kind == "mod") == true
            ? $"{name} cannot follow a curve: it is read once for every note. Move it with a modulation slot (mod)."
            : $"{name} cannot follow a curve: the block reads it once, when the song is built.";
    }

    /// <summary>
    /// The value that holds now when it is a plain one: what the block says, else the default of the template, in the unit of the parameter. Null for a curve or a text without a number.
    /// </summary>
    /// <param name="template">The template.</param>
    /// <param name="block">The block, or null for a new one.</param>
    /// <param name="name">The parameter.</param>
    /// <returns>The value.</returns>
    public static double? ValueNow(TemplateSpec? template, BlockNode? block, string name)
    {
        if (IsOption(name)) return OptionNow(template, block, name);
        if (MixChannels.Has(template?.Id) && MixChannels.Of(name) is { } channel)
        {
            // the level or the pan of one input: its own parameter, else its item in the list of the block
            string text = MixChannels.Text(n => block?.Parameters.LastOrDefault(p => p.Name == n)?.Value, channel.Kind, channel.Input);
            return PlainNumber(text, channel.Kind == "pan" ? null : "dB");
        }

        TemplateParameterSpec? spec = template?.ParameterSpecs.GetValueOrDefault(name);
        string? written = block?.Parameters.LastOrDefault(p => p.Name == name)?.Value;
        return PlainNumber(written, spec?.Unit) ?? (string.IsNullOrWhiteSpace(written) ? PlainNumber(spec?.Default, spec?.Unit) : null);
    }

    /// <summary>The number of a plain value in the unit of its parameter (<c>1.5 s</c> is 1500 on a value in ms; l, c and r are the places of a pan); null for anything else.</summary>
    /// <param name="written">The value as written.</param>
    /// <param name="unit">The unit of the parameter.</param>
    /// <returns>The number.</returns>
    public static double? PlainNumber(string? written, string? unit)
    {
        string text = CurveCalls.Word(written ?? string.Empty);
        if (text is "l" or "c" or "r") return text == "l" ? -32 : text == "r" ? 32 : 0;
        Match m = Number().Match(UnitValues.Normalize(text, unit));
        return m.Success && double.TryParse(m.Groups[1].ValueSpan, NumberStyles.Float, CultureInfo.InvariantCulture, out double n) && double.IsFinite(n) ? n : null;
    }

    private static CurveTarget? Made(string type, TemplateParameterSpec p)
    {
        if ((p.Follows is null && !p.Automatable) || p.Min is not { } min || p.Max is not { } max) return null;
        string unit = p.Unit is { Length: > 0 } own ? own : Units.GetValueOrDefault(type + "." + p.Name, string.Empty);
        bool log = min > 0 && ((unit is "Hz" or "ms" && max / min >= 100) || LogWithoutUnit.Contains(type + "." + p.Name));
        return new CurveTarget(p.Name, min, max, unit, log, p.Follows ?? "sample");
    }

    [GeneratedRegex(@"^\s*([+-]?(?:\d+(?:\.\d+)?|\.\d+))\s*[A-Za-z%/]*\s*$", RegexOptions.None, matchTimeoutMilliseconds: 1000)]
    private static partial Regex Number();
}
