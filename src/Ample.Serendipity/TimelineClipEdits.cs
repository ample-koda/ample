using System.Globalization;
using Ample.Language;

namespace Ample.Serendipity;

/// <summary>
/// Splitting and copying a clip of the arrangement (plan/native-studio-gaps.md C5). As <see cref="TimelineEdits"/>, only the placement in the header of the block changes:
/// a split shortens the part and writes a new part right after it (<c>at 1 for 8</c> becomes <c>at 1 for 3, 4 for 5</c>), a copy writes a new part of the same length right after
/// the clip. The name of a part (<c>as verse</c>) stays with the first piece of a split and is not copied. Each is one text change, so it is one undo step and one Redux edit.
/// </summary>
public static class TimelineClipEdits
{
    /// <summary>Splits part <paramref name="partIndex"/> of a block at a bar: the part ends before that bar and a new part starts there.</summary>
    /// <param name="doc">The parsed song.</param>
    /// <param name="text">The song text.</param>
    /// <param name="block">The block.</param>
    /// <param name="partIndex">The part (0-based).</param>
    /// <param name="bar">The first bar of the second piece; it must lie inside the part, after its first bar.</param>
    /// <returns>The new text, or why it was refused.</returns>
    /// <remarks>
    /// A split changes no music: the second piece goes on where the first one stops. A plain block plays on in its own time, so two placements say that already. A
    /// block that begins again at every placement (<c>placements restart</c>) would play its start again in the second piece: there the pieces are written by
    /// <see cref="ClipRepeats.Layout"/>, as the Playlist and the web do, with the second piece beginning later in what is played. Without
    /// <paramref name="context"/> such a split is refused.
    /// </remarks>
    /// <param name="context">The language data and the parser, for a block that begins again at every placement; null refuses the split of such a block.</param>
    public static (string? Text, string? Error) Split(AmpleDocument doc, string text, string block, int partIndex, int bar, SongEditContext? context = null)
    {
        if (Find(doc, block, partIndex) is not { } found) return (null, Missing(doc, block, partIndex));
        (BlockNode b, Part part, (int AtStart, int AtEnd, int LenStart, int LenEnd, int End) range, string raw) = found;
        int end = part.At + part.Length;   // the bar after the part
        if (bar <= part.At || bar >= end) return (null, $"A split goes at a bar inside the clip, after its first bar (bars {part.At + 1} to {end - 1}).");
        if (ClipPlaces.Restarts(b)) return GoingOn(doc, text, b, partIndex, bar, context);
        string first = (bar - part.At).ToString(CultureInfo.InvariantCulture);
        string second = ", " + bar.ToString(CultureInfo.InvariantCulture) + " for " + (end - bar).ToString(CultureInfo.InvariantCulture);
        // the length of the first piece replaces the length of the part (also an auto length: the piece has a fixed length now), the second piece follows the part
        List<TextEdit> edits =
        [
            new(b.Line + 1, range.LenStart + 1, b.Line + 1, range.LenEnd + 1, first),
            new(b.Line + 1, range.End + 1, b.Line + 1, range.End + 1, second),
        ];
        return (Edits.Apply(text, edits), null);
    }

    /// <summary>Copies part <paramref name="partIndex"/> of a block to the bars right after it (the same length, no name).</summary>
    /// <param name="doc">The parsed song.</param>
    /// <param name="text">The song text.</param>
    /// <param name="block">The block.</param>
    /// <param name="partIndex">The part (0-based).</param>
    /// <returns>The new text, or why it was refused.</returns>
    public static (string? Text, string? Error) CopyAfter(AmpleDocument doc, string text, string block, int partIndex)
    {
        if (Edits.OnLines(doc, text, null, (d, t) => CopyAfter(d, t, block, partIndex)) is { } spread) return spread;
        if (Find(doc, block, partIndex) is not { } found) return (null, Missing(doc, block, partIndex));
        (BlockNode b, Part part, (int AtStart, int AtEnd, int LenStart, int LenEnd, int End) range, string _) = found;
        int at = part.At + part.Length;
        if ((long)at + part.Length - 1 > TimelineEdits.MaxBar) return (null, $"The copy would end after bar {TimelineEdits.MaxBar}.");
        Part? hit = b.Parts.Where((p, i) => i != partIndex && p.At < at + part.Length && at < p.At + p.Length).FirstOrDefault();
        if (hit is not null) return (null, $"The copy would lie over the clip at bar {hit.At} of \"{block}\": move that clip first.");
        string copy = ", " + at.ToString(CultureInfo.InvariantCulture) + " for " + part.Length.ToString(CultureInfo.InvariantCulture);
        IReadOnlyList<TextEdit> notes = Edits.NotesFollow(doc, b, [.. b.Parts, new Part(at, part.Length, string.Empty)]);   // notes that begin again at every clip
        return (Edits.Apply(text, [new TextEdit(b.Line + 1, range.End + 1, b.Line + 1, range.End + 1, copy), .. notes]), null);
    }

