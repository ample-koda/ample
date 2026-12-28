using Ample.Language;

namespace Ample.Serendipity;

/// <summary>One note as the piano roll edits it: the start in beats from bar 1, the length in beats, the pitch and the velocity.</summary>
/// <param name="Start">The start in beats from bar 1.</param>
/// <param name="Length">The length in beats.</param>
/// <param name="Pitch">The MIDI pitch.</param>
/// <param name="Velocity">The velocity (1 to 127).</param>
/// <param name="Marks">Its marks as written (<c>;pan=20</c>), without a tie.</param>
/// <param name="Voice">Its channel, bank and program as written, or empty.</param>
/// <param name="Tied">Whether it is a note of tied pieces (it stays whole in the tools that cut).</param>
public readonly record struct RollItem(double Start, double Length, int Pitch, int Velocity, string Marks = "", string Voice = "", bool Tied = false);

/// <summary>
/// The note edits of the piano roll that are not a drag: copy, paste, duplicate, quantize, split, a velocity ramp and the loop bars of a ruler drag (plan/native-studio-gaps.md D1 to
/// D5, after web/lib/lite-roll-model.mjs, lite-gestures.mjs and notes-model.mjs). Pure: no WPF, so the rules are tested. The roll works with whole notes, also over a bar line
/// (<see cref="RollTies"/> cuts them for the text); <see cref="Place"/> can shorten them at the bar line instead, for a caller that writes one entry per note.
/// </summary>
public static class RollEdits
{
    /// <summary>The shortest note an edit makes (in beats); a shorter piece is dropped.</summary>
    public const double MinLength = 1.0 / 64;

    /// <summary>Copies notes for the clipboard: their starts become offsets from the earliest one, so a paste can put them anywhere.</summary>
    /// <param name="chosen">The notes.</param>
    /// <returns>The copied notes, in time order (empty for none).</returns>
    public static List<RollItem> Copy(IEnumerable<RollItem> chosen)
    {
        List<RollItem> list = [.. (chosen ?? []).OrderBy(n => n.Start).ThenBy(n => n.Pitch)];
        if (list.Count == 0) return list;
        double first = list[0].Start;
        return [.. list.Select(n => n with { Start = R(n.Start - first) })];
    }

    /// <summary>Places copied notes with their first start at a beat: each lands in the bar it starts in and is shortened at the bar line, or keeps its length when it is
    /// asked to stay whole; a note that would start before bar 1 or be shorter than <see cref="MinLength"/> is left out.</summary>
    /// <param name="copied">The notes of <see cref="Copy"/>.</param>
    /// <param name="at">Where the first one starts (beats from bar 1).</param>
    /// <param name="beatsPerBar">The beats in a bar.</param>
    /// <param name="whole">Whether a note keeps its length over a bar line (the web's <c>pasteRows</c>); false shortens it there (<c>pasteNotes</c>).</param>
    /// <returns>The placed notes.</returns>
    public static List<RollItem> Place(IEnumerable<RollItem> copied, double at, RollBars beatsPerBar, bool whole = false)
    {
        ArgumentNullException.ThrowIfNull(beatsPerBar);
        List<RollItem> placed = [];
        foreach (RollItem n in copied ?? [])
        {
            double start = R(at + n.Start);
            if (start < -1e-9) continue;
            start = Math.Max(0, start);
            double length = whole ? n.Length : R(Math.Min(n.Length, beatsPerBar.End(start) - start));
            if (length < MinLength) continue;
            if (whole) (start, length) = RollTies.Settle(start, length);
            placed.Add(n with { Start = start, Length = length });
        }

        return placed;
    }

    /// <summary>The place of a duplicate: right after the selection (its last end), as the web's Ctrl+B does.</summary>
    /// <param name="chosen">The selected notes.</param>
    /// <returns>The beat where the copy starts, or null for no notes.</returns>
    public static double? DuplicateAt(IReadOnlyCollection<RollItem> chosen) => chosen is { Count: > 0 } ? R(chosen.Max(n => n.Start + n.Length)) : null;

    /// <summary>
    /// Where a repeat of the selection starts so that a rest at its end goes along (issue 4; the web's <c>repeatAt</c>). A selection that is all there is in its bars, and longer
    /// than a beat, is a pattern: it is repeated as many whole bars later as it takes. Anything else goes to the first grid line at or after its end.
    /// </summary>
    /// <param name="chosen">The selected notes.</param>
    /// <param name="others">The notes that are not selected.</param>
    /// <param name="grid">The step of the grid in beats, or 0 for no grid.</param>
    /// <param name="bars">The bars.</param>
    /// <returns>The beat where the first note of the copy starts, or null for no notes.</returns>
    public static double? RepeatAt(IReadOnlyCollection<RollItem> chosen, IReadOnlyCollection<RollItem> others, double grid, RollBars bars)
    {
        ArgumentNullException.ThrowIfNull(others);
        ArgumentNullException.ThrowIfNull(bars);
        if (DuplicateAt(chosen) is not { } end) return null;
        double first = chosen.Min(n => n.Start), left = bars.Start(bars.BarOf(first)), right = bars.Start(bars.BarOf(Math.Max(first, end - 1e-6)) + 1);
        bool pattern = end - first > 1 + 1e-6 && !others.Any(n => n.Start < right - 1e-6 && n.Start + n.Length > left + 1e-6);
        if (pattern) return R(right + (first - left));
        if (!(grid > 0)) return end;
        double line = bars.Down(end, grid);
        return R(line >= end - 1e-6 ? line : line + grid);
    }

