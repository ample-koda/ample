using System.Globalization;
using System.Text.RegularExpressions;

namespace Ample.Language;

/// <summary>
/// <c>offset -2bars</c> on a midi-clip: the clip is a window on its notes that begins two bars later. The bars before it are hidden and stay in the text, so an edge that is drawn back finds
/// them again. The notes are made first (melody, chords, loop, pipeline), then the window is laid on them. What begins in a hidden bar is not heard, also when it sounds on over the edge. It is
/// the word of <c>import-audio</c> with the same sign, in whole bars. <see cref="ClipPlaces"/> hands the window to every reader as the bar a placement begins at; the cases are
/// spec-tests/clip-placements/window.json. @ample:clip-window
/// </summary>
public static partial class ClipWindow
{
    /// <summary>The parameter.</summary>
    public const string Parameter = "offset";

    /// <summary>The unit it is written in.</summary>
    public const string Unit = "bars";

    /// <summary>The most bars that can be hidden: as many as a midi-clip can count.</summary>
    public const int Most = 100_000;

    [GeneratedRegex(@"\A(?<n>-?[0-9]{1,6})[ \t]*bars?\z", RegexOptions.CultureInvariant)]
    private static partial Regex Written();

    /// <summary>How many bars of its notes a clip hides at its start.</summary>
    /// <param name="block">The block.</param>
    /// <returns>The bars; 0 without the word, for another block, and for a value that is refused (<see cref="Read"/>).</returns>
    public static int Hidden(BlockNode block)
    {
        ArgumentNullException.ThrowIfNull(block);
        return block.Type == "midi-clip" && block.Parameters.LastOrDefault(p => p.Name == Parameter) is { } said ? Read(said.Value) ?? 0 : 0;
    }

    /// <summary>The bars a value hides.</summary>
    /// <param name="value">The value as it is written.</param>
    /// <returns>The bars from 0, or null when it is not zero or a negative number of whole bars.</returns>
    public static int? Read(string value)
    {
        ArgumentNullException.ThrowIfNull(value);
        string plain = value.Trim().Trim('"').Trim();
        if (plain is "" or "0") return 0;
        return Written().Match(plain) is { Success: true } m && int.TryParse(m.Groups["n"].Value, NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture, out int bars)
            && bars <= 0 && bars >= -Most ? -bars : null;
    }

    /// <summary>The value that hides a number of bars, always written the same way.</summary>
    /// <param name="hidden">The bars.</param>
    /// <returns>The text.</returns>
    public static string Text(int hidden) => (-hidden).ToString(CultureInfo.InvariantCulture) + Unit;

    /// <summary>The notes without the pieces behind the edge that go on with a note from before it: a cut-off note is not struck again in the middle.</summary>
    /// <typeparam name="T">A piece of a note.</typeparam>
    /// <param name="pieces">The pieces.</param>
    /// <param name="edge">Where the window begins.</param>
    /// <param name="read">Where a piece begins and ends, and the tie it belongs to with its pitch and the round of the loop (null when it is not tied).</param>
    /// <returns>The pieces that may be heard, in their order; those before the edge are still there.</returns>
    public static IReadOnlyList<T> WithoutHeld<T>(IReadOnlyList<T> pieces, long edge, Func<T, (long At, long End, (int Tie, int Pitch, int Copy)? Tie)> read)
    {
        ArgumentNullException.ThrowIfNull(pieces);
        ArgumentNullException.ThrowIfNull(read);
        HashSet<int> gone = [];
        HashSet<((int Tie, int Pitch, int Copy) Tie, long End)> held = [];
        foreach ((long at, long end, (int, int, int) tie, int index) in pieces.Select((p, i) => (Read: read(p), Index: i)).Where(p => p.Read.Tie is not null)
            .Select(p => (p.Read.At, p.Read.End, p.Read.Tie!.Value, p.Index)).OrderBy(p => p.At))
        {
            if (at >= edge && !held.Contains((tie, at))) continue;
            held.Add((tie, end));
            if (at >= edge) gone.Add(index);
        }

        return gone.Count == 0 ? pieces : [.. pieces.Where((_, i) => !gone.Contains(i))];
    }

