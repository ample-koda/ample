using System.Globalization;
using Ample.Language;

namespace Ample.Serendipity.MidiLive;

/// <summary>A point of a curve of a clip.</summary>
/// <param name="Beat">Beats from the start of the clip.</param>
/// <param name="Value">The value in the unit of the parameter.</param>
/// <param name="Hold">Whether the value stands until the next point; otherwise it goes there in a straight line.</param>
internal readonly record struct CurvePoint(double Beat, int Value, bool Hold);

/// <summary>
/// The controllers of a take as the curves a midi-clip already has: <c>bend</c>, <c>modwheel</c>, <c>volume</c>, <c>expression</c>, <c>pan</c>, <c>sustain</c>,
/// the sends and <c>cc</c>. A take changes the curve inside its own bars only. Pure.
/// </summary>
internal static class ClipCurve
{
    private const int MaxPoints = 1000;
    private const double HoldBeats = 0.125;   // no move for longer than this: the value stood still, it did not glide
    private const double Before = 0.001;

    /// <summary>The parameter of a controller and its unit.</summary>
    /// <param name="number">The controller, or <see cref="TakeLane.Bend"/>.</param>
    /// <returns>The parameter (<c>cc</c> for a controller without a name) and the unit.</returns>
    public static (string Name, string Unit) ParameterOf(int number)
    {
        if (number == TakeLane.Bend) return ("bend", "bend");
        (string name, _, string unit) = ClipControlSyntax.Named.FirstOrDefault(n => n.Number == number);
        return name is null ? ("cc", "raw") : (name, unit);
    }

    /// <summary>The unit of a level that is written in hundredths of a dB.</summary>
    public const string FineLevel = "centidb";

    /// <summary>How many steps of a curve point are one of what the song writes.</summary>
    /// <param name="unit">The unit.</param>
    /// <returns>100 for a bend and a fine level, else 1.</returns>
    public static int StepsOf(string unit) => unit is FineLevel or "bend" ? 100 : 1;

    /// <summary>A MIDI value in steps (<see cref="StepsOf"/>) of the unit of a parameter.</summary>
    /// <param name="value">The value.</param>
    /// <param name="unit">The unit.</param>
    /// <returns>The value a clip has for it.</returns>
    public static int Value(int value, string unit) => unit switch
    {
        // the wheel has 8192 places to a side; the last one up (16383) is the whole range
        "bend" => value >= 16383 ? 10000 : (int)Math.Round((Math.Max(value, 0) - 8192) * 10000 / 8192.0, MidpointRounding.AwayFromZero),
        "percent" => NoteCurves.Percent(value),
        "onoff" => value >= 64 ? 100 : 0,
        "pan" => Math.Clamp((int)Math.Round((value - 64) * 100 / 63.0, MidpointRounding.AwayFromZero), -100, 100),
        "db" => value <= 0 ? -96 : (int)Math.Clamp(Math.Round(40 * Math.Log10(Math.Min(value, 127) / 127.0), MidpointRounding.AwayFromZero), -96, 0),
        FineLevel => value <= 0 ? -9600 : (int)Math.Clamp(Math.Round(4000 * Math.Log10(Math.Min(value, 127) / 127.0), MidpointRounding.AwayFromZero), -9600, 0),
        _ => Math.Clamp(value, 0, 127),
    };

    /// <summary>The curve of a parameter with a take in it.</summary>
    /// <param name="had">The curve the clip had, or empty.</param>
    /// <param name="lane">The controller, in beats of the clip.</param>
    /// <param name="unit">The unit.</param>
    /// <param name="from">The first beat of the take in the clip.</param>
    /// <param name="to">The beat after it.</param>
    /// <param name="after">Whether the clip has notes after the take.</param>
    /// <returns>The points.</returns>
    public static List<CurvePoint> With(IReadOnlyList<CurvePoint> had, KeptLane lane, string unit, double from, double to, bool after)
    {
        List<CurvePoint> made = Moves(lane, unit, from);
        List<CurvePoint> all = [];
        int? rest = unit == "raw" ? null : 0;   // a controller without a name has no value of its own to go back to
        if (from > 0)
        {
            all.AddRange(had.Where(p => p.Beat < from - Before));
            if ((At(had, from - Before) ?? rest) is { } level)
            {
                if (all.Count == 0) all.Add(new CurvePoint(0, level, true));
                if (all[^1] is { Hold: false }) all.Add(new CurvePoint(from - Before, level, true));
            }
        }

        all.AddRange(made);
        bool resets = unit is "bend" or "onoff" || after;   // a wheel or a pedal that was not let go must not reach what is played later
        int? next = had.Count > 0 ? At(had, to) : resets ? rest : null;
        if (next is { } resumed && (resumed != made[^1].Value || had.Any(p => p.Beat > to)))
        {
            all[^1] = all[^1] with { Hold = true };
            all.Add(new CurvePoint(to, resumed, had.LastOrDefault(p => p.Beat <= to).Hold));
        }

        all.AddRange(had.Where(p => p.Beat > to));
        return Clean(all);
    }

    /// <summary>The value of a curve at a beat, or null when it has no points.</summary>
    /// <param name="points">The points.</param>
    /// <param name="beat">The beat.</param>
    /// <returns>The value.</returns>
    public static int? At(IReadOnlyList<CurvePoint> points, double beat)
    {
        if (points.Count == 0) return null;
        if (beat <= points[0].Beat) return points[0].Value;
        for (int i = 1; i < points.Count; i++)
        {
            if (beat >= points[i].Beat) continue;
            (CurvePoint a, CurvePoint b) = (points[i - 1], points[i]);
            return a.Hold ? a.Value : (int)Math.Round(a.Value + ((b.Value - a.Value) * (beat - a.Beat) / (b.Beat - a.Beat)), MidpointRounding.AwayFromZero);
        }

        return points[^1].Value;
    }

