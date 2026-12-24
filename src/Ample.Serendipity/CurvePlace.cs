using Ample.Audio.Engine;
using Ample.Core.Abstractions;
using Ample.Language;

namespace Ample.Serendipity;

/// <summary>
/// The value a curve has at a place. A parameter with a curve is no longer one number: a knob, a controller that has to take it over and a display ask here what holds where the song is.
/// Twin of <c>web/lib/curve-place.mjs</c>; the shared cases are spec-tests/twins/curve-place.json. Pure.
/// </summary>
public static class CurvePlace
{
    private const int BarSamples = 1_000_000;   // a bar in steps fine enough for four decimals of a bar

    /// <summary>The value of an <c>auto</c>, <c>lfo</c> or <c>env</c> at a place, as the build joins its points: straight lines in the value, whatever the axis of the editor is.</summary>
    /// <param name="text">The value of the parameter as written.</param>
    /// <param name="bar">The place in the bars of the block (<see cref="CurveBars"/>); 1 is its start, 2.5 is halfway bar 2.</param>
    /// <param name="barSeconds">The length of a bar, for points in seconds.</param>
    /// <returns>The value, or null when the text is no such curve (a number, a fade, a control, a malformed text).</returns>
    public static double? ValueAt(string? text, double bar, double barSeconds = 2)
    {
        string curve = CurveCalls.Canonical(CurveCalls.Word(text ?? string.Empty));
        if (!NoteCatalog.CurveFunctions.Any(f => curve.StartsWith(f + "(", StringComparison.Ordinal)) || Fades.Is(curve) || !double.IsFinite(bar)) return null;
        IReadOnlyList<(long Sample, int Value)> points;
        try
        {
            int rate = (int)Math.Clamp(Math.Round(BarSamples / (barSeconds > 0 ? barSeconds : 2)), 1, int.MaxValue);
            points = Automation.ParseSamples(curve.Replace("%", string.Empty, StringComparison.Ordinal), BarSamples, rate, 100);
        }
        catch (AmpleException)
        {
            return null;
        }

        if (points.Count == 0) return null;
        double at = (bar - 1) * BarSamples;
        if (at <= points[0].Sample) return points[0].Value / 100.0;
        for (int i = 0; i + 1 < points.Count; i++)
        {
            (long from, int a) = points[i];
            (long to, int b) = points[i + 1];
            if (at < to) return (a + ((b - (double)a) * (at - from) / Math.Max(1, to - from))) / 100;
        }

        return points[^1].Value / 100.0;
    }

    /// <summary>The value a parameter has where the song is: the curve there, else the plain value, else the default of the template.</summary>
    /// <param name="doc">The song.</param>
    /// <param name="spec">The language data.</param>
    /// <param name="block">The block.</param>
    /// <param name="parameter">The parameter.</param>
    /// <param name="songBar">The place in the song, 1 is its start.</param>
    /// <returns>The value in the unit of the parameter, or null when it has none that a knob can show.</returns>
    public static double? ValueAt(AmpleDocument doc, SpecData spec, string block, string parameter, double songBar)
    {
        ArgumentNullException.ThrowIfNull(doc);
        ArgumentNullException.ThrowIfNull(spec);
        if (doc.Blocks.FirstOrDefault(b => b.Name == block) is not { } node) return null;
        TemplateSpec? template = BlockTemplates.Of(doc, node, doc.Spec ?? spec);
        string? written = CurveTargets.Written(node, parameter);
        double bar = songBar - CurveBars.Origin(doc, node) + 1 - CurveBars.Late(doc, node);   // a clip inside its bar is heard that much later
        double seconds = SongPlaces.SecondsAt(doc.Project, Math.Floor(Math.Max(1, songBar)) + 1) - SongPlaces.SecondsAt(doc.Project, Math.Floor(Math.Max(1, songBar)));
        return ValueAt(written, bar, seconds) ?? CurveTargets.ValueNow(template, node, parameter);
    }
}
