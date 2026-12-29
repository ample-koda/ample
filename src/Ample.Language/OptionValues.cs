using System.Globalization;
using System.Text.RegularExpressions;

namespace Ample.Language;

/// <summary>What a value of an option is, judged against the template: valid, empty, a curve or expression that is not judged here, or invalid.</summary>
public enum OptionValueState
{
    /// <summary>A number inside the range or one of the choices (or a kind that has no limits).</summary>
    Valid,

    /// <summary>Nothing written: the default applies.</summary>
    Empty,

    /// <summary>A curve, a control expression, a note value or a number in another unit of the option: not judged here.</summary>
    Expression,

    /// <summary>Not a number, a number outside the range, a unit the option does not take, a fraction on a whole number, or a word that is not a choice.</summary>
    Invalid,
}

/// <summary>The judgement of one value.</summary>
/// <param name="State">The state.</param>
/// <param name="Number">The number in the unit of the option when one could be read (also when it is out of range), or null.</param>
/// <param name="Problem">A short reason when the value is invalid (<c>outside 20 to 20000 Hz</c>, <c>not a choice</c>), or null.</param>
public sealed record OptionJudgement(OptionValueState State, double? Number, string? Problem);

/// <summary>The limits of one option, as its template lists them (a flat parameter or an option of a section).</summary>
/// <param name="Kind">number, choice or text (any other kind is not judged).</param>
/// <param name="Min">The lowest value of a number, or null.</param>
/// <param name="Max">The highest value of a number, or null.</param>
/// <param name="Step">The step of a number, or null; the limits themselves are always allowed.</param>
/// <param name="Whole">True when the number takes whole numbers only.</param>
/// <param name="Unit">The unit of a number, or null.</param>
/// <param name="Choices">The words of a choice, or null.</param>
public sealed record OptionLimits(
    string Kind, double? Min = null, double? Max = null, double? Step = null, bool Whole = false, string? Unit = null, IReadOnlyList<string>? Choices = null)
{
    /// <summary>Gets the other units the option takes (<c>"units"</c> in the template), or null.</summary>
    public IReadOnlyList<string>? Units { get; init; }

    /// <summary>Gets a value indicating whether the number may also be the word auto (a template default of auto: physical voices, the flute's jet).</summary>
    public bool TakesAuto { get; init; }

    /// <summary>Gets a value indicating whether the number may also be a start and an end (<c>2200Hz..190Hz</c>, <see cref="SectionOption.Range"/>).</summary>
    public bool TakesRange { get; init; }

    /// <summary>Gets a value indicating whether the unit is only a label: the name of the parameter (<c>bank</c>), which the song does not write after the number.</summary>
    public bool UnitIsLabel { get; init; }

    /// <summary>
    /// Gets the unit as a song writes it after a number, or null: a label is not written (a unit with a space, <c>GM program</c>; the name of the parameter,
    /// <c>bank</c>), since the check reads it as another setting (AMP2110).
    /// </summary>
    public string? WrittenUnit => UnitIsLabel || string.IsNullOrEmpty(Unit) || Unit.Any(char.IsWhiteSpace) ? null : Unit;

    /// <summary>The limits of a flat parameter of a block type.</summary>
    /// <param name="blockType">The block type (for the whole-number rule).</param>
    /// <param name="spec">The parameter.</param>
    /// <returns>The limits.</returns>
    public static OptionLimits Of(string blockType, TemplateParameterSpec spec)
    {
        ArgumentNullException.ThrowIfNull(spec);
        IReadOnlyList<string>? choices = spec.Kind == "choice" && spec.Options is { Count: > 0 } o ? o : null;
        double? step = spec.Step is > 0 ? spec.Step : null;
        bool whole = WholeParameters.Is(blockType ?? string.Empty, spec.Name);
        return new OptionLimits(spec.Kind, spec.Min, spec.Max, step, whole, spec.Unit, choices)
        {
            Units = spec.Units,
            UnitIsLabel = spec.Unit == spec.Name,
            TakesAuto = spec.Kind == "number" && spec.Default == "auto",
        };
    }

    /// <summary>The limits of an option of a section.</summary>
    /// <param name="option">The option.</param>
    /// <returns>The limits.</returns>
    public static OptionLimits Of(SectionOption option)
    {
        ArgumentNullException.ThrowIfNull(option);
        string kind = option.Choices is { Count: > 0 } ? "choice" : option.Kind;
        return new OptionLimits(kind, option.Min, option.Max, null, false, option.Unit, option.Choices is { Count: > 0 } c ? c : null)
        {
            Units = option.Units,
            TakesRange = option.Range,
        };
    }
}

