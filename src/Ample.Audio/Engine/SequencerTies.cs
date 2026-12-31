using System.Globalization;
using Ample.Core.Abstractions;
using Ample.Language;

namespace Ample.Audio.Engine;

/// <summary>
/// Which notes of a <c>gm</c> channel of a sequencer go on with the piece before the bar line. Up to ample 3 the last piece with the tie number decided, so of two notes with one number
/// the second was struck again there; from ample 4 on it is the rule of a midi-clip (<see cref="TiedNotes"/>, the same word). The notes count on through the playlist: a note can go
/// on from one pattern into the next.
/// </summary>
internal static class SequencerTies
{
    // a longer playlist is not worked out: whether it differs is not known then, so an old song keeps its word
    private const int MostBars = 100_000, MostPieces = 1_000_000;

    /// <summary>The reading of ample 1 to 3: a piece goes on when the last piece with its number is in the bar before.</summary>
    internal sealed class ByNumber
    {
        private readonly Dictionary<int, int> bars = [];

        public bool GoesOn(int tie, int bar)
        {
            bool before = bars.TryGetValue(tie, out int last) && last == bar - 1;
            bars[tie] = bar;
            return before;
        }
    }

    /// <summary>
    /// Whether the two readings can sound different in a sequencer: a piece that gains or loses its mark meets another one of its pitch, so the soundfont player joins them in one
    /// reading only.
    /// </summary>
    /// <param name="projectRoot">The project folder, or null when there is none.</param>
    /// <param name="block">The sequencer.</param>
    /// <param name="tempo">The tempo of the song, for a formula row.</param>
    /// <param name="bar">The quarters of a bar of the rows as a fraction.</param>
    /// <param name="version">The version the block is read as.</param>
    /// <returns>True or false, or null when the sequence is missing or cannot be read.</returns>
    public static bool? Differ(string? projectRoot, BlockNode block, string tempo, (long Quarters, long Over) bar, int version)
    {
        ArgumentNullException.ThrowIfNull(block);
        try
        {
            if (SequencerBends.TextOf(projectRoot, block) is not { } text) return null;
            if (!TiedNotes.MayTieInSequence(text)) return false;
            SequenceFile seq = SequenceFile.Parse(text);
            bool unread = false;
            foreach (SeqChannel channel in seq.Channels.Where(c => c.Type == "gm"))
            {
                if (PiecesOf(seq, channel, ClipPlaces.Of(block), tempo, bar, version) is not { } pieces) unread = true;
                else if (Differ(pieces)) return true;
            }

            return unread ? null : false;
        }
        catch (Exception ex) when (ex is AmpleException or IOException or UnauthorizedAccessException)
        {
            return null;
        }
    }

    private static bool Differ(List<(int Bar, TiedNotes.Piece Piece)> pieces)
    {
        TiedNotes.Piece[] all = [.. pieces.Select(p => p.Piece)];
        ByNumber number = new();
        bool[] was = [.. pieces.Select(p => p.Piece.Tie >= 0 && number.GoesOn(p.Piece.Tie, p.Bar))];
        return TiedNotes.Meets(all, was, TiedNotes.GoOn(all, legacy: false));
    }

    // the pieces of a channel in the order the renderer plays them, or null when a row cannot be read
    private static List<(int Bar, TiedNotes.Piece Piece)>? PiecesOf(
        SequenceFile seq, SeqChannel channel, IReadOnlyList<ClipPlace>? places, string tempo, (long Quarters, long Over) bar, int version)
    {
        int ppq = int.TryParse(channel.Get("ppq"), NumberStyles.None, CultureInfo.InvariantCulture, out int own) && own is >= 1 and <= 1_000_000 ? own : 1_000_000;
        Dictionary<string, ILookup<int, StructuredMidiNote>> rows = new(StringComparer.Ordinal);
        foreach (SeqPattern pattern in seq.Patterns)
        {
            string row = seq.RowsOf(pattern).GetValueOrDefault(channel.Name, string.Empty);
            if (row.Length == 0) continue;
            if (!SequenceRows.TryRead(row, ppq, tempo, (decimal)bar.Quarters / bar.Over, out IReadOnlyList<StructuredMidiNote> notes, out _, version)) return null;
            rows.TryAdd(pattern.Name, notes.ToLookup(n => n.Bar));
        }

        // up to the end of the playlist, and once more through its loop: what follows repeats
        long end = seq.Clips.Count == 0 ? 0 : seq.Clips.Max(c => (long)c.At + c.Bars - 1);
        if (seq.Loop is { } loop) end = Math.Max(end, loop.At + (2L * loop.Bars));
        if (places is not null) end = places.Max(p => p.Offset + p.Bars);
        if (end > MostBars) return null;
        List<(int Bar, TiedNotes.Piece Piece)> pieces = [];
        for (int absolute = 1; absolute <= end; absolute++)
        {
            int begun = ClipPlaces.SourceBar(places, absolute);
            if (begun == 0) continue;
            int song = seq.SourceBar(begun);
            foreach (SeqClip clip in seq.Clips.Where(c => song >= c.At && song < c.At + c.Bars))
            {
                if (seq.Patterns.FirstOrDefault(p => p.Name == clip.Pattern) is not { } pattern || !rows.TryGetValue(pattern.Name, out ILookup<int, StructuredMidiNote>? notes)) continue;
                long start = (absolute - 1) * bar.Quarters * NotePipeline.Beat / bar.Over;
                foreach (StructuredMidiNote n in notes[((song - clip.At) % pattern.Bars) + 1]) pieces.Add((absolute, TiedNotes.PieceOf(n, 0, start)));
                if (pieces.Count > MostPieces) return null;
            }
        }

        return pieces;
    }
}
