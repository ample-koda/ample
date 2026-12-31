using System.Globalization;

namespace Ample.Language;

/// <summary>One placement of a block in its own time.</summary>
/// <param name="Offset">The bars from the first bar of the block to the placement (0 for the first one).</param>
/// <param name="Bars">The length in bars.</param>
/// <param name="From">The bars of what is played that are hidden before it (<see cref="ClipWindow"/>).</param>
public readonly record struct ClipPlace(int Offset, int Bars, int From = 0);

/// <summary>
/// <c>placements restart</c>: what the block plays begins again at every placement. Without it (<c>continue</c>) a second placement goes on in the block's own time. A midi-clip gives its
/// notes once for every placement, a sequencer its playlist; a tracker has the word since ample 4 and keeps its own reader (TrackerPlaces). The one rule for the renderer, the note
/// flow and the twins: web/lib/clip-places.mjs has the same, and spec-tests/clip-placements/cases.json holds both to it. @ample:placements
/// </summary>
public static class ClipPlaces
{
    /// <summary>The parameter.</summary>
    public const string Parameter = "placements";

    /// <summary>The word that begins again.</summary>
    public const string Restart = "restart";

    /// <summary>Whether a block says that it begins again at every placement.</summary>
    /// <param name="block">The block.</param>
    /// <returns>True when it does, also with one placement.</returns>
    public static bool Restarts(BlockNode block)
    {
        ArgumentNullException.ThrowIfNull(block);
        return block.Parameters.LastOrDefault(p => p.Name == Parameter)?.Value.Trim().Trim('"').Trim() == Restart;
    }

    /// <summary>
    /// Whether two placements of a block may overlap: a sound file that begins again at each. The first flows into the second over the bars they share, with the block's
    /// <c>crossfade_curve</c>. Everywhere else a block plays one placement at a time (lint L004). @ample:clip-crossfade
    /// </summary>
    /// <param name="block">The block.</param>
    /// <returns>True when they may.</returns>
    public static bool Flows(BlockNode block)
    {
        ArgumentNullException.ThrowIfNull(block);
        return block.Type == "import-audio" && Restarts(block);
    }

    /// <summary>Whether clips follow each other: each begins and ends later than the one before it, and no three play at the same time. Two may overlap.</summary>
    /// <param name="clips">Where each begins and ends (the first place after it), in any order.</param>
    /// <returns>True when they do.</returns>
    public static bool InTurn(IEnumerable<(double At, double End)> clips)
    {
        (double At, double End)[] sorted = [.. clips.OrderBy(c => c.At)];
        for (int i = 1; i < sorted.Length; i++)
        {
            if (sorted[i].At <= sorted[i - 1].At || sorted[i].End <= sorted[i - 1].End || (i > 1 && sorted[i].At < sorted[i - 2].End)) return false;
        }

        return true;
    }

    /// <summary>Whether a block has placements that overlap and flow into each other.</summary>
    /// <param name="block">The block.</param>
    /// <returns>True when it has.</returns>
    public static bool HasFade(BlockNode block)
    {
        if (!Flows(block)) return false;
        Part[] sorted = [.. block.Parts.OrderBy(p => p.At)];
        return sorted.Zip(sorted.Skip(1)).Any(pair => pair.Second.At < pair.First.At + pair.First.Length);
    }

    /// <summary>The placements of a block that begins again at each, or null when what it plays goes on from its first bar.
    /// A midi-clip that hides its first bars (<see cref="ClipWindow"/>) and goes on has one place, as long as all its placements with the gaps between them.</summary>
    /// <param name="block">The block, with its placements as they are written or counted from 1.</param>
    /// <param name="autoBars">The bars of a placement that says <c>for auto</c>, or null when the parser filled its length in.</param>
    /// <param name="unplaced">The bars of a block without a placement that does not say its length, or null when that is not known.</param>
    /// <returns>The placements in order of time, or null.</returns>
    public static IReadOnlyList<ClipPlace>? Of(BlockNode block, int? autoBars = null, int? unplaced = null)
    {
        ArgumentNullException.ThrowIfNull(block);
        int from = ClipWindow.Hidden(block);
        bool again = block.Parts.Count > 1 && Restarts(block);
        if (!again && from == 0) return null;
        if (block.Parts.Count == 0) return [new ClipPlace(0, Math.Max(1, ClipEdits.OwnBars(block) ?? unplaced ?? autoBars ?? block.AutoBars ?? 8), from)];
        int origin = block.Parts.Min(p => p.At);
        int Long(Part p) => Math.Max(1, p.Auto && autoBars is { } bars ? bars : p.Length);
        if (!again) return [new ClipPlace(0, block.Parts.Max(p => p.At + Long(p)) - origin, from)];
        return [.. block.Parts.OrderBy(p => p.At).Select(p => new ClipPlace(p.At - origin, Long(p), from))];
    }

    /// <summary>How many bars of what is played the placements reach: the longest one, with the bars that are hidden before it.</summary>
    /// <param name="places">The placements.</param>
    /// <returns>The bars.</returns>
    public static int Longest(IReadOnlyList<ClipPlace> places) => places.Max(p => p.From + p.Bars);