/// <summary>
/// The one rule for the values the Studio controls write (knobs, sliders, number boxes, choice lists): whether a value is valid for its option, and the nearest
/// valid value of a number. A value the controls write is always <see cref="OptionValueState.Valid"/> (the table test runs every option of every template).
/// The check of the song (AMP2021, AMP2104, AMP2100, AMP2113, AMP2114) and the build (AMP5351) refuse the invalid values.
/// </summary>
public static partial class OptionValues
{
    private const int MaxDecimals = 6;

    /// <summary>Judges a value as written in the song.</summary>
    /// <param name="limits">The limits of the option.</param>
    /// <param name="text">The value as written (with its unit, maybe in quotes), or null.</param>
    /// <returns>The judgement.</returns>
    public static OptionJudgement Judge(OptionLimits limits, string? text)
    {
        ArgumentNullException.ThrowIfNull(limits);
        string t = (text ?? string.Empty).Trim().Trim('"').Trim();
        if (t.Length == 0) return new(OptionValueState.Empty, null, null);
        if (IsExpression(t)) return new(OptionValueState.Expression, null, null);
        if (limits.Choices is { Count: > 0 } words)
        {
            return words.Contains(t, StringComparer.Ordinal) ? new(OptionValueState.Valid, null, null) : new(OptionValueState.Invalid, null, "not a choice");
        }

        if (limits.Kind != "number" || (limits.TakesAuto && t == "auto")) return new(OptionValueState.Valid, null, null);
        if (limits.TakesRange && UnitValues.RangeParts(t) is var (start, end))
        {
            // no single number stands for a start and an end; a bad one of the two makes the value invalid
            OptionLimits one = limits with { TakesRange = false };
            OptionJudgement[] ends = [Judge(one, start), Judge(one, end)];
            return ends.FirstOrDefault(e => e.State == OptionValueState.Invalid) ?? new(OptionValueState.Expression, null, null);
        }

        string? own = limits.WrittenUnit;
        if (UnitValues.NotTaken(t, "number", own, limits.Units) is { } unit) return new(OptionValueState.Invalid, Lead(t), $"the unit {unit} is not taken");
        Match m = NumberAndUnit().Match(UnitValues.Normalize(t, own).Trim());
        if (!m.Success || !double.TryParse(m.Groups["n"].Value, NumberStyles.Float, CultureInfo.InvariantCulture, out double v) || !double.IsFinite(v))
        {
            // a note value (3/16)
            bool noteValue = UnitValues.Trailing(t, "number") is null && t.Contains('/', StringComparison.Ordinal) && Lead(t) is not null;
            if (noteValue) return new(OptionValueState.Expression, null, null);
            return new(OptionValueState.Invalid, Lead(t), "not a number");
        }

        string written = m.Groups["u"].Value;
        // another unit it takes (bars next to s): its range is not the one of the template
        if (written.Length > 0 && !written.Equals(own ?? string.Empty, StringComparison.OrdinalIgnoreCase)) return new(OptionValueState.Expression, null, null);
        if ((limits.Min is double lo && v < lo) || (limits.Max is double hi && v > hi)) return new(OptionValueState.Invalid, v, RangeText(limits));
        if (limits.Whole && v != Math.Floor(v)) return new(OptionValueState.Invalid, v, "not a whole number");
        return new(OptionValueState.Valid, v, null);
    }

    /// <summary>Whether a value is valid or empty (what a control may leave in the song).</summary>
    /// <param name="limits">The limits.</param>
    /// <param name="text">The value as written.</param>
    /// <returns>False only for an invalid value.</returns>
    public static bool IsValid(OptionLimits limits, string? text) => Judge(limits, text).State != OptionValueState.Invalid;

    /// <summary>
    /// The decimals a number of the option is rounded to: whole numbers none; else the given ones, more for a finer step, and enough for about a hundred values over
    /// a small range (0.001 to 1 gets 2). The limits themselves are always written exactly.
    /// </summary>
    /// <param name="limits">The limits.</param>
    /// <param name="preferred">The decimals the control would show.</param>
    /// <returns>The decimals, at most 6.</returns>
    public static int Decimals(OptionLimits limits, int preferred)
    {
        ArgumentNullException.ThrowIfNull(limits);
        if (limits.Whole) return 0;
        int d = Math.Max(0, preferred);
        if (limits.Step is double s) d = Math.Max(d, DecimalsOf(s));
        else if (limits is { Min: double lo, Max: double hi } && hi > lo) d = Math.Max(d, (int)Math.Ceiling(-Math.Log10((hi - lo) / 100)));
        return Math.Clamp(d, 0, MaxDecimals);
    }

