using System.Globalization;
using Ample.Language;

namespace Ample.Serendipity;

/// <summary>One note as a person sees it: one bar in the notes text, or the tied pieces of a note that goes over a bar line.</summary>
/// <param name="First">The place of its first piece in the notes that were read.</param>
/// <param name="Pieces">The pieces as they were written, at least one.</param>
/// <param name="Start">The start in beats from bar 1.</param>
/// <param name="Length">The length of the whole note in beats.</param>
public sealed record RollChain(int First, IReadOnlyList<RollNote> Pieces, double Start, double Length)
{
    /// <summary>Gets the piece the note is struck with: its velocity and its marks are those of the note.</summary>
    public RollNote Head => Pieces[0];
}

/// <summary>
/// The notes over a bar line (issue 10): a long note is one note in the piano roll and tied pieces in the song text, because the language keeps every entry in one bar.
/// <see cref="Merge"/> puts pieces together that share a tie id, a pitch and a voice and follow each other exactly; notes that only touch stay apart.
/// <see cref="Cut"/> cuts a note at the bar lines. The web's roll does the same (<c>mergeTies</c> in web/lib/live-synth.mjs, <c>segments</c> in web/lib/lite-gestures.mjs);
/// spec-tests/nectar/tied-notes.json holds what both must give. No WPF here.
/// </summary>
public static class RollTies
{
    /// <summary>The largest tie id the language takes.</summary>
    public const int MaxTie = 2_000_000;

    private const double Micro = 1_000_000;

    // what the rounding to six decimals can add up to over two times, in millionths of a beat
    private const long Slack = 2;

    // every grid of the roll (halves down to 1/64, and thirds) is a whole number of these steps in a beat
    private const double Lattice = 192;

    /// <summary>
    /// A time to six decimals, with the thirds put right: 0.333333 + 0.333333 is 0.666667 again, so three triplets fill a beat exactly. A time that is not within two
    /// millionths of such a step stays as it is.
    /// </summary>
    /// <param name="beat">The time in beats.</param>
    /// <returns>The time.</returns>
    public static double Settle(double beat)
    {
        double exact = Math.Round(beat * Lattice, MidpointRounding.AwayFromZero) / Lattice;
        return Math.Round(Math.Abs(beat - exact) <= (Slack + 0.5) / Micro ? exact : beat, 6);
    }

    /// <summary>A stretch with both ends settled: its length is the end less the start, so what follows it begins exactly where it ends.</summary>
    /// <param name="start">The start in beats.</param>
    /// <param name="length">The length in beats.</param>
    /// <returns>The stretch.</returns>
    public static (double Start, double Length) Settle(double start, double length)
    {
        double from = Settle(start);
        return (from, Math.Round(Math.Max(1 / Micro, Settle(start + length) - from), 6));
    }

    /// <summary>The tie id of a note: the mark <c>;tie=N</c>, or the ninth field of an entry with a channel, bank and program.</summary>
    /// <param name="note">The note.</param>
    /// <returns>The id, or null.</returns>
    public static int? TieOf(RollNote note)
    {
        ArgumentNullException.ThrowIfNull(note);
        string[] voice = note.Voice.Split(':', StringSplitOptions.RemoveEmptyEntries);
        string? text = voice.Length >= 4 ? voice[3] : NoteMarks.Get(note.Marks, "tie");
        return int.TryParse(text, NumberStyles.None, CultureInfo.InvariantCulture, out int id) ? id : null;
    }

    /// <summary>The marks of a note without its tie; the others stay to the letter.</summary>
    /// <param name="marks">The marks as written.</param>
    /// <returns>The marks.</returns>
    public static string WithoutTie(string marks)
    {
        ArgumentNullException.ThrowIfNull(marks);
        return string.Concat(marks.Split(';', StringSplitOptions.RemoveEmptyEntries).Where(m => !m.StartsWith("tie=", StringComparison.Ordinal)).Select(m => ";" + m));
    }

    /// <summary>The channel, bank and program of a note without a tie in the ninth field.</summary>
    /// <param name="voice">The fields as written (<c>:0:0:33:4</c>).</param>
    /// <returns><c>:0:0:33</c>, or empty.</returns>
    public static string VoiceOnly(string voice)
    {
        ArgumentNullException.ThrowIfNull(voice);
        return string.Concat(voice.Split(':', StringSplitOptions.RemoveEmptyEntries).Take(3).Select(f => ":" + f));
    }