    // the split of a block that begins again at every placement: the second piece skips what the first one played
    private static (string? Text, string? Error) GoingOn(AmpleDocument doc, string text, BlockNode b, int partIndex, int bar, SongEditContext? context)
    {
        const string Refused = "begins again at every clip, so its second piece would play the start again";
        if (context is null) return (null, $"\"{b.Name}\" {Refused}. Split it in the Playlist.");
        if (Edits.OnLines(doc, text, b.Name, (d, t) => Split(d, t, b.Name, partIndex, bar, context)) is { } spread) return spread;
        // the layout counts the clips of the first block of the line that has any, in the order of its header: when a block that plays these notes (also through
        // another block) has other clips, or the same ones in another order, part n here is not clip n there
        if (PlaysElsewhere(doc, b) is { } elsewhere)
        {
            return (null, $"\"{b.Name}\" begins again at every clip, and \"{elsewhere.Name}\" plays it at other bars. Split the clip of \"{elsewhere.Name}\" instead.");
        }

        ClipBars meter = ClipBars.Of(doc.Project, 1);
        if (!meter.Same) return (null, $"\"{b.Name}\" {Refused}, and the meter changes in this song.");
        Part part = b.Parts[partIndex];
        long first = (bar - part.At) * meter.First;
        List<ClipWish> wishes = [.. b.Parts.Select((p, i) => new ClipWish(i, new ClipSpot(p.At, 0), (i == partIndex ? bar - p.At : p.Length) * meter.First))];
        wishes.Add(new ClipWish(partIndex, new ClipSpot(bar, 0), (part.Length * meter.First) - first, first));
        SongEditResult made = ClipRepeats.Layout(text, context, b.Name, wishes);
        return (made.Text, made.Error);
    }

    // a block down the line from these notes whose clips are not these clips, one for one in the order they are written
    private static BlockNode? PlaysElsewhere(AmpleDocument doc, BlockNode notes)
    {
        HashSet<string> seen = new(StringComparer.Ordinal) { notes.Name };
        for (BlockNode now = notes; ;)
        {
            BlockNode[] readers = [.. doc.Blocks.Where(r => r.Froms.Any(f => !f.Disabled && f.Block == now.Name))];
            if (readers.FirstOrDefault(r => r.Parts.Count > 0 && !r.Parts.Select(x => (x.At, x.Length)).SequenceEqual(notes.Parts.Select(x => (x.At, x.Length)))) is { } other) return other;
            if (readers.Length != 1 || !seen.Add(readers[0].Name)) return null;
            now = readers[0];
        }
    }

    private static (BlockNode Block, Part Part, (int AtStart, int AtEnd, int LenStart, int LenEnd, int End) Range, string Raw)? Find(AmpleDocument doc, string block, int partIndex)
    {
        ArgumentNullException.ThrowIfNull(doc);
        BlockNode? b = doc.Blocks.FirstOrDefault(x => string.Equals(x.Name, block, StringComparison.Ordinal));
        if (b is null || partIndex < 0 || partIndex >= b.Parts.Count || b.Line < 0 || b.Line >= doc.Lines.Count) return null;
        string raw = doc.Lines[b.Line];
        List<(int AtStart, int AtEnd, int LenStart, int LenEnd, int End)>? ranges = TimelineEdits.FindPartRanges(raw);
        if (ranges is null || ranges.Count != b.Parts.Count) return null;
        return (b, b.Parts[partIndex], ranges[partIndex], raw);
    }

    private static string Missing(AmpleDocument doc, string block, int partIndex)
    {
        BlockNode? b = doc.Blocks.FirstOrDefault(x => string.Equals(x.Name, block, StringComparison.Ordinal));
        if (b is null) return $"There is no block named \"{block}\".";
        if (partIndex < 0 || partIndex >= b.Parts.Count) return $"Block \"{block}\" has no part {partIndex + 1}.";
        return $"The placement of block \"{block}\" could not be read from its header; edit it in the source.";
    }
}