    /// <summary>
    /// The nearest valid number: inside the limits, on the step (the limits themselves count as steps), whole when it must be, rounded to <see cref="Decimals"/>;
    /// a value that rounding would take out of the range is the limit itself.
    /// </summary>
    /// <param name="limits">The limits.</param>
    /// <param name="value">The wanted value (not a number: the lowest value, or 0).</param>
    /// <param name="preferred">The decimals the control would show.</param>
    /// <returns>The value.</returns>
    public static double Nearest(OptionLimits limits, double value, int preferred = 2)
    {
        ArgumentNullException.ThrowIfNull(limits);
        double lo = limits.Min ?? double.NegativeInfinity, hi = limits.Max ?? double.PositiveInfinity;
        if (limits.Whole) (lo, hi) = (Math.Ceiling(lo), Math.Floor(hi));
        if (hi < lo) hi = lo;
        double v = double.IsFinite(value) ? value : double.IsPositiveInfinity(value) && limits.Max is double top ? top : limits.Min ?? 0;
        if (v <= lo) return lo;
        if (v >= hi) return hi;
        int d = Decimals(limits, preferred);
        if (limits.Step is double step)
        {
            double k = Math.Round(v / step, MidpointRounding.AwayFromZero) * step;
            v = Math.Round(k, d, MidpointRounding.AwayFromZero);
        }

        if (limits.Whole) v = Math.Round(v, MidpointRounding.AwayFromZero);
        v = Math.Round(v, d, MidpointRounding.AwayFromZero);
        if (v < lo) v = lo;
        if (v > hi) v = hi;
        return v == 0 ? 0 : v;   // no -0
    }

    /// <summary>The number of the nearest valid value as text, without the unit (<c>0.001</c>, <c>20000</c>).</summary>
    /// <param name="limits">The limits.</param>
    /// <param name="value">The wanted value.</param>
    /// <param name="preferred">The decimals the control would show.</param>
    /// <returns>The text.</returns>
    public static string NearestText(OptionLimits limits, double value, int preferred = 2) =>
        Show(Nearest(limits, value, preferred));

    /// <summary>The range of an option as text: <c>20 to 20000 Hz</c>, <c>0 or more s</c>.</summary>
    /// <param name="limits">The limits.</param>
    /// <returns>The text, or empty when the option has no range.</returns>
    public static string RangeText(OptionLimits limits)
    {
        ArgumentNullException.ThrowIfNull(limits);
        string unit = string.IsNullOrEmpty(limits.Unit) ? string.Empty : " " + limits.Unit;
        return (limits.Min, limits.Max) switch
        {
            (double lo, double hi) => $"{Show(lo)} to {Show(hi)}{unit}",
            (double lo, null) => $"{Show(lo)} or more{unit}",
            (null, double hi) => $"{Show(hi)} or less{unit}",
            _ => string.Empty,
        };
    }

    private static bool IsExpression(string t) =>
        t.Contains('(', StringComparison.Ordinal) || t.StartsWith('=') || t.StartsWith("ctl:", StringComparison.Ordinal) || ControlExpression.LooksLike(t);

    private static double? Lead(string t)
    {
        Match m = LeadingNumber().Match(t);
        return m.Success && double.TryParse(m.Value, NumberStyles.Float, CultureInfo.InvariantCulture, out double v) && double.IsFinite(v) ? v : null;
    }

    private static int DecimalsOf(double v)
    {
        string s = Math.Abs(v).ToString("0.##########", CultureInfo.InvariantCulture);
        int dot = s.IndexOf('.', StringComparison.Ordinal);
        return dot < 0 ? 0 : Math.Min(MaxDecimals, s.Length - dot - 1);
    }

    private static string Show(double v) => Show(v, 10);

    private static string Show(double v, int decimals) =>
        Math.Round(v, decimals, MidpointRounding.AwayFromZero).ToString("0." + new string('#', Math.Max(1, decimals)), CultureInfo.InvariantCulture);

    [GeneratedRegex(@"^(?<n>[+-]?(?:\d+(?:\.\d+)?|\.\d+))\s*(?<u>[A-Za-z%/]*)\z", RegexOptions.CultureInvariant, 1000)]
    private static partial Regex NumberAndUnit();

    [GeneratedRegex(@"^[+-]?(?:\d+(?:\.\d+)?|\.\d+)", RegexOptions.CultureInvariant, 1000)]
    private static partial Regex LeadingNumber();
}