    /// <summary>Which notes one voice plays: no channel, bank and program is the same as 0, 0 and 0.</summary>
    /// <param name="voice">The fields as written.</param>
    /// <returns>The key.</returns>
    public static string VoiceKey(string voice) => VoiceOnly(voice) is { Length: > 0 } own ? own : ":0:0:0";

    /// <summary>Puts the pieces of tied notes together. The notes come back in the order of their first pieces.</summary>
    /// <param name="notes">The notes as they are written.</param>
    /// <param name="bars">The bars of the clip.</param>
    /// <returns>The notes a person sees.</returns>
    public static List<RollChain> Merge(IReadOnlyList<RollNote> notes, RollBars bars)
    {
        ArgumentNullException.ThrowIfNull(notes);
        ArgumentNullException.ThrowIfNull(bars);
        List<(int First, List<RollNote> Pieces, long Start, long End)> chains = [];
        Dictionary<(int Tie, int Pitch, string Voice), int> open = [];
        foreach ((RollNote note, int at, long start) in notes.Select((n, i) => (n, i, Ticks(NotesText.Start(n, bars)))).OrderBy(x => x.Item3).ThenBy(x => x.n.Pitch))
        {
            long end = start + Ticks(note.Length);
            if (TieOf(note) is not { } tie)
            {
                chains.Add((at, [note], start, end));
                continue;
            }

            (int, int, string) key = (tie, note.Pitch, VoiceKey(note.Voice));
            if (open.TryGetValue(key, out int found) && chains[found].End == start)
            {
                chains[found].Pieces.Add(note);
                chains[found] = chains[found] with { End = end };
                continue;
            }

            open[key] = chains.Count;
            chains.Add((at, [note], start, end));
        }

        return [.. chains.OrderBy(c => c.First).Select(c => new RollChain(c.First, c.Pieces, c.Start / Micro, (c.End - c.Start) / Micro))];
    }

    /// <summary>
    /// Cuts a note at the bar lines. One piece has no tie; more pieces share the id that <paramref name="tie"/> gives. Every piece has the pitch, velocity and marks of the
    /// note; a curve inside the note is cut for the later pieces. What the rounding of a third puts over a bar line is no piece.
    /// </summary>
    /// <param name="note">The whole note: its bar and beat are not read, its length is that of the note.</param>
    /// <param name="start">Where it starts, in beats from bar 1.</param>
    /// <param name="bars">The bars of the clip.</param>
    /// <param name="tie">Gives the id when the note needs one.</param>
    /// <returns>The pieces.</returns>
    public static List<RollNote> Cut(RollNote note, double start, RollBars bars, Func<int> tie)
    {
        ArgumentNullException.ThrowIfNull(note);
        ArgumentNullException.ThrowIfNull(bars);
        ArgumentNullException.ThrowIfNull(tie);
        long at = Math.Max(0, Ticks(start)), end = at + Math.Max(1, Ticks(note.Length));
        long next = Ticks(bars.End(at / Micro));
        if (next - at <= Slack && end > next) at = next;   // it starts on the line, a millionth early
        RollNote plain = note with { Marks = WithoutTie(note.Marks), Voice = VoiceOnly(note.Voice) };
        List<RollNote> pieces = [];
        while (at < end)
        {
            int bar = bars.BarOf(at / Micro);
            long from = Ticks(bars.Start(bar)), line = Ticks(bars.Start(bar + 1));
            if (line <= at) (bar, from, line) = (bar + 1, line, Ticks(bars.Start(bar + 2)));
            long to = end - line <= Slack ? Math.Min(end, line) : line;
            pieces.Add(plain with { Bar = bar, Beat = (at - from) / Micro, Length = (to - at) / Micro });
            if (to == line && end - line <= Slack) break;
            at = to;
        }

        if (pieces.Count == 1) return pieces;
        int id = tie();
        List<RollNote> tied = [];
        long into = 0;
        foreach (RollNote piece in pieces)
        {
            // the first piece has the whole curve: joined, it is the one that is played. A later one has the part of its own place, for a block that strikes every piece
            long length = Ticks(piece.Length);
            string marks = into == 0 ? piece.Marks : NoteCurveParts.CutExt(piece.Marks, into, length);
            tied.Add(WithTie(piece with { Marks = marks }, id));
            into += length;
        }

        return tied;
    }