    /// <summary>The written notes of a clip as it plays them, for every view that reads the text itself: those of the hidden bars are gone and the others stand that many bars earlier.</summary>
    /// <param name="text">The notes (<c>bar:beat:length:pitch:velocity</c>), with or without quotes; words that are no note stay as they are.</param>
    /// <param name="hidden">The bars that are hidden (<see cref="Hidden"/>).</param>
    /// <param name="bars">The bars of the clip.</param>
    /// <param name="ppq">The ticks of a quarter note the notes are written in.</param>
    /// <returns>The notes; the text itself when nothing is hidden.</returns>
    public static string Seen(string text, int hidden, ClipBars bars, int ppq = StructuredMidiNotes.MicrobeatsPerBeat)
    {
        ArgumentNullException.ThrowIfNull(text);
        ArgumentNullException.ThrowIfNull(bars);
        if (hidden <= 0) return text;
        string[] words = text.Trim().Trim('"').Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries);
        // a text the build refuses (a note while it is typed) is still shown: then only the bars of its words are looked at
        IReadOnlyList<StructuredMidiNote> read = StructuredMidiNotes.TryParse(text, ppq, out IReadOnlyList<StructuredMidiNote> found, bars) ? found : [];
        long At(StructuredMidiNote n) => bars.Start(n.Bar) + n.BeatMicrobeats;
        HashSet<int> heard = [.. WithoutHeld([.. Enumerable.Range(0, read.Count)], bars.Start(hidden + 1),
            i => (At(read[i]), At(read[i]) + read[i].LengthMicrobeats, read[i].TieId < 0 ? null : (read[i].TieId, read[i].Pitch, 0)))];
        List<string> seen = [];
        for (int i = 0; i < words.Length; i++)
        {
            string[] fields = words[i].Split(':', 4);
            if (fields.Length < 4 || !int.TryParse(fields[0], NumberStyles.None, CultureInfo.InvariantCulture, out int bar)) { seen.Add(words[i]); continue; }
            if (bar <= hidden || (read.Count > 0 && !heard.Contains(i))) continue;
            if (read.Count > 0 && bars.Length(bar) != bars.Length(bar - hidden))
            {
                // a shorter bar: a note behind its end is not there, and one over it stops at its end
                long room = bars.Length(bar - hidden) - read[i].BeatMicrobeats;
                if (room <= 0) continue;
                decimal beats = room / 1_000_000m;
                if (read[i].LengthMicrobeats > room)
                    fields[2] = (ppq == StructuredMidiNotes.MicrobeatsPerBeat ? beats : Math.Floor(beats * ppq)).ToString("0.######", CultureInfo.InvariantCulture);
            }

            seen.Add(string.Join(':', [(bar - hidden).ToString(CultureInfo.InvariantCulture), .. fields[1..]]));
        }

        return string.Join(' ', seen);
    }

    /// <summary>The written notes of a clip as it plays them, once: a loop goes round before the bars are hidden, so a caller that repeats them does that itself.</summary>
    /// <param name="project">The composition line, or null (4/4).</param>
    /// <param name="clip">The clip; its notes are a list and no formula (<see cref="NotePipeline.IsExpression"/>).</param>
    /// <returns>The notes, or null when it has none.</returns>
    public static string? Seen(ProjectInfo? project, BlockNode clip)
    {
        ArgumentNullException.ThrowIfNull(clip);
        if (clip.Parameters.LastOrDefault(p => p.Name == "notes")?.Value is not { } text) return null;
        int hidden = Hidden(clip);
        bool ticks = int.TryParse(clip.Parameters.LastOrDefault(p => p.Name == "ppq")?.Value.Trim(), NumberStyles.None, CultureInfo.InvariantCulture, out int ppq) && ppq > 0;
        return hidden == 0 ? text : Seen(text, hidden, ClipBars.Of(project, clip), ticks ? ppq : StructuredMidiNotes.MicrobeatsPerBeat);
    }

    /// <summary>The clip with its hidden bars in sight: without the word and that much longer. A melody or chords written out as notes come from this one, so the word can stay beside them.</summary>
    /// <param name="clip">The clip.</param>
    /// <returns>A copy with one placement at most, or the clip itself when it hides nothing.</returns>
    public static BlockNode Whole(BlockNode clip)
    {
        ArgumentNullException.ThrowIfNull(clip);
        int hidden = Hidden(clip);
        if (hidden == 0) return clip;
        BlockNode whole = clip.CopyHeader();
        whole.Parameters.AddRange(clip.Parameters.Where(p => p.Name != Parameter).Select(p => p.Name == "bars" && int.TryParse(
            UnitValues.Bare(p.Value.Trim().Trim('"'), "bars"), NumberStyles.None, CultureInfo.InvariantCulture, out int said)
            ? p with { Value = (said + hidden).ToString(CultureInfo.InvariantCulture) } : p));
        whole.Flags.AddRange(clip.Flags);
        whole.Froms.AddRange(clip.Froms);
        if (clip.Parts.Count == 0) return whole;
        int first = clip.Parts.Min(p => p.At), last = clip.Parts.Max(p => p.At + p.Length);
        whole.Parts.Add(clip.Parts[0] with { At = first, Length = (ClipPlaces.Restarts(clip) ? clip.Parts.Max(p => p.Length) : last - first) + hidden });
        return whole;
    }
}