    /// <summary>
    /// Quantizes one note: its start moves towards the nearest grid line by a strength (1: onto it, 0.5: half way). A start that would land in the next bar moves to the start of
    /// that bar; the length is kept, shortened at the bar line, but a note that goes over a bar line already keeps its whole length. Quantizing at full strength twice gives
    /// the same note as once.
    /// </summary>
    /// <param name="note">The note.</param>
    /// <param name="grid">The grid step in beats.</param>
    /// <param name="strength">How far it moves (0 to 1).</param>
    /// <param name="beatsPerBar">The beats in a bar.</param>
    /// <returns>The quantized note.</returns>
    public static RollItem Quantize(RollItem note, double grid, double strength, RollBars beatsPerBar)
    {
        ArgumentNullException.ThrowIfNull(beatsPerBar);
        if (!(grid > 0) || !double.IsFinite(grid)) return note;
        double s = Math.Clamp(double.IsFinite(strength) ? strength : 1, 0, 1);
        double target = beatsPerBar.Snap(note.Start, grid);
        double start = R(Math.Max(0, note.Start + ((target - note.Start) * s)));
        int barOfNote = beatsPerBar.BarOf(note.Start), barOfStart = beatsPerBar.BarOf(start);
        if (barOfStart > barOfNote) start = R(beatsPerBar.Start(barOfStart));   // onto the next bar line: the note goes into that bar
        else if (barOfStart < barOfNote) start = R(beatsPerBar.Start(barOfNote));
        if (note.Start + note.Length > beatsPerBar.End(note.Start) + 1e-6)
        {
            (double from, double whole) = RollTies.Settle(start, note.Length);
            return note with { Start = from, Length = whole };
        }

        double length = R(Math.Max(Math.Min(MinLength, note.Length), Math.Min(note.Length, beatsPerBar.End(start) - start)));
        return note with { Start = start, Length = length };
    }

    /// <summary>Removes notes that landed on the same start and pitch as an earlier one (the first wins), as the web does after a quantize.</summary>
    /// <param name="notes">The notes.</param>
    /// <returns>The notes without such doubles.</returns>
    public static List<RollItem> WithoutDoubles(IEnumerable<RollItem> notes)
    {
        HashSet<(double, int)> seen = [];
        return [.. (notes ?? []).Where(n => seen.Add((R(n.Start), n.Pitch)))];
    }

    /// <summary>Splits a note in two at a beat: the first part ends there, the second starts there with the same pitch, velocity and marks, and goes on with
    /// the curves of the note. Null when the beat is not inside the
    /// note or a part would be shorter than <see cref="MinLength"/>.</summary>
    /// <param name="note">The note.</param>
    /// <param name="at">The beat to cut at.</param>
    /// <returns>The two parts, or null.</returns>
    public static (RollItem First, RollItem Second)? Split(RollItem note, double at)
    {
        double cut = R(at), end = R(note.Start + note.Length);
        if (cut - note.Start < MinLength - 1e-9 || end - cut < MinLength - 1e-9) return null;
        long first = (long)Math.Round((cut - note.Start) * 1_000_000), second = (long)Math.Round((end - cut) * 1_000_000);
        return (
            note with { Length = R(cut - note.Start), Marks = NoteCurveParts.CutExt(note.Marks, 0, first) },
            note with { Start = cut, Length = R(end - cut), Marks = NoteCurveParts.CutExt(note.Marks, first, second) });
    }

    /// <summary>The velocities along a ramp from (beat A, velocity A) to (beat B, velocity B) for the notes that start between them (web velocityRamp).</summary>
    /// <param name="starts">The starts of the notes (beats), by their index.</param>
    /// <param name="beatA">One end of the ramp.</param>
    /// <param name="velocityA">Its velocity.</param>
    /// <param name="beatB">The other end.</param>
    /// <param name="velocityB">Its velocity.</param>
    /// <returns>The new velocity by index of the notes that start inside the ramp.</returns>
    public static Dictionary<int, int> Ramp(IReadOnlyList<double> starts, double beatA, int velocityA, double beatB, int velocityB)
    {
        (double t0, int v0, double t1, int v1) = beatA <= beatB ? (beatA, velocityA, beatB, velocityB) : (beatB, velocityB, beatA, velocityA);
        Dictionary<int, int> result = [];
        for (int i = 0; i < (starts?.Count ?? 0); i++)
        {
            double at = starts![i];
            if (at < t0 - 1e-9 || at > t1 + 1e-9) continue;
            double f = t1 - t0 < 1e-9 ? 1 : (at - t0) / (t1 - t0);
            result[i] = Math.Clamp((int)WebRounding.HalfUp(v0 + ((v1 - v0) * f)), 1, 127);
        }

        return result;
    }

    /// <summary>The bars of a drag on the ruler (beats from bar 1): every bar the drag touches, at least one.</summary>
    /// <param name="beatA">Where the drag began.</param>
    /// <param name="beatB">Where it is now.</param>
    /// <param name="beatsPerBar">The beats in a bar.</param>
    /// <returns>The loop range in bars (1-based, inclusive).</returns>
    public static LoopRange LoopBars(double beatA, double beatB, RollBars beatsPerBar)
    {
        ArgumentNullException.ThrowIfNull(beatsPerBar);
        double low = Math.Max(0, Math.Min(beatA, beatB)), high = Math.Max(0, Math.Max(beatA, beatB));
        int first = beatsPerBar.BarOf(low);
        int last = Math.Max(first, beatsPerBar.Count(high));
        return LoopRange.Of(first, last);
    }

    private static double R(double value) => Math.Round(value, 6);
}