    /// <summary>A note with a tie: in the ninth field when it has a channel, bank and program, else as the mark <c>;tie=N</c> at its place.</summary>
    /// <param name="note">The note without one.</param>
    /// <param name="tie">The id.</param>
    /// <returns>The note.</returns>
    public static RollNote WithTie(RollNote note, int tie)
    {
        ArgumentNullException.ThrowIfNull(note);
        string id = tie.ToString(CultureInfo.InvariantCulture);
        return note.Voice.Length > 0 ? note with { Voice = note.Voice + ":" + id } : note with { Marks = NoteExpressionLane.Set(note.Marks, "tie", tie, -1) };
    }

    /// <summary>The notes of a text as a person edits them.</summary>
    /// <param name="notes">The notes as they are written.</param>
    /// <param name="bars">The bars of the clip.</param>
    /// <returns>The notes.</returns>
    public static List<EditNote> Read(IReadOnlyList<RollNote> notes, RollBars bars) => [.. Merge(notes, bars).Select(chain => new EditNote(chain))];

    /// <summary>
    /// The notes as they are written: a note that was not changed comes back to the letter; a changed one is cut at the bar lines. It keeps the tie id it had, unless it
    /// would then melt with another note of that id; a note that needs a new id gets the smallest free one.
    /// </summary>
    /// <param name="notes">The notes.</param>
    /// <param name="bars">The bars of the clip.</param>
    /// <returns>The entries, not sorted yet.</returns>
    public static List<RollNote> Write(IReadOnlyList<EditNote> notes, RollBars bars)
    {
        ArgumentNullException.ThrowIfNull(notes);
        HashSet<int> used = [.. notes.Where(n => n.Tie is not null).Select(n => n.Tie!.Value)];
        List<RollNote> written = [];
        int free = 0;
        foreach (EditNote note in notes)
        {
            // a tied note that got the pitch of a neighbour with its id is written anew, with an id of its own
            bool melted = note.Tie is { } had && !note.PitchIsRead && Melts(notes, note, had);
            if (!melted && note.Unchanged is { } same)
            {
                written.AddRange(same);
                continue;
            }

            int New()
            {
                if (note.Tie is { } own && !Melts(notes, note, own)) return own;
                while (used.Contains(free) && free < MaxTie) free++;
                used.Add(free);
                note.Tie = free;
                return free;
            }

            List<RollNote> pieces = Cut(note.Whole(bars), note.Start, bars, New);
            if (pieces.Count == 1) note.Tie = null;
            written.AddRange(pieces);
        }

        return written;
    }

    // whether another note of this id, pitch and voice ends where the note starts or starts where it ends: readers would take the two for one note
    private static bool Melts(IReadOnlyList<EditNote> notes, EditNote note, int tie)
    {
        long start = Ticks(note.Start), end = start + Ticks(note.Length);
        string voice = VoiceKey(note.Voice);
        return notes.Any(o => !ReferenceEquals(o, note) && o.Tie == tie && o.Pitch == note.Pitch && VoiceKey(o.Voice) == voice
            && (Ticks(o.Start) == end || Ticks(o.Start) + Ticks(o.Length) == start));
    }

    /// <summary>A length as a person reads it: "2 bars 2.5 beats", "1 beat", "0.25 beats".</summary>
    /// <param name="start">Where the note starts, in beats from bar 1.</param>
    /// <param name="length">Its length in beats.</param>
    /// <param name="bars">The bars of the clip.</param>
    /// <returns>The text.</returns>
    public static string LengthText(double start, double length, RollBars bars)
    {
        ArgumentNullException.ThrowIfNull(bars);
        double bar = bars.Beats(bars.BarOf(start)), left = length;
        int whole = (int)Math.Floor((length / bar) + 1e-6);
        left -= whole * bar;
        string beats = Math.Round(Math.Max(0, left), 3).ToString("0.###", CultureInfo.InvariantCulture);
        string text = whole == 0 ? string.Empty : whole == 1 ? "1 bar" : $"{whole.ToString(CultureInfo.InvariantCulture)} bars";
        if (beats == "0" && whole > 0) return text;
        return (text.Length > 0 ? text + " " : string.Empty) + beats + (beats == "1" ? " beat" : " beats");
    }

    private static long Ticks(double beats) => (long)Math.Round(beats * Micro, MidpointRounding.AwayFromZero);
}