    /// <summary>
    /// The notes once for every placement. A note outside the bars of a placement is left out there. In a bar that is shorter than the one the note was written for, a note that begins past
    /// the end is left out and one that goes over it is cut, as in a copy of a loop.
    /// </summary>
    /// <typeparam name="T">A note.</typeparam>
    /// <param name="places">The placements.</param>
    /// <param name="notes">The notes of the longest placement, with a loop applied.</param>
    /// <param name="barOf">The bar of a note, from 0.</param>
    /// <returns>Every note with the number of its placement (from 0) and the bars it moves.</returns>
    public static IEnumerable<(T Note, int Place, int Offset)> Apply<T>(IReadOnlyList<ClipPlace> places, IReadOnlyList<T> notes, Func<T, int> barOf)
    {
        ArgumentNullException.ThrowIfNull(places);
        ArgumentNullException.ThrowIfNull(notes);
        ArgumentNullException.ThrowIfNull(barOf);
        for (int i = 0; i < places.Count; i++)
        {
            foreach (T note in notes)
            {
                int bar = barOf(note) - places[i].From;
                if (bar >= 0 && bar < places[i].Bars) yield return (note, i, places[i].Offset - places[i].From);
            }
        }
    }

    /// <summary>The bar a block plays at a bar of its own time: what a block with a timeline of its own (a sequencer) reads. 0 in a gap, where nothing plays.</summary>
    /// <param name="places">The placements, or null when it goes on.</param>
    /// <param name="bar">The bar, from 1.</param>
    /// <returns>The bar of what it plays, from 1.</returns>
    public static int SourceBar(IReadOnlyList<ClipPlace>? places, int bar)
    {
        if (places is null) return bar;
        foreach (ClipPlace place in places)
        {
            if (bar > place.Offset && bar <= place.Offset + place.Bars) return bar - place.Offset + place.From;
        }

        return 0;
    }

    /// <summary>How many bars are left in the placement at a bar, that bar with them; as many as there can be when what the block plays goes on.</summary>
    /// <param name="places">The placements, or null.</param>
    /// <param name="bar">The bar, from 1.</param>
    /// <returns>The bars.</returns>
    public static int Left(IReadOnlyList<ClipPlace>? places, int bar)
    {
        if (places is null) return int.MaxValue;
        foreach (ClipPlace place in places)
        {
            if (bar > place.Offset && bar <= place.Offset + place.Bars) return place.Offset + place.Bars + 1 - bar;
        }

        return 0;
    }

    /// <summary>A melody with its loop, once for every placement.</summary>
    /// <param name="places">The placements.</param>
    /// <param name="melody">The melody.</param>
    /// <param name="meter">The bars of the clip.</param>
    /// <param name="loop">The loop, or null.</param>
    /// <param name="legacyLengths">Read a fraction as one beat.</param>
    /// <param name="longNotes">Whether a note sounds over the bar line, to the end of its placement at most (<see cref="LongNotes"/>).</param>
    /// <param name="legacyBarLine">Read a lone | as a rest of one beat (ample 3 and older).</param>
    /// <returns>The notes, the bar from 1.</returns>
    public static IEnumerable<(int Bar, int Pitch, double Beat, double Beats, int Velocity)> Melody(
        IReadOnlyList<ClipPlace> places, string melody, ClipBars meter, ClipLoop? loop, bool legacyLengths, bool longNotes, bool legacyBarLine = false)
    {
        ArgumentNullException.ThrowIfNull(meter);
        List<(int Bar, int Pitch, double Beat, double Beats, int Velocity)> one = [.. ClipShorthand.MelodyLooped(melody, 1, Longest(places), meter, loop, legacyLengths, longNotes, legacyBarLine)];
        foreach (((int bar, int pitch, double beat, double beats, int velocity), int place, int offset) in Apply(places, one, n => n.Bar - 1))
        {
            double room = meter.Beats(bar + offset) - beat;
            if (offset != 0 && room <= 0) continue;
            if (longNotes)
            {
                yield return (bar + offset, pitch, beat, LongNotes.Fit(meter, bar + offset, beat, beats, places[place].Offset + places[place].Bars), velocity);
                continue;
            }

            yield return (bar + offset, pitch, beat, offset != 0 ? Math.Min(beats, room) : beats, velocity);
        }
    }

    /// <summary>The bars of a progression, once for every placement: the bar it sounds in and the bar of the progression that sounds there.</summary>
    /// <param name="places">The placements.</param>
    /// <param name="loop">The loop, or null: the chords go round then.</param>
    /// <param name="chords">How many chords the progression has.</param>
    /// <returns>The bars, both from 1.</returns>
    public static IEnumerable<(int Bar, int Source)> ChordBars(IReadOnlyList<ClipPlace> places, ClipLoop? loop, int chords)
    {
        ArgumentNullException.ThrowIfNull(places);
        return places.SelectMany(p => Enumerable.Range(1, p.Bars).Select(b => (Bar: p.Offset + b, Source: p.From + b)).Where(b => loop is not { } rule || rule.Allows(b.Source - 1, chords)));
    }

    /// <summary>What a recipe says of the placements, so that a take of other placements is another one.</summary>
    /// <param name="places">The placements.</param>
    /// <returns>The words.</returns>
    internal static string Words(IReadOnlyList<ClipPlace> places) =>
        string.Join(',', places.Select(p => p.Offset.ToString(CultureInfo.InvariantCulture) + ":" + p.Bars.ToString(CultureInfo.InvariantCulture)
            + (p.From == 0 ? string.Empty : "+" + p.From.ToString(CultureInfo.InvariantCulture))));
}
