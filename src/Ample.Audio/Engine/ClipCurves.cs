using System.Globalization;
using Ample.Language;

namespace Ample.Audio.Engine;

/// <summary>
/// The curves of a midi-clip whose notes begin again at every placement (<c>placements restart</c>): they begin again with the notes, and stop where the placement stops. The clip writes them out as
/// points of <c>auto(...)</c>, so the blocks that play the notes, Pulse, Fuse and a song with later tempos read them as they read any curve. Twin: web/lib/clip-curves.mjs; the cases of both are
/// spec-tests/clip-placements/curves.json. @ample:placements
/// </summary>
public static class ClipCurves
{
    /// <summary>The points of a curve once for every placement. Between two placements the last value stays, and a placement begins with a jump to the first.</summary>
    /// <param name="points">The points of the curve, joined by straight lines, from sample 0.</param>
    /// <param name="places">The placements.</param>
    /// <param name="samplesPerBar">The samples of a bar.</param>
    /// <returns>The points in order; two on one sample are a jump.</returns>
    public static IReadOnlyList<(long Sample, int Value)> Again(IReadOnlyList<(long Sample, int Value)> points, IReadOnlyList<ClipPlace> places, int samplesPerBar)
    {
        ArgumentNullException.ThrowIfNull(points);
        ArgumentNullException.ThrowIfNull(places);
        List<(long Sample, int Value)> made = [];
        foreach (ClipPlace place in places)
        {
            // the samples of the curve that the placement shows: from its first bar on, or from behind the bars that are hidden (ClipWindow)
            long start = (long)place.Offset * samplesPerBar, hidden = (long)place.From * samplesPerBar, length = hidden + ((long)place.Bars * samplesPerBar);
            if (made.Count > 0 && made[^1].Sample < start) made.Add((start, made[^1].Value));
            int next = 0;
            while (next < points.Count && points[next].Sample <= hidden) next++;
            // what the curve has at the first sample: the last point on it, else the first point of all, or on its way to the next point when the window begins there
            bool onTheWay = hidden > 0 && next > 0 && next < points.Count && points[next - 1].Sample < hidden;
            made.Add((start, onTheWay ? Between(next, hidden) : points[Math.Max(0, next - 1)].Value));
            for (; next < points.Count && points[next].Sample < length; next++) made.Add((start + points[next].Sample - hidden, points[next].Value));
            if (next == points.Count || next == 0) continue;
            // the curve is on its way to a point behind the end of the placement
            made.Add((start + length - hidden, Between(next, length)));
        }

        return made;

        // what the curve has at a sample between a point and the one before it
        int Between(int next, long at)
        {
            (long from, int low) = points[next - 1];
            (long to, int high) = points[next];
            return (int)(low + ((high - (long)low) * (at - Math.Max(0, from)) / Math.Max(1, to - Math.Max(0, from))));
        }
    }

    /// <summary>The text of a curve that begins again, or the text as it is: a number, a control or a fade counts in the song, and so does a point in seconds when the tempo changes.</summary>
    /// <param name="text">The value of the setting.</param>
    /// <param name="unit">The unit of the controller, or "bend" for the pitch bend.</param>
    /// <param name="places">The placements, or null.</param>
    /// <param name="request">The bars and the rate.</param>
    /// <returns>The text.</returns>
    public static string Again(string text, string unit, IReadOnlyList<ClipPlace>? places, RenderRequest request)
    {
        ArgumentNullException.ThrowIfNull(text);
        ArgumentNullException.ThrowIfNull(request);
        string plain = ClipControlSyntax.Plain(text);
        bool random = RandomCurves.Is(plain);
        if (places is null || ControlBinding.Is(plain) || Fades.Is(plain) || !(random || Automation.Is(plain))) return text;
        if (request.Span is not null && (random ? RateInSeconds(plain) : Seconds(plain))) return text;
        if (random && RandomCurveText.Read(plain) is null) return text;   // malformed: who reads it refuses it, and who does not follow it plays on
        // what stays counts in bars, so any length of a bar gives the same places; in a song with later tempos or meters no bar has the length of all, and that of the first one will do
        int bar = request.BaseBar;
        // levels, pans and the pitch bend keep the decimals they are written with; a General MIDI block reads whole numbers only, so nothing gets decimals of its own
        bool bend = unit == "bend" && !random && Automation.HasDecimalValues(plain);   // the rule of PitchBend: it reads such a curve in hundredths of a cent, also when it is written out here
        int scale = bend || (unit is "db" or "pan" && !random && Decimals(plain)) ? 100 : 1;
        IReadOnlyList<(long Sample, int Value)> points = random
            ? RandomCurves.Points(plain, bar, request.SampleRate)
            : Automation.ParseSamples(plain, bar, request.SampleRate, scale);
        if (points.Count == 0) return text;
        string Bar(long sample) => (1 + (sample / (decimal)bar)).ToString("0.#########", CultureInfo.InvariantCulture);
        string Value(int value) => (value / (decimal)scale).ToString(bend ? "0.0#" : "0.##", CultureInfo.InvariantCulture);
        return "auto(" + string.Join(", ", Again(points, places, bar).Select(p => $"{Bar(p.Sample)}:{Value(p.Value)}")) + ")";
    }

    // random(0.5s, ...) and walk(0.5s, ...): a value every so many seconds
    private static bool RateInSeconds(string text) =>
        text[(text.IndexOf('(', StringComparison.Ordinal) + 1)..].Split(',')[0].Trim().EndsWith("s", StringComparison.OrdinalIgnoreCase);

    private static bool Seconds(string text) => AutoPoints.TrySplit(text, true, out List<(string Position, string Value)> parts) && parts.Any(p => p.Position.Trim().EndsWith('s'));

    private static bool Decimals(string text) => AutoPoints.TrySplit(text, true, out List<(string Position, string Value)> parts)
        ? parts.Any(p => p.Value.Contains('.', StringComparison.Ordinal))
        : text.Contains('.', StringComparison.Ordinal);
}