    /// <summary>
    /// Reads a value of a clip that a take can be written into: a number, on or off, or <c>auto(...)</c> with places in bars and whole values, straight or held.
    /// </summary>
    /// <param name="text">The value as written, or empty.</param>
    /// <param name="beatsPerBar">The beats of a bar.</param>
    /// <param name="points">The points.</param>
    /// <param name="steps">The steps of a point in one of what is written (<see cref="StepsOf"/>).</param>
    /// <returns>False for any other curve: it stays as it is written.</returns>
    public static bool TryRead(string text, RollBars beatsPerBar, out List<CurvePoint> points, int steps = 1)
    {
        points = [];
        string plain = ClipControlSyntax.Plain(text ?? string.Empty);
        if (plain.Length == 0) return true;
        if (plain is "on" or "off")
        {
            points.Add(new CurvePoint(0, plain == "on" ? 100 : 0, true));
            return true;
        }

        if (Number(plain, steps) is { } constant)
        {
            points.Add(new CurvePoint(0, constant, true));
            return true;
        }

        if (!AutoPoints.TrySplit(plain, true, out List<(string Position, string Value)> parts)) return false;
        List<CurvePoint> read = [];
        foreach ((string position, string written) in parts)
        {
            AutomationShapeHelp.Split(written, out string value, out string shape);
            if (shape is not ("" or "linear" or "hold")
                || !double.TryParse(position, NumberStyles.AllowDecimalPoint, CultureInfo.InvariantCulture, out double bar) || bar < 1
                || Number(value, steps) is not { } number) return false;
            read.Add(new CurvePoint(beatsPerBar.At(bar), number, shape == "hold"));
        }

        points = [.. read.OrderBy(p => p.Beat)];
        return points.Count > 0;
    }

    /// <summary>Writes points as the value of a parameter.</summary>
    /// <param name="points">The points.</param>
    /// <param name="beatsPerBar">The beats of a bar.</param>
    /// <param name="steps">The steps of a point in one of what is written (<see cref="StepsOf"/>).</param>
    /// <returns>The text.</returns>
    public static string Write(IReadOnlyList<CurvePoint> points, RollBars beatsPerBar, int steps = 1) =>
        "auto(" + string.Join(", ", points.Select((p, i) => Text(p, beatsPerBar, steps, i == points.Count - 1))) + ")";

    // a number as steps, or null when it is none or finer than they are
    private static int? Number(string text, int steps)
    {
        bool read = decimal.TryParse(text, NumberStyles.AllowLeadingSign | NumberStyles.AllowDecimalPoint, CultureInfo.InvariantCulture, out decimal number);
        return read && Math.Abs(number) <= 1_000_000 && number * steps == Math.Round(number * steps) ? (int)(number * steps) : null;
    }

    private static string Text(CurvePoint p, RollBars beatsPerBar, int steps, bool last) =>
        NotesText.Number(beatsPerBar.BarsAt(p.Beat)) + ":" + (p.Value / (decimal)steps).ToString("0.##", CultureInfo.InvariantCulture)
        + (p.Hold && !last ? " hold" : string.Empty);

    // the moves as points: what stood still is held, what glided is a line with only the points it needs
    private static List<CurvePoint> Moves(KeptLane lane, string unit, double from)
    {
        List<(long Micro, int Value)> all = [((long)Math.Round(from * 1_000_000), Value(lane.Initial, unit))];
        foreach ((double beat, int raw) in lane.Points)
        {
            int value = Value(raw, unit);
            if (value == all[^1].Value) continue;
            long at = (long)Math.Round(beat * 1_000_000);
            if (at <= all[^1].Micro) all[^1] = (all[^1].Micro, value);
            else all.Add((at, value));
        }

        int first = unit switch { FineLevel => 25, "bend" => 4, _ => 1 };   // a quarter of a dB; 0.04 percent, half a cent at a range of 12
        for (int tolerance = first; ; tolerance *= 2)
        {
            List<CurvePoint> made = [];
            for (int i = 0; i < all.Count;)
            {
                int end = i;
                while (unit != "onoff" && end + 1 < all.Count && all[end + 1].Micro - all[end].Micro <= HoldBeats * 1_000_000) end++;
                List<(long Micro, int Value)> run = NoteCurves.Simplify(all.GetRange(i, end - i + 1), tolerance);
                made.AddRange(run.Select((p, k) => new CurvePoint(p.Micro / 1_000_000.0, p.Value, k == run.Count - 1)));
                i = end + 1;
            }

            if (made.Count <= MaxPoints) return made;
            if (tolerance <= 128 * first) continue;
            int every = (made.Count / MaxPoints) + 1;
            return [.. made.Where((_, i) => i % every == 0 || i == made.Count - 1)];
        }
    }

    // points on one place (six decimals of a bar) become one, the last; a held value that is said again is said once
    private static List<CurvePoint> Clean(List<CurvePoint> points)
    {
        List<CurvePoint> kept = [];
        foreach (CurvePoint p in points)
        {
            if (kept.Count > 0 && p.Beat - kept[^1].Beat < 0.0001) kept[^1] = p;
            else if (kept.Count == 0 || !(kept[^1].Hold && p.Hold && kept[^1].Value == p.Value)) kept.Add(p);
        }

        return kept;
    }
}
