using System.Globalization;
using System.Text.RegularExpressions;

namespace Ample.Language;

/// <summary>A point of a curve as an editor gives it.</summary>
/// <param name="Bar">The place, 1 is the start of the song; it may have decimals.</param>
/// <param name="Value">The value, in the unit of the parameter; a curve holds two decimals.</param>
/// <param name="Shape">How the curve goes to the next point (<c>hold</c>, <c>exp 40</c>), empty for a straight line.</param>
public sealed record CurvePoint(double Bar, double Value, string Shape = "");

/// <summary>
/// Writes a curve on a parameter. Before its first point a curve holds the value that held until now, so making one changes nothing that was heard; without points it is a flat line at
/// that value from bar 1 to the last bar. A value with more decimals than a curve holds gets no flat line: rounding it would change the sound.
/// Bars count from the start of the block when it is placed (<see cref="CurveBars"/>).
/// </summary>
public static partial class CurveEdits
{
    /// <summary>The most points of one curve.</summary>
    public const int MaxPoints = 4000;

    /// <summary>The last bar a point may stand at.</summary>
    public const int LastBar = 99_999;

    /// <summary>Gets the edits of this family by type.</summary>
    internal static IEnumerable<KeyValuePair<string, SongEditRule>> Rules { get; } =
    [
        new("auto.set", (text, op, ctx) => Set(text, ctx, op.Text("block"), op.Text("param"), Points(op))),
    ];

    /// <summary>Writes a curve.</summary>
    /// <param name="text">The song.</param>
    /// <param name="context">The language data and the parser.</param>
    /// <param name="block">The block.</param>
    /// <param name="param">The parameter.</param>
    /// <param name="points">The points, or none for a flat line at the value that holds now.</param>
    /// <returns>The result; the block stays chosen.</returns>
    public static SongEditResult Set(string text, SongEditContext context, string block, string param, IReadOnlyList<CurvePoint> points)
    {
        ArgumentNullException.ThrowIfNull(points);
        EditSteps steps = new(text, context);
        steps.Do(doc =>
        {
            (string? curve, string? error) = TextOf(doc, steps.Spec, block, param, points);
            return error is not null ? EditResult.Refuse(error) : curve is null ? new EditResult([], null) : Edits.SetParameter(doc, block, param, curve);
        });
        return steps.Result(SongSelection.Block(block));
    }

    /// <summary>The text of a curve as <see cref="Set"/> writes it: no text and no error when a flat line is asked for and the parameter follows a curve already.</summary>
    /// <param name="doc">The song.</param>
    /// <param name="spec">The language data.</param>
    /// <param name="block">The block.</param>
    /// <param name="param">The parameter.</param>
    /// <param name="points">The points, or none for a flat line.</param>
    /// <returns>The text, or why it is refused.</returns>
    public static (string? Curve, string? Error) TextOf(AmpleDocument doc, SpecData spec, string block, string param, IReadOnlyList<CurvePoint> points)
    {
        if (doc.Blocks.FirstOrDefault(b => b.Name == block) is not { } node) return (null, $"There is no block named \"{block}\".");
        TemplateSpec? template = BlockTemplates.Of(doc, node, spec);
        if (CurveTargets.Find(template, param) is not { } target) return (null, CurveTargets.WhyNot(template, param));
        double? now = CurveTargets.ValueNow(template, node, param);
        CultureInfo plain = CultureInfo.InvariantCulture;
        if (points.Count == 0)
        {
            string written = CurveTargets.Written(node, param) ?? string.Empty;
            if (AnyCurve().IsMatch(CurveCalls.Canonical(written))) return (null, null);
            if (now is not { } held) return (null, $"{param} of {block} is no plain number, so a curve cannot start from it. Edit it in the source.");
            if (Math.Abs(held - Hundredths(held)) > 1e-9) return (null,
                $"{param} of {block} is {held.ToString("0.######", plain)}, and a curve holds two decimals: a flat curve would change the sound. Round the value first.");
            int end = Math.Clamp(CurveBars.Length(doc, node), 2, LastBar);
            points = [new CurvePoint(1, held), new CurvePoint(end, held)];
        }

        SortedDictionary<double, CurvePoint> byBar = [];
        foreach (CurvePoint point in points)
        {
            if (!double.IsFinite(point.Bar) || point.Bar is < 1 or > LastBar) return (null, string.Create(plain, $"The bars of a curve go from 1 to {LastBar}."));
            if (point.Value < target.Min || point.Value > target.Max)
            {
                return (null, string.Create(plain,
                    $"{param} goes from {target.Min:0.####} to {target.Max:0.####}{(target.Unit.Length > 0 ? " " + target.Unit : string.Empty)} (found {point.Value})."));
            }

            if (point.Shape.Length > 0 && !Shape().IsMatch(point.Shape)) return (null, $"\"{point.Shape}\" is no way to the next point (linear, hold, exp, s, sine, square, saw, pulse, stairs).");
            byBar[Math.Round(point.Bar, 4, MidpointRounding.AwayFromZero)] = point with { Value = Hundredths(point.Value) };
        }

        // before its first point a curve has the value of that point: the value that held until now is written in front of it
        if (byBar.Keys.First() > 1 && now is { } before)
        {
            double start = Hundredths(Math.Clamp(before, target.Min, target.Max));
            if (start != byBar.Values.First().Value) byBar[1] = new CurvePoint(1, start, "hold");
        }

        return ("auto(" + string.Join(", ", byBar.Select(p => p.Key.ToString("0.####", plain) + ":" + p.Value.Value.ToString("0.##", plain)
            + (p.Value.Shape.Length > 0 && p.Value.Shape != "linear" ? " " + p.Value.Shape : string.Empty))) + ")", null);
    }

    private static double Hundredths(double value) => WebRounding.HalfUp(value * 100) / 100;

    private static List<CurvePoint> Points(SongEditOp op)
    {
        IReadOnlyList<SongEditOp> given = op.Objects("points");
        if (given.Count > MaxPoints) throw new SongEditFieldException("points", $"a list of at most {MaxPoints} points");
        return [.. given.Select(p => new CurvePoint(p.Number("bar"), p.Number("value"), string.Join(' ', (p.TextOrNull("shape") ?? string.Empty).Split(' ', StringSplitOptions.RemoveEmptyEntries))))];
    }

    [GeneratedRegex(@"^\s*""?\s*(auto|lfo|env|fadein|fadeout)\(", RegexOptions.None, matchTimeoutMilliseconds: 1000)]
    private static partial Regex AnyCurve();

    [GeneratedRegex(@"^(linear|hold|(exp|s)( -?\d{1,3}%?)?|(sine|square|saw)( \d{1,3})?|pulse( \d{1,3}( \d{1,2}%?)?)?|stairs( \d{1,3})?)$", RegexOptions.None, matchTimeoutMilliseconds: 1000)]
    private static partial Regex Shape();
}
