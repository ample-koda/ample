namespace Ample.Language;

/// <summary>
/// The placements of notes that begin again (<c>placements restart</c>) go along with the clips of the instrument that plays them. Without this a clip that is moved would play silence: its
/// notes would still begin on the old bar.
/// </summary>
public static partial class Edits
{
    /// <summary>The edits of the header of the notes for other placements of the block that plays them: none when the notes go on, when the same bars are played (a split), when
    /// another block reads the notes too and would hear the change, or when the notes are not placed as the clips are.</summary>
    /// <param name="doc">The song, before the change.</param>
    /// <param name="player">The block whose placements change, as it was.</param>
    /// <param name="next">Its placements after it.</param>
    /// <returns>The edits, to be applied together with those of the block.</returns>
    public static IReadOnlyList<TextEdit> NotesFollow(AmpleDocument doc, BlockNode player, IReadOnlyList<Part> next)
    {
        ArgumentNullException.ThrowIfNull(doc);
        ArgumentNullException.ThrowIfNull(player);
        ArgumentNullException.ThrowIfNull(next);
        if (player.Parts.Count == 0 || next.Count == 0 || player.Type is "midi-clip" or "midi" || NotesOf(doc, player) is not { } clip) return [];
        if (clip.Parts.Count == 0 || !ClipPlaces.Restarts(clip) || Bars(player.Parts).SetEquals(Bars(next))) return [];
        int shift = clip.Parts.Min(p => p.At) - player.Parts.Min(p => p.At);
        List<Part> gone = [.. player.Parts.Where(p => !next.Any(n => Same(n, p))).Select(p => p with { At = p.At + shift })];
        List<Part> come = [.. next.Where(n => !player.Parts.Any(p => Same(n, p))).Select(n => n with { At = n.At + shift, Name = string.Empty })];
        if (gone.Any(g => !clip.Parts.Any(p => Same(p, g))) || come.Any(c => c.At < 1)) return [];
        bool shared = doc.Blocks.Any(b => b.Name != player.Name && b.Froms.Any(f => !f.Disabled && f.Block == clip.Name))
            || doc.Blocks.Any(b => b.Name != clip.Name && b.Parameters.Any(p => p.Value.Contains(clip.Name + ".notes", StringComparison.Ordinal)));
        if (shared) return [];
        List<Part> kept = [.. clip.Parts.Where(p => !gone.Any(g => Same(p, g)))];
        HashSet<int> played = Bars(kept);
        come = [.. come.Where(c => !Bars([c]).IsSubsetOf(played))];
        if (come.Any(c => Bars([c]).Overlaps(played))) return [];
        List<Part> parts = [.. kept.Concat(come).OrderBy(p => p.At)];
        EditResult made = parts.Count == 0 ? EditResult.Of() : Placed(doc, clip, parts);
        return made.Ok ? made.Edits : [];
    }

    /// <summary>Whether what a block plays begins again at every one of its clips.</summary>
    /// <param name="doc">The song.</param>
    /// <param name="player">The instrument, its notes or a block with a timeline of its own.</param>
    /// <returns>True when it does and there is more than one clip.</returns>
    public static bool BeginsAgain(AmpleDocument doc, BlockNode player)
    {
        ArgumentNullException.ThrowIfNull(doc);
        ArgumentNullException.ThrowIfNull(player);
        BlockNode notes = player.Type is "midi-clip" or "midi" ? player : NotesOf(doc, player) ?? player;
        return ClipPlaces.Restarts(notes) && ClipPlaces.Of(notes) is { Count: > 1 };
    }

    private static bool Same(Part a, Part b) => a.At == b.At && a.Length == b.Length;

    private static HashSet<int> Bars(IEnumerable<Part> parts) => [.. parts.SelectMany(p => Enumerable.Range(p.At, Math.Max(0, p.Length)))];

    // the midi-clip or the MIDI file behind the notes input of a block, through the note blocks between them; null when there is none
    internal static BlockNode? NotesOf(AmpleDocument doc, BlockNode player)
    {
        BlockNode now = player;
        for (int guard = 0; guard < 16; guard++)
        {
            if (now.Froms.FirstOrDefault(f => !f.Disabled && f.Input == "notes") is not { } from) return null;
            if (doc.Blocks.FirstOrDefault(b => b.Name == from.Block) is not { } up) return null;
            if (up.Type is "midi-clip" or "midi") return up;
            now = up;
        }

        return null;
    }
}
